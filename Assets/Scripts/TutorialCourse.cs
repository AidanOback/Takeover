using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// The tutorial. The first player to land on platform 03 starts a possession of a random player. Then:
//   team task:  everyone stands on a glowing plate (one per player, the possessed body included) to
//               charge the bridge. The bridge path appears at 100%. The AI holds a plate like a good
//               teammate and sabotages it quietly; it only steps off openly when the bridge is nearly charged.
//   ghost task: fly to the switch by the exit (a purple beam marks it), look at it and press E to break free.
// The green exit pad needs the bridge open and nobody possessed.
public sealed class TutorialCourse : NetworkBehaviour
{
    public static TutorialCourse Instance { get; private set; }
    public const float SwitchUseDistance = 4f;
    public readonly NetworkVariable<bool> PossessionTriggered = new NetworkVariable<bool>(false);
    public readonly NetworkVariable<bool> PathRevealed = new NetworkVariable<bool>(false);
    public readonly NetworkVariable<float> Charge = new NetworkVariable<float>(0);
    public readonly NetworkVariable<byte> PlatesRequired = new NetworkVariable<byte>(0);
    public readonly NetworkVariable<byte> PlatesOccupied = new NetworkVariable<byte>(0);
    public Transform startSpawn, checkpointSpawn;
    public BoxCollider landingArea, finishArea;
    public Collider landingSurface, finishSurface, ghostSwitch;
    public GameObject revealedGround;
    public Renderer switchRenderer;
    public Material switchOff, switchOn;
    public string nextScene = "Level1";
    public float fallResetY = -11;

    [Header("Possession tasks")]
    public TutorialPlate[] plates;
    [Tooltip("Seconds of every plate being held to fully charge the bridge.")]
    public float chargeSeconds = 12f;
    [Tooltip("Seconds for a full charge to drain while any plate is empty.")]
    public float drainSeconds = 10f;

    private bool loading;
    private float nextCheck, lastCheck;

    public bool TaskRunning => PossessionTriggered.Value && !PathRevealed.Value;
    public bool AllPlatesHeld
    {
        get
        {
            int required = PlatesRequired.Value;
            return TaskRunning && required > 0 && PlatesOccupied.Value == (byte)((1 << required) - 1);
        }
    }

    private void Awake() => Instance = this;
    // Runs when the tutorial appears on the network.
    public override void OnNetworkSpawn()
    {
        Instance = this;
        PathRevealed.OnValueChanged += OnPathChanged;
        ApplyPath();
        // Playing the tutorial again (picked in the lobby): nobody keeps a checkpoint from last time.
        if (IsServer)
            foreach (var client in NetworkManager.ConnectedClientsList)
            {
                var player = client.PlayerObject != null ? client.PlayerObject.GetComponent<TutorialPlayer>() : null;
                if (player != null) player.HasCheckpoint.Value = false;
            }
    }
    // Stops listening and clears the hint when the tutorial leaves the network.
    public override void OnNetworkDespawn()
    {
        PathRevealed.OnValueChanged -= OnPathChanged;
        ObjectiveHUD.Clear();
    }
    // Clears the "current tutorial" pointer when this is destroyed.
    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }
    private void OnPathChanged(bool oldValue, bool value) => ApplyPath();
    // Shows or hides the hidden path, and tells the AI's map that the floor changed.
    private void ApplyPath()
    {
        Takeover.AI.PlatformGraph.Invalidate();
        if (revealedGround != null) revealedGround.SetActive(PathRevealed.Value);
    }

    // Every frame: update the hint, and on the host check the plates, the finish and falls.
    private void Update()
    {
        if (IsSpawned)
        {
            UpdateObjective();
            UpdateSwitchLook();
        }
        if (!IsServer || !IsSpawned || loading || Time.unscaledTime < nextCheck) return;
        float dt = lastCheck > 0 ? Time.unscaledTime - lastCheck : 0;
        lastCheck = Time.unscaledTime;
        nextCheck = Time.unscaledTime + 0.08f;
        UpdateCharge(dt);
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (client.PlayerObject == null || GameplayInput.IsGhost(client.ClientId)) continue;
            var player = client.PlayerObject.GetComponent<TutorialPlayer>();
            if (player == null) continue;
            if (BodyOnSurface(player, landingArea, landingSurface))
            {
                player.HasCheckpoint.Value = true;
                var possession = PossessionManager.Instance;
                // The first player to land starts the possession, but the victim is random.
                if (!PossessionTriggered.Value && !PathRevealed.Value && possession != null && possession.BeginPossession())
                {
                    PlatesRequired.Value = (byte)Mathf.Clamp(NetworkManager.ConnectedClientsIds.Count, 1, plates != null ? plates.Length : 0);
                    Charge.Value = 0;
                    PossessionTriggered.Value = true;
                }
            }
            if (PathRevealed.Value && BodyOnSurface(player, finishArea, finishSurface))
            {
                AdvanceLevel();
                break;
            }
        }
    }

    // Server: which plates have a body on them (possessed bodies count), and the bridge charge.
    private void UpdateCharge(float dt)
    {
        if (!TaskRunning || plates == null) { PlatesOccupied.Value = 0; return; }
        int required = PlatesRequired.Value;
        byte occupied = 0;
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (client.PlayerObject == null) continue;
            Vector3 feet = PossessedBodyAI.FeetOf(client.PlayerObject.transform);
            for (int i = 0; i < required && i < plates.Length; i++)
                if (plates[i] != null && plates[i].Contains(feet)) occupied |= (byte)(1 << i);
        }
        PlatesOccupied.Value = occupied;
        bool allHeld = required > 0 && occupied == (byte)((1 << required) - 1);
        float rate = allHeld ? 1f / Mathf.Max(0.1f, chargeSeconds) : -1f / Mathf.Max(0.1f, drainSeconds);
        Charge.Value = Mathf.Clamp01(Charge.Value + rate * dt);
        if (Charge.Value >= 1f) PathRevealed.Value = true;
    }

    // Is this player standing on a given surface inside a given area?
    private bool BodyOnSurface(TutorialPlayer player, BoxCollider area, Collider surface)
    {
        if (area == null || surface == null || !player.Grounded.Value || !area.bounds.Contains(player.transform.position)) return false;
        foreach (var hit in Physics.RaycastAll(player.transform.position + Vector3.up * 0.2f, Vector3.down, 1.5f, ~0, QueryTriggerInteraction.Ignore))
            if (hit.collider == surface) return true;
        return false;
    }

    // True when an eye here, looking this way, is close to the switch and looking at it. Generous on
    // purpose: the switch is small and the ghost shouldn't have to line up a single pixel.
    public bool AimsAtSwitch(Vector3 eye, Vector3 forward, float extraAngle = 0f, float extraDistance = 0f)
    {
        if (ghostSwitch == null || forward.sqrMagnitude < 0.0001f) return false;
        float distance = Vector3.Distance(eye, ghostSwitch.ClosestPoint(eye));
        if (distance > SwitchUseDistance + extraDistance) return false;
        Vector3 to = ghostSwitch.bounds.center - eye;
        float range = to.magnitude;
        if (range < 0.05f) return true;
        // Close up the switch fills more of the view, so more angle is allowed.
        float allowed = Mathf.Lerp(50f, 22f, distance / SwitchUseDistance) + extraAngle;
        if (Vector3.Angle(forward, to) > allowed) return false;
        // Nothing solid in between. Players and ghosts don't block, and neither does anything behind the switch's front.
        foreach (var hit in Physics.RaycastAll(eye, to / range, range, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider == ghostSwitch || hit.distance >= distance - 0.05f) continue;
            if (hit.collider.GetComponentInParent<PlayerMovement>() != null || hit.collider.GetComponentInParent<GhostMovement>() != null) continue;
            return false;
        }
        return true;
    }

    // The switch is green for the ghost (that's where to go) and red for everyone else.
    private void UpdateSwitchLook()
    {
        if (switchRenderer == null || NetworkManager == null) return;
        var material = GameplayInput.IsGhost(NetworkManager.LocalClientId) ? switchOn : switchOff;
        if (material != null && switchRenderer.sharedMaterial != material) switchRenderer.sharedMaterial = material;
    }

    // A ghost says it pressed the tutorial switch. The host checks it is looking at it, then reveals the path.
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void PressGhostSwitchRpc(Vector3 eye, Vector3 forward, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (!GameplayInput.IsGhost(sender) || !Finite(eye) || !Finite(forward)) return;
        // The view travels in the RPC (the ghost isn't networked). Allow for a little lag and rounding.
        if (!AimsAtSwitch(eye, forward, 12f, 0.75f)) return;
        PossessionManager.Instance.GhostTaskCompleted();
    }
    // Is every number in this vector a real number? (Guards against bad data from a client.)
    private static bool Finite(Vector3 value) => !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z) &&
        !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);
    // Host: the tutorial is done. Move everyone on to the waiting room.
    private void AdvanceLevel()
    {
        if (loading || PossessionManager.Instance == null || PossessionManager.Instance.Phase.Value != PossessionManager.PossessionPhase.None) return;
        loading = true;
        MarkFinishedRpc();
        // After the tutorial everyone gathers in the lobby, with the first real level up next.
        string scene = LevelCatalog.HasLobby ? LevelCatalog.LobbyScene : nextScene;
        LevelCatalog.Suggested = Mathf.Min(1, LevelCatalog.Levels.Length - 1);
        var status = NetworkManager.SceneManager.LoadScene(scene, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            loading = false;
            Debug.LogError("Tutorial could not load " + scene + ": " + status);
        }
    }
    // Everyone: remember to show "tutorial finished" in the next scene.
    [Rpc(SendTo.ClientsAndHost)]
    private void MarkFinishedRpc()
    {
        foreach (var player in FindObjectsByType<TutorialPlayer>())
            if (player.IsOwner) player.ShowCompletionOnNextScene = true;
    }
    // Where a player appears in the tutorial. Players are spread out in rows of three.
    public Vector3 SpawnPosition(ulong client, bool checkpoint)
    {
        Vector3 center = (checkpoint ? checkpointSpawn : startSpawn).position;
        int column = (int)(client % 3);
        return center + new Vector3(column == 0 ? 0 : column == 1 ? -1.4f : 1.4f, 0, (client / 3 % 2) * 0.6f);
    }

    // What this machine's player should be doing right now.
    private void UpdateObjective()
    {
        var possession = PossessionManager.Instance;
        if (possession == null || NetworkManager == null) return;
        ulong me = NetworkManager.LocalClientId;
        int percent = Mathf.FloorToInt(Charge.Value * 100f);
        string text = "";
        if (possession.Phase.Value == PossessionManager.PossessionPhase.Countdown)
            text = "Someone is being possessed...";
        else if (GameplayInput.IsGhost(me))
            text = "YOU ARE POSSESSED\nFly to the switch and press " + GameKeys.Name(GameKeys.Action.Use) + ".   " +
                GameKeys.Name(GameKeys.Action.Jump) + " / " + GameKeys.Name(GameKeys.Action.FlyDown) + ": up / down";
        else if (TaskRunning)
        {
            text = "Everyone on a plate   " + percent + "%";
        }
        else if (PathRevealed.Value && possession.Phase.Value == PossessionManager.PossessionPhase.Active)
            text = "Someone is still possessed";
        else if (PathRevealed.Value)
            text = "";
        ObjectiveHUD.Set(text);
    }
}
