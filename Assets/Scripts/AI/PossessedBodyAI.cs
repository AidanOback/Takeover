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
// Decisions come from a reactive behavior tree, in priority order:
//   recover        get back onto the navigation graph after being knocked somewhere odd
//   step away      walk off a deadly co-op mechanic it just let go of
//   get bearings   right after the possession starts, look around like everyone else does
//   strike         push the teammate with the best sabotage score toward a lethal drop (levels only)
//   team task      hold a co-op mechanic the team needs (a pressure plate) like a good teammate.
//                  It sabotages quietly (a short step off when nobody is watching, hops "copied" from
//                  someone) and only blows its cover at a critical moment: the bridge is nearly charged,
//                  someone would die, or its ghost is about to break free.
//   blend in       follow the group along the leader's own route and hang around the way they do
//   progress       head along the course when nobody else is around
// Movement uses A* over PlatformGraph (walk, drop and jump edges).
// Push targets get a utility score: lethality x (airborne bonus) x (unwatched) x (reachable).
// Dynamic difficulty (PossessionManager.AIAggression) sets the AI's patience, its sabotage threshold
// and how much witnesses put it off.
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
    public int QuietSlips => quietSlips;
    public int CriticalMoves => criticalMoves;
    public string HoldStateText => hook != null ? hook.name + " " + holdState : "";
    public float HookDanger => hook != null ? hook.DangerIfReleased(OwnerClientId) : 0f;
    public float MotorYaw => motor != null ? motor.Yaw : transform.eulerAngles.y;
    public static bool ShowDebug;

    private sealed class Mate
    {
        public PlayerMovement body;
        public HumanMotionTracker tracker;
        public ulong id;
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

    private enum Freedom { None, InPlace, Full }
    private enum ReactionKind { LookBack, Spin, Hops, StrafeDance, HeadShake, PushBack }
    private struct Reaction
    {
        public ReactionKind kind;
        public Mate mate;
        public float at, expires, duration, direction;
        public int count;
        public bool copied;
        public string reason;
    }
    private enum HoldState { Approach, Hold, Slip, Return }

    private PlayerMovement movement;
    private PlayerCombat combat;
    private PlayerVitals vitals;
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
    private Mate target;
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
    // Graph nodes are points on the floor; the player's pivot is at the body's centre.
    private Vector3 Body => FeetOf(transform);
    private Vector3 Eye => transform.position + Vector3.up * 0.6f;
    public static Vector3 FeetOf(Transform body)
    {
        var cc = body.GetComponent<CharacterController>();
        float offset = cc != null ? cc.height * 0.5f - cc.center.y : 1f;
        return body.position - Vector3.up * offset;
    }

    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        combat = GetComponent<PlayerCombat>();
        vitals = GetComponent<PlayerVitals>();
        // Every player gets a tracker. On its own machine it learns this player's style, ready for the
        // day the AI has to impersonate them.
        selfTracker = GetComponent<HumanMotionTracker>();
        if (selfTracker == null) selfTracker = gameObject.AddComponent<HumanMotionTracker>();
        motor = new HumanMotor(transform.eulerAngles.y);
        style = HumanMotionTracker.Prior();
        root = new Selector("Root",
            new Sequence("Recover", new Condition("off course", OffGraph), new ActionNode("Get back on course", Recover)),
            new Sequence("Step away", new Condition("let go of a deadly mechanic", () => Time.time < leaveUntil), new ActionNode("Walk off the mechanic", StepAway)),
            new Sequence("Get bearings", new Condition("just possessed", () => Time.time < bearingsUntil), new ActionNode("Look around like everyone else", GetBearings)),
            new Sequence("Strike", new Condition("not tutorial", () => !PossessionManager.InTutorial), new Condition("ready", SabotageReady), new Condition("good target", PickTarget), new ActionNode("Push", ExecutePush)),
            new Sequence("Team task", new Condition("team needs it", TeamTaskAvailable), new ActionNode("Hold it like a teammate", HoldTeamTask)),
            new Sequence("Blend in", new Condition("has teammates", () => mates.Count > 0), new ActionNode("Act like the group", BlendIn)),
            new ActionNode("Head along the course", Progress));
    }

    public override void OnNetworkSpawn()
    {
        if (IsOwner) movement.ExternalInput = this;
    }

    public override void OnNetworkDespawn()
    {
        if (movement != null && ReferenceEquals(movement.ExternalInput, this)) movement.ExternalInput = null;
    }

    private void Update()
    {
        if (!IsOwner || !IsSpawned) return;
        if (Keyboard.current != null && Keyboard.current.f3Key.wasPressedThisFrame) ShowDebug = !ShowDebug;

        bool possessed = GameplayInput.IsGhost(OwnerClientId);
        if (!possessed)
        {
            if (IsDriving) StopDriving();
            return;
        }
        if (!IsDriving) StartDriving();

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

    private void ApplyMotor()
    {
        motor.Tick(Time.deltaTime, movement.IsGrounded, style);
        transform.rotation = Quaternion.Euler(0f, motor.Yaw, 0f);
    }

    private void StartDriving()
    {
        IsDriving = true;
        HasSafeSpot = false;
        possessedSince = Time.time;
        nextSabotageAt = Time.time + Patience;
        attempts = quietSlips = criticalMoves = 0;
        criticalRolled = false;
        target = null;
        hook = null;
        holdState = HoldState.Approach;
        leaveUntil = 0f;
        path.Clear();
        reactions.Clear();
        lookBackMate = pushBackMate = null;
        travelling = false;
        followAt = -1f;
        nextQuietSlipAt = Time.time + Random.Range(8f, 14f);
        // Everyone was just frozen by the countdown: take a moment to look around and read the objective.
        bearingsUntil = Time.time + Random.Range(1.0f, 2.0f);
        glanceUntil = 0f;
        nextGestureAt = Time.time + 2f;
        motor.Reset(transform.eulerAngles.y);
        style = ResolveStyle();
        nextStyleAt = Time.time + 2f;
        idleSpot = Body;
        foreach (var m in mates) m.lastGesture = HumanMotionTracker.LatestSerial;
    }

    private void StopDriving()
    {
        IsDriving = false;
        motor.Reset(transform.eulerAngles.y);
        path.Clear();
        target = null;
        hook = null;
        reactions.Clear();
        StatusText = "";
        if (pathLine != null) pathLine.enabled = false;
    }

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
        if (Random.value < Mathf.Lerp(0.3f, 0.65f, Aggression))
            Queue(new Reaction { kind = ReactionKind.PushBack, mate = pusher, at = now + Random.Range(0.6f, 1.1f), reason = "pushed " + pusher.name + " back" });
    }

    public void OnRespawned()
    {
        path.Clear();
        target = null;
        hook = null;
        holdState = HoldState.Approach;
        leaveUntil = 0f;
        travelling = false;
        idleSpot = Body;
        motor.Reset(transform.eulerAngles.y);
    }

    // ---------------- Style ----------------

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

    private void Sense()
    {
        if (Time.time < nextSense) return;
        nextSense = Time.time + 0.1f;

        mates.RemoveAll(m => m.body == null || !m.body.IsSpawned);
        foreach (var body in FindObjectsByType<PlayerMovement>())
        {
            if (body == movement || !body.IsSpawned) continue;
            if (!mateById.TryGetValue(body.OwnerClientId, out var mate) || mate.body != body)
            {
                var plate = body.GetComponent<PlayerNameplate>();
                mate = new Mate
                {
                    body = body, id = body.OwnerClientId, name = plate != null ? plate.DisplayName : "player",
                    tracker = body.GetComponent<HumanMotionTracker>(), lastPosition = FeetOf(body.transform),
                    lastGesture = HumanMotionTracker.LatestSerial,
                };
                mateById[body.OwnerClientId] = mate;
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

    private void Queue(Reaction r)
    {
        if (r.expires <= 0f) r.expires = r.at + (r.kind == ReactionKind.LookBack ? 1f : 1.5f);
        foreach (var other in reactions)
            if (other.kind == r.kind && other.mate == r.mate) return;
        if (reactions.Count >= 6) return;
        reactions.Add(r);
    }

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
                if (to.magnitude <= PlayerCombat.Range * 0.9f && motor.FacingError(to) < 20f && combat != null && combat.TryPush(pushBackMate.body))
                    pushBackMate = null;
            }
        }
    }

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
                return freedom == Freedom.Full || r.copied;
            case ReactionKind.StrafeDance:
                return freedom == Freedom.Full && SafeAround(1.3f);
        }
        return false;
    }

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

    private void NoteReaction(string text)
    {
        LastReaction = text;
        LastReactionTime = Time.time;
    }

    private void NoteSabotage(string text)
    {
        LastSabotage = text;
        LastSabotageTime = Time.time;
    }

    // ---------------- Behavior tree leaves ----------------

    private bool OffGraph()
    {
        if (graph == null || !movement.IsGrounded) return false;
        return graph.Nearest(Body, 1.5f) < 0;
    }

    private BTStatus Recover()
    {
        motor.Cancel();
        int nearest = graph.Nearest(Body, 8f);
        if (nearest < 0) return BTStatus.Running; // nowhere to go: wait for a respawn
        Steer(graph.nodes[nearest].position, false);
        return BTStatus.Running;
    }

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

    private bool SabotageReady() =>
        Time.time >= nextSabotageAt && Time.time - possessedSince >= Patience;

    private bool PickTarget()
    {
        // Holding something a teammate's life depends on: letting go is quicker and surer than a push,
        // so that decision belongs to the team task.
        if (hook != null && holdState == HoldState.Hold && hook.DangerIfReleased(OwnerClientId) > 0f) { target = null; return false; }
        float threshold = Threshold + (hook != null ? 0.3f : 0f);
        Mate best = null;
        foreach (var m in mates)
        {
            // Hysteresis: stick with the current target unless another is clearly better.
            float score = m.score + (m == target ? 0.1f : 0f);
            if (m.lethality > 0 && score >= threshold && (best == null || score > best.score + (best == target ? 0.1f : 0f))) best = m;
        }
        if (best == null) { target = null; return false; }
        if (best != target) { target = best; chaseStarted = Time.time; nextReplan = 0; }
        return true;
    }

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

    // ---- Team task: hold the team's mechanic like a good teammate, betray it quietly ----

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

    private BTStatus HoldTeamTask()
    {
        float now = Time.time;
        Vector3 spot = hook.OperatePosition;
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
            if (holdState == HoldState.Approach && (ClaimedByMate(hook) || !hook.ReachableFrom(Body))) { hook = null; return BTStatus.Failure; }
            if (!secure)
            {
                // Not getting any closer (something in the way): stop looking around, path there, hop.
                if (toSpot < approachBest - 0.2f) { approachBest = toSpot; approachSince = now; }
                bool stuck = now - approachSince > 1.5f;
                if (toSpot > 2.5f || stuck)
                {
                    MoveTo(spot, toSpot > 8f && style.sprintFraction > 0.3f);
                    if (stuck && now - approachSince > 2.5f && movement.IsGrounded)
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
        hook.Operate(OwnerClientId);
        if (!secure) motor.Tap(spot - Body, toSpot);   // near the edge: a little tap back in

        // Someone stepped onto this plate while another one is still empty: "notice" after a moment and move over.
        var free = FreeHookWhileSharing();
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
        if (criticalMoves >= criticalMovesPerPossession) return false;
        bool critical = hook.IsCriticalMoment(OwnerClientId, Aggression) ||
                        (ControlEndingSoon() && hook.QuietSabotageValue(OwnerClientId) >= 0.5f);
        if (!critical) { criticalRolled = false; return false; }
        if (!criticalRolled)
        {
            // Decide once per critical moment.
            criticalRolled = true;
            criticalWanted = Random.value < Mathf.Lerp(0.55f, 0.95f, Aggression);
        }
        return criticalWanted;
    }

    private void CriticalRelease(Vector3 spot)
    {
        criticalMoves++;
        attempts++;
        if (!hook.ReleasedByWalkingAway)
        {
            hook.Sabotage(OwnerClientId);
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

    private bool QuietSlipNow()
    {
        if (!hook.ReleasedByWalkingAway || quietSlips >= quietSlipsPerPossession || Time.time < nextQuietSlipAt) return false;
        // Only once a slip actually costs something, and never while someone is looking.
        if (hook.QuietSabotageValue(OwnerClientId) < 0.15f || Watchers(Body, 40f) > 0) return false;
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

    private float MostRecentMateHop()
    {
        float best = float.MaxValue;
        foreach (var m in mates)
            if (m.tracker != null) best = Mathf.Min(best, Time.time - m.tracker.LastHopTime);
        return best;
    }

    // ---- Blending in ----

    private BTStatus BlendIn()
    {
        float now = Time.time;
        Mate leader = Leader();
        float spacing = Mathf.Clamp(style.personalSpace, 1.2f, 4f);
        Vector3 anchor = FollowPoint(leader, spacing + 0.8f);
        float distance = Flat(Body, anchor);
        bool leaderMoving = leader.tracker != null ? leader.tracker.Moving : leader.velocity.sqrMagnitude > 1.5f;
        // Start following a moment after the leader sets off, like a person reacting.
        if (leaderMoving) { if (followAt < 0f) followAt = now + Random.Range(0.25f, 0.9f); }
        else followAt = -1f;
        if (!travelling && distance > Mathf.Max(3.2f, spacing + 1.5f) && ((followAt >= 0f && now >= followAt) || distance > 7f))
            travelling = true;
        if (travelling && distance < 1.2f) travelling = false;
        if (travelling)
        {
            bool hurry = (leader.tracker != null && leader.tracker.Sprinting) || distance > 9f || (style.sprintFraction > 0.55f && distance > 5f);
            MoveTo(anchor, hurry);
            MaybeHopWhileRunning();
            idleSpot = anchor;
            return BTStatus.Running;
        }
        HangAround(anchor, spacing);
        return BTStatus.Running;
    }

    // A point a little behind the leader along the route they actually took.
    private Vector3 FollowPoint(Mate leader, float back)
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
        point += Vector3.Cross(Vector3.up, forward) * (OwnerClientId % 2 == 0 ? 0.8f : -0.8f);
        return SnapToGraph(point, 2.5f, leader.position);
    }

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
                if (SafeStandingSpot(spot)) idleSpot = spot;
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
    private void LookAtMate(Mate m)
    {
        if (m != null && m.body != null) motor.LookAt(Eye, m.position + Vector3.up * 1.6f);
    }

    // ---------------- Movement ----------------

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

    private void NextStep()
    {
        pathIndex++;
        bestNextDistance = float.MaxValue;
        stuckSince = Time.time;
    }

    private void Steer(Vector3 goal, bool hurry)
    {
        Vector3 direction = goal - Body; direction.y = 0;
        float distance = direction.magnitude;
        if (distance < 0.05f) return;
        // Within half a metre, tap instead of walking so it doesn't overshoot small platforms.
        if (distance < 0.5f && movement.IsGrounded) motor.Tap(direction, distance);
        else motor.Move(direction, hurry && distance > 1.5f);
    }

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

    private bool SafeStandingSpot(Vector3 point)
    {
        if (!SafeFloorAt(point)) return false;
        for (int k = 0; k < 4; k++)
            if (!SafeFloorAt(point + Quaternion.Euler(0f, k * 90f + 45f, 0f) * Vector3.forward * 0.8f)) return false;
        return true;
    }

    private bool SafeAround(float radius)
    {
        for (int k = 0; k < 8; k++)
            if (!SafeFloorAt(Body + Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * radius)) return false;
        return true;
    }

    private Vector3 SnapToGraph(Vector3 point, float radius, Vector3 fallback)
    {
        if (graph == null) return point;
        int node = graph.Nearest(point, radius);
        return node >= 0 ? graph.nodes[node].position : fallback;
    }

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

    private static float Flat(Vector3 a, Vector3 b) { a.y = 0; b.y = 0; return Vector3.Distance(a, b); }

    // ---------------- Debug view (F3, possessed player only) ----------------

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

    public override void OnDestroy()
    {
        if (pathLine != null) Destroy(pathLine.gameObject);
        base.OnDestroy();
    }

    private void OnGUI()
    {
        if (!ShowDebug || !IsOwner || !IsDriving) return;
        var text = new StringBuilder();
        text.AppendLine("AI brain (F3)");
        text.AppendLine("Behavior: " + StatusText);
        text.AppendFormat("Aggression {0:0.00}   patience {1:0}s   push threshold {2:0.00}   attempts {3}\n", Aggression, Patience, Threshold, attempts);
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

    private void OnDrawGizmosSelected()
    {
        if (graph == null || path.Count == 0) return;
        Gizmos.color = Color.magenta;
        for (int i = Mathf.Max(1, pathIndex); i < path.Count; i++)
            Gizmos.DrawLine(Node(i - 1) + Vector3.up * 0.2f, Node(i) + Vector3.up * 0.2f);
    }
}
