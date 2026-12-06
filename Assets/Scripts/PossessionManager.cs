using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Runs the possession: picks who the AI takes over, counts down, and ends it when the ghost finishes its task.
public class PossessionManager : NetworkBehaviour
{
    public static PossessionManager Instance;

    // The stages of a possession.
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

    // Hard mode (the host's choice, Esc > Levels): nobody is told when someone is taken over. No countdown,
    // no messages, no face or name effects, and only the ghost is silenced (everyone else keeps talking).
    // Accusations can be made at any time instead of only during a possession.
    public NetworkVariable<bool> HardMode = new NetworkVariable<bool>(false);
    private const string HardModeKey = "Takeover.HardMode";
    // (Never in the tutorial or lobby: the tutorial teaches possession with its countdown.)
    // The switch itself (what the menu shows), whatever level we're in.
    public static bool HardModeSetting => Instance != null && Instance.IsSpawned && Instance.HardMode.Value;
    public static bool HardModeOn => Instance != null && Instance.IsSpawned && Instance.HardMode.Value && !InTutorial && !InLobby;
    // Host: turn hard mode on or off (remembered on this computer).
    public void ServerSetHardMode(bool on)
    {
        if (!IsServer) return;
        HardMode.Value = on;
        PlayerPrefs.SetInt(HardModeKey, on ? 1 : 0);
        PlayerPrefs.Save();
    }
    // Hard mode: is this body the silenced ghost's? (Their voice is dropped; nobody else's is.)
    public static bool GhostSilenced(ulong id) =>
        HardModeOn && Instance.Phase.Value == PossessionPhase.Active && Instance.PossessedClientId.Value == id;

    [Header("Countdown")]
    [SerializeField] private float countdownLength = 3f;

    [Header("Random possession (levels only, not the tutorial)")]
    [SerializeField] private bool randomPossession = true;
    [SerializeField] private float minSecondsBetween = 40f;
    [SerializeField] private float maxSecondsBetween = 80f;
    [Tooltip("A possession that nobody ends is over after this long (the team survived it).")]
    [SerializeField] private float maxPossessionSeconds = 75f;
    [Tooltip("A possessed bot has no ghost to free it, so its possession is shorter.")]
    [SerializeField] private float maxBotPossessionSeconds = 40f;
    [Tooltip("No new possession for this long after the team resets.")]
    [SerializeField] private float graceAfterReset = 20f;
    [Tooltip("A possession waits up to this long for everyone to be standing on solid floor, so the freeze can't catch someone mid-jump or on a bridge.")]
    [SerializeField] private float waitForSolidFloor = 6f;
    [Tooltip("When a possession ends, the player gets the body back once it is on solid floor, or after this long.")]
    [SerializeField] private float handBackWithin = 2.5f;

    [Header("Difficulty")]
    [SerializeField] private float aggressionAfterKill = -0.15f;
    [SerializeField] private float aggressionAfterSurvival = 0.1f;

    private bool possessionRunning;
    private Coroutine countdown;
    private float nextPossessionAt = float.MaxValue;
    private float activeSince;
    private ulong lastPossessed = ulong.MaxValue;
    private float handBackAt = -1f;     // > 0 while a finished possession waits for the body to land
    private float handBackNotBefore;    // a body that was just knocked off gets a moment to be put back on the floor
    private readonly List<NetworkObject> members = new List<NetworkObject>();

    public float CountdownRemaining =>
        NetworkManager == null ? 0f : (float)(CountdownEndsAt.Value - NetworkManager.ServerTime.Time);
    public static bool InTutorial => TutorialCourse.Instance != null;
    public static bool InLobby => LobbyRoom.Instance != null;

    // Sets this as the possession manager.
    private void Awake()
    {
        Instance = this;
    }

    // Runs when the manager appears on the network. It stays alive through level changes.
    public override void OnNetworkSpawn()
    {
        NetworkObject.DestroyWithScene = false;
        DontDestroyOnLoad(gameObject);
        Phase.OnValueChanged += AnnouncePhase;
        if (IsServer)
        {
            HardMode.Value = PlayerPrefs.GetInt(HardModeKey, 0) == 1;
            NetworkManager.OnClientDisconnectCallback += OnClientLeft;
            NetworkManager.SceneManager.OnLoadEventCompleted += OnLevelLoaded;
            ScheduleNext(FirstDelay());
        }
    }

    // Stops listening when the manager leaves the network.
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

    // Clears the "current manager" pointer when this is destroyed.
    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    // The possessed player left the game: end the possession.
    private void OnClientLeft(ulong client)
    {
        if (IsServer && PossessedClientId.Value == client) EndPossession();
    }

    // A new level loaded: end any possession and wait a while before the first one.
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

    // A ghost says it finished its task. The host checks it, then gives the body back.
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
        if (handBackAt > 0f) return;
        if (!HardMode.Value) AnnounceRpc("They broke free", 3f, 0);
        ChangeAggression(aggressionAfterSurvival);
        handBackAt = Time.time;
    }

    // Server: the team accused this body and they were right. It is handed back like a solved puzzle,
    // and the AI gets more careful. Returns false if that body isn't the possessed one (a wrong accusation).
    public bool CaughtByAccusation(ulong client)
    {
        if (!IsServer || Phase.Value != PossessionPhase.Active || PossessedClientId.Value != client || handBackAt > 0f) return false;
        ChangeAggression(aggressionAfterKill);
        handBackAt = Time.time;
        return true;
    }

    // Server: the team accused an innocent body (or nobody was possessed). The AI gets bolder.
    public void FalseAccusation()
    {
        if (!IsServer) return;
        ChangeAggression(aggressionAfterSurvival);
    }

    // Server: the team shoved the possessed body off the level. It is put back on the last safe floor it stood on
    // (the level does that) and its player gets it back there, free.
    public void PossessedBodyKnockedOut(ulong client)
    {
        if (!IsServer || Phase.Value != PossessionPhase.Active || PossessedClientId.Value != client || handBackAt > 0f) return;
        AnnounceRpc(TeamDirector.NameOf(client) + " was knocked free", 3.5f, 0);
        ChangeAggression(aggressionAfterSurvival);
        handBackAt = Time.time;
        handBackNotBefore = Time.time + 0.7f;
    }

    // Server: this body is standing on floor that will still be there in a few seconds
    // (not in the air, not on a bridge that someone could drop).
    public static bool OnSolidFloor(Vector3 body)
    {
        if (!Physics.Raycast(body, Vector3.down, out var hit, 1.45f, ~0, QueryTriggerInteraction.Ignore)) return false;
        if (hit.collider.GetComponentInParent<CoopBridge>() != null) return false;
        var course = Level1Course.Instance;
        if (course != null && course.bridges != null)
            foreach (var bridge in course.bridges)
                if (bridge != null && bridge.Contains(body)) return false;
        return true;
    }

    // Is every player standing on proper floor (not falling, not on a moving platform)?
    private bool EveryoneOnSolidFloor()
    {
        Team.ServerMembers(members);
        foreach (var member in members)
            if (!OnSolidFloor(member.transform.position)) return false;
        return true;
    }

    // Is the possessed body standing on proper floor?
    private bool PossessedBodyOnSolidFloor()
    {
        var body = Team.BodyOf(PossessedClientId.Value);
        return body == null || OnSolidFloor(body.position);
    }

    private bool showingGhostObjective;

    // Every frame: the host decides when the next possession starts and when the current one may end.
    private void Update()
    {
        UpdateGhostObjective();
        if (!IsServer || !IsSpawned) return;

        if (!InTutorial && !InLobby && !LevelRules.LevelFinished)
        {
            // The countdown freezes everyone where they are, so it waits (a little) until nobody is mid-jump or on a bridge.
            if (randomPossession && Phase.Value == PossessionPhase.None && !possessionRunning && Time.time >= nextPossessionAt &&
                NetworkManager.ConnectedClientsIds.Count > 0 &&
                (Time.time >= nextPossessionAt + waitForSolidFloor || EveryoneOnSolidFloor()))
                BeginPossession(PickVictim());
            if (Phase.Value == PossessionPhase.Active && handBackAt < 0f &&
                Time.time - activeSince > (Team.IsBot(PossessedClientId.Value) ? maxBotPossessionSeconds : maxPossessionSeconds))
            {
                if (!HardMode.Value) AnnounceRpc("The possession wore off", 3f, 0);
                ChangeAggression(aggressionAfterSurvival);
                handBackAt = Time.time;
            }
        }
        // A finished possession hands the body back once the AI has it standing somewhere safe.
        if (handBackAt > 0f && Time.time >= handBackNotBefore &&
            (Phase.Value != PossessionPhase.Active || Time.time - handBackAt > handBackWithin || PossessedBodyOnSolidFloor()))
            EndPossession();

        // Host test keys: P starts a possession, O ends it.
        if (GameplayInput.Blocked || InTutorial || InLobby || Keyboard.current == null) return;
        if (Keyboard.current.pKey.wasPressedThisFrame && !possessionRunning)
            BeginPossession();
        if (Keyboard.current.oKey.wasPressedThisFrame)
            EndPossession();
    }

    // Anyone but last round's victim, when there is a choice. Bots that fill a level's empty places can be
    // possessed too (so "who is it?" stays a question in a small team), but a person is twice as likely.
    private ulong PickVictim()
    {
        var ids = TeamIds();
        if (ids.Count == 0) return ulong.MaxValue;
        if (ids.Count > 1) ids.Remove(lastPossessed);
        int total = 0;
        foreach (ulong id in ids) total += Team.IsBot(id) ? 1 : 2;
        int roll = Random.Range(0, total);
        foreach (ulong id in ids)
        {
            roll -= Team.IsBot(id) ? 1 : 2;
            if (roll < 0) return id;
        }
        return ids[0];
    }

    // The ids of everyone on the team.
    private List<ulong> TeamIds()
    {
        Team.ServerMembers(members);
        var ids = new List<ulong>(members.Count);
        foreach (var member in members) ids.Add(Team.IdOf(member));
        return ids;
    }

    // Host: start a possession. A player can be asked for; otherwise one is picked.
    public bool BeginPossession(ulong preferredClient = ulong.MaxValue)
    {
        if (!IsServer || !IsSpawned || possessionRunning || Phase.Value != PossessionPhase.None) return false;
        countdown = StartCoroutine(StartPossessionRoutine(preferredClient));
        return true;
    }

    // The start of a possession, step by step: pick a player, count down, hand the body to the AI.
    private IEnumerator StartPossessionRoutine(ulong preferredClient)
    {
        possessionRunning = true;
        bool hard = HardModeOn;
        // (Hard mode: no voice boundary, so nobody hears the chat cut out.)
        if (!hard) VoiceEpoch.Value++;

        // Nobody knows who is possessed yet.
        PossessedClientId.Value = ulong.MaxValue;

        // Begin the face-spazz countdown. Hard mode skips it: the body is just taken, with no warning.
        if (!hard)
        {
            CountdownEndsAt.Value = NetworkManager.ServerTime.Time + countdownLength;
            Phase.Value = PossessionPhase.Countdown;
            yield return new WaitForSeconds(countdownLength);
        }
        countdown = null;

        // Pick someone on the team (the one that was asked for, if they are still here).
        List<ulong> playerIds = TeamIds();

        if (playerIds.Count == 0)
        {
            EndPossession();
            yield break;
        }

        PossessedClientId.Value = playerIds.Contains(preferredClient) ? preferredClient : PickVictim();
        lastPossessed = PossessedClientId.Value;
        activeSince = Time.time;

        // Everybody gets the evil face.
        // Selected player becomes ghost; their body is now driven by PossessedBodyAI.
        Phase.Value = PossessionPhase.Active;
    }

    // Host: end the possession and give the body back.
    public void EndPossession()
    {
        if (!IsServer)
            return;

        bool wasRunning = possessionRunning || Phase.Value != PossessionPhase.None;
        handBackAt = -1f;
        if (countdown != null) StopCoroutine(countdown);
        countdown = null;
        if (wasRunning && !HardMode.Value) VoiceEpoch.Value++;

        Phase.Value = PossessionPhase.None;
        PossessedClientId.Value = ulong.MaxValue;

        possessionRunning = false;
        if (wasRunning) ScheduleNext(Random.Range(minSecondsBetween, maxSecondsBetween));
    }

    // Server: someone died and the team was sent back. `aiKill`: it happened while a body was possessed.
    public void OnTeamReset(bool aiKill = true)
    {
        if (!IsServer) return;
        if (aiKill) ChangeAggression(aggressionAfterKill);
        EndPossession();
        ScheduleNext(Mathf.Max(graceAfterReset, Random.Range(minSecondsBetween, maxSecondsBetween) * 0.5f));
    }

    // Levels without ghost puzzles (the AI test course): tell the possessed player what to do.
    public static string LevelGhostObjective =
        "YOU ARE POSSESSED\nPress F to break free";

    // Tells a ghost what to do to get its body back.
    private void UpdateGhostObjective()
    {
        // The tutorial and Derek's ghost puzzles show their own instructions.
        if (!IsSpawned || NetworkManager == null || InTutorial || InLobby || GhostPuzzleManager.Instance != null)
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

    // Shows everyone a message when a possession starts or ends.
    private void AnnouncePhase(PossessionPhase previous, PossessionPhase current)
    {
        if (InTutorial || NetworkManager == null || HardMode.Value) return;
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
            GameMessageHUD.Show("One of you is possessed", 3f, 1);
    }
}
