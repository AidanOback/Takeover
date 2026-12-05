using UnityEngine;
using Unity.Netcode;

// Supplies input in place of the keyboard (the possessed-body AI). It is keyboard-shaped on purpose:
// MoveInput is what WASD would give (x = A/D, y = S/W, relative to where the body faces).
public interface IBodyInputSource
{
    bool IsDriving { get; }
    Vector2 MoveInput { get; }
    bool Jump { get; }
    bool Sprint { get; }
}

// Walking, sprinting, jumping and falling. Runs on the machine that owns the body; the others just see where it is.
[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : NetworkBehaviour
{
    [Header("Movement Settings")]
    public float walkSpeed = 6f;
    public float sprintSpeed = 12f;
    public float gravity = -19.62f;
    public float jumpHeight = 1.5f;

    // How long it takes to reach full speed, to stop, and to change direction in the air (seconds).
    // Short on the ground, so the body starts and stops when the keys do instead of gliding.
    private const float GroundStartSeconds = 0.08f, GroundStopSeconds = 0.05f, AirSteerSeconds = 0.22f;
    private const float SpeedChangePerSecond = 30f;      // walk <-> sprint, metres per second per second
    // A push throws the body about three metres and is over in half a second. On the ground it is scrubbed
    // off quickly; in the air it carries a little further, so a push near an edge still sends someone over.
    private const float KnockbackGroundDrag = 12f, KnockbackGroundFriction = 5f, KnockbackAirDrag = 3f;
    // For a moment after being pushed the keys count for less: a push can't simply be walked off.
    private const float StaggerSeconds = 0.3f, StaggerControl = 0.3f;

    // Multiplies gravity (the Feather clutch lowers it briefly).
    public float GravityScale { get; set; } = 1f;

    private CharacterController controller;
    private Vector3 velocity;
    private Vector3 knockback;
    private bool isGrounded;

    private Vector2 currentInputVector;
    private float currentSpeed;
    private float staggerUntil;

    // Moving platforms: the one the body stands on (or is still above, mid-jump), and the speed it leaves the body with.
    private MovingPlatform platform;
    private Vector3 carry;
    // From the last gravity move. (controller.isGrounded goes false after any sideways move, such as being
    // carried by a platform, which used to block jumping on one.)
    private bool grounded;
    private float lastGroundedAt = -10f;
    // Sideways speed from input. A freeze in mid-air keeps it, so the jump under way still lands where it was going.
    private Vector3 planar;
    private const float CoyoteSeconds = 0.1f;
    private const float CarryDrag = 3f;
    private const float MaxCarrySpeed = 9f;

    public IBodyInputSource ExternalInput { get; set; }
    public bool IsGrounded => grounded;
    // The moving platform under the feet, if any.
    public MovingPlatform Platform => grounded ? platform : null;
    public Vector3 Velocity { get; private set; }
    // True for a moment after a push lands (the hit reaction).
    public bool Staggered => Time.time < staggerUntil;
    public float JumpVelocity => Mathf.Sqrt(jumpHeight * -2f * gravity);

    // Finds the body's parts and adds the leg and arm swinging.
    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        // Every body, on every machine, swings its legs and arms from how it is moving.
        if (GetComponent<PlayerAnimator>() == null) gameObject.AddComponent<PlayerAnimator>();
    }

    // Owner only: set the upward speed (used by the Feather clutch item).
    public void Launch(float upwardSpeed)
    {
        if (!IsOwner) return;
        velocity.y = Mathf.Max(velocity.y, upwardSpeed);
    }

    // Moves the body straight to a place (respawns and resets).
    public void TeleportPlayer(Vector3 position, Quaternion rotation)
    {
        if (!IsOwner) return;
        bool wasEnabled = controller.enabled;
        controller.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        velocity = Vector3.zero;
        knockback = Vector3.zero;
        planar = carry = Vector3.zero;
        platform = null;
        currentInputVector = Vector2.zero;
        currentSpeed = 0;
        staggerUntil = 0;
        controller.enabled = wasEnabled;
        var networkTransform = GetComponent<Unity.Netcode.Components.NetworkTransform>();
        if (networkTransform != null && IsSpawned) networkTransform.Teleport(position, rotation, transform.localScale);
    }

    // Owner only: a push from another player. The upward part lifts the body off the ground.
    public void AddKnockback(Vector3 impulse)
    {
        if (!IsOwner) return;
        // A second push while the first is still carrying the body replaces it instead of stacking up.
        Vector3 flat = new Vector3(impulse.x, 0, impulse.z);
        knockback = Vector3.ClampMagnitude(knockback * 0.35f + flat, Mathf.Max(flat.magnitude, knockback.magnitude));
        if (impulse.y > 0) velocity.y = Mathf.Max(velocity.y, impulse.y);
        staggerUntil = Time.time + StaggerSeconds;
    }

    // Every frame: read the keys (or the AI), then move, jump, fall and ride platforms.
    private void Update()
    {
        if (!IsOwner) return;
        Vector3 start = transform.position;
        float dt = Time.deltaTime;
        FollowPlatform(dt);
        if (grounded && velocity.y < 0) velocity.y = -2f;

        bool aiDriving = ExternalInput != null && ExternalInput.IsDriving;
        // A bot's body is the host's, but the host's keys are never for it: when its AI isn't driving, it stands.
        if (!aiDriving && (GameplayInput.Blocked || GameplayInput.MovementFrozen || Team.IsBot(this)))
        {
            // No new input. On the ground the body stops; in the air it finishes the jump it was making.
            currentInputVector = Vector2.zero;
            if (grounded) planar = Vector3.zero;
            else controller.Move(planar * dt);
        }
        else
        {
            //Speed and Sprinting
            bool sprinting = aiDriving ? ExternalInput.Sprint : GameKeys.Held(GameKeys.Action.Sprint);
            float targetSpeed = sprinting ? sprintSpeed : walkSpeed;
            currentSpeed = Mathf.MoveTowards(Mathf.Max(currentSpeed, walkSpeed), targetSpeed, SpeedChangePerSecond * dt);

            //Movement
            Vector2 targetInput;
            if (aiDriving) targetInput = Vector2.ClampMagnitude(ExternalInput.MoveInput, 1f);
            else targetInput = GameKeys.Move;       // the keys chosen in Settings > Keys
            if (Staggered) targetInput *= StaggerControl;
            // Straight-line ramps: quick to start, quicker to stop, slower to change course in the air.
            bool stopping = targetInput.sqrMagnitude < currentInputVector.sqrMagnitude - 0.0001f;
            float seconds = !grounded ? AirSteerSeconds : stopping ? GroundStopSeconds : GroundStartSeconds;
            currentInputVector = Vector2.MoveTowards(currentInputVector, targetInput, dt / seconds);
            Vector3 move = transform.right * currentInputVector.x + transform.forward * currentInputVector.y;
            planar = move * currentSpeed;
            controller.Move(planar * dt);

            //Jumping (a moment after walking off an edge still counts)
            bool jump = aiDriving ? ExternalInput.Jump : GameKeys.Held(GameKeys.Action.Jump);
            if (jump && (grounded || Time.time - lastGroundedAt < CoyoteSeconds))
            {
                velocity.y = JumpVelocity;
                lastGroundedAt = -10f;
            }
        }

        //Gravity
        velocity.y += gravity * GravityScale * dt;
        ApplyKnockback();
        controller.Move(Vector3.up * velocity.y * dt);
        grounded = controller.isGrounded;
        if (grounded) lastGroundedAt = Time.time;
        TrackVelocity(start);
    }

    // Standing on a moving platform carries the body with it. Jumping keeps the platform's speed: straight up
    // lands back on it, and jumping off it throws the body the way the platform was going.
    private void FollowPlatform(float dt)
    {
        if (dt <= 0f || !controller.enabled) return;

        // First go with the platform the body was already on: it has moved this frame, the body hasn't yet.
        if (platform != null)
        {
            Vector3 delta = platform.FrameDelta;
            if (!grounded) delta.y = 0f;
            if (delta.sqrMagnitude > 0.16f)
            {
                // It skipped ahead (the shared clock caught up after a hitch). Go with it, or it would leave
                // the body standing on nothing.
                controller.enabled = false;
                transform.position += delta;
                controller.enabled = true;
            }
            else if (delta.sqrMagnitude > 0f)
            {
                carry = Vector3.ClampMagnitude(new Vector3(delta.x, 0f, delta.z) / dt, MaxCarrySpeed);
                controller.Move(delta);
            }
        }

        // Then see what is under the feet now.
        MovingPlatform under = PlatformBelow(grounded ? 0.35f : 6f);
        if (grounded)
        {
            platform = under;
            if (platform == null) carry = Vector3.zero;
        }
        else if (platform != null && under != platform) platform = null;   // cleared its edge

        // Off the platform and still in the air: keep the speed it gave, fading.
        if (platform == null && !grounded && carry.sqrMagnitude > 0.0001f)
        {
            controller.Move(carry * dt);
            carry = Vector3.MoveTowards(carry, Vector3.zero, CarryDrag * dt);
        }
    }

    // The moving platform under the feet, if there is one.
    private MovingPlatform PlatformBelow(float reach)
    {
        Vector3 origin = transform.TransformPoint(controller.center);
        float radius = controller.radius * 0.95f;
        float toFeet = Mathf.Max(0f, controller.height * 0.5f - radius);
        return Physics.SphereCast(origin, radius, Vector3.down, out var hit, toFeet + reach, ~0, QueryTriggerInteraction.Ignore)
            ? hit.collider.GetComponentInParent<MovingPlatform>() : null;
    }

    // Slides the body along after a shove. The push fades out quickly.
    private void ApplyKnockback()
    {
        if (knockback.sqrMagnitude < 0.01f) { knockback = Vector3.zero; return; }
        controller.Move(knockback * Time.deltaTime);
        float speed = knockback.magnitude;
        float loss = grounded ? speed * KnockbackGroundDrag + KnockbackGroundFriction : speed * KnockbackAirDrag;
        knockback = Vector3.MoveTowards(knockback, Vector3.zero, loss * Time.deltaTime);
    }

    // Works out how fast the body actually moved this frame.
    private void TrackVelocity(Vector3 start)
    {
        if (Time.deltaTime > 0) Velocity = (transform.position - start) / Time.deltaTime;
    }
}
