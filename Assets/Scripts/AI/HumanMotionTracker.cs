using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Takeover.AI
{
    // The little things players do that the AI can copy: a hop, lots of hops, a spin, a side-to-side dance, a head shake.
    public enum GestureKind : byte { Hop, HopSpam, Spin, StrafeDance, HeadShake }

    // Something a player just did that another player could notice and copy.
    public struct Gesture
    {
        public int serial;
        public GestureKind kind;
        public float time;
        public float direction;   // Spin: +1 turned right (clockwise from above), -1 turned left
        public float duration;    // seconds it took
        public int count;         // hops, strafe swaps or head swings
        public Vector3 position;
    }

    // How a player tends to move and look. Exponentially weighted, so the last couple of minutes count most.
    public struct StyleValues
    {
        public float sprintFraction;   // of moving time spent sprinting
        public float strafeFraction;   // of moving time spent moving sideways or backwards
        public float idleTurnRate;     // average turning speed while standing still, degrees per second
        public float moveTurnRate;     // the same while moving
        public float shuffleFraction;  // of hanging-around time spent walking about
        public float hopsPerMinute;    // jumps for fun while hanging around
        public float spinsPerMinute;
        public float lookAtOthers;     // of hanging-around time spent facing another player
        public float personalSpace;    // metres to the nearest player while hanging around
        public float observedSeconds;

        // Blends two play styles. t = 0 gives a, t = 1 gives b.
        public static StyleValues Lerp(StyleValues a, StyleValues b, float t)
        {
            t = Mathf.Clamp01(t);
            return new StyleValues
            {
                sprintFraction = Mathf.Lerp(a.sprintFraction, b.sprintFraction, t),
                strafeFraction = Mathf.Lerp(a.strafeFraction, b.strafeFraction, t),
                idleTurnRate = Mathf.Lerp(a.idleTurnRate, b.idleTurnRate, t),
                moveTurnRate = Mathf.Lerp(a.moveTurnRate, b.moveTurnRate, t),
                shuffleFraction = Mathf.Lerp(a.shuffleFraction, b.shuffleFraction, t),
                hopsPerMinute = Mathf.Lerp(a.hopsPerMinute, b.hopsPerMinute, t),
                spinsPerMinute = Mathf.Lerp(a.spinsPerMinute, b.spinsPerMinute, t),
                lookAtOthers = Mathf.Lerp(a.lookAtOthers, b.lookAtOthers, t),
                personalSpace = Mathf.Lerp(a.personalSpace, b.personalSpace, t),
                observedSeconds = Mathf.Lerp(a.observedSeconds, b.observedSeconds, t),
            };
        }
    }

    // Watches one player's body the way everyone else sees it (its position and facing; nothing here is
    // networked) and turns that into a style profile and gesture events: hops, hop spam, 360s, strafe
    // dances and head shakes. Every machine runs one per player. The possessed-body AI reads them to
    // impersonate the player it possessed and to copy what the other players do.
    [DisallowMultipleComponent]
    public sealed class HumanMotionTracker : MonoBehaviour
    {
        public static readonly List<HumanMotionTracker> All = new List<HumanMotionTracker>();
        public static int LatestSerial { get; private set; }

        private const float Memory = 120f;      // seconds; older behaviour fades out
        private const float MovingSpeed = 1.2f;
        private const float SprintSpeed = 8.5f;

        public ulong ClientId => network != null && network.IsSpawned ? Team.IdOf(network) : ulong.MaxValue;
        public bool IsBot => Team.IsBot(network);
        public Vector3 Feet { get; private set; }
        public Vector3 Velocity { get; private set; }
        public float Yaw { get; private set; }
        public float YawRate { get; private set; }
        public bool Grounded { get; private set; }
        public float FlatSpeed => new Vector2(Velocity.x, Velocity.z).magnitude;
        public bool Moving => FlatSpeed > MovingSpeed;
        public bool Sprinting => Grounded && FlatSpeed > SprintSpeed;
        public float StillSeconds { get; private set; }
        public float MovingSeconds { get; private set; }
        public float LastHopTime { get; private set; } = -100f;
        public Vector3 Forward => Quaternion.Euler(0f, Yaw, 0f) * Vector3.forward;
        public IReadOnlyList<Gesture> Gestures => gestures;
        // Recent standing positions, oldest first: the route this player took.
        public IReadOnlyList<Vector3> Trail => trail;

        private NetworkObject network;
        private CharacterController controller;
        private readonly List<Gesture> gestures = new List<Gesture>();

        // Style accumulators, all decayed together.
        private float totalTime, moveTime, idleTime, sprintTime, strafeTime, idleTurn, moveTurn;
        private float hangTime, shuffleTime, hangHops, spins, lookTime, spaceSum;

        // Motion and gesture detection state.
        private bool hasLast, learning, wasRising;
        private Vector3 lastFeet;
        private float lastYaw, verticalSpeed, takeoffHeight;
        private float unwrappedYaw;
        private readonly List<Vector2> yawHistory = new List<Vector2>();   // (time, unwrapped yaw)
        private readonly List<float> hopTimes = new List<float>();
        private readonly List<Vector3> hopSpots = new List<Vector3>();
        private float swingSign, swingAmount;
        private readonly List<float> swingReversals = new List<float>();
        private float strafeSign;
        private readonly List<float> strafeReversals = new List<float>();
        private readonly List<Vector3> trail = new List<Vector3>();
        private float nextTrail;
        private readonly Vector3[] recentSpots = new Vector3[16];
        private int recentIndex;
        private float nextRecent;

        // Finds the parts of the player this watches.
        private void Awake()
        {
            network = GetComponent<NetworkObject>();
            controller = GetComponent<CharacterController>();
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        // True when this player faces the point (flat), within the given angle.
        public bool Faces(Vector3 point, float degrees)
        {
            Vector3 to = point - Feet; to.y = 0f;
            return to.sqrMagnitude > 0.01f && Vector3.Angle(Forward, to) <= degrees;
        }

        // The style with nothing observed yet.
        public static StyleValues Prior() => new HumanMotionTracker.Accumulated().Resolve();

        // The player's style so far, boiled down to a few numbers (how much they sprint, strafe, look around...).
        public StyleValues Style() => new Accumulated
        {
            totalTime = totalTime, moveTime = moveTime, idleTime = idleTime, sprintTime = sprintTime, strafeTime = strafeTime,
            idleTurn = idleTurn, moveTurn = moveTurn, hangTime = hangTime, shuffleTime = shuffleTime, hangHops = hangHops,
            spins = spins, lookTime = lookTime, spaceSum = spaceSum,
        }.Resolve();

        // The running totals the style numbers are worked out from.
        private struct Accumulated
        {
            public float totalTime, moveTime, idleTime, sprintTime, strafeTime, idleTurn, moveTurn;
            public float hangTime, shuffleTime, hangHops, spins, lookTime, spaceSum;

            // Each value starts at a typical player's and moves toward what was observed (a few seconds of prior).
            public StyleValues Resolve() => new StyleValues
            {
                sprintFraction = Ratio(sprintTime, moveTime, 0.45f, 6f),
                strafeFraction = Ratio(strafeTime, moveTime, 0.15f, 6f),
                idleTurnRate = Ratio(idleTurn, idleTime, 25f, 6f),
                moveTurnRate = Ratio(moveTurn, moveTime, 45f, 6f),
                shuffleFraction = Ratio(shuffleTime, hangTime, 0.25f, 8f),
                hopsPerMinute = Ratio(hangHops * 60f, hangTime, 2f, 15f),
                spinsPerMinute = Ratio(spins * 60f, totalTime, 0.4f, 20f),
                lookAtOthers = Ratio(lookTime, hangTime, 0.35f, 8f),
                personalSpace = Ratio(spaceSum, hangTime, 2.4f, 8f),
                observedSeconds = totalTime,
            };

            // A fair share: amount per second, starting from a default so the first seconds do not swing wildly.
            private static float Ratio(float amount, float time, float prior, float priorSeconds) =>
                (amount + prior * priorSeconds) / (time + priorSeconds);
        }

        // Every frame: measure how the player moved and turned, and spot hops, spins and other gestures.
        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            float now = Time.time;
            Vector3 feet = transform.position - Vector3.up * (controller != null ? controller.height * 0.5f - controller.center.y : 1f);
            float yaw = transform.eulerAngles.y;
            // First frame, or a teleport (respawn): start over instead of seeing a huge speed.
            if (!hasLast || (feet - lastFeet).sqrMagnitude > 25f)
            {
                hasLast = true;
                lastFeet = Feet = feet;
                lastYaw = Yaw = yaw;
                Velocity = Vector3.zero;
                YawRate = verticalSpeed = 0f;
                yawHistory.Clear();
                trail.Clear();   // the route doesn't run through a teleport
                takeoffHeight = feet.y;
                wasRising = false;
                return;
            }

            Vector3 raw = (feet - lastFeet) / dt;
            float turned = Mathf.DeltaAngle(lastYaw, yaw);
            lastFeet = feet;
            lastYaw = yaw;
            Feet = feet;
            Yaw = yaw;
            Velocity = Vector3.Lerp(Velocity, raw, 1f - Mathf.Exp(-dt / 0.08f));
            YawRate = Mathf.Lerp(YawRate, turned / dt, 1f - Mathf.Exp(-dt / 0.06f));
            verticalSpeed = Mathf.Lerp(verticalSpeed, raw.y, 1f - Mathf.Exp(-dt / 0.03f));
            bool owner = network != null && network.IsSpawned && network.IsOwner;
            Grounded = owner && controller != null && controller.enabled
                ? controller.isGrounded
                : Mathf.Abs(verticalSpeed) < 1.2f && Physics.Raycast(feet + Vector3.up * 0.25f, Vector3.down, 0.5f, ~0, QueryTriggerInteraction.Ignore);
            if (Moving) { MovingSeconds += dt; StillSeconds = 0f; }
            else { StillSeconds += dt; MovingSeconds = 0f; }

            learning = LearningAllowed(owner);
            bool hanging = HangingAround(feet, now);
            DetectHop(feet, now, hanging);
            DetectSpin(turned, feet, now);
            DetectHeadShake(turned, dt, feet, now);
            DetectStrafeDance(feet, now);
            RecordTrail(feet, now);
            if (learning) Learn(dt, hanging);
        }

        // Don't learn from a body the AI is driving, from the frozen countdown, or from someone in a menu.
        private bool LearningAllowed(bool owner)
        {
            if (IsBot) return false;
            var manager = PossessionManager.Instance;
            if (manager != null && manager.IsSpawned)
            {
                if (GameplayInput.IsGhost(ClientId) || GameplayInput.MovementFrozen) return false;
            }
            return !(owner && GameplayInput.Blocked);
        }

        // Has this player stayed roughly in one place for the last few seconds?
        private bool HangingAround(Vector3 feet, float now)
        {
            if (now >= nextRecent)
            {
                nextRecent = now + 0.25f;
                recentSpots[recentIndex] = feet;
                recentIndex = (recentIndex + 1) % recentSpots.Length;
            }
            Vector3 oldest = recentSpots[recentIndex];
            if (oldest == Vector3.zero) return true;
            oldest.y = feet.y;
            return Vector3.Distance(oldest, feet) < 3.5f;
        }

        // A jump shows up at its apex: rose and is now falling, well above where it left the ground.
        // (A step up a stair or the small lift from a push doesn't get that high.)
        private void DetectHop(Vector3 feet, float now, bool hanging)
        {
            if (Grounded) { takeoffHeight = feet.y; wasRising = false; return; }
            if (verticalSpeed > 1f) { wasRising = true; return; }
            if (!wasRising || verticalSpeed > 0f) return;
            wasRising = false;
            if (feet.y - takeoffHeight < 0.8f) return;
            float when = now - 0.35f;
            LastHopTime = when;
            if (learning && hanging) hangHops += 1f;
            Emit(GestureKind.Hop, 0f, 0.35f, 1, feet, when);
            hopTimes.Add(when);
            hopSpots.Add(feet);
            while (hopTimes.Count > 0 && now - hopTimes[0] > 3.5f) { hopTimes.RemoveAt(0); hopSpots.RemoveAt(0); }
            if (hopTimes.Count < 3) return;
            Vector3 first = hopSpots[0]; first.y = feet.y;
            if (Vector3.Distance(first, feet) < 2.5f) Emit(GestureKind.HopSpam, 0f, now - hopTimes[0], hopTimes.Count, feet, now);
            hopTimes.Clear();
            hopSpots.Clear();
        }

        // 300 degrees or more the same way within about two seconds.
        private void DetectSpin(float turned, Vector3 feet, float now)
        {
            unwrappedYaw += turned;
            yawHistory.Add(new Vector2(now, unwrappedYaw));
            while (yawHistory.Count > 0 && now - yawHistory[0].x > 2.2f) yawHistory.RemoveAt(0);
            for (int i = yawHistory.Count - 1; i >= 0; i--)
            {
                float total = unwrappedYaw - yawHistory[i].y;
                if (Mathf.Abs(total) < 300f) continue;
                if (learning) spins += 1f;
                Emit(GestureKind.Spin, Mathf.Sign(total), now - yawHistory[i].x, 1, feet, now);
                yawHistory.Clear();
                return;
            }
        }

        // Quick look left, right, left: three reversals of at least 14 degrees inside 1.6 seconds.
        private void DetectHeadShake(float turned, float dt, Vector3 feet, float now)
        {
            if (Mathf.Abs(turned) / dt > 45f)
            {
                float sign = Mathf.Sign(turned);
                if (sign != swingSign)
                {
                    if (swingAmount >= 14f) swingReversals.Add(now);
                    swingSign = sign;
                    swingAmount = 0f;
                }
                swingAmount += Mathf.Abs(turned);
            }
            while (swingReversals.Count > 0 && now - swingReversals[0] > 1.6f) swingReversals.RemoveAt(0);
            if (swingReversals.Count < 3) return;
            Emit(GestureKind.HeadShake, 0f, 1.6f, swingReversals.Count, feet, now);
            swingReversals.Clear();
        }

        // Side to side to side (A, D, A...) without really going anywhere.
        private void DetectStrafeDance(Vector3 feet, float now)
        {
            Vector3 right = Quaternion.Euler(0f, Yaw, 0f) * Vector3.right;
            float sideways = Vector3.Dot(Velocity, right);
            float ahead = Vector3.Dot(Velocity, Forward);
            if (Mathf.Abs(sideways) > 1.5f && Mathf.Abs(ahead) < 2.5f)
            {
                float sign = Mathf.Sign(sideways);
                if (sign != strafeSign)
                {
                    if (strafeSign != 0f) strafeReversals.Add(now);
                    strafeSign = sign;
                }
            }
            while (strafeReversals.Count > 0 && now - strafeReversals[0] > 2f) strafeReversals.RemoveAt(0);
            if (strafeReversals.Count < 3) return;
            Emit(GestureKind.StrafeDance, 0f, 2f, strafeReversals.Count + 1, feet, now);
            strafeReversals.Clear();
            strafeSign = 0f;
        }

        // Drops a breadcrumb every so often so the AI knows the path this player took.
        private void RecordTrail(Vector3 feet, float now)
        {
            if (!Grounded || now < nextTrail) return;
            nextTrail = now + 0.3f;
            if (trail.Count > 0 && (trail[trail.Count - 1] - feet).sqrMagnitude < 0.09f) return;
            trail.Add(feet);
            if (trail.Count > 90) trail.RemoveAt(0);
        }

        // Adds this frame to the totals. Old behaviour slowly fades so the style follows how they play now.
        private void Learn(float dt, bool hanging)
        {
            float keep = Mathf.Exp(-dt / Memory);
            totalTime *= keep; moveTime *= keep; idleTime *= keep; sprintTime *= keep; strafeTime *= keep;
            idleTurn *= keep; moveTurn *= keep; hangTime *= keep; shuffleTime *= keep; hangHops *= keep;
            spins *= keep; lookTime *= keep; spaceSum *= keep;

            totalTime += dt;
            float turnSpeed = Mathf.Min(Mathf.Abs(YawRate), 720f);
            if (Moving)
            {
                moveTime += dt;
                moveTurn += turnSpeed * dt;
                if (Sprinting) sprintTime += dt;
                Vector3 flat = new Vector3(Velocity.x, 0f, Velocity.z);
                if (Vector3.Angle(flat, Forward) > 55f) strafeTime += dt;
            }
            else
            {
                idleTime += dt;
                idleTurn += turnSpeed * dt;
            }
            if (!hanging) return;
            hangTime += dt;
            if (Moving) shuffleTime += dt;
            float nearest = 10f;
            bool facingSomeone = false;
            foreach (var other in All)
            {
                if (other == this || !other.hasLast) continue;
                Vector3 to = other.Feet - Feet; to.y = 0f;
                float distance = to.magnitude;
                if (distance < nearest) nearest = distance;
                if (distance < 15f && distance > 0.1f && Vector3.Angle(Forward, to) < 20f) facingSomeone = true;
            }
            if (facingSomeone) lookTime += dt;
            spaceSum += Mathf.Min(nearest, 8f) * dt;
        }

        // Records that the player just did a gesture, so the AI can copy it.
        private void Emit(GestureKind kind, float direction, float duration, int count, Vector3 position, float time)
        {
            gestures.Add(new Gesture
            {
                serial = ++LatestSerial, kind = kind, time = time, direction = direction,
                duration = duration, count = count, position = position,
            });
            if (gestures.Count > 12) gestures.RemoveAt(0);
        }
    }
}
