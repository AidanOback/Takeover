using System.Collections.Generic;
using System.Text;
using Takeover.AI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// Drives a possessed player's body while that player is a ghost.
// Runs on the possessed player's machine, which owns the body, and feeds PlayerMovement through
// IBodyInputSource with keyboard-shaped input, so the AI moves with exactly the same physics as a human.
//
// Its first job is not to get caught, so it plays like the person it possessed:
//   - HumanMotionTracker has been learning that player's style all along: how much they sprint, hop,
//     spin and look around, and how close they stand to others. The others' styles fill the gaps.
//   - HumanMotor turns every decision into input a person could produce: mouse-like turning with
//     reaction time, flicks and overshoot; WASD in eight directions; taps near small targets.
//   - It notices what the others do and sometimes copies it a moment later (a 360, hop spam, a strafe
//     dance, a head shake). It looks back at people who look at it, and turns on whoever pushes it.
//
// Each frame it picks the first thing on this list that applies:
// recover        get back onto the map after being knocked somewhere odd
//   step away      walk off a deadly co-op mechanic it just let go of
//   get bearings   right after the possession starts, look around like everyone else does
//   strike         push the teammate with the best sabotage score toward a lethal drop (levels only)
//   team task      hold a co-op mechanic the team needs (a pressure plate) like a good teammate.
//                  It sabotages quietly (a short step off when nobody is watching, hops "copied" from
//                  someone) and only blows its cover at a critical moment: the bridge is nearly charged,
//                  someone would die, or its ghost is about to break free.
//   blend in       follow the group along the leader's own route and hang around the way they do
//   progress       head along the course when nobody else is around
// It finds its way with AStar over PlatformGraph (walking, dropping and jumping).
// It scores who to shove: how deadly the fall is, whether they are in the air, whether anyone is watching, and whether it can get to them.
// The game makes it harder over time (PossessionManager.AIAggression): the AI waits less, strikes more
// easily and cares less about being seen.
//
// Bots. The same brain drives the bots that fill a level's empty places (Team, BotCrew), all the time and on
// the host. A bot does what it is told: follow a player (the "blend in" walking, aimed at that player), wait
// (standing on the plate or holding the crank its player was at, through the same hooks), or go to a plate or
// crank its player pointed at and wait there. It never strikes,
// meddles or slips unless it is the one that is possessed. Then it gets a mood like any possessed body and
// carries on with its orders as cover.
[RequireComponent(typeof(PlayerMovement))]
public sealed class PossessedBodyAI : NetworkBehaviour, IBodyInputSource
{
    [Header("Patience (seconds before the first push attempt), calm -> aggressive")]
    [SerializeField] private float patienceCalm = 14f;
    [SerializeField] private float patienceAggressive = 5f;
    [Header("Seconds between push attempts, calm -> aggressive")]
    [SerializeField] private float retryCalm = 10f;
    [SerializeField] private float retryAggressive = 3.5f;
    [Header("Minimum score to attempt a push, calm -> aggressive")]
    [SerializeField] private float thresholdCalm = 0.6f;
    [SerializeField] private float thresholdAggressive = 0.25f;
    [Tooltip("Score lost per teammate looking at the AI (scaled down as aggression rises).")]
    [SerializeField] private float witnessPenalty = 0.35f;
    [SerializeField] private float chaseTimeout = 9f;

    [Header("Movement")]
    [SerializeField] private float arriveRadius = 0.55f;

    [Header("Blending in")]
    [Tooltip("Base chance of copying a gesture it notices (a 360, hop spam, a strafe dance).")]
    [SerializeField, Range(0f, 1f)] private float mimicry = 0.65f;
    [Tooltip("Obvious sabotage moves per possession (stepping off a plate right before the bridge opens).")]
    [SerializeField] private int criticalMovesPerPossession = 1;
    [Tooltip("Quiet step-offs per possession, only while nobody is looking.")]
    [SerializeField] private int quietSlipsPerPossession = 4;

    // IBodyInputSource: keyboard-shaped input from HumanMotor.
    public bool IsDriving { get; private set; }
    public Vector2 MoveInput => IsDriving && motor != null ? motor.MoveInput : Vector2.zero;
    public bool Jump => IsDriving && motor != null && motor.Jump;
    public bool Sprint => IsDriving && motor != null && motor.Sprint;

    public string StatusText { get; private set; } = "";
    public string LastReaction { get; private set; } = "";
    public float LastReactionTime { get; private set; } = -100f;
    public string LastSabotage { get; private set; } = "";
    public float LastSabotageTime { get; private set; } = -100f;
    // How much harm letting go of the current device would do right now (0 = none).
    public float HookDanger { get { if (hook == null) return 0f; AskHooksAsMe(); return hook.DangerIfReleased(Me); } }
    // A bot: the player it follows, or ulong.MaxValue while it waits. (Every machine reads it for the prompt.)
    public readonly NetworkVariable<ulong> Following = new NetworkVariable<ulong>(ulong.MaxValue);
    // A bot: the device (Level1Course.devices index) it is waiting at or on its way to, or -1.
    public readonly NetworkVariable<int> WaitingAt = new NetworkVariable<int>(-1);
    // Read from what every machine is sent, so it says the same thing on the host and on a client.
    public string OrderText
    {
        get
        {
            if (!bot) return "";
            var course = Level1Course.Instance;
            if (WaitingAt.Value >= 0 && course != null)
                foreach (var device in course.devices)
                    if (device != null && device.index == WaitingAt.Value)
                        return (Following.Value == ulong.MaxValue ? "wait at " : "on its own: ") + device.displayName;
            if (IsServer ? waitingOrder : Following.Value == ulong.MaxValue) return "wait";
            return "follow " + Team.NameOf(Following.Value);
        }
    }
    public static bool ShowDebug;

    // What the AI knows about one other player: where they are, how they move, how long since it looked at them.
    private sealed class Mate
    {
        public PlayerMovement body;
        public HumanMotionTracker tracker;
        public ulong id;
        public bool bot;
        public string name;
        public Vector3 position, velocity, lastPosition;
        public bool grounded;
        public float lethality;
        public Vector3 pushDirection;
        public int watchers;
        public float score;
        public int lastGesture;
        public float lookingSince = -1f, nextLookBack;
    }

    // How much the AI may move for a gesture: not at all, on the spot only, or freely.
    private enum Freedom { None, InPlace, Full }
    // The ways the AI can answer what another player does.
    private enum ReactionKind { LookBack, Spin, Hops, StrafeDance, HeadShake, PushBack }
    // One answer waiting to be played, with when to play it and who it is aimed at.
    private struct Reaction
    {
        public ReactionKind kind;
        public Mate mate;
        public float at, expires, duration, direction;
        public int count;
        public bool copied;
        public string reason;
    }
    // Where the AI is with a device: walking to it, holding it, sneaking off it, or coming back.
    private enum HoldState { Approach, Hold, Slip, Return }
    // How a possession goes is decided when it starts. A sleeper only plays along. An opportunist takes one
    // chance. A menace takes a few. Nobody can tell which it is by watching: that is the point.
    private enum Mood { Sleeper, Opportunist, Menace }
    // Harmless ways to get in the way: stand in someone's path, or take a key back out of its socket.
    private enum MeddleKind { None, Block, PullKey }

    private PlayerMovement movement;
    private PlayerCombat combat;
    private PlayerVitals vitals;
    private PlayerGameplay gameplay;
    // Who this body is to the game (Team.IdOf): its player's client id, or a bot's own id.
    private ulong Me => Team.IdOf(this);
    private bool bot, wasPossessed;

    // A bot's orders. (The host owns every bot, so this lives on the host.)
    private bool waitingOrder;          // false = follow the player in `Following`
    private CoopDevice autoDevice;      // host: the plate or crank it holds without being told (BotPlanner)
    private const float BlinkAfter = 2f;        // cut off from the device it is wanted at for this long: it is put there
    private const float StrandedAfter = 6f;     // cut off from the player it follows for this long: it is put beside them
    private const float NoHeadwayAfter = 6f;    // not on its plate and no nearer to it for this long: it is put there
    private float autoNearest = float.MaxValue, autoNearerAt;
    private float autoSince, cutOffSince = -1f, strandedSince = -1f, farSince = -1f, nextReachCheck;
    private readonly List<PathStep> reachRoute = new List<PathStep>();
    private Vector3 stayPoint;
    private CoopDevice stayDevice;
    private SabotageHook stayHook;
    private bool atStayPoint, ordered;
    private HumanMotionTracker selfTracker;
    private HumanMotor motor;
    private StyleValues style;
    private float nextStyleAt;
    private PlatformGraph graph;
    private BTNode root;
    private readonly BTTrace trace = new BTTrace();
    private readonly List<Mate> mates = new List<Mate>();
    private readonly Dictionary<ulong, Mate> mateById = new Dictionary<ulong, Mate>();
    private readonly List<PathStep> path = new List<PathStep>();
    private int pathIndex;
    private Vector3 pathGoal;
    private float nextReplan, stuckSince, bestNextDistance, runUpUntil, jumpAt;
    private bool pathFailed;

    private float possessedSince = -1f, nextSabotageAt, stunnedUntil, chaseStarted, nextSense, nextScore, bearingsUntil;
    private int attempts;
    private Mood mood;
    private int sabotageBudget;     // pushes, critical let-gos and meddling all spend from this
    private Mate target;

    // Meddling: getting in the team's way without hurting anyone.
    private MeddleKind meddle;
    private CoopPlate meddlePlate;
    private CoopBridge meddleBridge;
    private int meddleSocket = -1;
    private float meddleUntil, meddleHoldUntil, nextMeddleAt, nextMeddleScan;
    private bool tookKey;
    private Vector3 leaveFrom;
    private float leaveUntil;

    // Team task.
    private SabotageHook hook;
    private HoldState holdState;
    private float holdStateUntil, swapAt = -1f, nextQuietSlipAt, hookCooldownUntil;
    private float approachBest = float.MaxValue, approachSince;
    private Vector3 slipTarget, slipLook;
    private bool criticalRolled, criticalWanted;
    private int quietSlips, criticalMoves;

    // Hanging around and looking.
    private Vector3 idleSpot;
    private float nextIdleMove, followAt = -1f;
    private bool travelling;
    private Mate glanceMate;
    private Vector3 glancePoint;
    private float glanceUntil;

    // Social.
    private Freedom freedom, lastFreedom;
    private readonly List<Reaction> reactions = new List<Reaction>();
    private Mate lookBackMate, pushBackMate;
    private float lookBackUntil, pushBackUntil, nextGestureAt, copyFatigue;

    private LineRenderer pathLine;
    private static readonly RaycastHit[] Hits = new RaycastHit[16];

    private float Aggression => PossessionManager.Instance != null ? PossessionManager.Instance.AIAggression.Value : 0.5f;
    private float Patience => Mathf.Lerp(patienceCalm, patienceAggressive, Aggression);
    private float Retry => Mathf.Lerp(retryCalm, retryAggressive, Aggression);
    private float Threshold => Mathf.Lerp(thresholdCalm, thresholdAggressive, Aggression);
    // The map's spots are on the floor, but a player's position is the middle of the body. This is the feet.
    private Vector3 Body => FeetOf(transform);
    private Vector3 Eye => transform.position + Vector3.up * 0.6f;
    // The point on the floor under a body.
    public static Vector3 FeetOf(Transform body)
    {
        var cc = body.GetComponent<CharacterController>();
        float offset = cc != null ? cc.height * 0.5f - cc.center.y : 1f;
        return body.position - Vector3.up * offset;
    }

    // Finds the other parts of the player and builds the list of things the AI can decide to do.
    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        combat = GetComponent<PlayerCombat>();
        vitals = GetComponent<PlayerVitals>();
        gameplay = GetComponent<PlayerGameplay>();
        // Every player gets a tracker. On its own machine it learns this player's style, ready for the
        // day the AI has to impersonate them.
        selfTracker = GetComponent<HumanMotionTracker>();
        if (selfTracker == null) selfTracker = gameObject.AddComponent<HumanMotionTracker>();
        motor = new HumanMotor(transform.eulerAngles.y);
        style = HumanMotionTracker.Prior();
        root = new Selector("Root",
            new Sequence("Get off", new Condition("standing on someone", OnSomeonesHead), new ActionNode("Step off them", StepOffThem)),
            new Sequence("Recover", new Condition("off course", OffGraph), new ActionNode("Get back on course", Recover)),
            new Sequence("Step away", new Condition("let go of a deadly mechanic", () => Time.time < leaveUntil), new ActionNode("Walk off the mechanic", StepAway)),
            new Sequence("Get bearings", new Condition("just possessed", () => Time.time < bearingsUntil), new ActionNode("Look around like everyone else", GetBearings)),
            new Sequence("Strike", new Condition("not tutorial", () => !PossessionManager.InTutorial), new Condition("ready", SabotageReady), new Condition("good target", PickTarget), new ActionNode("Push", ExecutePush)),
            new Sequence("Meddle", new Condition("not tutorial", () => !PossessionManager.InTutorial), new Condition("a harmless way to get in the way", MeddleAvailable), new ActionNode("Get in the way", Meddle)),
            new Sequence("Orders", new Condition("a bot", () => bot), new ActionNode("Do as it was told", FollowOrders)),
            new Sequence("Team task", new Condition("team needs it", TeamTaskAvailable), new ActionNode("Hold it like a teammate", HoldTeamTask)),
            new Sequence("Blend in", new Condition("has teammates", () => mates.Count > 0), new ActionNode("Act like the group", BlendIn)),
            new ActionNode("Head along the course", Progress));
    }

    // Runs when the body appears on the network. A bot's body is driven by this script from the start.
    public override void OnNetworkSpawn()
    {
        if (IsOwner) movement.ExternalInput = this;
        bot = Team.IsBot(this);
        if (bot && !Team.Bots.Contains(this)) Team.Bots.Add(this);
    }

    // Runs when the body leaves the network.
    public override void OnNetworkDespawn()
    {
        Team.Bots.Remove(this);
        if (movement != null && ReferenceEquals(movement.ExternalInput, this)) movement.ExternalInput = null;
    }

    // The hooks answer for whichever body asked last, and send that body's actions.
    private void AskHooksAsMe()
    {
        SabotageHook.Asker = Me;
        SabotageHook.AskerGameplay = gameplay;
    }

    // Every frame on the machine that owns this body: if the AI is in charge, think and move.
    private void Update()
    {
        if (!IsOwner || !IsSpawned) return;
        if (!bot && Keyboard.current != null && Keyboard.current.f3Key.wasPressedThisFrame) ShowDebug = !ShowDebug;

        bool possessed = GameplayInput.IsGhost(Me);
        if (bot)
        {
            // A bot plays for as long as the level does.
            var course = Level1Course.Instance;
            if (course == null || !course.IsSpawned || course.Finished)
            {
                if (IsDriving) StopDriving();
                return;
            }
            if (!IsDriving) StartDriving();
            if (possessed != wasPossessed)
            {
                wasPossessed = possessed;
                if (possessed) RollMood();
                else PossessionOver();
            }
            AskHooksAsMe();
            // The countdown freezes everybody. A bot keeps hold of what it was holding, like a player would.
            if (GameplayInput.MovementFrozen)
            {
                if (hook != null && holdState == HoldState.Hold) hook.Operate(Me);
                motor.Reset(transform.eulerAngles.y);
                return;
            }
        }
        else
        {
            if (!possessed)
            {
                if (IsDriving) StopDriving();
                return;
            }
            if (!IsDriving) StartDriving();
            AskHooksAsMe();
        }

        lastFreedom = freedom;
        freedom = Freedom.None;
        if (Time.time < stunnedUntil || (vitals != null && vitals.AwaitingRespawn))
        {
            ApplyMotor();
            UpdateDebugLine();
            return;
        }

        graph = PlatformGraph.Get(movement.JumpVelocity, movement.gravity, movement.sprintSpeed, GetComponent<CharacterController>().stepOffset);
        TrackSafeSpot();
        if (Time.time >= nextStyleAt)
        {
            nextStyleAt = Time.time + 2f;
            style = ResolveStyle();
        }
        Sense();
        Socialize();
        trace.path.Clear();
        root.Tick(trace);
        StatusText = trace.ToString();
        PerformReactions();
        ApplyMotor();
        UpdateDebugLine();
    }

    // The last solid, permanent floor it stood on (not a bridge or a moving platform). If the body falls, the
    // game puts it back here instead of killing it: the AI never dies by its own mistake.
    public bool HasSafeSpot { get; private set; }
    public Vector3 SafeSpot { get; private set; }

    // Remembers the last safe place the body stood, to go back to if it ends up somewhere it cannot walk from.
    private void TrackSafeSpot()
    {
        if (graph == null || !movement.IsGrounded || movement.Platform != null) return;
        Vector3 feet = Body;
        if (!Physics.Raycast(feet + Vector3.up * 0.6f, Vector3.down, out var hit, 1.3f, ~0, QueryTriggerInteraction.Ignore)) return;
        if (KillZone.IsKillCollider(hit.collider) || hit.collider.GetComponentInParent<PlayerMovement>() != null ||
            hit.collider.GetComponentInParent<MovingPlatform>() != null || hit.collider.GetComponentInParent<CoopBridge>() != null) return;
        var course = Level1Course.Instance;
        if (course != null)
            foreach (var bridge in course.bridges)
                if (bridge != null && bridge.Contains(transform.position)) return;
        int nearest = graph.Nearest(feet, 1.2f);
        if (nearest < 0 || graph.nodes[nearest].platform != null) return;
        // On a ledge, remember the middle of that floor square instead of the exact spot at the rim.
        var node = graph.nodes[nearest];
        SafeSpot = (node.edge ? node.position : feet) + Vector3.up * LevelRules.PivotHeight;
        HasSafeSpot = true;
    }

    // Lets the motor turn this frame's wishes into movement, and turns the body to match.
    private void ApplyMotor()
    {
        motor.Tick(Time.deltaTime, movement.IsGrounded, style);
        transform.rotation = Quaternion.Euler(0f, motor.Yaw, 0f);
    }

    // The AI takes over the body: pick a mood, reset the counters, look around first.
    private void StartDriving()
    {
        IsDriving = true;
        HasSafeSpot = false;
        RollMood();
        // A bot that isn't possessed is only ever a good teammate.
        if (bot) { mood = Mood.Sleeper; sabotageBudget = 0; wasPossessed = false; }
        hook = null;
        holdState = HoldState.Approach;
        leaveUntil = 0f;
        path.Clear();
        reactions.Clear();
        lookBackMate = pushBackMate = null;
        travelling = false;
        followAt = -1f;
        // Everyone was just frozen by the countdown: take a moment to look around and read the objective.
        bearingsUntil = bot ? 0f : Time.time + Random.Range(1.0f, 2.0f);
        glanceUntil = 0f;
        nextGestureAt = Time.time + 2f;
        motor.Reset(transform.eulerAngles.y);
        style = ResolveStyle();
        nextStyleAt = Time.time + 2f;
        idleSpot = Body;
        foreach (var m in mates) m.lastGesture = HumanMotionTracker.LatestSerial;
    }

    // A possession starts: how it will go is decided now.
    private void RollMood()
    {
        possessedSince = Time.time;
        // Most possessions are not all-out griefing: sometimes it only blends in, usually it waits for one chance.
        float roll = Random.value, sleeper = Mathf.Lerp(0.42f, 0.2f, Aggression), menace = Mathf.Lerp(0.1f, 0.35f, Aggression);
        mood = roll < sleeper ? Mood.Sleeper : roll > 1f - menace ? Mood.Menace : Mood.Opportunist;
        sabotageBudget = mood == Mood.Sleeper ? 0 : mood == Mood.Opportunist ? 1 : 3;
        nextSabotageAt = Time.time + Patience * (mood == Mood.Menace ? 1f : 1.6f);
        EndMeddle(Patience * 0.6f);
        tookKey = false;
        attempts = quietSlips = criticalMoves = 0;
        criticalRolled = false;
        target = null;
        nextQuietSlipAt = Time.time + Random.Range(8f, 14f);
    }

    // A bot's possession ended: it is a good teammate again, and puts down whatever it took (a key from the
    // vault door, a weight stone).
    private void PossessionOver()
    {
        mood = Mood.Sleeper;
        sabotageBudget = 0;
        target = null;
        leaveUntil = 0f;
        EndMeddle(0f);
        pushBackMate = null;
        var inventory = GetComponent<HotbarInventory>();
        if (inventory != null) inventory.ServerDropEverything();
    }

    // The AI gives the body back: stop moving and forget its plans.
    private void StopDriving()
    {
        IsDriving = false;
        motor.Reset(transform.eulerAngles.y);
        path.Clear();
        target = null;
        hook = null;
        meddle = MeddleKind.None;
        reactions.Clear();
        StatusText = "";
        if (pathLine != null) pathLine.enabled = false;
    }

    // Called when somebody shoves this body. The AI stumbles for a moment and may shove back.
    public void OnPushed(Vector3 impulse)
    {
        stunnedUntil = Time.time + 0.35f;
        nextReplan = 0f;
        if (!IsDriving) return;
        // Whoever stands on the side the push came from did it. People turn around, and some push back.
        Vector3 flat = new Vector3(impulse.x, 0f, impulse.z);
        if (flat.sqrMagnitude < 0.01f) return;
        Vector3 from = Body - flat.normalized * 1.6f;
        Mate pusher = null;
        float best = 3.5f;
        foreach (var m in mates)
        {
            float d = Flat(m.position, from);
            if (d < best) { best = d; pusher = m; }
        }
        if (pusher == null) return;
        float now = Time.time;
        Queue(new Reaction { kind = ReactionKind.LookBack, mate = pusher, at = now + Random.Range(0.35f, 0.55f), duration = Random.Range(1.2f, 2.2f), reason = "turned to " + pusher.name + " after being pushed" });
        // (A bot that isn't possessed takes it and doesn't shove back: it could cost the team the level.)
        if ((!bot || wasPossessed) && Random.value < Mathf.Lerp(0.3f, 0.65f, Aggression))
            Queue(new Reaction { kind = ReactionKind.PushBack, mate = pusher, at = now + Random.Range(0.6f, 1.1f), reason = "pushed " + pusher.name + " back" });
    }

    // Called after the body is put back at a checkpoint: forget the old route and device.
    public void OnRespawned()
    {
        path.Clear();
        target = null;
        hook = null;
        meddle = MeddleKind.None;
        holdState = HoldState.Approach;
        leaveUntil = 0f;
        travelling = false;
        idleSpot = Body;
        motor.Reset(transform.eulerAngles.y);
    }

    // ---------------- Style ----------------

    // Works out how to move so the AI looks like the people around it: a mix of the team's style and this player's own.
    private StyleValues ResolveStyle()
    {
        // The others, weighted by how long each has been watched, starting from a typical player.
        StyleValues group = HumanMotionTracker.Prior();
        float weight = 10f;
        foreach (var m in mates)
        {
            if (m.tracker == null) continue;
            var s = m.tracker.Style();
            if (s.observedSeconds <= 0f) continue;
            weight += s.observedSeconds;
            group = StyleValues.Lerp(group, s, s.observedSeconds / weight);
        }
        // Mostly this player's own style: the body has to move the way its owner moves.
        if (selfTracker == null) return group;
        var own = selfTracker.Style();
        float trust = Mathf.Clamp01(own.observedSeconds / 45f);
        return StyleValues.Lerp(group, own, 0.35f + 0.55f * trust);
    }

    // ---------------- Sensing ----------------

    // Ten times a second: update what the AI knows about each other player.
    private void Sense()
    {
        if (Time.time < nextSense) return;
        nextSense = Time.time + 0.1f;

        mates.RemoveAll(m => m.body == null || !m.body.IsSpawned);
        foreach (var body in FindObjectsByType<PlayerMovement>())
        {
            if (body == movement || !body.IsSpawned) continue;
            ulong id = Team.IdOf(body);
            if (!mateById.TryGetValue(id, out var mate) || mate.body != body)
            {
                var plate = body.GetComponent<PlayerNameplate>();
                mate = new Mate
                {
                    body = body, id = id, bot = Team.IsBot(body), name = plate != null ? plate.DisplayName : "player",
                    tracker = body.GetComponent<HumanMotionTracker>(), lastPosition = FeetOf(body.transform),
                    lastGesture = HumanMotionTracker.LatestSerial,
                };
                mateById[id] = mate;
            }
            if (!mates.Contains(mate)) mates.Add(mate);
        }
        foreach (var m in mates)
        {
            if (m.tracker != null)
            {
                m.position = m.tracker.Feet;
                m.velocity = m.tracker.Velocity;
                m.grounded = m.tracker.Grounded;
            }
            else
            {
                m.position = FeetOf(m.body.transform);
                m.velocity = (m.position - m.lastPosition) / 0.1f;
                m.grounded = Physics.Raycast(m.position + Vector3.up * 0.2f, Vector3.down, 0.5f, ~0, QueryTriggerInteraction.Ignore);
            }
            m.lastPosition = m.position;
        }

        if (Time.time < nextScore) return;
        nextScore = Time.time + 0.25f;
        foreach (var m in mates) ScoreMate(m);
    }

    // Utility score for pushing this teammate right now.
    private void ScoreMate(Mate m)
    {
        // Shoving a bot gains nothing: it is only put back on the floor.
        if (m.bot) { m.lethality = 0f; m.score = 0f; m.watchers = 0; return; }
        m.lethality = Lethality(m, out m.pushDirection);
        m.watchers = 0;
        foreach (var other in mates)
        {
            if (other == m || other.tracker == null || Flat(other.position, Body) > 18f) continue;
            if (other.tracker.Faces(Body, 41f) && Clear(other.position + Vector3.up * 1.6f, Eye)) m.watchers++;
        }
        float airborne = m.grounded ? 1f : 1.4f;
        float witnessFactor = Mathf.Max(0.1f, 1f - m.watchers * witnessPenalty * (1.2f - Aggression));
        float reach = 1f / (1f + Vector3.Distance(Body, m.position) / 20f);
        m.score = m.lethality * airborne * witnessFactor * reach;
    }

    // How deadly a push would be: probe around the target for a drop into a kill zone or the void.
    private float Lethality(Mate m, out Vector3 pushDirection)
    {
        pushDirection = Vector3.zero;
        float best = 0;
        for (int k = 0; k < 8; k++)
        {
            Vector3 direction = Quaternion.Euler(0, k * 45f, 0) * Vector3.forward;
            float value = DeathBelow(m.position + direction * 1.4f, m.position.y) ? 1f :
                          DeathBelow(m.position + direction * 2.6f, m.position.y) ? 0.7f : 0f;
            if (value <= best) continue;
            // The AI must be able to stand on the far side to push this way.
            int behind = graph != null ? graph.Nearest(m.position - direction * 1.3f, 1.2f) : -1;
            if (behind < 0) continue;
            best = value;
            pushDirection = direction;
        }
        return best;
    }

    // Would a fall from this point land in lava or a pit?
    private static bool DeathBelow(Vector3 point, float fromHeight)
    {
        var hits = Physics.RaycastAll(point + Vector3.up * 1.2f, Vector3.down, 40f, ~0, QueryTriggerInteraction.Collide);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (var hit in hits)
        {
            if (hit.collider.GetComponentInParent<PlayerMovement>() != null) continue;
            if (KillZone.IsKillCollider(hit.collider)) return true;
            if (hit.collider.isTrigger) continue;
            return hit.point.y < fromHeight - 6f || hit.point.y < LevelRules.KillHeight;
        }
        return true; // nothing below: the void
    }

    // Nothing solid between two points (players and ghosts don't block a view).
    private static bool Clear(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        float length = d.magnitude;
        if (length < 0.01f) return true;
        int count = Physics.RaycastNonAlloc(from, d / length, Hits, length, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var c = Hits[i].collider;
            if (c.GetComponentInParent<PlayerMovement>() != null || c.GetComponentInParent<GhostMovement>() != null) continue;
            return false;
        }
        return true;
    }

    // Teammates looking at a point right now (within the cone, close enough, nothing in the way).
    private int Watchers(Vector3 point, float cone)
    {
        int count = 0;
        foreach (var m in mates)
        {
            if (m.tracker == null || Flat(m.position, point) > 25f) continue;
            if (m.tracker.Faces(point, cone) && Clear(m.position + Vector3.up * 1.6f, point + Vector3.up * 1.2f)) count++;
        }
        return count;
    }

    // Would a person in this body have seen what that teammate just did?
    private bool Notices(Mate m)
    {
        Vector3 to = m.position - Body; to.y = 0f;
        float distance = to.magnitude;
        if (distance > 25f) return false;
        bool inView = distance < 7f || Vector3.Angle(Quaternion.Euler(0f, motor.Yaw, 0f) * Vector3.forward, to) < 80f;
        return inView && Clear(Eye, m.position + Vector3.up * 1.6f);
    }

    // ---------------- Social: copying and reacting ----------------

    // Watches the others for hops, spins and the like, and decides whether to answer.
    private void Socialize()
    {
        float now = Time.time;
        foreach (var m in mates)
        {
            if (m.tracker == null) continue;
            var gestures = m.tracker.Gestures;
            for (int i = 0; i < gestures.Count; i++)
            {
                var g = gestures[i];
                if (g.serial <= m.lastGesture) continue;
                m.lastGesture = g.serial;
                if (now - g.time < 2.5f && Notices(m)) ConsiderCopying(m, g);
            }
            // Someone looking straight at it gets looked back at.
            bool looking = Flat(m.position, Body) < 12f && m.tracker.Faces(Body, 14f) && Clear(m.position + Vector3.up * 1.6f, Eye);
            if (!looking) m.lookingSince = -1f;
            else if (m.lookingSince < 0f) m.lookingSince = now;
            else if (now - m.lookingSince > 0.6f && now >= m.nextLookBack)
            {
                m.nextLookBack = now + Random.Range(5f, 9f);
                Queue(new Reaction { kind = ReactionKind.LookBack, mate = m, at = now + Random.Range(0.15f, 0.4f), duration = Random.Range(1.2f, 2.8f), reason = "looked back at " + m.name });
                // A long stare sometimes gets a little hello back.
                if (Random.value < 0.25f)
                    Queue(new Reaction { kind = Random.value < 0.5f ? ReactionKind.Hops : ReactionKind.HeadShake, mate = m, count = Random.Range(1, 3), copied = true, at = now + Random.Range(0.9f, 1.6f), reason = "said hi to " + m.name });
            }
        }
        // This player's own habits while hanging around.
        if (lastFreedom == Freedom.Full && !motor.Busy && now >= nextGestureAt && reactions.Count == 0)
        {
            float dt = Time.deltaTime;
            if (Random.value < style.hopsPerMinute / 60f * dt)
                Queue(new Reaction { kind = ReactionKind.Hops, count = Random.value < 0.7f ? 1 : 2, at = now, reason = "hopped (a habit of this player)" });
            else if (Random.value < style.spinsPerMinute / 60f * dt)
                Queue(new Reaction { kind = ReactionKind.Spin, direction = Random.value < 0.5f ? 1f : -1f, duration = Random.Range(0.45f, 1f), at = now, reason = "spun around (a habit of this player)" });
        }
    }

    // Decides whether to copy a gesture a player just made. Copying too often looks fake, so it holds back.
    private void ConsiderCopying(Mate m, Gesture g)
    {
        float now = Time.time;
        // Copying everything looks robotic, so each copy makes the next one less likely for a while.
        float appetite = mimicry * Mathf.Lerp(1f, 0.35f, copyFatigue);
        var r = new Reaction { mate = m, copied = true };
        float chance;
        switch (g.kind)
        {
            case GestureKind.Spin:
                chance = appetite * Mathf.Lerp(0.8f, 1.25f, Mathf.InverseLerp(0f, 1.5f, style.spinsPerMinute));
                r.kind = ReactionKind.Spin;
                r.direction = Random.value < 0.75f ? g.direction : -g.direction;
                r.duration = Mathf.Clamp(g.duration * Random.Range(0.85f, 1.25f), 0.35f, 1.4f);
                r.at = now + Random.Range(0.35f, 1.0f);
                r.reason = "copied " + m.name + "'s 360";
                break;
            case GestureKind.HopSpam:
                chance = appetite;
                r.kind = ReactionKind.Hops;
                r.count = Mathf.Clamp(g.count + Random.Range(-1, 2), 2, 5);
                r.at = now + Random.Range(0.25f, 0.8f);
                r.reason = "copied " + m.name + "'s hopping";
                break;
            case GestureKind.Hop:
                chance = appetite * 0.18f;
                r.kind = ReactionKind.Hops;
                r.count = 1;
                r.at = now + Random.Range(0.2f, 0.6f);
                r.reason = "hopped after " + m.name;
                break;
            case GestureKind.StrafeDance:
                chance = appetite;
                r.kind = ReactionKind.StrafeDance;
                r.count = Random.Range(3, 6);
                r.at = now + Random.Range(0.3f, 0.8f);
                r.reason = "copied " + m.name + "'s strafe dance";
                break;
            case GestureKind.HeadShake:
                chance = appetite * 0.5f;
                r.kind = ReactionKind.HeadShake;
                r.count = Random.Range(3, 5);
                r.at = now + Random.Range(0.3f, 0.7f);
                r.reason = "copied " + m.name + "'s head shake";
                break;
            default:
                return;
        }
        if (Random.value > chance) return;
        Queue(r);
        copyFatigue = Mathf.Min(1f, copyFatigue + 0.45f);
    }

    // Puts an answer in the waiting list, unless the same one is already there.
    private void Queue(Reaction r)
    {
        if (r.expires <= 0f) r.expires = r.at + (r.kind == ReactionKind.LookBack ? 1f : 1.5f);
        foreach (var other in reactions)
            if (other.kind == r.kind && other.mate == r.mate) return;
        if (reactions.Count >= 6) return;
        reactions.Add(r);
    }

    // Plays the waiting answers when their time comes and throws away the ones that are too old.
    private void PerformReactions()
    {
        float now = Time.time;
        copyFatigue = Mathf.MoveTowards(copyFatigue, 0f, Time.deltaTime / 12f);
        for (int i = reactions.Count - 1; i >= 0; i--)
        {
            var r = reactions[i];
            if (now > r.expires || (r.mate != null && r.mate.body == null)) { reactions.RemoveAt(i); continue; }
            if (now < r.at) continue;
            if (r.kind == ReactionKind.LookBack || r.kind == ReactionKind.PushBack)
            {
                if (freedom == Freedom.None) continue;
                if (r.kind == ReactionKind.LookBack) { lookBackMate = r.mate; lookBackUntil = now + r.duration; }
                else { pushBackMate = r.mate; pushBackUntil = now + 1.2f; }
                NoteReaction(r.reason);
                reactions.RemoveAt(i);
                continue;
            }
            if (motor.Busy || now < nextGestureAt || !Allowed(r)) continue;
            reactions.RemoveAt(i);
            Perform(r);
        }

        if (lookBackMate != null)
        {
            if (now >= lookBackUntil || lookBackMate.body == null || freedom == Freedom.None)
            {
                lookBackMate = null;
                glanceUntil = 0f;
            }
            else LookAtMate(lookBackMate);
        }
        if (pushBackMate != null)
        {
            if (now >= pushBackUntil || pushBackMate.body == null || freedom == Freedom.None) pushBackMate = null;
            else
            {
                LookAtMate(pushBackMate);
                Vector3 to = pushBackMate.position - Body; to.y = 0f;
                bool deadly = pushBackMate.lethality > 0f && (mood != Mood.Menace || MischiefOnly);
                if (deadly) pushBackMate = null;
                else if (to.magnitude <= PlayerCombat.Range * 0.9f && motor.FacingError(to) < 20f && combat != null && combat.TryPush(pushBackMate.body))
                    pushBackMate = null;
            }
        }
    }

    // Is it safe and sensible to play this answer right now?
    private bool Allowed(Reaction r)
    {
        switch (r.kind)
        {
            case ReactionKind.Spin:
            case ReactionKind.HeadShake:
                return freedom != Freedom.None;
            case ReactionKind.Hops:
                if (freedom == Freedom.None || !movement.IsGrounded || !SafeAround(0.9f)) return false;
                // On a plate a hop drains the charge: fine when copying someone (that's cover), not as a habit.
                // A bot nobody has taken over is on the team's side: it never hops on a plate it is holding.
                if (bot && !wasPossessed && freedom != Freedom.Full) return false;
                return freedom == Freedom.Full || r.copied;
            case ReactionKind.StrafeDance:
                return freedom == Freedom.Full && SafeAround(1.3f);
        }
        return false;
    }

    // Plays one answer.
    private void Perform(Reaction r)
    {
        switch (r.kind)
        {
            case ReactionKind.Spin: motor.PlaySpin(r.direction, r.duration); break;
            case ReactionKind.Hops: motor.PlayHops(r.count); break;
            case ReactionKind.HeadShake: motor.PlayHeadShake(r.count); break;
            case ReactionKind.StrafeDance:
                motor.PlayStrafeDance(r.count);
                if (r.mate != null) { lookBackMate = r.mate; lookBackUntil = Time.time + 1.6f; }
                break;
        }
        nextGestureAt = Time.time + Random.Range(1.5f, 3f);
        NoteReaction(r.reason);
    }

    // Remembers the last answer for the debug view.
    private void NoteReaction(string text)
    {
        LastReaction = text;
        LastReactionTime = Time.time;
    }

    // Remembers the last dirty trick for the debug view.
    private void NoteSabotage(string text)
    {
        LastSabotage = text;
        LastSabotageTime = Time.time;
    }

    // ---------------- Behavior tree leaves ----------------

    // A jump can come down on a teammate's head (bodies are solid). Nobody stays up there.
    private PlayerMovement under;
    // Is the body standing on top of another player?
    private bool OnSomeonesHead()
    {
        if (!movement.IsGrounded) return false;
        int count = Physics.RaycastNonAlloc(Body + Vector3.up * 0.3f, Vector3.down, Hits, 0.9f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var other = Hits[i].collider.GetComponentInParent<PlayerMovement>();
            if (other != null && other != movement) { under = other; return true; }
        }
        return false;
    }

    // Steps off the player underneath.
    private BTStatus StepOffThem()
    {
        motor.Cancel();
        Vector3 theirs = FeetOf(under.transform);
        Vector3 away = Body - theirs; away.y = 0f;
        if (away.sqrMagnitude < 0.01f) away = transform.forward;
        away.Normalize();
        // Whichever way has floor to land on, starting with the way it is already leaning.
        for (int k = 0; k < 8; k++)
        {
            float turn = (k + 1) / 2 * 45f * (k % 2 == 0 ? 1f : -1f);
            Vector3 direction = Quaternion.Euler(0f, turn, 0f) * away;
            if (!SafeFloorAt(theirs + direction * 1.4f)) continue;
            motor.Move(direction, false);
            return BTStatus.Running;
        }
        motor.Move(away, false);
        return BTStatus.Running;
    }

    // Is the body somewhere the map does not cover?
    private bool OffGraph()
    {
        if (graph == null || !movement.IsGrounded) return false;
        return graph.Nearest(Body, 1.5f) < 0;
    }

    // Walks back to the nearest place the map knows.
    private BTStatus Recover()
    {
        motor.Cancel();
        int nearest = graph.Nearest(Body, 8f);
        if (nearest < 0) return BTStatus.Running; // nowhere to go: wait for a respawn
        Steer(graph.nodes[nearest].position, false);
        return BTStatus.Running;
    }

    // After letting go of a device on purpose, walks a few steps away so it looks like an accident.
    private BTStatus StepAway()
    {
        motor.Cancel();
        Vector3 away = Body - leaveFrom; away.y = 0;
        if (away.sqrMagnitude < 0.01f) away = -transform.forward;
        int node = graph != null ? graph.Nearest(Body + away.normalized * 3f, 2f) : -1;
        if (node >= 0) Steer(graph.nodes[node].position, false);
        else motor.Move(away, false);
        return BTStatus.Running;
    }

    // Right after the countdown everyone looks around at each other. So does it.
    private BTStatus GetBearings()
    {
        if (mates.Count == 0) return BTStatus.Running;
        if (glanceMate == null || glanceMate.body == null || Time.time >= glanceUntil)
        {
            glanceMate = mates[Random.Range(0, mates.Count)];
            glanceUntil = Time.time + Random.Range(0.4f, 0.8f);
        }
        LookAtMate(glanceMate);
        return BTStatus.Running;
    }

    // Levels marked "mischief only" are the ones where it never shoves anybody.
    private static bool MischiefOnly => Level1Course.Instance != null && Level1Course.Instance.aiMischiefOnly;

    // Has the AI waited long enough, and does it still have a dirty trick left?
    private bool SabotageReady() =>
        sabotageBudget > 0 && !MischiefOnly && Time.time >= nextSabotageAt &&
        Time.time - possessedSince >= Patience * (mood == Mood.Menace ? 1f : 1.6f);

    // Picks a player to shove: someone near an edge with nobody watching.
    private bool PickTarget()
    {
        // Holding something a teammate's life depends on: letting go is quicker and surer than a push,
        // so that decision belongs to the team task.
        if (hook != null && holdState == HoldState.Hold && hook.DangerIfReleased(Me) > 0f) { target = null; return false; }
        float threshold = Threshold + (hook != null ? 0.3f : 0f);
        Mate best = null;
        foreach (var m in mates)
        {
            // Keep the current target unless another one is clearly better, so it does not flip back and forth.
            float score = m.score + (m == target ? 0.1f : 0f);
            if (m.lethality > 0 && score >= threshold && (best == null || score > best.score + (best == target ? 0.1f : 0f))) best = m;
        }
        if (best == null) { target = null; return false; }
        if (best != target) { target = best; chaseStarted = Time.time; nextReplan = 0; }
        return true;
    }

    // Walks up to the chosen player and shoves them.
    private BTStatus ExecutePush()
    {
        if (target == null || target.body == null) return BTStatus.Failure;
        if (Time.time - chaseStarted > chaseTimeout)
        {
            target = null;
            nextSabotageAt = Time.time + Retry * 0.5f;
            return BTStatus.Failure;
        }
        motor.Cancel();
        Vector3 to = target.position - Body; to.y = 0;
        float distance = to.magnitude;
        LookAtMate(target);
        // Line up squarely: the server pushes along attacker -> target, so that has to point at the drop.
        bool behind = distance > 0.01f && Vector3.Dot(to / distance, target.pushDirection) > 0.8f;
        if (distance <= PlayerCombat.Range * 0.85f && behind)
        {
            if (distance > 1.4f) motor.Move(to, false);
            if (motor.FacingError(to) < 20f && combat != null && combat.TryPush(target.body))
            {
                attempts++;
                sabotageBudget--;
                nextSabotageAt = Time.time + Retry;
                NoteSabotage("pushed " + target.name + " toward a drop");
                target = null;
                return BTStatus.Success;
            }
            return BTStatus.Running;
        }
        Vector3 spot = target.position - target.pushDirection * 1.3f;
        if (Flat(Body, spot) < 0.8f) Steer(target.position, false);
        else MoveTo(spot, distance > 7f || !target.grounded);
        return BTStatus.Running;
    }

    // ---- Meddle: get in the team's way without hurting anyone ----
    // Two tricks, both from things a level can have:
    //   - a plate that switches a bridge OFF (CoopBridge.blockers): stand on it while a teammate is on that
    //     bridge, as long as they only drop to the floor
    //   - the vault door's keys: take one back out. It goes into this body's pockets, so the team gets it back
    //     by freeing the player (their ghost task, or knocking the body out).

    // Stops getting in the way and waits a while before trying again.
    private void EndMeddle(float rest)
    {
        meddle = MeddleKind.None;
        meddlePlate = null;
        meddleBridge = null;
        meddleSocket = -1;
        meddleHoldUntil = 0f;
        nextMeddleAt = Time.time + rest;
    }

    // Is there a harmless way to get in the way right now (block a plate, take a key back out)?
    private bool MeddleAvailable()
    {
        if (meddle != MeddleKind.None) return true;
        float now = Time.time;
        if (sabotageBudget <= 0 || mates.Count == 0 || now < nextMeddleAt || now < nextMeddleScan) return false;
        nextMeddleScan = now + 0.4f;
        var course = Level1Course.Instance;
        if (course == null || !course.IsSpawned || course.Finished) return false;

        foreach (var bridge in course.bridges)
        {
            if (bridge == null || bridge.blockers == null || !bridge.IsUp || !RidersLandSoftly(bridge)) continue;
            foreach (var blocker in bridge.blockers)
            {
                if (!(blocker is CoopPlate plate) || course.IsDeviceActive(plate.index)) continue;
                if (Flat(Body, plate.transform.position) > 26f || Mathf.Abs(plate.transform.position.y - Body.y) > 1.5f) continue;
                meddle = MeddleKind.Block;
                meddlePlate = plate;
                meddleBridge = bridge;
                meddleUntil = now + 10f;
                meddleHoldUntil = 0f;
                return true;
            }
        }

        if (!tookKey && course.vaultDoor != null && !course.VaultOpen && (mood == Mood.Menace || course.aiMischiefOnly))
        {
            int filled = course.FilledInGroup(1, out int total);
            if (filled > 0 && filled < total)
            {
                int best = -1;
                float bestDistance = 40f;
                for (int i = 0; i < course.sockets.Length; i++)
                {
                    var socket = course.sockets[i];
                    if (socket == null || socket.group != 1 || !course.IsSocketFilled(i)) continue;
                    float d = Vector3.Distance(Body, socket.transform.position);
                    if (d < bestDistance && Mathf.Abs(socket.transform.position.y - Body.y) < 2f) { bestDistance = d; best = i; }
                }
                if (best >= 0)
                {
                    meddle = MeddleKind.PullKey;
                    meddleSocket = best;
                    meddleUntil = now + 20f;
                    meddleHoldUntil = 0f;
                    return true;
                }
            }
        }
        return false;
    }

    // Is a teammate on that bridge, and would everyone on it only drop onto solid floor?
    private bool RidersLandSoftly(CoopBridge bridge)
    {
        bool any = false;
        foreach (var m in mates)
        {
            if (!bridge.Contains(m.position + Vector3.up * LevelRules.PivotHeight) || !Over(m.position, bridge)) continue;
            if (!SoftLandingUnder(m.position)) return false;
            any = true;
        }
        return any;
    }

    // Standing on that bridge, or in the middle of a hop along it (not walking underneath it).
    private static bool Over(Vector3 feet, CoopBridge bridge)
    {
        int count = Physics.RaycastNonAlloc(feet + Vector3.up * 0.3f, Vector3.down, Hits, 2f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (Hits[i].collider.GetComponentInParent<CoopBridge>() == bridge) return true;
        return false;
    }

    // Is there floor not far below this point, so a fall here would not kill?
    private static bool SoftLandingUnder(Vector3 feet)
    {
        var course = Level1Course.Instance;
        int count = Physics.RaycastNonAlloc(feet + Vector3.up * 0.3f, Vector3.down, Hits, 12f, ~0, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        Collider floor = null;
        for (int i = 0; i < count; i++)
        {
            var c = Hits[i].collider;
            if (c.GetComponentInParent<CoopBridge>() != null || c.GetComponentInParent<PlayerMovement>() != null) continue;
            if (Hits[i].distance < nearest) { nearest = Hits[i].distance; floor = c; }
        }
        if (floor == null || KillZone.IsKillCollider(floor)) return false;
        return course == null || feet.y + 0.3f - nearest > course.lavaSurfaceY + 1.5f;
    }

    // Does the harmless trick that was picked.
    private BTStatus Meddle()
    {
        float now = Time.time;
        var course = Level1Course.Instance;
        if (course == null || now > meddleUntil) { EndMeddle(8f); return BTStatus.Failure; }
        motor.Cancel();

        if (meddle == MeddleKind.Block)
        {
            if (meddlePlate == null || meddleBridge == null) { EndMeddle(8f); return BTStatus.Failure; }
            Vector3 spot = meddlePlate.transform.position;
            if (!meddlePlate.BodyOnPlate(transform.position))
            {
                // Too late: they are off the bridge already.
                if (meddleHoldUntil <= 0f && !RidersLandSoftly(meddleBridge)) { EndMeddle(6f); return BTStatus.Failure; }
                MoveTo(spot, Flat(Body, spot) > 5f);
                return BTStatus.Running;
            }
            if (meddleHoldUntil <= 0f)
            {
                meddleHoldUntil = now + Random.Range(1.6f, 3.2f);
                sabotageBudget--;
                attempts++;
                NoteSabotage("stood on " + meddlePlate.displayName + " to switch " + meddleBridge.name + " off");
            }
            freedom = Freedom.InPlace;
            IdleLook(true);
            if (now < meddleHoldUntil) return BTStatus.Running;
            // "Oh, was that me?" Step off again and carry on.
            leaveFrom = spot;
            leaveUntil = now + 1.3f;
            EndMeddle(Random.Range(18f, 30f));
            return BTStatus.Success;
        }

        var socket = meddleSocket >= 0 && meddleSocket < course.sockets.Length ? course.sockets[meddleSocket] : null;
        if (socket == null || !course.IsSocketFilled(meddleSocket) || course.VaultOpen) { EndMeddle(6f); return BTStatus.Failure; }
        Vector3 at = socket.transform.position;
        if (Vector3.Distance(transform.position, at) > 2.7f)
        {
            Vector3 floor = new Vector3(at.x, Body.y, at.z);
            MoveTo(SnapToGraph(floor, 2.5f, floor), false);
            meddleHoldUntil = 0f;
            return BTStatus.Running;
        }
        // Stand at the door like someone checking on it, and take the key when nobody is looking (or after a while anyway).
        if (meddleHoldUntil <= 0f) meddleHoldUntil = now + Random.Range(1.2f, 2.4f);
        LookAtPoint(at + Vector3.up * 0.9f);
        freedom = Freedom.InPlace;
        if (now < meddleHoldUntil || (Watchers(Body, 40f) > 0 && now < meddleHoldUntil + 4f)) return BTStatus.Running;
        var gameplay = GetComponent<PlayerGameplay>();
        if (gameplay != null) gameplay.AIPullKey(meddleSocket);
        tookKey = true;
        sabotageBudget--;
        attempts++;
        NoteSabotage("took a key back out of the vault door");
        leaveFrom = at;
        leaveUntil = now + 1.2f;
        EndMeddle(Random.Range(20f, 35f));
        return BTStatus.Success;
    }

    // ---- Team task: hold the team's mechanic like a good teammate, betray it quietly ----

    // Is there a plate or crank the team needs someone on?
    private bool TeamTaskAvailable()
    {
        // With nobody to fool, helping would only help.
        if (mates.Count == 0) { hook = null; return false; }
        if (hook != null && hook.Available) return true;
        hook = null;
        if (Time.time < hookCooldownUntil) return false;
        float best = 45f;   // far enough to see the plate at the other end of a bridge
        foreach (var candidate in SabotageHook.All)
        {
            if (!candidate.Available || !candidate.TeamNeedsOperator || !candidate.ReachableFrom(Body) || ClaimedByMate(candidate)) continue;
            float d = Vector3.Distance(Body, candidate.OperatePosition);
            if (d < best) { best = d; hook = candidate; }
        }
        if (hook != null)
        {
            holdState = HoldState.Approach;
            swapAt = -1f;
            approachBest = float.MaxValue;
        }
        return hook != null;
    }

    // A teammate is standing on it, or is closer and already heading there.
    private bool ClaimedByMate(SabotageHook candidate)
    {
        Vector3 spot = candidate.OperatePosition;
        float mine = Flat(Body, spot);
        foreach (var m in mates)
        {
            if (candidate.Covers(m.position)) return true;
            float d = Flat(m.position, spot);
            if (d >= mine || d > 5f) continue;
            Vector3 heading = new Vector3(m.velocity.x, 0f, m.velocity.z);
            Vector3 to = spot - m.position; to.y = 0f;
            if (heading.sqrMagnitude > 1f && Vector3.Angle(heading, to) < 35f) return true;
        }
        return false;
    }

    // Goes to the device and holds it like a good teammate, until the moment comes to let go.
    private BTStatus HoldTeamTask()
    {
        float now = Time.time;
        Vector3 spot = ordered ? OrderedSpot() : hook.OperatePosition;
        float toSpot = Flat(Body, spot);

        if (holdState == HoldState.Slip)
        {
            motor.Cancel();
            LookAtPoint(slipLook);
            if (Flat(Body, slipTarget) > 0.2f) Steer(slipTarget, false);
            if (now >= holdStateUntil)
            {
                holdState = HoldState.Return;
                // Still looking at whatever "distracted" it while it steps back on.
                glanceMate = null;
                glancePoint = slipLook;
                glanceUntil = now + Random.Range(0.5f, 1.1f);
            }
            return BTStatus.Running;
        }

        bool onIt = hook.Covers(Body);
        bool secure = onIt && Secure(spot);
        // Knocked or drifted off: go back.
        if (holdState == HoldState.Hold && !onIt) holdState = HoldState.Return;
        if (holdState != HoldState.Hold)
        {
            // (A bot that was told to wait here goes whoever else is around, and waits at the gap if it can't get across.)
            if (!ordered && holdState == HoldState.Approach && (ClaimedByMate(hook) || !hook.ReachableFrom(Body))) { hook = null; return BTStatus.Failure; }
            if (!secure)
            {
                // Not getting any closer (something in the way): stop looking around, path there, hop.
                if (toSpot < approachBest - 0.2f) { approachBest = toSpot; approachSince = now; }
                bool stuck = now - approachSince > 1.5f;
                if (toSpot > 2.5f || stuck)
                {
                    MoveTo(spot, toSpot > 8f && style.sprintFraction > 0.3f);
                    if (stuck && now - approachSince > 2.5f && movement.IsGrounded && !(ordered && onIt))
                    {
                        motor.RequestJump();
                        approachSince = now;
                    }
                }
                else
                {
                    // A step or two: just the keys, still looking around (people strafe or back onto a plate).
                    IdleLook(true);
                    Steer(spot, false);
                }
                return BTStatus.Running;
            }
            holdState = HoldState.Hold;
        }
        approachBest = float.MaxValue;
        approachSince = now;

        // On it. A good teammate stays put, so it does too (and keeps E held on a crank).
        freedom = Freedom.InPlace;
        hook.Operate(Me);
        if (!secure) motor.Tap(spot - Body, toSpot);   // near the edge: a little tap back in

        // Someone stepped onto this plate while another one is still empty: "notice" after a moment and move over.
        var free = ordered ? null : FreeHookWhileSharing();
        if (free != null)
        {
            if (swapAt < 0f) swapAt = now + Random.Range(1.5f, 3.5f) * (Watchers(Body, 40f) > 0 ? 0.6f : 1.4f);
            if (now >= swapAt)
            {
                hook = free;
                holdState = HoldState.Approach;
                swapAt = -1f;
                approachBest = float.MaxValue;
                return BTStatus.Running;
            }
        }
        else swapAt = -1f;

        if (CriticalMomentNow())
        {
            CriticalRelease(spot);
            return BTStatus.Running;
        }
        if (QuietSlipNow())
        {
            StartSlip(spot, false);
            return BTStatus.Running;
        }
        IdleLook(true);
        return BTStatus.Running;
    }

    // On the hook with room to spare: a short step outward would still be on it.
    private bool Secure(Vector3 spot)
    {
        Vector3 outward = Body - spot; outward.y = 0f;
        if (outward.sqrMagnitude < 0.04f) return true;
        return hook.Covers(Body + outward.normalized * 0.3f);
    }

    // While sharing a plate with someone, looks for another device that still needs a body.
    private SabotageHook FreeHookWhileSharing()
    {
        bool sharing = false;
        foreach (var m in mates)
            if (hook.Covers(m.position)) sharing = true;
        if (!sharing) return null;
        SabotageHook best = null;
        float bestDistance = 20f;
        foreach (var candidate in SabotageHook.All)
        {
            if (candidate == hook || !candidate.Available || !candidate.TeamNeedsOperator || !candidate.ReachableFrom(Body) || ClaimedByMate(candidate)) continue;
            float d = Flat(Body, candidate.OperatePosition);
            if (d < bestDistance) { bestDistance = d; best = candidate; }
        }
        return best;
    }

    // The bridge is about to open, someone would die, or its ghost is about to break free.
    private bool CriticalMomentNow()
    {
        if (criticalMoves >= criticalMovesPerPossession || sabotageBudget <= 0) return false;
        bool critical = hook.IsCriticalMoment(Me, Aggression) ||
                        (ControlEndingSoon() && hook.QuietSabotageValue(Me) >= 0.5f);
        if (!critical) { criticalRolled = false; return false; }
        if (!criticalRolled)
        {
            // Decide once per critical moment.
            criticalRolled = true;
            criticalWanted = Random.value < Mathf.Lerp(0.4f, 0.85f, Aggression);
        }
        return criticalWanted;
    }

    // Lets go at the worst moment for the team. Counts as one of the AI's dirty tricks.
    private void CriticalRelease(Vector3 spot)
    {
        criticalMoves++;
        attempts++;
        sabotageBudget--;
        if (!hook.ReleasedByWalkingAway)
        {
            hook.Sabotage(Me);
            NoteSabotage("sabotaged " + hook.name + " at a critical moment");
            return;
        }
        if (!hook.ReturnAfterRelease)
        {
            // Someone is about to die: walk away for good.
            leaveFrom = spot;
            leaveUntil = Time.time + 1.5f;
            hookCooldownUntil = Time.time + 15f;
            NoteSabotage("let go of " + hook.name + " at a critical moment");
            hook = null;
            return;
        }
        StartSlip(spot, true);
    }

    // Is this a good moment to step off quietly? Only when it costs the team something and nobody is looking.
    private bool QuietSlipNow()
    {
        if (mood == Mood.Sleeper || !hook.ReleasedByWalkingAway || quietSlips >= quietSlipsPerPossession || Time.time < nextQuietSlipAt) return false;
        // Only once a slip actually costs something, and never while someone is looking.
        if (hook.QuietSabotageValue(Me) < 0.15f || Watchers(Body, 40f) > 0) return false;
        return Random.value < Time.deltaTime / Mathf.Lerp(6f, 2.5f, Aggression);
    }

    // Drift off the spot for a moment, the way a distracted person shuffles off a plate, then come back.
    private void StartSlip(Vector3 spot, bool critical)
    {
        // Just past the edge of the footprint: a quiet slip is barely a step, a critical one a few.
        float margin = critical ? Random.Range(0.9f, 1.4f) : Random.Range(0.2f, 0.35f);
        // A critical step-off heads for the exit ("I thought it was done"); a quiet one drifts toward
        // something off to the side it seems to be looking at.
        Vector3 lookToward = critical && ObjectivePoint(out var objective)
            ? objective
            : Body + Quaternion.Euler(0f, motor.Yaw + Random.Range(-70f, 70f), 0f) * Vector3.forward * 6f;
        Vector3 preferred = lookToward - spot; preferred.y = 0f;
        float bestScore = float.MinValue;
        Vector3 best = spot;
        for (int k = 0; k < 8; k++)
        {
            Vector3 direction = Quaternion.Euler(0f, k * 45f + Random.Range(-15f, 15f), 0f) * Vector3.forward;
            float edge = hook.OperateRadius * 0.5f;
            while (edge < 3f && hook.Covers(spot + direction * edge)) edge += 0.1f;
            if (edge >= 3f) continue;
            float reach = edge + margin;
            Vector3 point = spot + direction * reach;
            // Solid floor all the way, with room to spare beyond it (never near a drop).
            if (!SafeFloorAt(point) || !SafeFloorAt(spot + direction * reach * 0.5f) || !SafeFloorAt(point + direction * 0.8f)) continue;
            float score = Random.value * 0.5f + (preferred.sqrMagnitude > 0.01f ? Vector3.Dot(direction, preferred.normalized) * 0.6f : 0f);
            foreach (var m in mates) if (Flat(m.position, point) < 1.3f) score -= 2f;
            foreach (var other in SabotageHook.All)
                if (other != hook && other.Available && other.Covers(point)) score -= 1f;
            if (score > bestScore) { bestScore = score; best = point; }
        }
        if (bestScore == float.MinValue)
        {
            nextQuietSlipAt = Time.time + 5f;   // nowhere safe to step
            return;
        }
        slipTarget = best;
        slipLook = lookToward + Vector3.up * 1.5f;
        holdState = HoldState.Slip;
        holdStateUntil = Time.time + (critical ? Random.Range(2.4f, 3.6f) : Random.Range(0.5f, 0.9f));
        motor.Cancel();
        if (critical)
        {
            nextQuietSlipAt = Time.time + 12f;
            // With cover (a teammate hopped a moment ago) it goes with a hop: "I was just copying them".
            if (MostRecentMateHop() < 4f && movement.IsGrounded) motor.RequestJump();
            NoteSabotage("stepped off at a critical moment");
        }
        else
        {
            quietSlips++;
            nextQuietSlipAt = Time.time + Random.Range(9f, 16f) * Mathf.Lerp(1.3f, 0.7f, Aggression);
            NoteSabotage("quiet step off while nobody was looking");
        }
    }

    // In the tutorial the AI can feel its ghost closing in on the switch that ends the possession.
    private bool ControlEndingSoon()
    {
        var course = TutorialCourse.Instance;
        var tutorialPlayer = GetComponent<TutorialPlayer>();
        if (course == null || course.ghostSwitch == null || tutorialPlayer == null) return false;
        return Vector3.Distance(tutorialPlayer.GhostLocation.Value, course.ghostSwitch.bounds.center) < 9f;
    }

    // How many seconds ago any other player last hopped.
    private float MostRecentMateHop()
    {
        float best = float.MaxValue;
        foreach (var m in mates)
            if (m.tracker != null) best = Mathf.Min(best, Time.time - m.tracker.LastHopTime);
        return best;
    }

    // ---- Blending in ----

    // Nothing special to do: stay with the group and act like them.
    private BTStatus BlendIn()
    {
        FollowMate(Leader(), 0);
        return BTStatus.Running;
    }

    // Walk with `leader`, and hang around near them when they stop. `rank`: how many others are already
    // following that leader ahead of this body (bots line up instead of sharing one spot).
    private void FollowMate(Mate leader, int rank)
    {
        float now = Time.time;
        // A bot keeps close and sets off at once: its player counts on it being there. (A possessed body hangs
        // back and dawdles the way the people it copies do.)
        bool keen = bot && !wasPossessed;
        float spacing = keen ? 1.5f : Mathf.Clamp(style.personalSpace, 1.2f, 4f);
        bool left = ((bot ? NetworkObjectId : OwnerClientId) + (ulong)rank) % 2 == 0;
        Vector3 anchor = FollowPoint(leader, keen ? 2f + rank * 1.2f : spacing + 0.8f + rank * 1.3f, left);
        // Never the leader's own spot (their trail is empty after a respawn): beside them.
        if (Flat(anchor, leader.position) < 1.5f)
        {
            Vector3 side = Body - leader.position; side.y = 0f;
            if (side.sqrMagnitude < 0.04f) side = left ? Vector3.left : Vector3.right;
            Vector3 beside = leader.position + side.normalized * 1.9f;
            if (SafeStandingSpot(beside)) anchor = beside;
        }
        // Nor does a bot wait on a bridge once its leader is off it: a bridge can drop under whoever is left there.
        if (bot && !wasPossessed && OnABridge(anchor) && !OnABridge(leader.position))
        {
            Vector3 onward = leader.position - anchor; onward.y = 0f;
            onward = onward.sqrMagnitude > 0.04f ? onward.normalized : transform.forward;
            Vector3 across = Vector3.Cross(Vector3.up, onward) * (left ? -1f : 1f);
            if (RoomBeside(leader.position, across, out var spot)) anchor = spot;
        }
        // A bot doesn't park itself on a plate nobody sent it to: that could switch something off.
        if (bot && !wasPossessed && OnAPlate(anchor) && Flat(Body, leader.position) < 7f && !OnAPlate(Body)) anchor = Body;
        float distance = Flat(Body, anchor);
        bool leaderMoving = leader.tracker != null ? leader.tracker.Moving : leader.velocity.sqrMagnitude > 1.5f;
        // Start following a moment after the leader sets off, like a person reacting.
        if (leaderMoving) { if (followAt < 0f) followAt = now + (keen ? Random.Range(0.05f, 0.25f) : Random.Range(0.25f, 0.9f)); }
        else followAt = -1f;
        if (!travelling && distance > (keen ? 1.8f : Mathf.Max(3.2f, spacing + 1.5f)) && ((followAt >= 0f && now >= followAt) || distance > (keen ? 3.5f : 7f)))
            travelling = true;
        if (travelling && distance < 1.2f) travelling = false;
        if (travelling)
        {
            bool hurry = (leader.tracker != null && leader.tracker.Sprinting) || distance > (keen ? 2.5f : 9f) || (style.sprintFraction > 0.55f && distance > 5f);
            MoveTo(anchor, hurry);
            MaybeHopWhileRunning();
            idleSpot = anchor;
            return;
        }
        HangAround(anchor, spacing);
    }

    // A point a little behind the leader along the route they actually took.
    private Vector3 FollowPoint(Mate leader, float back, bool left)
    {
        Vector3 point = leader.position;
        var trail = leader.tracker != null ? leader.tracker.Trail : null;
        if (trail != null && trail.Count > 0)
        {
            float travelled = Flat(leader.position, trail[trail.Count - 1]);
            point = trail[trail.Count - 1];
            for (int i = trail.Count - 1; i > 0 && travelled < back; i--)
            {
                float step = Vector3.Distance(trail[i], trail[i - 1]);
                if (step > 3f) break;   // a gap in the route (a respawn or a teleport): don't follow it back
                travelled += step;
                point = trail[i - 1];
            }
        }
        else if (leader.tracker != null) point = leader.position - leader.tracker.Forward * back;
        // Stand a little to one side rather than exactly in line.
        Vector3 forward = leader.tracker != null ? leader.tracker.Forward : Vector3.forward;
        point += Vector3.Cross(Vector3.up, forward) * (left ? 0.8f : -0.8f);
        return SnapToGraph(point, 2.5f, leader.position);
    }

    // Stands around near a spot the way waiting players do: small steps, looking about.
    private void HangAround(Vector3 anchor, float spacing)
    {
        float now = Time.time;
        freedom = Freedom.Full;
        IdleLook(false);
        Mate nearest = NearestMate();
        if (nearest != null && Flat(nearest.position, Body) < spacing * 0.5f)
        {
            // Too close: step back a little, like people do.
            Vector3 away = Body - nearest.position; away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = -transform.forward;
            Vector3 back = Body + away.normalized * spacing * 0.6f;
            if (SafeStandingSpot(back)) idleSpot = back;
        }
        else if (now >= nextIdleMove)
        {
            nextIdleMove = now + Random.Range(1.5f, 4f);
            if (Random.value < Mathf.Clamp01(style.shuffleFraction * 1.6f))
            {
                Vector3 spot = anchor + new Vector3(Random.Range(-1.5f, 1.5f), 0f, Random.Range(-1.5f, 1.5f));
                if (SafeStandingSpot(spot) && !(bot && !wasPossessed && OnAPlate(spot))) idleSpot = spot;
            }
        }
        // On a moving platform, or the floor there is gone (a bridge dropped): stay where it stands.
        if (graph != null && graph.RidingNode(Body) != null || !SafeFloorAt(idleSpot)) idleSpot = Body;
        // Keys are relative to where it is looking, so this comes out as a strafe or a step back.
        float off = Flat(Body, idleSpot);
        if (off > 1.2f) motor.Move(idleSpot - Body, false);
        else if (off > 0.45f) motor.Tap(idleSpot - Body, off);
    }

    // Some people hop along as they run. If this player does, so does the AI, on safe flat ground only.
    private void MaybeHopWhileRunning()
    {
        if (!movement.IsGrounded || style.hopsPerMinute < 3f) return;
        if (Random.value > (style.hopsPerMinute - 2f) / 120f * Time.deltaTime) return;
        for (int i = pathIndex + 1; i < path.Count && i <= pathIndex + 3; i++)
            if (path[i].arriveBy != EdgeKind.Walk) return;
        Vector3 ahead = Quaternion.Euler(0f, motor.Yaw, 0f) * Vector3.forward;
        if (SafeFloorAt(Body + ahead * 2f) && SafeFloorAt(Body + ahead * 3.5f)) motor.RequestJump();
    }

    // ---- A bot's orders ----

    // Host: follow that player. ulong.MaxValue = whoever has the fewest bots with them.
    public void ServerFollow(ulong leader)
    {
        if (!IsServer) return;
        bool acknowledge = leader != ulong.MaxValue;
        waitingOrder = false;
        autoDevice = null;
        stayDevice = null;
        stayHook = null;
        atStayPoint = false;
        hook = null;
        holdState = HoldState.Approach;
        WaitingAt.Value = -1;
        Following.Value = leader;
        followAt = Time.time;
        nextReplan = 0f;
        if (!acknowledge) return;
        OrderFxRpc();
        if (mateById.TryGetValue(leader, out var mate))
            Queue(new Reaction { kind = ReactionKind.LookBack, mate = mate, at = Time.time + 0.1f, duration = 0.8f, reason = "told to follow " + mate.name });
        if (movement.IsGrounded && SafeAround(0.9f) && !OnAPlate(Body)) motor.PlayHops(1);
    }

    // Host: wait. If the player who said so is standing at a plate or a crank (and this bot is with them), it
    // takes that over: it stands on the plate, or holds the crank. Otherwise it stays where it is.
    public void ServerStay(Vector3 commander)
    {
        if (!IsServer) return;
        ulong was = Following.Value;
        CoopDevice chosen = null;
        var course = Level1Course.Instance;
        if (course != null && Vector3.Distance(transform.position, commander) < 14f)
        {
            float best = 1.5f;
            foreach (var device in course.devices)
            {
                float distance;
                if (device is CoopPlate plate)
                {
                    Vector3 to = commander - plate.transform.position;
                    if (to.y < 0.2f || to.y > 2.4f) continue;
                    to.y = 0f;
                    distance = plate.BodyOnPlate(commander) ? -1f : to.magnitude - Mathf.Min(plate.size.x, plate.size.y) * 0.5f;
                }
                else if (device is CoopCrank crank)
                {
                    if (!crank.InRange(commander)) continue;
                    distance = Flat(crank.transform.position, commander) * 0.4f;
                }
                else continue;
                if (distance >= best || TakenByOtherBots(device)) continue;
                best = distance;
                chosen = device;
            }
        }
        WaitAt(chosen);
        OrderFxRpc();
        if (mateById.TryGetValue(was, out var mate))
            Queue(new Reaction { kind = ReactionKind.LookBack, mate = mate, at = Time.time + 0.1f, duration = 0.8f, reason = "told to wait by " + mate.name });
    }

    // Host: go to that plate or crank and wait there (its player pointed at it). False if other bots have it.
    public bool ServerSend(CoopDevice device)
    {
        if (!IsServer || device == null || !(device is CoopPlate || device is CoopCrank) || TakenByOtherBots(device)) return false;
        WaitAt(device);
        OrderFxRpc();
        return true;
    }

    // Wait at `device` (stand on the plate, hold the crank), or right here if there is none.
    private void WaitAt(CoopDevice device)
    {
        waitingOrder = true;
        autoDevice = null;
        Following.Value = ulong.MaxValue;
        stayDevice = device;
        stayHook = device != null ? device.GetComponent<CoopDeviceHook>() : null;
        stayPoint = device == null ? Body : stayHook != null ? stayHook.OperatePosition : device.transform.position;
        WaitingAt.Value = device != null ? device.index : -1;
        atStayPoint = false;
        hook = null;
        holdState = HoldState.Approach;
        approachBest = float.MaxValue;
        approachSince = Time.time;
        nextReplan = 0f;
    }

    // Enough other bots are already waiting at that device.
    public bool TakenByOtherBots(CoopDevice device)
    {
        int others = 0;
        foreach (var other in Team.Bots)
            if (other != null && other != this && other.waitingOrder && other.stayDevice == device) others++;
        int room = device is CoopPlate plate ? Mathf.Max(1, plate.requiredBodies) : 1;
        return others >= room;
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void OrderFxRpc() => Sfx.Play(Sfx.Id.Ping, transform.position, 0.45f);

    // A bot does what it was told: wait at a device, wait here, or follow a player.
    private BTStatus FollowOrders()
    {
        if (waitingOrder)
        {
            if (stayHook != null && stayHook.isActiveAndEnabled)
            {
                if (hook != stayHook)
                {
                    hook = stayHook;
                    holdState = HoldState.Approach;
                    approachBest = float.MaxValue;
                    approachSince = Time.time;
                }
                ordered = true;
                HoldTeamTask();
                ordered = false;
                return BTStatus.Running;
            }
            hook = null;
            float off = Flat(Body, stayPoint);
            if (off > (atStayPoint ? 1.4f : 0.6f) || Mathf.Abs(Body.y - stayPoint.y) > 1.5f)
            {
                atStayPoint = false;
                MoveTo(stayPoint, off > 8f);
            }
            else
            {
                atStayPoint = true;
                freedom = Freedom.InPlace;
                IdleLook(true);
            }
            return BTStatus.Running;
        }
        // Nobody told it to, but a person needs this plate or crank held (BotPlanner): hold it.
        if (autoDevice != null && stayHook != null && stayHook.isActiveAndEnabled)
        {
            if (hook != stayHook)
            {
                hook = stayHook;
                holdState = HoldState.Approach;
                approachBest = float.MaxValue;
                approachSince = Time.time;
            }
            if (!wasPossessed && CutOffFromDevice()) return BTStatus.Running;
            ordered = true;
            HoldTeamTask();
            ordered = false;
            return BTStatus.Running;
        }
        hook = null;
        Mate leader = OrderLeader();
        if (leader == null)
        {
            freedom = Freedom.InPlace;
            return BTStatus.Running;
        }
        if (!wasPossessed && CatchUp(leader)) return BTStatus.Running;
        int rank = 0;
        foreach (var other in Team.Bots)
            if (other != null && other != this && !other.waitingOrder && other.Following.Value == leader.id && other.NetworkObjectId < NetworkObjectId) rank++;
        FollowMate(leader, rank);
        return BTStatus.Running;
    }

    // ---- A bot on its own ----

    // Host: is this bot free to be given a job? (Not one a player told to wait.)
    public bool TakesJobs => bot && IsSpawned && IsDriving && !waitingOrder;
    public CoopDevice AutoDevice => autoDevice;
    public Vector3 Feet => Body;

    // Host (BotPlanner): hold that plate or crank until told otherwise, or go back to following (null).
    public void ServerAutoHold(CoopDevice device)
    {
        if (!IsServer || waitingOrder || autoDevice == device) return;
        autoDevice = device;
        stayDevice = device;
        stayHook = device != null ? device.GetComponent<CoopDeviceHook>() : null;
        WaitingAt.Value = device != null ? device.index : -1;
        hook = null;
        holdState = HoldState.Approach;
        approachBest = float.MaxValue;
        approachSince = autoSince = autoNearerAt = Time.time;
        autoNearest = float.MaxValue;
        cutOffSince = -1f;
        travelling = false;
        nextReplan = 0f;
    }

    // There is no way to walk to the device it is wanted at (the bridge to it is down, it is up a tower whose
    // stairs are gone). It stops and looks over there, and after a moment it is put there. The same if it has
    // been trying to get there for far too long.
    private bool CutOffFromDevice()
    {
        float now = Time.time;
        if (hook.Covers(Body)) { cutOffSince = -1f; autoSince = autoNearerAt = now; autoNearest = float.MaxValue; return false; }
        bool reachable = hook.ReachableFrom(Body);
        // Getting nowhere (caught on something, or falling in and being put back over and over) counts as too long.
        float away = Flat(Body, hook.OperatePosition);
        if (away < autoNearest - 0.75f) { autoNearest = away; autoNearerAt = now; }
        bool tooLong = now - autoSince > 25f || now - autoNearerAt > NoHeadwayAfter;
        if (reachable && !tooLong) { cutOffSince = -1f; return false; }
        if (cutOffSince < 0f) cutOffSince = now;
        if (!tooLong && now - cutOffSince < BlinkAfter)
        {
            freedom = Freedom.InPlace;
            LookAtPoint(hook.OperatePosition + Vector3.up);
            return true;
        }
        Blink(OrderedSpot());
        return true;
    }

    // Left behind: no way to walk to the player it follows, or a long way off for a long time. It is put beside
    // them, once they are standing on solid ground with room next to them.
    private bool CatchUp(Mate leader)
    {
        float now = Time.time;
        if (now >= nextReachCheck)
        {
            nextReachCheck = now + 0.5f;
            int reach = CanWalkTo(leader.position);
            if (reach > 0) strandedSince = -1f;
            else if (reach == 0 && strandedSince < 0f) strandedSince = now;
            bool far = Flat(Body, leader.position) > 24f || Mathf.Abs(Body.y - leader.position.y) > 9f;
            if (!far) farSince = -1f;
            else if (farSince < 0f) farSince = now;
        }
        bool stranded = strandedSince >= 0f && now - strandedSince > StrandedAfter;
        bool lagging = farSince >= 0f && now - farSince > 12f;
        if (!stranded && !lagging) return false;
        if (stranded)
        {
            // Nothing to walk towards: wait, looking at them.
            freedom = Freedom.InPlace;
            LookAtPoint(leader.position + Vector3.up * 1.5f);
        }
        if (Mathf.Abs(leader.velocity.y) > 0.5f || !SolidGround(leader.position)) return stranded;
        Vector3 toMe = Body - leader.position; toMe.y = 0f;
        toMe = toMe.sqrMagnitude > 0.04f ? toMe.normalized : Vector3.back;
        if (!RoomBeside(leader.position, toMe, out var spot)) return stranded;
        Blink(spot);
        return true;
    }

    // A place to stand next to someone: solid floor that is not a bridge or a plate, with nobody on it. Looks
    // towards `first` and then round to both sides, a couple of steps away, then closer in (a small landing).
    private bool RoomBeside(Vector3 centre, Vector3 first, out Vector3 spot)
    {
        first.y = 0f;
        first = first.sqrMagnitude > 0.01f ? first.normalized : Vector3.back;
        for (int pass = 0; pass < 2; pass++)
        {
            float radius = pass == 0 ? 1.9f : 1.25f;
            for (int k = 0; k < 8; k++)
            {
                float turn = (k + 1) / 2 * 45f * (k % 2 == 0 ? 1f : -1f);
                spot = centre + Quaternion.Euler(0f, turn, 0f) * first * radius;
                if (!SolidGround(spot) || OnAPlate(spot)) continue;
                if (pass == 0 ? !SafeStandingSpot(spot) : !SafeAt(spot, 0.45f)) continue;
                bool crowded = false;
                foreach (var m in mates) if (Flat(m.position, spot) < 0.85f && Mathf.Abs(m.position.y - spot.y) < 2f) crowded = true;
                if (!crowded) return true;
            }
        }
        spot = centre;
        return false;
    }

    // Is there safe floor at this point and a little way out on every side?
    private bool SafeAt(Vector3 point, float margin)
    {
        if (!SafeFloorAt(point)) return false;
        for (int k = 0; k < 4; k++)
            if (!SafeFloorAt(point + Quaternion.Euler(0f, k * 90f, 0f) * Vector3.forward * margin)) return false;
        return true;
    }

    // 1: there is a way to walk there. 0: there isn't. -1: can't tell (off the map, in the air).
    private int CanWalkTo(Vector3 feet)
    {
        if (graph == null) return -1;
        int from = graph.Nearest(Body), to = graph.Nearest(feet);
        if (from < 0 || to < 0) return -1;
        return from == to || AStar.FindPath(graph, from, to, reachRoute, 6000) ? 1 : 0;
    }

    // Permanent floor: not a bridge, not a moving platform, not somebody's head.
    private static bool SolidGround(Vector3 feet)
    {
        if (!Physics.Raycast(feet + Vector3.up * 0.6f, Vector3.down, out var hit, 1.3f, ~0, QueryTriggerInteraction.Ignore)) return false;
        return !KillZone.IsKillCollider(hit.collider) && hit.collider.GetComponentInParent<PlayerMovement>() == null &&
               hit.collider.GetComponentInParent<MovingPlatform>() == null && hit.collider.GetComponentInParent<CoopBridge>() == null &&
               !OnABridge(feet);
    }

    // Moves a bot straight to a spot with a small flash (used when it cannot get there on foot).
    private void Blink(Vector3 feet)
    {
        if (gameplay == null) return;
        Vector3 from = transform.position, to = feet + Vector3.up * (LevelRules.PivotHeight + 0.05f);
        Vector3 facing = to - from; facing.y = 0f;
        gameplay.TeleportOwnerRpc(to, facing.sqrMagnitude > 0.01f ? Quaternion.LookRotation(facing) : transform.rotation);
        BlinkFxRpc(from, to);
        cutOffSince = strandedSince = farSince = -1f;
        autoSince = Time.time;
        nextReachCheck = Time.time + 1f;
    }

    // Everyone: shows the flash at both ends of that move.
    [Rpc(SendTo.ClientsAndHost)]
    private void BlinkFxRpc(Vector3 from, Vector3 to)
    {
        var colour = new Color(0.45f, 0.95f, 0.85f);
        RuntimeArt.Burst(from, colour, 16, 2.5f, 0.2f, 0.6f, 0f);
        RuntimeArt.Burst(to, colour, 22, 3f, 0.22f, 0.7f, 0f);
        Sfx.Play(Sfx.Id.Whoosh, to, 0.5f);
    }

    // The player this bot follows. With nobody chosen (or they left), the one with the fewest bots, then the nearest.
    private Mate OrderLeader()
    {
        if (mateById.TryGetValue(Following.Value, out var chosen) && chosen.body != null && chosen.body.IsSpawned && !chosen.bot && mates.Contains(chosen)) return chosen;
        Mate best = null;
        float bestValue = float.MaxValue;
        foreach (var m in mates)
        {
            if (m.bot) continue;
            int followers = 0;
            foreach (var other in Team.Bots)
                if (other != null && other != this && !other.waitingOrder && other.Following.Value == m.id) followers++;
            float value = followers * 1000f + Flat(m.position, Body);
            if (value < bestValue) { bestValue = value; best = m; }
        }
        ulong id = best != null ? best.id : ulong.MaxValue;
        if (IsServer && Following.Value != id) Following.Value = id;
        return best;
    }

    // Where to stand on the device it was told to wait at: its middle, or beside whoever is already there
    // (a plate for two, or the player who hasn't stepped off yet).
    private Vector3 OrderedSpot()
    {
        Vector3 spot = hook.OperatePosition;
        if (!(stayDevice is CoopPlate)) return spot;
        foreach (var m in mates)
        {
            if (Flat(m.position, spot) > 0.9f || Mathf.Abs(m.position.y - spot.y) > 1f) continue;
            Vector3 away = Body - m.position; away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = transform.right;
            away.Normalize();
            for (int k = 0; k < 8; k++)
            {
                // Straight away from them first, then further round to either side.
                float turn = (k + 1) / 2 * 45f * (k % 2 == 0 ? 1f : -1f);
                Vector3 beside = m.position + Quaternion.Euler(0f, turn, 0f) * away * 1.05f;
                beside.y = spot.y;
                if (hook.Covers(beside)) return beside;
            }
        }
        return spot;
    }

    // Feet at this point would be pressing a pressure plate.
    private static bool OnAPlate(Vector3 feet)
    {
        var course = Level1Course.Instance;
        if (course == null) return false;
        Vector3 body = feet + Vector3.up * LevelRules.PivotHeight;
        foreach (var device in course.devices)
            if (device is CoopPlate plate && plate.BodyOnPlate(body)) return true;
        return false;
    }

    // Feet at this point would be standing on a bridge that is up (or right at its end).
    private static bool OnABridge(Vector3 feet)
    {
        var course = Level1Course.Instance;
        if (course == null) return false;
        Vector3 body = feet + Vector3.up * LevelRules.PivotHeight;
        foreach (var bridge in course.bridges)
            if (bridge != null && bridge.Contains(body)) return true;
        return false;
    }

    // Heads for the level's next goal.
    private BTStatus Progress()
    {
        if (LevelRules.TryGetProgressTarget(out var goal) && MoveTo(goal, style.sprintFraction > 0.35f))
            IdleLook(false);
        return BTStatus.Running;
    }

    // The teammate furthest along the course (closest to the next checkpoint), else the nearest.
    private Mate Leader()
    {
        bool hasGoal = LevelRules.TryGetProgressTarget(out var goal);
        Mate best = mates[0];
        float bestValue = float.MaxValue;
        foreach (var m in mates)
        {
            float value = hasGoal ? Vector3.Distance(m.position, goal) : Vector3.Distance(m.position, Body);
            if (value < bestValue) { bestValue = value; best = m; }
        }
        return best;
    }

    // The other player closest to this body.
    private Mate NearestMate()
    {
        Mate nearest = null;
        foreach (var m in mates)
            if (nearest == null || Flat(m.position, Body) < Flat(nearest.position, Body)) nearest = m;
        return nearest;
    }

    // A teammate who isn't on any plate while one still needs someone.
    private Mate MateOffThePlates()
    {
        bool needed = false;
        foreach (var h in SabotageHook.All) if (h.Available && h.TeamNeedsOperator) needed = true;
        if (!needed) return null;
        foreach (var m in mates)
        {
            bool onOne = false;
            foreach (var h in SabotageHook.All)
                if (h.Available && h.Covers(m.position)) onOne = true;
            if (!onOne) return m;
        }
        return null;
    }

    // Where the team is headed: the tutorial's exit, else the next checkpoint.
    private bool ObjectivePoint(out Vector3 point)
    {
        var course = TutorialCourse.Instance;
        if (course != null && course.finishSurface != null)
        {
            point = course.finishSurface.bounds.center;
            return true;
        }
        return LevelRules.TryGetProgressTarget(out point);
    }

    // ---- Looking around ----

    // Looks around while standing still: sometimes at a player, sometimes at a point.
    private void IdleLook(bool holding)
    {
        if (Time.time >= glanceUntil || (glanceMate != null && glanceMate.body == null)) PickGlance(holding);
        if (glanceMate != null) LookAtMate(glanceMate);
        else LookAtPoint(glancePoint);
    }

    // People glance between teammates, where the team is going, where others are looking, and around.
    private void PickGlance(bool holding)
    {
        float busy = Mathf.InverseLerp(10f, 60f, style.idleTurnRate);
        glanceUntil = Time.time + Random.Range(1.0f, 3.2f) * Mathf.Lerp(1.5f, 0.6f, busy);
        // People mostly look at things within a comfortable turn; now and then they turn right round.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            ChooseGlance(holding);
            Vector3 look = (glanceMate != null ? glanceMate.position : glancePoint) - Body; look.y = 0f;
            if (look.sqrMagnitude < 0.01f || Mathf.Abs(Mathf.DeltaAngle(motor.Yaw, HumanMotor.YawOf(look))) < 110f || Random.value < 0.25f) return;
        }
    }

    // Picks what to look at next.
    private void ChooseGlance(bool holding)
    {
        glanceMate = null;
        Mate slacker = holding ? MateOffThePlates() : null;
        if (slacker != null && Random.value < 0.4f) { glanceMate = slacker; return; }
        // How much this player looks at other people.
        if (mates.Count > 0 && Random.value < Mathf.Clamp(style.lookAtOthers, 0.1f, 0.8f)) { glanceMate = mates[Random.Range(0, mates.Count)]; return; }
        float roll = Random.value;
        if (roll < 0.4f && ObjectivePoint(out var objective)) { glancePoint = objective + Vector3.up * 1.5f; return; }
        if (roll < 0.65f && mates.Count > 0)
        {
            var m = mates[Random.Range(0, mates.Count)];
            if (m.tracker != null) { glancePoint = m.position + m.tracker.Forward * 8f + Vector3.up * 1.5f; return; }
        }
        // Somewhere off to the side of where it already looks.
        glancePoint = Body + Quaternion.Euler(0f, motor.Yaw + Random.Range(-100f, 100f), 0f) * Vector3.forward * 8f + Vector3.up * 1.5f;
    }

    private void LookAtPoint(Vector3 point) => motor.LookAt(Eye, point);
    // Looks at a player's head.
    private void LookAtMate(Mate m)
    {
        if (m != null && m.body != null) motor.LookAt(Eye, m.position + Vector3.up * 1.6f);
    }

    // ---------------- Movement ----------------

    // Walks to a goal along the map. Returns true on arrival.
    private bool MoveTo(Vector3 goal, bool hurry)
    {
        if (graph == null) { Steer(goal, hurry); return Flat(Body, goal) < arriveRadius; }
        bool goalMoved = Vector3.Distance(goal, pathGoal) > 1.5f;
        if (path.Count == 0 || goalMoved || Time.time >= nextReplan)
        {
            int start = graph.Nearest(Body, 2.5f), end = graph.Nearest(goal, 3f);
            int previousNext = path.Count > pathIndex + 1 ? path[pathIndex + 1].node : -1;
            pathFailed = !AStar.FindPath(graph, start, end, path);
            pathIndex = 0;
            pathGoal = goal;
            nextReplan = Time.time + (target != null ? 0.5f : 1.5f);
            // Keep the stuck timer running across routine re-plans that aim at the same next node.
            if (path.Count < 2 || path[1].node != previousNext)
            {
                bestNextDistance = float.MaxValue;
                stuckSince = Time.time;
            }
        }
        if (pathFailed || path.Count == 0)
        {
            // No route (a bridge is down, or the goal is somewhere it can't get to): head straight for it
            // as far as the floor goes and wait there, hopping if something small is in the way.
            Vector3 toGoal = goal - Body; toGoal.y = 0f;
            float d = toGoal.magnitude;
            if (d < 0.05f) return true;
            Vector3 heading = toGoal / d;
            if (!SafeFloorAt(Body + heading * 0.9f) || !SafeFloorAt(Body + heading * 1.7f))
            {
                LookAtPoint(goal + Vector3.up * 1.5f);
                stuckSince = Time.time;
                return false;
            }
            Steer(goal, hurry);
            if (d < bestNextDistance - 0.25f) { bestNextDistance = d; stuckSince = Time.time; }
            else if (Time.time - stuckSince > 1f && movement.IsGrounded && SafeAround(1.2f)) { motor.RequestJump(); stuckSince = Time.time; }
            return d < arriveRadius;
        }
        return FollowPath(hurry);
    }

    // Follows the current route one step at a time, walking, dropping or jumping as each step needs.
    private bool FollowPath(bool hurry)
    {
        // Skip ahead along straight walkable stretches so movement isn't zig-zag.
        while (pathIndex + 2 < path.Count && path[pathIndex + 1].arriveBy == EdgeKind.Walk && path[pathIndex + 2].arriveBy == EdgeKind.Walk &&
               Flat(Body, Node(pathIndex + 2)) < 4f && WalkableStraight(Body, Node(pathIndex + 2)))
            pathIndex++;

        if (pathIndex >= path.Count - 1)
        {
            Vector3 last = Node(path.Count - 1);
            Steer(last, hurry);
            return Flat(Body, last) < arriveRadius;
        }

        var next = path[pathIndex + 1];
        var fromNode = graph.nodes[path[pathIndex].node];
        var toNode = graph.nodes[next.node];
        if (fromNode.platform != null || toNode.platform != null) return RidePlatform(fromNode, toNode);
        Vector3 from = Node(pathIndex), to = Node(pathIndex + 1);
        Steer(to, hurry || next.arriveBy == EdgeKind.Jump);

        if (next.arriveBy == EdgeKind.Jump && movement.IsGrounded)
        {
            Vector3 run = to - from; run.y = 0;
            Vector3 fromTakeoff = Body - from; fromTakeoff.y = 0;
            Vector3 aim = to - Body; aim.y = 0;
            bool groundAhead = GroundAhead(aim);
            bool atTakeoff = Vector3.Dot(fromTakeoff, run.normalized) > -0.3f || !groundAhead;
            bool hopUp = to.y - Body.y > PlatformGraph.StepHeight;
            if (atTakeoff && (Flat(Body, to) > 1.2f || hopUp))
            {
                // Line the jump up first, like a person does; at the very edge, go if it's close enough.
                motor.LookAt(Eye, to);
                float error = motor.FacingError(aim);
                if (error < 14f || (!groundAhead && error < 35f)) motor.RequestJump();
                else if (!groundAhead) motor.Stop();
            }
        }

        float distance = Flat(Body, to);
        bool arrived = next.arriveBy == EdgeKind.Walk
            ? distance < arriveRadius
            : distance < 1.1f && movement.IsGrounded && Mathf.Abs(Body.y - to.y) < 1f;
        if (arrived)
        {
            pathIndex++;
            bestNextDistance = float.MaxValue;
            stuckSince = Time.time;
        }
        else if (distance < bestNextDistance - 0.25f)
        {
            bestNextDistance = distance;
            stuckSince = Time.time;
        }
        else if (Time.time - stuckSince > 1.2f)
        {
            // Stuck on something: hop once and plan again.
            if (movement.IsGrounded) motor.RequestJump();
            nextReplan = 0;
            stuckSince = Time.time;
        }
        // Fell off the planned route.
        if (movement.IsGrounded && Body.y < Mathf.Min(from.y, to.y) - 1.5f) nextReplan = 0;
        return false;
    }

    private Vector3 Node(int index) => graph.nodes[path[index].node].position;

    // Jumps onto and off a moving platform are timed: wait where a person would, watch it come,
    // and go when the landing will be within reach.
    private bool RidePlatform(GraphNode fromNode, GraphNode toNode)
    {
        bool grounded = movement.IsGrounded;
        if (toNode.platform != null && fromNode.platform == null)
        {
            // Getting on.
            if (grounded && PlatformGraph.OnTop(toNode, Body)) { NextStep(); return false; }
            if (!grounded)
            {
                Steer(PlatformGraph.TopPointNear(toNode, Body, 0.2f), true);
                return false;
            }
            // Wait at the ledge and watch it. Aim at where it will be when the jump comes down.
            Vector3 landing = PlatformGraph.TopPointNear(toNode, Body, 0.6f);
            motor.LookAt(Eye, landing + Vector3.up * 0.8f);
            Vector3 aim = landing - Body; aim.y = 0f;
            if (TimedJump(aim, landing.y - Body.y, Flat(Body, fromNode.position) < 0.9f)) return false;
            if (Flat(Body, fromNode.position) > 0.4f) Steer(fromNode.position, false);
            return false;
        }

        // On it (or just jumped off it), heading for a ledge.
        Vector3 goal = toNode.position;
        bool riding = grounded && PlatformGraph.OnTop(fromNode, Body);
        if (!riding)
        {
            if (!grounded) Steer(goal, true);
            else if (Flat(Body, goal) < 1.1f && Mathf.Abs(Body.y - goal.y) < 1f) NextStep();
            else nextReplan = 0f;   // came down somewhere else
            return false;
        }
        // Stand on the side nearest the ledge until it comes within reach.
        Vector3 wait = PlatformGraph.TopPointNear(fromNode, goal);
        float off = Flat(Body, wait);
        motor.LookAt(Eye, goal + Vector3.up * 0.8f);
        Vector3 jump = goal - Body; jump.y = 0f;
        if (TimedJump(jump, goal.y - Body.y, off < 0.9f)) return false;
        if (off > 0.3f) motor.Tap(wait - Body, off);
        return false;
    }

    // A jump that has to be timed. Once the landing is within reach and it is facing the right way, it
    // takes a short run-up and jumps at the edge. True while the run-up or the jump is under way.
    private bool TimedJump(Vector3 aim, float rise, bool inPlace)
    {
        stuckSince = Time.time;
        float now = Time.time;
        if (now < runUpUntil)
        {
            motor.Move(aim, true);
            if (now >= jumpAt || !GroundAhead(aim)) motor.RequestJump();
            return true;
        }
        float limit = PlatformGraph.MaxJumpDistance(movement.JumpVelocity, movement.gravity, movement.sprintSpeed, rise) * PlatformGraph.MovingJumpReach;
        if (!inPlace || aim.magnitude > limit || aim.magnitude < 0.5f || motor.FacingError(aim) > 16f) return false;
        jumpAt = now + 0.16f;
        runUpUntil = now + 0.45f;
        motor.Move(aim, true);
        return true;
    }

    // Moves on to the next step of the route.
    private void NextStep()
    {
        pathIndex++;
        bestNextDistance = float.MaxValue;
        stuckSince = Time.time;
    }

    // Walks straight toward a point.
    private void Steer(Vector3 goal, bool hurry)
    {
        Vector3 direction = goal - Body; direction.y = 0;
        float distance = direction.magnitude;
        if (distance < 0.05f) return;
        // Within half a metre, tap instead of walking so it doesn't overshoot small platforms.
        if (distance < 0.5f && movement.IsGrounded) motor.Tap(direction, distance);
        else motor.Move(direction, hurry && distance > 1.5f);
    }

    // Is there floor just ahead in this direction?
    private bool GroundAhead(Vector3 direction)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) direction = transform.forward;
        Vector3 ahead = Body + direction.normalized * 0.9f;
        return Physics.Raycast(ahead + Vector3.up * 0.5f, Vector3.down, 1.2f, ~0, QueryTriggerInteraction.Ignore);
    }

    // Solid, harmless floor at about this height.
    private bool SafeFloorAt(Vector3 point)
    {
        if (!Physics.Raycast(point + Vector3.up * 0.6f, Vector3.down, out var hit, 1.3f, ~0, QueryTriggerInteraction.Ignore)) return false;
        return !KillZone.IsKillCollider(hit.collider) && hit.collider.GetComponentInParent<PlayerMovement>() == null &&
               Mathf.Abs(hit.point.y - point.y) < 0.45f;
    }

    // Is this a safe place to stand, with floor all around it?
    private bool SafeStandingSpot(Vector3 point)
    {
        if (!SafeFloorAt(point)) return false;
        for (int k = 0; k < 4; k++)
            if (!SafeFloorAt(point + Quaternion.Euler(0f, k * 90f + 45f, 0f) * Vector3.forward * 0.8f)) return false;
        return true;
    }

    // Is there floor all the way around the body at this distance?
    private bool SafeAround(float radius)
    {
        for (int k = 0; k < 8; k++)
            if (!SafeFloorAt(Body + Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * radius)) return false;
        return true;
    }

    // Moves a point onto the nearest spot the map knows, or gives back `fallback` if none is close.
    private Vector3 SnapToGraph(Vector3 point, float radius, Vector3 fallback)
    {
        if (graph == null) return point;
        int node = graph.Nearest(point, radius);
        return node >= 0 ? graph.nodes[node].position : fallback;
    }

    // Can the body walk in a straight line between two points without hitting a wall or a gap?
    private static bool WalkableStraight(Vector3 a, Vector3 b)
    {
        if (Physics.Linecast(a + Vector3.up * 0.9f, b + Vector3.up * 0.9f, ~0, QueryTriggerInteraction.Ignore)) return false;
        for (int i = 1; i <= 3; i++)
        {
            Vector3 p = Vector3.Lerp(a, b, i / 4f);
            if (!Physics.Raycast(p + Vector3.up * 0.6f, Vector3.down, 1.2f, ~0, QueryTriggerInteraction.Ignore)) return false;
        }
        return true;
    }

    // Distance along the ground, ignoring height.
    private static float Flat(Vector3 a, Vector3 b) { a.y = 0; b.y = 0; return Vector3.Distance(a, b); }

    // ---------------- Debug view (F3, possessed player only) ----------------

    // Draws the current route as a line when the debug view (F3) is on.
    private void UpdateDebugLine()
    {
        bool show = ShowDebug && IsDriving && graph != null && path.Count > 0;
        if (!show) { if (pathLine != null) pathLine.enabled = false; return; }
        if (pathLine == null)
        {
            var go = new GameObject("AI path (debug)");
            pathLine = go.AddComponent<LineRenderer>();
            pathLine.widthMultiplier = 0.12f;
            pathLine.material = new Material(Shader.Find("Sprites/Default"));
            pathLine.startColor = pathLine.endColor = new Color(1f, 0.2f, 0.9f);
        }
        pathLine.enabled = true;
        int count = path.Count - pathIndex + 1;
        pathLine.positionCount = count;
        pathLine.SetPosition(0, Body + Vector3.up * 0.3f);
        for (int i = pathIndex, j = 1; i < path.Count; i++, j++) pathLine.SetPosition(j, Node(i) + Vector3.up * 0.3f);
    }

    // Removes the debug line with the body.
    public override void OnDestroy()
    {
        if (pathLine != null) Destroy(pathLine.gameObject);
        base.OnDestroy();
    }

    // One box at a time: the host's own possessed body, else a possessed bot, else the bot the camera is on.
    private static PossessedBodyAI debugSubject;
    private static int debugFrame = -1;
    // Which AI the debug view shows: the possessed body, or else the nearest bot.
    private static PossessedBodyAI DebugSubject()
    {
        if (Time.frameCount == debugFrame) return debugSubject;
        debugFrame = Time.frameCount;
        debugSubject = null;
        float best = float.MaxValue;
        var camera = Camera.main;
        foreach (var ai in FindObjectsByType<PossessedBodyAI>())
        {
            if (!ai.IsSpawned || !ai.IsOwner || !ai.IsDriving) continue;
            float score = !ai.bot ? -2f : ai.wasPossessed ? -1f :
                camera != null ? Vector3.Angle(camera.transform.forward, ai.transform.position - camera.transform.position) : 0f;
            if (score < best) { best = score; debugSubject = ai; }
        }
        return debugSubject;
    }

    // Draws the debug text (F3): mood, plan, what it is holding and so on.
    private void OnGUI()
    {
        if (!ShowDebug || !IsOwner || !IsDriving || DebugSubject() != this) return;
        var text = new StringBuilder();
        text.AppendLine("AI brain (F3)" + (bot ? "   " + name + (wasPossessed ? "   POSSESSED" : "") + "   order: " + OrderText : ""));
        text.AppendLine("Behavior: " + StatusText);
        text.AppendFormat("Mood {4} ({5} left)   aggression {0:0.00}   patience {1:0}s   push threshold {2:0.00}   attempts {3}\n", Aggression, Patience, Threshold, attempts, mood, sabotageBudget);
        text.AppendFormat("Impersonating ({0:0}s learned): sprint {1:0%}  strafe {2:0%}  turns {3:0} deg/s  hops {4:0.0}/min  spins {5:0.0}/min  space {6:0.0} m\n",
            selfTracker != null ? selfTracker.Style().observedSeconds : 0f, style.sprintFraction, style.strafeFraction, style.idleTurnRate,
            style.hopsPerMinute, style.spinsPerMinute, style.personalSpace);
        text.AppendFormat("Hands: keys {0}{1}{2}\n", motor.KeysText, motor.Sprint ? " + sprint" : "", motor.Busy ? "   gesture: " + motor.ProgramName : "");
        if (hook != null)
            text.AppendFormat("Team task: {0} ({1})   quiet step-offs {2}/{3}   critical {4}/{5}   watched by {6}   danger if released {7:0.0}\n",
                hook.name, holdState, quietSlips, quietSlipsPerPossession, criticalMoves, criticalMovesPerPossession, Watchers(Body, 40f), HookDanger);
        if (!string.IsNullOrEmpty(LastReaction))
            text.AppendFormat("Last reaction: {0} ({1:0.0}s ago)\n", LastReaction, Time.time - LastReactionTime);
        if (!string.IsNullOrEmpty(LastSabotage))
            text.AppendFormat("Last sabotage: {0} ({1:0.0}s ago)\n", LastSabotage, Time.time - LastSabotageTime);
        foreach (var m in mates)
            text.AppendFormat("{0}: push score {1:0.00}  lethal {2:0.0}  watchers {3}  {4}{5}\n", m.name, m.score, m.lethality, m.watchers,
                m.grounded ? "grounded" : "airborne", m == target ? "  <- TARGET" : "");
        if (graph != null)
            text.AppendFormat("Graph: {0} nodes, {1} edges, built in {2:0} ms   path {3}/{4} (A* expanded {5})\n",
                graph.nodes.Count, graph.EdgeCount, graph.BuildMilliseconds, pathIndex, path.Count, AStar.LastExpanded);
        string body = text.ToString();
        int lines = body.Split('\n').Length;
        GUI.color = Color.white;
        GUI.Box(new Rect(10, 10, 760, 12 + 18 * lines), "");
        GUI.Label(new Rect(18, 14, 750, 18 * lines), body);
    }

    // In the editor, draws the route when the body is selected.
    private void OnDrawGizmosSelected()
    {
        if (graph == null || path.Count == 0) return;
        Gizmos.color = Color.magenta;
        for (int i = Mathf.Max(1, pathIndex); i < path.Count; i++)
            Gizmos.DrawLine(Node(i - 1) + Vector3.up * 0.2f, Node(i) + Vector3.up * 0.2f);
    }
}
