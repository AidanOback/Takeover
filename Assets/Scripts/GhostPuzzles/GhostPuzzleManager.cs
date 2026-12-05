using Unity.Netcode;
using UnityEngine;

// Ghost puzzles: when someone is possessed in a level that has this component, the server builds a puzzle
// around where their body was. Only the ghost sees it (GhostPuzzleView). Solving it ends the possession.
//   Rings    - fly through 5 numbered rings in order
//   Switches - watch the signal orb flash a colour sequence, then press the matching switches (aim + E)
//   Wisps    - find and fly into 6 wisps scattered around the area, in any order
// The server checks every claim (distance and aim) before it counts.
public sealed class GhostPuzzleManager : NetworkBehaviour
{
    // The three puzzles a ghost can get: fly through rings, press switches in order, or collect wisps.
    public enum PuzzleKind : byte { None, Rings, Switches, Wisps }
    public static GhostPuzzleManager Instance { get; private set; }

    public const int RingCount = 5, SwitchCount = 4, SequenceLength = 5, WispCount = 6;
    public const float RingRadius = 2.4f, TouchRadius = 2.7f, WispReachUpDown = 3.4f, SwitchRange = 7.5f, SwitchAimDegrees = 14f;
    public static readonly Color[] SwitchColors =
        { new Color(1f, 0.25f, 0.25f), new Color(0.25f, 1f, 0.4f), new Color(0.3f, 0.55f, 1f), new Color(1f, 0.85f, 0.2f) };
    public static readonly string[] SwitchNames = { "red", "green", "blue", "yellow" };

    [Header("Which tasks this level gives its ghosts")]
    public bool allowRings = true;
    public bool allowSwitches = true;
    public bool allowWisps = true;
    [Tooltip("How many rings a ring task has.")]
    [Range(3, 8)] public int rings = RingCount;
    [Tooltip("Indoor levels: keep everything inside this box (world space). Zero size = anywhere.")]
    public Vector3 areaCenter, areaSize;

    public readonly NetworkVariable<PuzzleKind> Kind = new NetworkVariable<PuzzleKind>(PuzzleKind.None);
    public readonly NetworkVariable<ulong> ForClient = new NetworkVariable<ulong>(ulong.MaxValue);
    public readonly NetworkVariable<int> Seed = new NetworkVariable<int>(0);
    public readonly NetworkVariable<int> Progress = new NetworkVariable<int>(0);   // rings/switches: which step is next. wisps: one on/off flag per wisp collected
    public readonly NetworkVariable<int> Mistakes = new NetworkVariable<int>(0);
    public readonly NetworkVariable<Vector3> Anchor = new NetworkVariable<Vector3>(Vector3.zero);
    public NetworkList<Vector3> Points;

    private GhostPuzzleView view;
    private PuzzleKind lastKind;

    // Sets this as the puzzle manager and creates the shared list of points.
    private void Awake()
    {
        Instance = this;
        Points = new NetworkList<Vector3>();
    }

    public override void OnNetworkSpawn() => Instance = this;

    // Removes the puzzle's visuals when this leaves the network.
    public override void OnNetworkDespawn()
    {
        if (view != null) Destroy(view.gameObject);
    }

    // Clears the "current manager" pointer when this is destroyed.
    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    // The order the switches must be pressed in. The same seed gives the same order on every machine.
    public static int[] Sequence(int seed)
    {
        var random = new System.Random(seed);
        var sequence = new int[SequenceLength];
        for (int i = 0; i < sequence.Length; i++)
        {
            int value;
            do value = random.Next(SwitchCount); while (i > 0 && value == sequence[i - 1]);
            sequence[i] = value;
        }
        return sequence;
    }

    public bool IsComplete =>
        Kind.Value == PuzzleKind.Rings ? Points.Count > 0 && Progress.Value >= Points.Count :
        Kind.Value == PuzzleKind.Switches ? Progress.Value >= SequenceLength :
        Kind.Value == PuzzleKind.Wisps && Progress.Value == (1 << WispCount) - 1;

    // Every frame: the host runs the rules, and everyone keeps the visuals up to date.
    private void Update()
    {
        if (!IsSpawned) return;
        if (IsServer) ServerUpdate();
        if (IsClient) ClientUpdate();
    }

    // ---------------- server ----------------
    private void ServerUpdate()
    {
        var possession = PossessionManager.Instance;
        bool active = possession != null && possession.IsSpawned &&
            possession.Phase.Value == PossessionManager.PossessionPhase.Active && possession.PossessedClientId.Value != ulong.MaxValue;
        var course = Level1Course.Instance;
        if (course != null && course.Finished) active = false;
        // A possessed bot has no ghost to give a task to.
        if (active && Team.IsBot(possession.PossessedClientId.Value)) active = false;
        if (active && (Kind.Value == PuzzleKind.None || ForClient.Value != possession.PossessedClientId.Value))
            Generate(possession.PossessedClientId.Value);
        else if (!active && Kind.Value != PuzzleKind.None)
            Clear();
    }

    // Host: makes up a new puzzle around the player who just lost their body.
    private void Generate(ulong client)
    {
        var body = Level1Course.BodyOf(client);
        if (body == null) return;
        var kinds = new System.Collections.Generic.List<PuzzleKind>();
        if (allowRings) kinds.Add(PuzzleKind.Rings);
        if (allowSwitches) kinds.Add(PuzzleKind.Switches);
        if (allowWisps) kinds.Add(PuzzleKind.Wisps);
        if (kinds.Count == 0) kinds.Add(PuzzleKind.Rings);
        PuzzleKind kind;
        do kind = kinds[Random.Range(0, kinds.Count)]; while (kinds.Count > 1 && kind == lastKind && Random.value < 0.75f);
        lastKind = kind;

        float floor = Level1Course.Instance != null ? Level1Course.Instance.lavaSurfaceY + 3f : -100f;
        Vector3 anchor = body.position + Vector3.up * 2.5f;
        Points.Clear();
        if (kind == PuzzleKind.Rings)
        {
            float angle = Random.Range(0f, 360f);
            Vector3 previous = anchor;
            int count = Mathf.Clamp(rings, 3, 8);
            for (int i = 0; i < count; i++)
            {
                angle += Random.Range(55f, 95f);
                float radius = Random.Range(7f, 12f);
                Vector3 wanted = anchor + Quaternion.Euler(0, angle, 0) * Vector3.forward * radius + Vector3.up * (1.5f + i * 1.4f);
                previous = FreeSpot(wanted, RingRadius + 0.4f, floor);
                Points.Add(previous);
            }
        }
        else if (kind == PuzzleKind.Switches)
        {
            float angle = Random.Range(0f, 360f);
            for (int i = 0; i < SwitchCount; i++)
            {
                Vector3 wanted = anchor + Quaternion.Euler(0, angle + i * 90f + Random.Range(-15f, 15f), 0) * Vector3.forward * Random.Range(4.5f, 6f) +
                    Vector3.up * Random.Range(-0.5f, 2f);
                Points.Add(FreeSpot(wanted, 1.2f, floor));
            }
        }
        else
        {
            for (int i = 0; i < WispCount; i++)
            {
                Vector3 wanted = anchor + Quaternion.Euler(0, i * 60f + Random.Range(-20f, 20f), 0) * Vector3.forward * Random.Range(7f, 16f) +
                    Vector3.up * Random.Range(-1f, 9f);
                Points.Add(FreeSpot(wanted, 1.2f, floor));
            }
        }
        Anchor.Value = anchor;
        Seed.Value = Random.Range(1, int.MaxValue);
        Progress.Value = 0;
        Mistakes.Value = 0;
        ForClient.Value = client;
        Kind.Value = kind;
    }

    // Nudge a point out of level geometry (and above the lava).
    private Vector3 FreeSpot(Vector3 wanted, float clearance, float floor)
    {
        wanted = Inside(wanted, clearance, floor);
        if (!Physics.CheckSphere(wanted, clearance, ~0, QueryTriggerInteraction.Ignore)) return wanted;
        for (int attempt = 1; attempt <= 24; attempt++)
        {
            Vector3 candidate = Inside(wanted + Random.insideUnitSphere * (attempt * 0.5f) + Vector3.up * (attempt * 0.35f), clearance, floor);
            if (!Physics.CheckSphere(candidate, clearance, ~0, QueryTriggerInteraction.Ignore)) return candidate;
        }
        return Inside(wanted + Vector3.up * 6f, clearance, floor);
    }

    // Pulls a point back inside the level's puzzle area so nothing ends up in a wall or under the floor.
    private Vector3 Inside(Vector3 point, float clearance, float floor)
    {
        point.y = Mathf.Max(point.y, floor);
        if (areaSize.x <= 0f || areaSize.y <= 0f || areaSize.z <= 0f) return point;
        Vector3 half = areaSize * 0.5f - Vector3.one * clearance;
        point.x = Mathf.Clamp(point.x, areaCenter.x - half.x, areaCenter.x + half.x);
        point.y = Mathf.Clamp(point.y, areaCenter.y - half.y, areaCenter.y + half.y);
        point.z = Mathf.Clamp(point.z, areaCenter.z - half.z, areaCenter.z + half.z);
        return point;
    }

    // Removes the current puzzle.
    private void Clear()
    {
        Kind.Value = PuzzleKind.None;
        ForClient.Value = ulong.MaxValue;
        Progress.Value = 0;
        Points.Clear();
    }

    // Is this message really from the ghost the puzzle is for?
    private bool ValidSender(ulong client) =>
        IsServer && Kind.Value != PuzzleKind.None && client == ForClient.Value && GameplayInput.IsGhost(client);

    // Is every number in this vector a real number? (Guards against bad data from a client.)
    private static bool Finite(Vector3 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
        !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

    // Is a ghost at `ghost` touching the ring or wisp at `point`? A ring counts anywhere inside it. A wisp also
    // counts from a little above or below, so skimming over one still catches it.
    public static bool Touching(Vector3 ghost, Vector3 point, PuzzleKind kind, float slack)
    {
        if (kind != PuzzleKind.Wisps) return Vector3.Distance(ghost, point) <= TouchRadius + slack;
        Vector3 flat = ghost - point;
        float up = Mathf.Abs(flat.y);
        flat.y = 0f;
        return flat.magnitude <= TouchRadius + slack && up <= WispReachUpDown + slack;
    }

    // Host: the ghost says it touched a ring or wisp. Check it is really there, then count it.
    public void ServerReach(ulong client, int index, Vector3 ghostPosition)
    {
        if (!ValidSender(client) || !Finite(ghostPosition) || index < 0 || index >= Points.Count) return;
        if (!Touching(ghostPosition, Points[index], Kind.Value, 0.6f)) return;
        if (Kind.Value == PuzzleKind.Rings)
        {
            if (index != Progress.Value) return;
            Progress.Value++;
        }
        else if (Kind.Value == PuzzleKind.Wisps)
        {
            int bit = 1 << index;
            if ((Progress.Value & bit) != 0) return;
            Progress.Value |= bit;
        }
        else return;
        if (IsComplete) Solve(client);
    }

    // Host: the ghost says it pressed a switch. Check it is looking at it, and whether it is the next one in order.
    public void ServerPressSwitch(ulong client, int index, Vector3 eye, Vector3 forward)
    {
        if (!ValidSender(client) || Kind.Value != PuzzleKind.Switches || index < 0 || index >= Points.Count ||
            !Finite(eye) || !Finite(forward) || forward.sqrMagnitude < 0.001f) return;
        Vector3 toSwitch = Points[index] - eye;
        if (toSwitch.magnitude > SwitchRange + 0.5f || Vector3.Angle(forward, toSwitch) > SwitchAimDegrees + 4f) return;
        var sequence = Sequence(Seed.Value);
        if (sequence[Progress.Value] == index) Progress.Value++;
        else { Progress.Value = 0; Mistakes.Value++; }
        if (IsComplete) Solve(client);
    }

    // Host: the puzzle is done. The player gets their body back.
    private void Solve(ulong client)
    {
        SolvedRpc(client);
        Clear();
        // Tells the team, raises the AI's difficulty for surviving, and hands the body back once it is on solid floor.
        if (PossessionManager.Instance != null) PossessionManager.Instance.GhostTaskCompleted();
    }

    // Everyone: the player who solved it hears the fanfare and sees the message.
    [Rpc(SendTo.ClientsAndHost)]
    private void SolvedRpc(ulong client)
    {
        if (NetworkManager.LocalClientId != client) return;
        Sfx.Play2D(Sfx.Id.Fanfare, 0.6f);
        GameHud.Toast("You took your body back", 3);
    }

    // ---------------- ghost's computer ----------------
    private void ClientUpdate()
    {
        bool mine = Kind.Value != PuzzleKind.None && ForClient.Value == NetworkManager.LocalClientId &&
            GameplayInput.IsGhost(NetworkManager.LocalClientId) && Points.Count > 0;
        if (view != null && (!mine || view.Seed != Seed.Value || view.Kind != Kind.Value))
        {
            Destroy(view.gameObject);
            view = null;
        }
        if (mine && view == null)
        {
            view = new GameObject("Ghost puzzle (only you can see this)").AddComponent<GhostPuzzleView>();
            view.Build(this);
        }
    }
}
