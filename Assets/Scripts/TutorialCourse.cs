using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class TutorialCourse : NetworkBehaviour
{
    public static TutorialCourse Instance { get; private set; }
    public const float SwitchUseDistance = 4f;
    public readonly NetworkVariable<bool> PossessionTriggered = new NetworkVariable<bool>(false);
    public readonly NetworkVariable<bool> PathRevealed = new NetworkVariable<bool>(false);
    public readonly NetworkVariable<ulong> TaskClient = new NetworkVariable<ulong>(ulong.MaxValue);
    public bool LocalCountdown => NetworkManager != null && TaskClient.Value == NetworkManager.LocalClientId &&
        PossessionManager.Instance != null && PossessionManager.Instance.Phase.Value == PossessionManager.PossessionPhase.Countdown;
    public Transform startSpawn, checkpointSpawn;
    public BoxCollider landingArea, finishArea;
    public Collider landingSurface, finishSurface, ghostSwitch;
    public GameObject revealedGround;
    public Renderer switchRenderer;
    public Material switchOff, switchOn;
    public string nextScene = "Level1";
    public float fallResetY = -11;
    private bool loading;
    private float nextCheck;

    private void Awake() => Instance = this;
    public override void OnNetworkSpawn()
    {
        Instance = this;
        PathRevealed.OnValueChanged += OnPathChanged;
        ApplyPath();
    }
    public override void OnNetworkDespawn() => PathRevealed.OnValueChanged -= OnPathChanged;
    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }
    private void OnPathChanged(bool oldValue, bool value) => ApplyPath();
    private void ApplyPath()
    {
        if (revealedGround != null) revealedGround.SetActive(PathRevealed.Value);
        if (switchRenderer != null) switchRenderer.sharedMaterial = PathRevealed.Value ? switchOn : switchOff;
    }
    private void Update()
    {
        if (!IsServer || !IsSpawned || loading || Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.08f;
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (client.PlayerObject == null || GameplayInput.IsGhost(client.ClientId)) continue;
            var player = client.PlayerObject.GetComponent<TutorialPlayer>();
            if (player == null) continue;
            if (BodyOnSurface(player, landingArea, landingSurface))
            {
                player.HasCheckpoint.Value = true;
                var possession = PossessionManager.Instance;
                if (!PathRevealed.Value && possession != null && possession.BeginPossession(client.ClientId))
                {
                    TaskClient.Value = client.ClientId;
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
    private bool BodyOnSurface(TutorialPlayer player, BoxCollider area, Collider surface)
    {
        if (area == null || surface == null || !player.Grounded.Value || !area.bounds.Contains(player.transform.position)) return false;
        foreach (var hit in Physics.RaycastAll(player.transform.position + Vector3.up * 0.2f, Vector3.down, 1.5f, ~0, QueryTriggerInteraction.Ignore))
            if (hit.collider == surface) return true;
        return false;
    }
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void PressGhostSwitchRpc(Vector3 eye, Vector3 forward, RpcParams rpcParams = default)
    {
        ulong sender = rpcParams.Receive.SenderClientId;
        if (!PossessionTriggered.Value || PathRevealed.Value || !GameplayInput.IsGhost(sender) ||
            !NetworkManager.ConnectedClients.TryGetValue(sender, out var client) || client.PlayerObject == null) return;
        var player = client.PlayerObject.GetComponent<TutorialPlayer>();
        // The current view travels in the RPC; owner NetworkVariable updates can arrive later.
        if (player == null || ghostSwitch == null || !Finite(eye) || !Finite(forward) || forward.sqrMagnitude < 0.001f ||
            Vector3.Distance(eye, ghostSwitch.ClosestPoint(eye)) > SwitchUseDistance + 0.25f) return;
        if (!Physics.Raycast(eye, forward.normalized, out var hit, SwitchUseDistance + 0.25f, ~0, QueryTriggerInteraction.Ignore) || hit.collider != ghostSwitch) return;
        PathRevealed.Value = true;
        PossessionManager.Instance.EndPossession();
    }
    private static bool Finite(Vector3 value) => !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z) &&
        !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);
    private void AdvanceLevel()
    {
        if (loading || PossessionManager.Instance == null || PossessionManager.Instance.Phase.Value != PossessionManager.PossessionPhase.None) return;
        loading = true;
        MarkFinishedRpc();
        var status = NetworkManager.SceneManager.LoadScene(nextScene, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started)
        {
            loading = false;
            Debug.LogError("Tutorial could not load " + nextScene + ": " + status);
        }
    }
    [Rpc(SendTo.ClientsAndHost)]
    private void MarkFinishedRpc()
    {
        foreach (var player in FindObjectsByType<TutorialPlayer>())
            if (player.IsOwner) player.ShowCompletionOnNextScene = true;
    }
    public Vector3 SpawnPosition(ulong client, bool checkpoint)
    {
        Vector3 center = (checkpoint ? checkpointSpawn : startSpawn).position;
        int column = (int)(client % 3);
        return center + new Vector3(column == 0 ? 0 : column == 1 ? -1.4f : 1.4f, 0, (client / 3 % 2) * 0.6f);
    }
}
