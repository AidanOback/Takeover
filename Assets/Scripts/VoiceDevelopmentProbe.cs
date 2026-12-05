#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Reflection;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

// Opt-in only: headless development client for the repeatable two-process check.
// No code runs in a normal player session, and release builds exclude this file.
public sealed class VoiceDevelopmentProbe : MonoBehaviour
{
    private ushort sequence;
    private float nextSend;
    private bool attemptedFinish;
    private bool sendVoice = true;
    private bool loggedTutorialReveal, loggedTutorialFinish;
    // Starts the voice test player when the game is launched with -takeover-voice-probe.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Launch()
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-takeover-voice-probe") < 0) return;
        var obj = new GameObject("Development voice probe"); GameSession.KeepForever(obj); obj.AddComponent<VoiceDevelopmentProbe>();
    }
    // Joins the host as a second player.
    private IEnumerator Start()
    {
        yield return null;
        NetworkManager.Singleton.OnClientConnectedCallback += OnConnected;
        NetworkManager.Singleton.StartClient();
    }
    // Once connected, listens for the host's test messages.
    private void OnConnected(ulong client)
    {
        var manager = NetworkManager.Singleton;
        if (client != manager.LocalClientId) return;
        manager.CustomMessagingManager.RegisterNamedMessageHandler("Takeover.Probe.Voice", (sender, reader) =>
        {
            if (sender != NetworkManager.ServerClientId) return;
            reader.ReadValueSafe(out bool enabled); sendVoice = enabled;
        });
        manager.CustomMessagingManager.RegisterNamedMessageHandler("Takeover.Probe.Exchange", (sender, reader) =>
        {
            if (sender != NetworkManager.ServerClientId) return;
            reader.ReadValueSafe(out ulong id); StartCoroutine(ExchangeItem(id));
        });
        manager.CustomMessagingManager.RegisterNamedMessageHandler("Takeover.Probe.TutorialGhost", (sender, reader) =>
        {
            if (sender == NetworkManager.ServerClientId) StartCoroutine(TutorialGhostCheck());
        });
    }
    // Test: plays through the ghost part of the tutorial and logs the result.
    private IEnumerator TutorialGhostCheck()
    {
        var course = TutorialCourse.Instance;
        var player = NetworkManager.Singleton.LocalClient.PlayerObject;
        var actor = player.GetComponent<TutorialPlayer>();
        player.GetComponent<PlayerMovement>().TeleportPlayer(course.checkpointSpawn.position, Quaternion.identity);
        float until = Time.unscaledTime + 7;
        while (!GameplayInput.IsGhost(actor.OwnerClientId) && Time.unscaledTime < until) yield return null;
        if (!GameplayInput.IsGhost(actor.OwnerClientId)) { Debug.LogError("PROBE tutorial remote possession failed"); yield break; }
        var camera = (Camera)typeof(TutorialPlayer).GetField("ghostView", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(actor);
        var ghost = camera.GetComponentInParent<GhostMovement>();
        var controller = ghost.GetComponent<CharacterController>();
        Vector3 eye = course.ghostSwitch.bounds.center + new Vector3(0, 0.5f, -2);
        controller.enabled = false; ghost.transform.SetPositionAndRotation(eye - camera.transform.localPosition, Quaternion.identity); controller.enabled = true;
        camera.transform.rotation = Quaternion.LookRotation(course.ghostSwitch.bounds.center - camera.transform.position);
        typeof(GhostMovement).GetField("pitch", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ghost, camera.transform.localEulerAngles.x);
        Physics.SyncTransforms();
        yield return new WaitForSecondsRealtime(0.4f);
        actor.UseGhostSwitch();
        yield return new WaitForSecondsRealtime(0.4f);
        if (GameplayInput.IsGhost(actor.OwnerClientId)) Debug.LogError("PROBE tutorial remote switch failed");
        else Debug.Log("PROBE PASS remote ghost used switch and body restored");
    }
    // Test: picks an item up and drops it again, and logs the result.
    private IEnumerator ExchangeItem(ulong id)
    {
        var manager = NetworkManager.Singleton;
        var inventory = manager.LocalClient.PlayerObject.GetComponent<HotbarInventory>();
        if (!manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var item)) { Debug.LogError("PROBE exchange: item missing"); yield break; }
        foreach (var station in FindObjectsByType<FaceCustomizationStation>()) station.DoneEditing();
        var controller = inventory.GetComponent<CharacterController>();
        controller.enabled = false; inventory.transform.position = item.transform.position + Vector3.right * 1.3f + Vector3.up * 0.5f; controller.enabled = true;
        Physics.SyncTransforms();
        yield return new WaitForSecondsRealtime(0.5f);
        typeof(HotbarInventory).GetMethod("RequestPickupServerRpc", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(inventory, new object[] { new NetworkObjectReference(item) });
        yield return new WaitForSecondsRealtime(0.5f);
        if (inventory.SelectedItem == 0) { Debug.LogError("PROBE exchange: pickup failed"); yield break; }
        byte color = inventory.SelectedItem;
        Debug.Log("PROBE picked up color " + color);
        inventory.DropSelected();
        yield return new WaitForSecondsRealtime(0.5f);
        if (inventory.SelectedItem != 0) Debug.LogError("PROBE exchange: drop failed");
        else Debug.Log("PROBE dropped color " + color + "; PASS exchange");
    }
    // Every frame: log changes in the possession so a test can read them.
    private void Update()
    {
        var manager = NetworkManager.Singleton;
        var possession = PossessionManager.Instance;
        if (manager == null || !manager.IsConnectedClient || possession == null || !possession.IsSpawned) return;
        if (!loggedTutorialReveal && TutorialCourse.Instance != null && TutorialCourse.Instance.PathRevealed.Value)
        { loggedTutorialReveal = true; Debug.Log("PROBE tutorial revealed platforms replicated"); }
        if (!loggedTutorialFinish && FindAnyObjectByType<TutorialFinishedMessage>() != null)
        { loggedTutorialFinish = true; Debug.Log("PROBE tutorial finished message received in " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name); }
        // A non-possessed remote client must not be allowed to finish the host's task.
        if (GameVoiceChat.PossessionMuted && possession.PossessedClientId.Value != manager.LocalClientId && !attemptedFinish)
        { attemptedFinish = true; possession.FinishGhostTaskRpc(); Debug.Log("PROBE attempted unauthorized completion"); }
        if (!sendVoice || Time.unscaledTime < nextSend) return;
        nextSend = Time.unscaledTime + 0.032f;
        var frame = new float[VoiceCodec.FrameSamples];
        for (int i = 0; i < frame.Length; i++) frame[i] = 0.1f * Mathf.Sin(i * 2 * Mathf.PI * 440 / VoiceCodec.SampleRate);
        var packet = VoiceCodec.Encode(frame);
        using var writer = new FastBufferWriter(VoiceCodec.PacketBytes + 6, Allocator.Temp);
        writer.WriteValueSafe(possession.VoiceEpoch.Value); writer.WriteValueSafe(++sequence); writer.WriteBytesSafe(packet);
        // Deliberately send while possessed too, testing the server's blackout enforcement.
        manager.CustomMessagingManager.SendNamedMessage("Takeover.Voice.Up.v1", NetworkManager.ServerClientId, writer, NetworkDelivery.Unreliable);
    }
}
#endif
