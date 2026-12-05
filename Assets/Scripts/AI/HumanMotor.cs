using UnityEngine;

namespace Takeover.AI
{
    // Turns what the AI wants to do into key presses and mouse movement a real person could have made.
    // Turning:  the view moves like a hand on a mouse. It notices something new after a short delay, gets
    // there with one quick movement that goes a little too far and then corrects. Things that
    // move are followed smoothly, and when standing still the view wanders a little.
    // Keys:     walking uses W, A, S and D: one of eight directions, a key is either down or it is not, and
    // no key is held for less than a quick tap. Close to a small target it taps instead of holding.
    // Gestures: a full spin, hops, a side-to-side dance and a head shake are short canned moves on top.
    public sealed class HumanMotor
    {
        public Vector2 MoveInput { get; private set; }
        public bool Jump { get; private set; }
        public bool Sprint { get; private set; }
        public float Yaw { get; private set; }
        public bool Busy => program != Program.None;
        public string ProgramName => program == Program.None ? "" : program.ToString();
        public string KeysText => key < 0 ? "-" : KeyNames[key];

        // A canned move the body is in the middle of: none, a spin, some hops, a side-to-side dance, or a head shake.
        private enum Program { None, Spin, Hops, StrafeDance, HeadShake }
        private static readonly string[] KeyNames = { "W", "W+D", "D", "S+D", "S", "S+A", "A", "W+A" };
        private const float MinKeyHold = 0.06f;
        private const int NoOverride = -2;

        // What the AI asked for this frame. Tick uses it and then forgets it.
        private Vector3 moveDirection;
        private bool moveSet, movePrecise, sprintWanted, jumpWanted, lookSet;
        private float tapDistance = -1f, lookYawWanted;

        // Facing.
        private float restYaw, settledTarget, yawVelocity;
        private bool flicking;
        private float flickFrom, flickTo, flickStart, flickDuration;
        private float pendingFlickAt = -1f;
        private readonly float noiseSeed;

        // Keys.
        private int key = -1;
        private float keyChangedAt, sprintChangedAt, tapPhaseEnds;
        private bool sprintHeld, tapPressing;

        // Gesture programs.
        private Program program;
        private float programStart, programEnd, programBaseYaw, programDirection, programAmplitude, programPeriod;
        private float programSegmentEnds, nextHopAt;
        private int programCount, programSide;
        private bool programAirborne, twoSwipeSpin;

        // Starts the motor facing a given direction.
        public HumanMotor(float yaw)
        {
            noiseSeed = Random.Range(0f, 500f);
            Reset(yaw);
        }

        // Back to a clean start, facing a given direction.
        public void Reset(float yaw)
        {
            Yaw = restYaw = settledTarget = Mathf.Repeat(yaw, 360f);
            yawVelocity = 0f;
            flicking = false;
            pendingFlickAt = -1f;
            key = -1;
            sprintHeld = false;
            program = Program.None;
            MoveInput = Vector2.zero;
            Jump = Sprint = false;
            ClearIntent();
        }

        // ---------------- Intent ----------------

        // Walk this way (world direction). Casual walking faces the way it goes and holds W;
        // precise walking picks whichever of the eight key directions is closest right now.
        public void Move(Vector3 worldDirection, bool sprint, bool precise = true)
        {
            worldDirection.y = 0f;
            if (worldDirection.sqrMagnitude < 0.0001f) return;
            moveDirection = worldDirection.normalized;
            moveSet = true;
            movePrecise = precise;
            sprintWanted = sprint;
            tapDistance = -1f;
        }

        // Short key taps toward a spot less than a step away.
        public void Tap(Vector3 worldDirection, float distance)
        {
            Move(worldDirection, false, true);
            if (moveSet) tapDistance = Mathf.Max(0f, distance);
        }

        // Stop walking.
        public void Stop()
        {
            moveSet = false;
            tapDistance = -1f;
        }

        public void RequestJump() => jumpWanted = true;

        // Turn to look at a point in the world.
        public void LookAt(Vector3 from, Vector3 point)
        {
            Vector3 direction = point - from;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.01f) LookYaw(YawOf(direction));
        }

        // Turn to face a compass direction (in degrees).
        public void LookYaw(float yaw)
        {
            lookYawWanted = yaw;
            lookSet = true;
        }

        // How many degrees the body is turned away from a direction.
        public float FacingError(Vector3 worldDirection)
        {
            worldDirection.y = 0f;
            return worldDirection.sqrMagnitude < 0.0001f ? 0f : Mathf.Abs(Mathf.DeltaAngle(Yaw, YawOf(worldDirection)));
        }

        public static float YawOf(Vector3 direction) => Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;

        // ---------------- Gestures ----------------

        // Start a full spin on the spot.
        public void PlaySpin(float direction, float duration)
        {
            Begin(Program.Spin, Mathf.Clamp(duration, 0.3f, 1.6f));
            programDirection = direction >= 0f ? 1f : -1f;
            // A slower 360 is usually two swipes of the mouse with a re-grip in between.
            twoSwipeSpin = programEnd - programStart > 0.55f && Random.value < 0.6f;
        }

        // Start a number of hops.
        public void PlayHops(int count)
        {
            Begin(Program.Hops, 1.1f * Mathf.Max(1, count) + 1f);
            programCount = Mathf.Max(1, count);
            nextHopAt = Time.time + Random.Range(0.02f, 0.12f);
            programAirborne = false;
        }

        // Start stepping left and right a few times.
        public void PlayStrafeDance(int swaps)
        {
            Begin(Program.StrafeDance, 3f);
            programCount = Mathf.Max(2, swaps);
            programSide = Random.value < 0.5f ? 2 : 6;
            programSegmentEnds = Time.time + Random.Range(0.14f, 0.24f);
        }

        // Start shaking the view left and right.
        public void PlayHeadShake(int swings)
        {
            programAmplitude = Random.Range(16f, 28f);
            programPeriod = Random.Range(0.3f, 0.42f);
            Begin(Program.HeadShake, Mathf.Max(2, swings) * programPeriod * 0.5f);
        }

        // Stop whatever canned move is running.
        public void Cancel()
        {
            if (program == Program.None) return;
            program = Program.None;
            settledTarget = restYaw = Yaw;
        }

        // Common start for every canned move.
        private void Begin(Program kind, float duration)
        {
            program = kind;
            programStart = Time.time;
            programEnd = Time.time + duration;
            programBaseYaw = Yaw;
            flicking = false;
            pendingFlickAt = -1f;
            yawVelocity = 0f;
        }

        // ---------------- Per frame ----------------

        // Every frame: turn what the AI wants (walk there, look there, jump) into key presses and mouse movement that look like a person's.
        public void Tick(float dt, bool grounded, StyleValues style)
        {
            float now = Time.time;
            Jump = false;
            int programKey = NoOverride;
            bool programTurns = false;
            RunProgram(now, grounded, ref programKey, ref programTurns);

            if (!programTurns)
            {
                bool idle = !moveSet && program == Program.None;
                restYaw = lookSet ? lookYawWanted : moveSet ? YawOf(moveDirection) : restYaw;
                float target = restYaw;
                // Standing around, nobody holds the mouse perfectly still.
                if (idle) target += (Mathf.PerlinNoise(now * 0.35f, noiseSeed) - 0.5f) * 2f * DriftAmplitude(style);
                TurnToward(target, dt, now, moveSet);
            }

            // Keys.
            int desired = -1;
            if (programKey != NoOverride) desired = programKey;
            else if (moveSet)
            {
                float relative = Mathf.DeltaAngle(Yaw, YawOf(moveDirection));
                desired = !movePrecise && Mathf.Abs(relative) <= 50f ? 0 : Mod8(Mathf.RoundToInt(relative / 45f));
                if (tapDistance >= 0f) desired = TapGate(desired, now);
            }
            bool tapping = tapDistance >= 0f && programKey == NoOverride;
            if (desired != key && (tapping || key < 0 || now - keyChangedAt >= MinKeyHold))
            {
                key = desired;
                keyChangedAt = now;
            }
            MoveInput = key < 0 ? Vector2.zero : KeyVector(key);

            bool sprint = moveSet && sprintWanted && programKey == NoOverride && tapDistance < 0f;
            if (sprint != sprintHeld && now - sprintChangedAt >= 0.2f)
            {
                sprintHeld = sprint;
                sprintChangedAt = now;
            }
            Sprint = sprintHeld && key >= 0;
            if (jumpWanted) Jump = true;
            ClearIntent();
        }

        // Plays the current canned move for this frame.
        private void RunProgram(float now, bool grounded, ref int programKey, ref bool programTurns)
        {
            switch (program)
            {
                case Program.Spin:
                {
                    float t = Mathf.InverseLerp(programStart, programEnd, now);
                    float done = twoSwipeSpin ? TwoSwipes(t) : MinJerk(t);
                    Yaw = Mathf.Repeat(programBaseYaw + programDirection * 360f * done, 360f);
                    programTurns = true;
                    programKey = -1;
                    if (t >= 1f) FinishProgram();
                    break;
                }
                case Program.Hops:
                    programKey = -1;
                    if (!grounded) programAirborne = true;
                    else if (programAirborne)
                    {
                        // Landed: press again after a human beat.
                        programAirborne = false;
                        nextHopAt = now + Random.Range(0.04f, 0.22f);
                    }
                    if (programCount > 0 && grounded && now >= nextHopAt)
                    {
                        Jump = true;
                        programCount--;
                        nextHopAt = now + 0.3f;
                    }
                    if ((programCount == 0 && grounded && !programAirborne && now >= nextHopAt) || now > programEnd) FinishProgram();
                    break;
                case Program.StrafeDance:
                    if (now >= programSegmentEnds)
                    {
                        programCount--;
                        programSide = programSide == 2 ? 6 : 2;
                        programSegmentEnds = now + Random.Range(0.14f, 0.24f);
                    }
                    programKey = programCount > 0 ? programSide : -1;
                    if (programCount <= 0 || now > programEnd) FinishProgram();
                    break;
                case Program.HeadShake:
                {
                    float t = now - programStart;
                    float length = Mathf.Max(0.01f, programEnd - programStart);
                    float envelope = Mathf.Max(0.35f, Mathf.Sin(Mathf.Clamp01(t / length) * Mathf.PI));
                    Yaw = Mathf.Repeat(programBaseYaw + Mathf.Sin(t / programPeriod * 2f * Mathf.PI) * programAmplitude * envelope, 360f);
                    programTurns = true;
                    programKey = -1;
                    if (now >= programEnd)
                    {
                        Yaw = Mathf.Repeat(programBaseYaw, 360f);
                        FinishProgram();
                    }
                    break;
                }
            }
        }

        // Ends a canned move and stays facing wherever it finished.
        private void FinishProgram()
        {
            program = Program.None;
            settledTarget = Yaw;
            yawVelocity = 0f;
        }

        // Turns toward a direction the way a hand on a mouse does: a quick flick, then a small fix.
        private void TurnToward(float target, float dt, float now, bool moving)
        {
            if (flicking)
            {
                float t = Mathf.InverseLerp(flickStart, flickStart + flickDuration, now);
                Yaw = Mathf.Repeat(flickFrom + (flickTo - flickFrom) * MinJerk(t), 360f);
                if (t < 1f) return;
                flicking = false;
                yawVelocity = 0f;
                settledTarget = target;
                // A small correction after the ballistic part, if it missed.
                if (Mathf.Abs(Mathf.DeltaAngle(Yaw, target)) > 2.5f) StartFlick(target, now, Random.Range(0.06f, 0.12f), false);
                return;
            }
            if (pendingFlickAt >= 0f)
            {
                if (now < pendingFlickAt) return;   // still noticing it
                pendingFlickAt = -1f;
                settledTarget = target;
                StartFlick(target, now, -1f, true);
                return;
            }
            float error = Mathf.DeltaAngle(Yaw, target);
            if (Mathf.Abs(Mathf.DeltaAngle(settledTarget, target)) > 20f && Mathf.Abs(error) > 20f)
            {
                // Something new to look at: react first (faster when already busy moving).
                pendingFlickAt = now + Random.Range(0.1f, 0.22f) * (moving ? 0.4f : 1f);
                return;
            }
            settledTarget = target;
            if (Mathf.Abs(error) > 28f)
            {
                StartFlick(target, now, -1f, true);
                return;
            }
            // Small error: follow smoothly, like tracking something with the mouse.
            float omega = moving ? 11f : 8f;
            yawVelocity += (omega * omega * error - 2f * omega * yawVelocity) * dt;
            yawVelocity = Mathf.Clamp(yawVelocity, -540f, 540f);
            Yaw = Mathf.Repeat(Yaw + yawVelocity * dt, 360f);
        }

        // Fitts-like timing: bigger turns take longer, but not proportionally.
        private void StartFlick(float target, float now, float duration, bool overshoot)
        {
            float delta = Mathf.DeltaAngle(Yaw, target);
            float size = Mathf.Abs(delta);
            float over = overshoot && size > 30f ? delta * Random.Range(0.03f, 0.09f) : 0f;
            flickFrom = Yaw;
            flickTo = Yaw + delta + over;
            flickDuration = duration > 0f ? duration : (0.09f + 0.06f * Mathf.Log(1f + size / 6f, 2f)) * Random.Range(0.85f, 1.2f);
            flickStart = now;
            flicking = true;
        }

        // For tiny distances a person taps the key instead of holding it. This switches the key on and off in short taps.
        private int TapGate(int desired, float now)
        {
            if (now >= tapPhaseEnds)
            {
                tapPressing = !tapPressing;
                tapPhaseEnds = now + (tapPressing ? Mathf.Clamp(tapDistance * 0.2f, 0.04f, 0.11f) : Random.Range(0.07f, 0.13f));
            }
            return tapPressing ? desired : -1;
        }

        // Forgets what was asked this frame, ready for the next one.
        private void ClearIntent()
        {
            moveSet = false;
            lookSet = false;
            jumpWanted = false;
            tapDistance = -1f;
        }

        // How much the view wanders while standing still. People who look around more get more of it.
        private static float DriftAmplitude(StyleValues style) =>
            Mathf.Lerp(0.6f, 3.5f, Mathf.InverseLerp(5f, 70f, style.idleTurnRate));

        // 0 = W, 2 = D, 4 = S, 6 = A. Diagonals are normalised, like a 2D-vector WASD binding.
        private static Vector2 KeyVector(int index)
        {
            float angle = index * 45f * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        }

        private static int Mod8(int value) => ((value % 8) + 8) % 8;

        // Minimum-jerk profile: the bell-shaped speed of a quick hand movement.
        private static float MinJerk(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t * (10f - 15f * t + 6f * t * t);
        }

        // A spin done as two mouse swipes with a short stop in between, like lifting the mouse.
        private static float TwoSwipes(float t)
        {
            if (t <= 0.5f) return 0.55f * MinJerk(t / 0.5f);
            if (t <= 0.56f) return 0.55f;
            return 0.55f + 0.45f * MinJerk((t - 0.56f) / 0.44f);
        }
    }
}
