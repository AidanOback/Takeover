using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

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

    // Server time when the countdown ends and the possession starts.
    public NetworkVariable<double> CountdownEndsAt = new NetworkVariable<double>(0);

    // The team's furthest checkpoint in the current level (LevelRules.respawnPoints index).
    public NetworkVariable<int> TeamCheckpoint = new NetworkVariable<int>(0);

    // Dynamic difficulty, 0..1. Rises when the team survives a possession, falls when the AI gets a kill.
    public NetworkVariable<float> AIAggression = new NetworkVariable<float>(0.5f);

    [Header("Countdown")]
    [SerializeField] private float countdownLength = 3f;

    [Header("Random possession (levels only, not the tutorial)")]
    [SerializeField] private bool randomPossession = true;
    [SerializeField] private float minSecondsBetween = 40f;
    [SerializeField] private float maxSecondsBetween = 80f;
    [Tooltip("A possession that nobody ends is over after this long (the team survived it).")]
    [SerializeField] private float maxPossessionSeconds = 75f;
    [Tooltip("No new possession for this long after the team resets.")]
    [SerializeField] private float graceAfterReset = 20f;

    [Header("Difficulty")]
    [SerializeField] private float aggressionAfterKill = -0.15f;
    [SerializeField] private float aggressionAfterSurvival = 0.1f;

    private bool possessionRunning;
    private Coroutine countdown;
    private float nextPossessionAt = float.MaxValue;
    private float activeSince;
    private ulong lastPossessed = ulong.MaxValue;

    public float CountdownRemaining =>
        NetworkManager == null ? 0f : (float)(CountdownEndsAt.Value - NetworkManager.ServerTime.Time);
    public float SecondsUntilNextPossession => Mathf.Max(0, nextPossessionAt - Time.time);
    public static bool InTutorial => TutorialCourse.Instance != null;

    private void Awake()
    {
        Instance = this;
    }

    public override void OnNetworkSpawn()
    {
        NetworkObject.DestroyWithScene = false;
        DontDestroyOnLoad(gameObject);
        Phase.OnValueChanged += AnnouncePhase;
        if (IsServer)
        {
            NetworkManager.OnClientDisconnectCallback += OnClientLeft;
            NetworkManager.SceneManager.OnLoadEventCompleted += OnLevelLoaded;
            ScheduleNext(FirstDelay());
        }
    }

    public override void OnNetworkDespawn()
    {
        Phase.OnValueChanged -= AnnouncePhase;
        if (NetworkManager != null)
        {
            NetworkManager.OnClientDisconnectCallback -= OnClientLeft;
            if (NetworkManager.SceneManager != null) NetworkManager.SceneManager.OnLoadEventCompleted -= OnLevelLoaded;
        }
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

    private void OnLevelLoaded(string sceneName, LoadSceneMode mode, List<ulong> completed, List<ulong> timedOut)
    {
        if (!IsServer) return;
        EndPossession();
        TeamCheckpoint.Value = 0;
        TeamDirector.ResetForLevel();
        ScheduleNext(FirstDelay());
    }

    private static float FirstDelay() => LevelRules.Current != null ? LevelRules.Current.firstPossessionDelay : 30f;

    private void ScheduleNext(float seconds) => nextPossessionAt = Time.time + seconds;

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void FinishGhostTaskRpc(RpcParams rpcParams = default)
    {
        if (TutorialCourse.Instance != null && !TutorialCourse.Instance.PathRevealed.Value) return;
        // Levels with ghost puzzles end possession only when the puzzle is solved.
        if (GhostPuzzleManager.Instance != null) return;
        if (Phase.Value == PossessionPhase.Active &&
            rpcParams.Receive.SenderClientId == PossessedClientId.Value)
            GhostTaskCompleted();
    }

    // Server: the possessed player solved their puzzle and takes their body back.
    // Ghost puzzles call this when they are solved.
    public void GhostTaskCompleted()
    {
        if (!IsServer || Phase.Value != PossessionPhase.Active) return;
        AnnounceRpc("The possessed player broke free!", 3f, 0);
        ChangeAggression(aggressionAfterSurvival);
        EndPossession();
    }

    private bool showingGhostObjective;

    private void Update()
    {
        UpdateGhostObjective();
        if (!IsServer || !IsSpawned) return;

        if (!InTutorial && !LevelRules.LevelFinished)
        {
            if (randomPossession && Phase.Value == PossessionPhase.None && !possessionRunning && Time.time >= nextPossessionAt &&
                NetworkManager.ConnectedClientsIds.Count > 0)
                BeginPossession(PickVictim());
            if (Phase.Value == PossessionPhase.Active && Time.time - activeSince > maxPossessionSeconds)
            {
                AnnounceRpc("The possession wore off. Everyone made it.", 3f, 0);
                ChangeAggression(aggressionAfterSurvival);
                EndPossession();
            }
        }

        // Host test keys: P starts a possession, O ends it.
        if (GameplayInput.Blocked || InTutorial || Keyboard.current == null) return;
        if (Keyboard.current.pKey.wasPressedThisFrame && !possessionRunning)
            BeginPossession();
        if (Keyboard.current.oKey.wasPressedThisFrame)
            EndPossession();
    }

    // Anyone but last round's victim, when there is a choice.
    private ulong PickVictim()
    {
        var ids = new List<ulong>(NetworkManager.ConnectedClientsIds);
        if (ids.Count > 1) ids.Remove(lastPossessed);
        return ids[Random.Range(0, ids.Count)];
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
        CountdownEndsAt.Value = NetworkManager.ServerTime.Time + countdownLength;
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
        lastPossessed = PossessedClientId.Value;
        activeSince = Time.time;

        // Everybody gets the evil face.
        // Selected player becomes ghost; their body is now driven by PossessedBodyAI.
        Phase.Value = PossessionPhase.Active;
    }

    public void EndPossession()
    {
        if (!IsServer)
            return;

        bool wasRunning = possessionRunning || Phase.Value != PossessionPhase.None;
        if (countdown != null) StopCoroutine(countdown);
        countdown = null;
        if (wasRunning) VoiceEpoch.Value++;

        Phase.Value = PossessionPhase.None;
        PossessedClientId.Value = ulong.MaxValue;

        possessionRunning = false;
        if (wasRunning) ScheduleNext(Random.Range(minSecondsBetween, maxSecondsBetween));
    }

    // Server: after the AI kills someone and the team resets.
    public void OnTeamReset()
    {
        if (!IsServer) return;
        ChangeAggression(aggressionAfterKill);
        EndPossession();
        ScheduleNext(Mathf.Max(graceAfterReset, Random.Range(minSecondsBetween, maxSecondsBetween) * 0.5f));
    }

    // Levels without ghost puzzles (the AI test course): tell the possessed player what to do.
    public static string LevelGhostObjective =
        "YOU ARE POSSESSED. The AI is controlling your body and will try to get your team killed.\nComplete your ghost task to break free. (Placeholder: press F)";

    private void UpdateGhostObjective()
    {
        // The tutorial and Derek's ghost puzzles show their own instructions.
        if (!IsSpawned || NetworkManager == null || InTutorial || GhostPuzzleManager.Instance != null)
        {
            if (showingGhostObjective) ObjectiveHUD.Clear();
            showingGhostObjective = false;
            return;
        }
        bool ghost = GameplayInput.IsGhost(NetworkManager.LocalClientId);
        if (ghost) { ObjectiveHUD.Set(LevelGhostObjective); showingGhostObjective = true; }
        else if (showingGhostObjective) { ObjectiveHUD.Clear(); showingGhostObjective = false; }
    }

    private void ChangeAggression(float delta) => AIAggression.Value = Mathf.Clamp01(AIAggression.Value + delta);

    // style: 0 = info, 1 = warning, 2 = death
    [Rpc(SendTo.ClientsAndHost)]
    public void AnnounceRpc(FixedString128Bytes text, float seconds, byte style)
    {
        GameMessageHUD.Show(text.ToString(), seconds, style);
    }

    private void AnnouncePhase(PossessionPhase previous, PossessionPhase current)
    {
        if (InTutorial || NetworkManager == null) return;
        if (current == PossessionPhase.Countdown)
            GameMessageHUD.Show("Someone is being possessed...", countdownLength, 1);
        else if (current == PossessionPhase.Active)
            StartCoroutine(AnnounceActiveNextFrame());
    }

    // Phase can arrive a moment before PossessedClientId, so check who was picked one frame later.
    private IEnumerator AnnounceActiveNextFrame()
    {
        yield return null;
        if (Phase.Value == PossessionPhase.Active && PossessedClientId.Value != NetworkManager.LocalClientId)
            GameMessageHUD.Show("One of you is possessed. Trust no one.", 4f, 1);
    }
}
