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
    public enum PuzzleKind : byte { None, Rings, Switches, Wisps }
    public static GhostPuzzleManager Instance { get; private set; }

    public const int RingCount = 5, SwitchCount = 4, SequenceLength = 5, WispCount = 6;
    public const float TouchRadius = 2.6f, SwitchRange = 7.5f, SwitchAimDegrees = 14f;
    public static readonly Color[] SwitchColors =
        { new Color(1f, 0.25f, 0.25f), new Color(0.25f, 1f, 0.4f), new Color(0.3f, 0.55f, 1f), new Color(1f, 0.85f, 0.2f) };
    public static readonly string[] SwitchNames = { "red", "green", "blue", "yellow" };

    public readonly NetworkVariable<PuzzleKind> Kind = new NetworkVariable<PuzzleKind>(PuzzleKind.None);
    public readonly NetworkVariable<ulong> ForClient = new NetworkVariable<ulong>(ulong.MaxValue);
    public readonly NetworkVariable<int> Seed = new NetworkVariable<int>(0);
    public readonly NetworkVariable<int> Progress = new NetworkVariable<int>(0);   // rings/switches: next step. wisps: bitmask
    public readonly NetworkVariable<int> Mistakes = new NetworkVariable<int>(0);
    public readonly NetworkVariable<Vector3> Anchor = new NetworkVariable<Vector3>(Vector3.zero);
    public NetworkList<Vector3> Points;

    private GhostPuzzleView view;
    private PuzzleKind lastKind;

    private void Awake()
    {
        Instance = this;
        Points = new NetworkList<Vector3>();
    }

    public override void OnNetworkSpawn() => Instance = this;

    public override void OnNetworkDespawn()
    {
        if (view != null) Destroy(view.gameObject);
    }

    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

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
        Kind.Value == PuzzleKind.Rings ? Progress.Value >= RingCount :
        Kind.Value == PuzzleKind.Switches ? Progress.Value >= SequenceLength :
        Kind.Value == PuzzleKind.Wisps && Progress.Value == (1 << WispCount) - 1;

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
        if (active && (Kind.Value == PuzzleKind.None || ForClient.Value != possession.PossessedClientId.Value))
            Generate(possession.PossessedClientId.Value);
        else if (!active && Kind.Value != PuzzleKind.None)
            Clear();
    }

    private void Generate(ulong client)
    {
        var body = Level1Course.BodyOf(client);
        if (body == null) return;
        var kinds = new[] { PuzzleKind.Rings, PuzzleKind.Switches, PuzzleKind.Wisps };
        PuzzleKind kind;
        do kind = kinds[Random.Range(0, kinds.Length)]; while (kind == lastKind && Random.value < 0.75f);
        lastKind = kind;

        float floor = Level1Course.Instance != null ? Level1Course.Instance.lavaSurfaceY + 3f : -100f;
        Vector3 anchor = body.position + Vector3.up * 2.5f;
        Points.Clear();
        if (kind == PuzzleKind.Rings)
        {
            float angle = Random.Range(0f, 360f);
            Vector3 previous = anchor;
            for (int i = 0; i < RingCount; i++)
            {
                angle += Random.Range(55f, 95f);
                float radius = Random.Range(6f, 10f);
                Vector3 wanted = anchor + Quaternion.Euler(0, angle, 0) * Vector3.forward * radius + Vector3.up * (1f + i * 1.3f);
                previous = FreeSpot(wanted, 1.6f, floor);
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
    private static Vector3 FreeSpot(Vector3 wanted, float clearance, float floor)
    {
        wanted.y = Mathf.Max(wanted.y, floor);
        if (!Physics.CheckSphere(wanted, clearance, ~0, QueryTriggerInteraction.Ignore)) return wanted;
        for (int attempt = 1; attempt <= 24; attempt++)
        {
            Vector3 candidate = wanted + Random.insideUnitSphere * (attempt * 0.5f) + Vector3.up * (attempt * 0.35f);
            candidate.y = Mathf.Max(candidate.y, floor);
            if (!Physics.CheckSphere(candidate, clearance, ~0, QueryTriggerInteraction.Ignore)) return candidate;
        }
        return wanted + Vector3.up * 6f;
    }

    private void Clear()
    {
        Kind.Value = PuzzleKind.None;
        ForClient.Value = ulong.MaxValue;
        Progress.Value = 0;
        Points.Clear();
    }

    private bool ValidSender(ulong client) =>
        IsServer && Kind.Value != PuzzleKind.None && client == ForClient.Value && GameplayInput.IsGhost(client);

    private static bool Finite(Vector3 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
        !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

    public void ServerReach(ulong client, int index, Vector3 ghostPosition)
    {
        if (!ValidSender(client) || !Finite(ghostPosition) || index < 0 || index >= Points.Count) return;
        if (Vector3.Distance(ghostPosition, Points[index]) > TouchRadius + 0.6f) return;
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

    private void Solve(ulong client)
    {
        SolvedRpc(client);
        Clear();
        // Tells the team, raises the AI's difficulty for surviving, and hands the body back once it is on solid floor.
        if (PossessionManager.Instance != null) PossessionManager.Instance.GhostTaskCompleted();
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void SolvedRpc(ulong client)
    {
        if (NetworkManager.LocalClientId != client) return;
        Sfx.Play2D(Sfx.Id.Fanfare, 0.6f);
        if (LevelHUD.Instance != null) LevelHUD.Instance.Toast("You took your body back!", 3);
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
