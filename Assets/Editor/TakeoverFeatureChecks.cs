using System;
using System.Linq;
using System.Reflection;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

// Run through Unity MCP or the menu. Runtime checks operate only on a fresh Play Mode session.
public static class TakeoverFeatureChecks
{
    public static string LastResult { get; private set; } = "Not run";
    private static int step;
    private static double next;
    private static HotbarInventory inventory;
    private static Vector3 initialPosition;
    private static int passed;
    private static uint epoch;

    // Menu item: checks the voice code and that the item prefabs are installed.
    [MenuItem("Takeover/Checks/Audio and installed assets")]
    public static void RunDataChecks()
    {
        var samples = new float[VoiceCodec.FrameSamples];
        for (int i = 0; i < samples.Length; i++) samples[i] = (float)Math.Sin(i * 2 * Math.PI * 440 / VoiceCodec.SampleRate) * 0.3f;
        var packet = VoiceCodec.Encode(samples);
        var decoded = VoiceCodec.Decode(packet);
        double error = samples.Select((v, i) => (double)(v - decoded[i]) * (v - decoded[i])).Average();
        Check(packet.Length == VoiceCodec.PacketBytes && error < 0.001, "ADPCM speech-band signal quality");
        Check(VoiceCodec.Decode(new byte[2]) == null, "Reject short voice packets");
        packet[2] = 255;
        Check(VoiceCodec.Decode(packet) == null, "Reject corrupt ADPCM state");
        Check(VoiceCodec.IsNewer(0, 65535) && !VoiceCodec.IsNewer(65535, 0) && !VoiceCodec.IsNewer(10, 10), "Voice sequence rollover and replay rejection");
        var random = new System.Random(47);
        var filter = new VoiceNoiseSuppressor();
        double inputPower = 0, outputPower = 0;
        for (int frame = 0; frame < 150; frame++)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = (float)(random.NextDouble() * 2 - 1) * 0.006f;
                if (frame > 100) inputPower += samples[i] * samples[i];
            }
            filter.Process(samples, true);
            foreach (float value in samples)
            {
                Check(!float.IsNaN(value) && Math.Abs(value) <= 0.951f, "DSP stays finite and limited");
                if (frame > 100) outputPower += value * value;
            }
        }
        Check(outputPower < inputPower * 0.4, "Steady background noise is suppressed");
        var bypass = new VoiceNoiseSuppressor();
        double bypassPower = 0;
        for (int frame = 0; frame < 10; frame++)
        {
            for (int i = 0; i < samples.Length; i++) samples[i] = 0.3f * (float)Math.Sin((frame * samples.Length + i) * 2 * Math.PI * 440 / VoiceCodec.SampleRate);
            bypass.Process(samples, false);
            if (frame > 1) foreach (float sample in samples) bypassPower += sample * sample;
        }
        Check(bypassPower / (8 * samples.Length) > 0.03, "Suppression bypass preserves speech");
        Check(HotbarItems.WrapSlot(-1) == 4 && HotbarItems.WrapSlot(5) == 0, "Hotbar wraparound");
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player.prefab");
        Check(prefab.GetComponent<HotbarInventory>() != null, "Player hotbar installed");
        Check(prefab.GetComponent<PlayerNameplate>() != null, "Player nameplate installed");
        var prefabSettings = new SerializedObject(prefab.GetComponent<HotbarInventory>());
        var pickups = prefabSettings.FindProperty("pickupPrefabs");
        Check(pickups.arraySize == 5, "Five drop prefabs configured");
        for (int i = 0; i < pickups.arraySize; i++) Check(pickups.GetArrayElementAtIndex(i).objectReferenceValue != null, "Drop prefab reference " + i);
        var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/DefaultNetworkPrefabs.asset");
        Check(list.PrefabList.Count(p => p.Prefab != null && p.Prefab.GetComponent<CubePickup>() != null) == 5, "Five registered pickup colors");
        LastResult = "PASS: codec quality, malformed packets, sequence rollover, noise suppression, bypass, slot wrapping and installed prefabs. Noise power ratio=" + (outputPower / inputPower).ToString("F3");
        Debug.Log(LastResult);
    }

    // Starts a host and runs the in-game checks one step at a time.
    public static void StartHostChecks()
    {
        if (!Application.isPlaying || NetworkManager.Singleton == null || NetworkManager.Singleton.IsListening)
            throw new InvalidOperationException("Run in a fresh Play Mode session before connecting.");
        step = 0; passed = 0; next = EditorApplication.timeSinceStartup + 1;
        LastResult = "Running host integration checks";
        NetworkManager.Singleton.StartHost();
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
    }
    // Runs the next step of the in-game checks.
    private static void Tick()
    {
        if (!Application.isPlaying) { EditorApplication.update -= Tick; return; }
        if (EditorApplication.timeSinceStartup < next) return;
        next = EditorApplication.timeSinceStartup + 0.25;
        try
        {
            if (step == 0)
            {
                inventory = NetworkManager.Singleton.LocalClient.PlayerObject.GetComponent<HotbarInventory>();
                initialPosition = inventory.transform.position;
                bool empty = inventory.Slots.Count == 5;
                foreach (byte value in inventory.Slots) empty &= value == 0;
                Check(empty, "Five empty slots on spawn");
                Check(UnityEngine.Object.FindAnyObjectByType<HotbarHUD>() != null, "Owner HUD created");
                Check(GameVoiceChat.Instance != null, "Voice service installed");
                Check(inventory.GetComponent<PlayerNameplate>().DisplayName == "Aidan", "First player defaults to Aidan");
                var hud = UnityEngine.Object.FindAnyObjectByType<HotbarHUD>();
                Check(hud.transform.Find("Controls") == null && hud.transform.Find("Inventory heading") == null &&
                    hud.transform.Find("Voice status") == null, "Extra HUD text removed");
            }
            else if (step >= 1 && step <= 5)
            {
                var item = UnityEngine.Object.FindObjectsByType<CubePickup>().First(p => p.itemId == step);
                Teleport(item.transform.position + Vector3.back * 1.2f + Vector3.up * 0.5f);
                Invoke("RequestPickupServerRpc", new NetworkObjectReference(item.NetworkObject));
                Check(inventory.Slots[step - 1] == step, "Pickup color " + step);
            }
            else if (step == 6)
            {
                Check(!inventory.TryAddOnServer(1), "Reject pickup when hotbar full");
                inventory.SwapSlots(0, 4);
                Check(inventory.Slots[0] == 5 && inventory.Slots[4] == 1, "Swap occupied slots through RPC");
                Invoke("SwapSlotsServerRpc", -1, 6);
                Check(inventory.Slots[0] == 5, "Reject invalid slot indices");
                inventory.SelectSlot(-1);
                Check(inventory.SelectedSlot.Value == 4, "Scroll wraps below first slot");
                inventory.SelectSlot(5);
                Check(inventory.SelectedSlot.Value == 0, "Scroll wraps above last slot");
                foreach (var station in UnityEngine.Object.FindObjectsByType<FaceCustomizationStation>()) station.DoneEditing();
                Teleport(TutorialCourse.Instance != null ? TutorialCourse.Instance.startSpawn.position : new Vector3(0, -4, -8));
                inventory.DropSelected();
                Check(inventory.Slots[0] == 0, "Drop clears selected slot");
                var dropped = UnityEngine.Object.FindObjectsByType<CubePickup>().First(p => p.IsSpawned && !p.NetworkObject.InScenePlaced);
                Check(dropped.itemId == 5, "Dropped cube preserves color");
                var reference = new NetworkObjectReference(dropped.NetworkObject);
                Invoke("RequestPickupServerRpc", reference);
                Invoke("RequestPickupServerRpc", reference);
                Check(inventory.Slots[0] == 5, "Dropped cube can be picked up exactly once");
                if (TutorialCourse.Instance != null)
                {
                    Teleport(initialPosition);
                    LastResult = "PASS: " + passed + " hotbar/name/drop assertions. Use TutorialPlayValidation.Run for the tutorial possession sequence.";
                    Debug.Log(LastResult); EditorApplication.update -= Tick; return;
                }
                var manager = PossessionManager.Instance;
                epoch = manager.VoiceEpoch.Value;
                manager.PossessedClientId.Value = inventory.OwnerClientId;
                manager.Phase.Value = PossessionManager.PossessionPhase.Active;
            }
            else if (step == 7)
            {
                Check(GameVoiceChat.PossessionMuted, "Everyone's voice blocked during possession");
                inventory.SwapSlots(0, 1);
                Check(inventory.Slots[0] == 5, "Ghost cannot rearrange items");
                Invoke("DropSelectedServerRpc");
                Check(inventory.Slots[0] == 5, "Ghost cannot drop items");
                PossessionManager.Instance.FinishGhostTaskRpc();
                Check(PossessionManager.Instance.Phase.Value == PossessionManager.PossessionPhase.None, "Ghost task completion ends possession");
                Check(!GameVoiceChat.PossessionMuted && PossessionManager.Instance.VoiceEpoch.Value != epoch, "Voice restored with a fresh epoch");
                Teleport(initialPosition);
                LastResult = "PASS: " + passed + " host integration assertions (names, minimal HUD, pickups, drops, color, double pickup prevention, swaps, wrapping and possession).";
                Debug.Log(LastResult); EditorApplication.update -= Tick;
            }
            step++;
        }
        catch (Exception exception)
        {
            LastResult = "FAIL at host step " + step + ": " + exception;
            Debug.LogError(LastResult); EditorApplication.update -= Tick;
        }
    }
    private static void Invoke(string name, params object[] arguments) => typeof(HotbarInventory).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(inventory, arguments);
    // Moves the test player to a position.
    private static void Teleport(Vector3 position)
    {
        var controller = inventory.GetComponent<CharacterController>();
        controller.enabled = false; inventory.transform.position = position; controller.enabled = true;
        Physics.SyncTransforms();
    }
    // Counts a passed check, or stops with an error if it failed.
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        passed++;
    }
}
