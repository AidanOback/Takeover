using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

public class PossessionManager : NetworkBehaviour
{
    public static PossessionManager Instance;

    public enum PossessionPhase : byte
    {
        None,
        Countdown,
        Active
    }

    public NetworkVariable<PossessionPhase> Phase =
        new NetworkVariable<PossessionPhase>(PossessionPhase.None);

    public NetworkVariable<ulong> PossessedClientId =
        new NetworkVariable<ulong>(ulong.MaxValue);

    // Reject late voice packets from before a possession boundary.
    public NetworkVariable<uint> VoiceEpoch = new NetworkVariable<uint>(0);

    [Header("Testing")]
    [SerializeField] private float countdownLength = 3f;

    private bool possessionRunning;
    private Coroutine countdown;

    private void Awake()
    {
        Instance = this;
    }

    public override void OnNetworkSpawn()
    {
        NetworkObject.DestroyWithScene = false;
        DontDestroyOnLoad(gameObject);
        if (IsServer) NetworkManager.OnClientDisconnectCallback += OnClientLeft;
    }

    public override void OnNetworkDespawn()
    {
        if (NetworkManager != null) NetworkManager.OnClientDisconnectCallback -= OnClientLeft;
        if (countdown != null) StopCoroutine(countdown);
        countdown = null;
        possessionRunning = false;
    }

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    private void OnClientLeft(ulong client)
    {
        if (IsServer && PossessedClientId.Value == client) EndPossession();
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void FinishGhostTaskRpc(RpcParams rpcParams = default)
    {
        if (TutorialCourse.Instance != null && !TutorialCourse.Instance.PathRevealed.Value) return;
        // Levels with ghost puzzles end possession only when the puzzle is solved.
        if (GhostPuzzleManager.Instance != null) return;
        if (Phase.Value == PossessionPhase.Active &&
            rpcParams.Receive.SenderClientId == PossessedClientId.Value)
            EndPossession();
    }

    private void Update()
    {
        // For now P only needs to be pressed by the HOST.
        if (!IsServer || !IsSpawned || GameplayInput.Blocked || TutorialCourse.Instance != null)
            return;

        if (Keyboard.current != null &&
            Keyboard.current.pKey.wasPressedThisFrame)
        {
            if (!possessionRunning)
                BeginPossession();
        }

        // Temporary test reset key.
        if (Keyboard.current != null &&
            Keyboard.current.oKey.wasPressedThisFrame)
        {
            EndPossession();
        }
    }

    public bool BeginPossession(ulong preferredClient = ulong.MaxValue)
    {
        if (!IsServer || !IsSpawned || possessionRunning || Phase.Value != PossessionPhase.None) return false;
        countdown = StartCoroutine(StartPossessionRoutine(preferredClient));
        return true;
    }

    private IEnumerator StartPossessionRoutine(ulong preferredClient)
    {
        possessionRunning = true;
        VoiceEpoch.Value++;

        // Nobody knows who is possessed yet.
        PossessedClientId.Value = ulong.MaxValue;

        // Begin the face-spazz countdown.
        Phase.Value = PossessionPhase.Countdown;

        yield return new WaitForSeconds(countdownLength);
        countdown = null;

        // Pick a random connected player.
        List<ulong> playerIds = new List<ulong>();

        foreach (ulong clientId in NetworkManager.Singleton.ConnectedClientsIds)
        {
            playerIds.Add(clientId);
        }

        if (playerIds.Count == 0)
        {
            EndPossession();
            yield break;
        }

        int randomIndex = Random.Range(0, playerIds.Count);

        PossessedClientId.Value = playerIds.Contains(preferredClient) ? preferredClient : playerIds[randomIndex];

        // Everybody gets the evil face.
        // Selected player becomes ghost.
        Phase.Value = PossessionPhase.Active;
    }

    public void EndPossession()
    {
        if (!IsServer)
            return;

        if (countdown != null) StopCoroutine(countdown);
        countdown = null;
        VoiceEpoch.Value++;

        Phase.Value = PossessionPhase.None;
        PossessedClientId.Value = ulong.MaxValue;

        possessionRunning = false;
    }
}
