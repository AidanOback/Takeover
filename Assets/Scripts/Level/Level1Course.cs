using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// Level 1's game rules and shared state: co-op devices, the cube gate, team checkpoints, lives,
// lava/fall deaths, the finish pad, and win / game over. Everything authoritative runs on the server.
public sealed class Level1Course : NetworkBehaviour
{
    public enum GameState : byte { Playing, Won, Lost }
    public static Level1Course Instance { get; private set; }

    [Header("Wiring (set by the Level 1 builder)")]
    public CoopDevice[] devices;
    public CoopBridge[] bridges;
    public CubeSocket[] sockets;
    public Transform gate;
    public Vector3 gateOpenOffset = new Vector3(0, -4.8f, 0);
    public Checkpoint[] checkpoints;      // 0 = start
    public BoxCollider finishArea;

    [Header("Rules")]
    public float lavaSurfaceY = -3f;
    public float voidY = -40f;
    public int startingLives = 8;
    public string levelName = "LEVEL 1  •  THE CALDERA";

    public readonly NetworkVariable<uint> ActiveDevices = new NetworkVariable<uint>(0);
    public readonly NetworkVariable<byte> SocketsFilled = new NetworkVariable<byte>(0);
    public readonly NetworkVariable<int> TeamCheckpoint = new NetworkVariable<int>(0);
    public readonly NetworkVariable<int> Lives = new NetworkVariable<int>(8);
    public readonly NetworkVariable<int> Deaths = new NetworkVariable<int>(0);
    public readonly NetworkVariable<double> StartTime = new NetworkVariable<double>(0);
    public readonly NetworkVariable<float> FinishSeconds = new NetworkVariable<float>(0);
    public readonly NetworkVariable<GameState> State = new NetworkVariable<GameState>(GameState.Playing);

    public bool Finished => IsSpawned && State.Value != GameState.Playing;
    public bool GateOpen => sockets != null && sockets.Length > 0 && SocketsFilled.Value == (byte)((1 << sockets.Length) - 1);
    public float ElapsedSeconds => !IsSpawned ? 0 : State.Value != GameState.Playing ? FinishSeconds.Value :
        (float)(NetworkManager.ServerTime.Time - StartTime.Value);

    private readonly List<KeyValuePair<ulong, Vector3>> bodies = new List<KeyValuePair<ulong, Vector3>>();
    private readonly Dictionary<ulong, float> deathCooldown = new Dictionary<ulong, float>();
    // A body's feet are about 1.08 m under its centre (the controller's skin keeps it 8 cm off the surface),
    // so a body standing on the lava has its feet this close to it.
    private const float LavaTouch = 0.3f;
    private float gateProgress;
    private Vector3 gateClosed;
    private bool restarting;
    private float graceUntil;

    private void Awake()
    {
        Instance = this;
        if (devices == null) devices = new CoopDevice[0];
        if (bridges == null) bridges = new CoopBridge[0];
        if (sockets == null) sockets = new CubeSocket[0];
        if (checkpoints == null) checkpoints = new Checkpoint[0];
        for (int i = 0; i < devices.Length; i++) if (devices[i] != null) devices[i].index = i;
        for (int i = 0; i < sockets.Length; i++) if (sockets[i] != null) sockets[i].index = i;
        for (int i = 0; i < checkpoints.Length; i++) if (checkpoints[i] != null) checkpoints[i].index = i;
        if (gate != null) gateClosed = gate.position;
    }

    public override void OnNetworkSpawn()
    {
        Instance = this;
        State.OnValueChanged += OnStateChanged;
        TeamCheckpoint.OnValueChanged += OnCheckpointChanged;
        if (IsServer)
        {
            Lives.Value = startingLives;
            StartTime.Value = NetworkManager.ServerTime.Time;
            // Players arrive still standing where they were in the last scene (the tutorial is below the lava's
            // height) and move to their spawn points a moment later. Nobody dies before that.
            graceUntil = Time.time + 3f;
            // Start the level with empty hotbars so cubes from the tutorial or a previous run don't carry over.
            foreach (var client in NetworkManager.ConnectedClientsList)
            {
                var inventory = client.PlayerObject != null ? client.PlayerObject.GetComponent<HotbarInventory>() : null;
                if (inventory != null && inventory.Slots != null)
                    for (int i = 0; i < inventory.Slots.Count; i++) inventory.Slots[i] = HotbarItems.Empty;
            }
        }
        if (IsClient)
        {
            new GameObject("Level HUD").AddComponent<LevelHUD>();
            if (State.Value != GameState.Playing) OnStateChanged(GameState.Playing, State.Value);
        }
        ApplyLevelAtmosphere();
    }

    public override void OnNetworkDespawn()
    {
        State.OnValueChanged -= OnStateChanged;
        TeamCheckpoint.OnValueChanged -= OnCheckpointChanged;
    }

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    public bool IsDeviceActive(int index) => IsSpawned && index >= 0 && index < 32 && (ActiveDevices.Value & (1u << index)) != 0;
    public bool IsSocketFilled(int index) => IsSpawned && (SocketsFilled.Value & (1 << index)) != 0;

    public static Transform BodyOf(ulong clientId)
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || !manager.ConnectedClients.TryGetValue(clientId, out var client) || client.PlayerObject == null) return null;
        return client.PlayerObject.transform;
    }

    public Checkpoint CurrentCheckpoint => checkpoints[Mathf.Clamp(TeamCheckpoint.Value, 0, checkpoints.Length - 1)];

    // ---------------- every client: visuals ----------------
    private void Update()
    {
        if (!IsSpawned) return;
        for (int i = 0; i < devices.Length; i++) if (devices[i] != null) devices[i].ShowActive(IsDeviceActive(i));
        for (int i = 0; i < sockets.Length; i++) if (sockets[i] != null) sockets[i].ShowFilled(IsSocketFilled(i));
        for (int i = 0; i < checkpoints.Length; i++) if (checkpoints[i] != null) checkpoints[i].ShowReached(i <= TeamCheckpoint.Value);
        if (gate != null)
        {
            float before = gateProgress;
            gateProgress = Mathf.MoveTowards(gateProgress, GateOpen ? 1 : 0, Time.deltaTime / 2.2f);
            if (before == 0 && gateProgress > 0) { Sfx.Play(Sfx.Id.Clunk, gate.position, 1f); Sfx.Play(Sfx.Id.Rumble, gate.position, 0.6f); }
            gate.position = gateClosed + gateOpenOffset * Mathf.SmoothStep(0, 1, gateProgress);
            if (gateProgress >= 1 && gate.gameObject.activeSelf) gate.gameObject.SetActive(false);
        }
        if (IsServer) ServerUpdate();
    }

    // ---------------- server: rules ----------------
    private void ServerUpdate()
    {
        bodies.Clear();
        foreach (var client in NetworkManager.ConnectedClientsList)
            if (client.PlayerObject != null) bodies.Add(new KeyValuePair<ulong, Vector3>(client.ClientId, client.PlayerObject.transform.position));

        if (State.Value != GameState.Playing) return;

        foreach (var body in bodies)
        {
            Vector3 p = body.Value;
            if (deathCooldown.TryGetValue(body.Key, out float until) && Time.time < until) continue;
            if (Time.time >= graceUntil && p.y - 1f < lavaSurfaceY + LavaTouch) { ServerKill(body.Key, p.y < voidY ? PlayerDeaths.Cause.Fall : PlayerDeaths.Cause.Lava); continue; }
            if (GameplayInput.IsGhost(body.Key)) continue;
            for (int i = TeamCheckpoint.Value + 1; i < checkpoints.Length; i++)
                if (checkpoints[i] != null && checkpoints[i].Contains(p)) { TeamCheckpoint.Value = i; break; }
        }

        uint bits = 0;
        for (int i = 0; i < devices.Length && i < 32; i++)
        {
            if (devices[i] == null) continue;
            devices[i].ServerTick(bodies);
            if (devices[i].ServerHasHolders) bits |= 1u << i;
        }
        if (ActiveDevices.Value != bits) ActiveDevices.Value = bits;

        if (finishArea != null && bodies.Count > 0 && (PossessionManager.Instance == null ||
            PossessionManager.Instance.Phase.Value == PossessionManager.PossessionPhase.None))
        {
            bool everyone = true;
            foreach (var body in bodies) if (!finishArea.bounds.Contains(body.Value)) { everyone = false; break; }
            if (everyone) EndGame(GameState.Won);
        }
    }

    // Players standing on bridges that only `device` is keeping up.
    public void ServerDependentsOf(CoopDevice device, List<ulong> into)
    {
        if (!IsServer) return;
        foreach (var bridge in bridges)
        {
            if (bridge == null || !bridge.IsUp || !bridge.DrivenBy(device) || !IsDeviceActive(device.index)) continue;
            bool otherDriver = false;
            foreach (var driver in bridge.drivers)
                if (driver != null && driver != device && IsDeviceActive(driver.index)) { otherDriver = true; break; }
            if (otherDriver) continue;
            foreach (var body in bodies)
                if (bridge.Contains(body.Value) && !into.Contains(body.Key)) into.Add(body.Key);
        }
    }

    public void ServerSetCrankHold(ulong clientId, int deviceIndex, bool hold)
    {
        if (!IsServer || State.Value != GameState.Playing || deviceIndex < 0 || deviceIndex >= devices.Length) return;
        if (devices[deviceIndex] is CoopCrank crank) crank.ServerSetHeld(clientId, hold);
    }

    public bool ServerTryInsertCube(ulong clientId, int socketIndex, HotbarInventory inventory)
    {
        if (!IsServer || State.Value != GameState.Playing || socketIndex < 0 || socketIndex >= sockets.Length || IsSocketFilled(socketIndex)) return false;
        var socket = sockets[socketIndex];
        var body = BodyOf(clientId);
        if (socket == null || body == null || inventory == null || inventory.SelectedItem != socket.requiredItem) return false;
        if (Vector3.Distance(body.position, socket.transform.position) > CubeSocket.UseRange + 1.5f) return false;
        inventory.Slots[inventory.SelectedSlot.Value] = HotbarItems.Empty;
        SocketsFilled.Value = (byte)(SocketsFilled.Value | (1 << socketIndex));
        if (GateOpen) ToastRpc("The gate is opening!", 0);
        return true;
    }

    // ---------------- deaths and respawns ----------------
    public void ServerKill(ulong clientId, PlayerDeaths.Cause cause)
    {
        if (!IsServer || State.Value != GameState.Playing) return;
        var body = BodyOf(clientId);
        if (body == null) return;
        deathCooldown[clientId] = Time.time + 2f;
        bool possessedBody = GameplayInput.IsGhost(clientId);
        foreach (var device in devices) if (device != null) device.ServerForget(clientId);
        if (!possessedBody)
        {
            Deaths.Value++;
            Lives.Value = Mathf.Max(0, Lives.Value - 1);
        }
        DeathFxRpc(body.position, clientId, (byte)cause);
        PlayerDeaths.RaiseDied(clientId, cause, possessedBody);
        if (Lives.Value <= 0) { EndGame(GameState.Lost); return; }
        if (PlayerDeaths.OverrideRespawn != null && PlayerDeaths.OverrideRespawn(clientId, cause)) return;
        Respawn(clientId);
    }

    public void Respawn(ulong clientId)
    {
        if (!IsServer) return;
        var checkpoint = CurrentCheckpoint;
        if (checkpoint == null || checkpoint.spawn == null) return;
        int slot = 0;
        foreach (var id in NetworkManager.ConnectedClientsIds) { if (id == clientId) break; slot++; }
        deathCooldown[clientId] = Time.time + 1.5f;
        var body = BodyOf(clientId);
        var gameplay = body != null ? body.GetComponent<PlayerGameplay>() : null;
        if (gameplay != null) gameplay.TeleportOwnerRpc(checkpoint.SpawnFor(slot), checkpoint.spawn.rotation);
    }

    // Everyone back to the team checkpoint (use this for "everyone resets when the AI kills a player").
    public void RespawnEveryone()
    {
        if (!IsServer) return;
        foreach (var id in NetworkManager.ConnectedClientsIds) Respawn(id);
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void DeathFxRpc(Vector3 position, ulong clientId, byte cause)
    {
        RuntimeArt.Burst(position + Vector3.down * 0.8f, new Color(1f, 0.45f, 0.1f), 50, 6f, 0.35f, 1.2f, 0.6f);
        RuntimeArt.Burst(position, new Color(0.15f, 0.12f, 0.12f), 25, 2.5f, 0.6f, 1.8f, -0.15f);
        Sfx.Play(Sfx.Id.Sizzle, position, 1f);
        var hud = LevelHUD.Instance;
        if (hud == null) return;
        bool me = NetworkManager.LocalClientId == clientId;
        string what = cause == (byte)PlayerDeaths.Cause.Fall ? "fell" : "fell into the lava";
        if (me) { hud.Flash(new Color(1f, 0.25f, 0.05f, 0.75f)); hud.Toast("You " + what + "!", 1); }
        else hud.Toast(NameOf(clientId) + " " + what + ".", 1);
    }

    [Rpc(SendTo.ClientsAndHost)]
    public void ToastRpc(string text, byte style)
    {
        if (LevelHUD.Instance != null) LevelHUD.Instance.Toast(text, style);
    }

    public static string NameOf(ulong clientId)
    {
        foreach (var plate in FindObjectsByType<PlayerNameplate>())
            if (plate.OwnerClientId == clientId) return plate.DisplayName;
        return "Player " + (clientId + 1);
    }

    private void OnCheckpointChanged(int previous, int current)
    {
        if (current <= previous || current >= checkpoints.Length) return;
        var cp = checkpoints[current];
        if (cp != null) Sfx.Play(Sfx.Id.Chime, cp.transform.position, 1f);
        if (LevelHUD.Instance != null) LevelHUD.Instance.Toast("Checkpoint " + current + " reached", 2);
    }

    // ---------------- win / game over ----------------
    private void EndGame(GameState result)
    {
        if (!IsServer || State.Value != GameState.Playing) return;
        FinishSeconds.Value = (float)(NetworkManager.ServerTime.Time - StartTime.Value);
        State.Value = result;
        foreach (var device in devices) if (device != null) device.ServerForgetAll();
        if (PossessionManager.Instance != null && PossessionManager.Instance.Phase.Value != PossessionManager.PossessionPhase.None)
            PossessionManager.Instance.EndPossession();
    }

    private void OnStateChanged(GameState previous, GameState current)
    {
        if (current == GameState.Playing) return;
        EndScreen.Show(current == GameState.Won, ElapsedSeconds, Deaths.Value, Lives.Value);
    }

    // Host only: replay the level from the start.
    public void RestartLevel()
    {
        if (!IsServer || restarting) return;
        restarting = true;
        var status = NetworkManager.SceneManager.LoadScene(gameObject.scene.name, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started) { restarting = false; Debug.LogError("Could not restart level: " + status); }
    }

    private void ApplyLevelAtmosphere()
    {
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.32f, 0.16f, 0.13f);
        RenderSettings.fogStartDistance = 45f;
        RenderSettings.fogEndDistance = 190f;
    }
}
