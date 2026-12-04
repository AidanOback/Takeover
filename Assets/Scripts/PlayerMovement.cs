using UnityEngine;
using UnityEngine.InputSystem;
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

[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : NetworkBehaviour
{
    [Header("Movement Settings")]
    public float walkSpeed = 6f;
    public float sprintSpeed = 12f;
    public float gravity = -19.62f;
    public float jumpHeight = 1.5f;

    [Header("Momentum Settings")]
    public float movementSmoothTime = 0.1f;
    public float speedSmoothTime = 0.15f;

    [Header("Knockback")]
    public float groundKnockbackDrag = 7f;
    public float airKnockbackDrag = 1.2f;

    [Header("Input Bindings")]
    public InputActionReference moveAction;
    public InputActionReference jumpAction;
    public InputActionReference sprintAction;

    // Multiplies gravity (the Feather clutch lowers it briefly).
    public float GravityScale { get; set; } = 1f;

    private CharacterController controller;
    private Vector3 velocity;
    private Vector3 knockback;
    private bool isGrounded;

    private Vector2 currentInputVector;
    private Vector2 smoothInputVelocity;
    private float currentSpeed;
    private float speedSmoothVelocity;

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
    public float JumpVelocity => Mathf.Sqrt(jumpHeight * -2f * gravity);

    private void Awake() => controller = GetComponent<CharacterController>();

    // Owner only: set the upward speed (used by the Feather clutch item).
    public void Launch(float upwardSpeed)
    {
        if (!IsOwner) return;
        velocity.y = Mathf.Max(velocity.y, upwardSpeed);
    }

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
        currentInputVector = smoothInputVelocity = Vector2.zero;
        currentSpeed = speedSmoothVelocity = 0;
        controller.enabled = wasEnabled;
        var networkTransform = GetComponent<Unity.Netcode.Components.NetworkTransform>();
        if (networkTransform != null && IsSpawned) networkTransform.Teleport(position, rotation, transform.localScale);
    }

    // Owner only: a push from another player. The upward part lifts the body off the ground.
    public void AddKnockback(Vector3 impulse)
    {
        if (!IsOwner) return;
        knockback += new Vector3(impulse.x, 0, impulse.z);
        if (impulse.y > 0) velocity.y = Mathf.Max(velocity.y, impulse.y);
    }

    private void OnEnable() => EnableActions();

    // The input actions are one shared asset used by every player object on this machine, so they are never
    // switched off here: a teammate's body being disabled or removed (they left the game) used to take the
    // local player's controls with it.
    private void EnableActions()
    {
        if (moveAction != null && !moveAction.action.enabled) moveAction.action.Enable();
        if (jumpAction != null && !jumpAction.action.enabled) jumpAction.action.Enable();
        if (sprintAction != null && !sprintAction.action.enabled) sprintAction.action.Enable();
    }

    private void Update()
    {
        if (!IsOwner) return;
        EnableActions();
        Vector3 start = transform.position;
        float dt = Time.deltaTime;
        FollowPlatform(dt);
        if (grounded && velocity.y < 0) velocity.y = -2f;

        bool aiDriving = ExternalInput != null && ExternalInput.IsDriving;
        if (!aiDriving && (GameplayInput.Blocked || GameplayInput.MovementFrozen))
        {
            // No new input. On the ground the body stops; in the air it finishes the jump it was making.
            currentInputVector = smoothInputVelocity = Vector2.zero;
            if (grounded) planar = Vector3.zero;
            else controller.Move(planar * dt);
        }
        else
        {
            //Speed and Sprinting
            bool sprinting = aiDriving ? ExternalInput.Sprint : sprintAction != null && sprintAction.action.IsPressed();
            float targetSpeed = sprinting ? sprintSpeed : walkSpeed;
            currentSpeed = Mathf.SmoothDamp(currentSpeed, targetSpeed, ref speedSmoothVelocity, speedSmoothTime);

            //Movement
            Vector2 targetInput;
            if (aiDriving) targetInput = Vector2.ClampMagnitude(ExternalInput.MoveInput, 1f);
            else targetInput = moveAction.action.ReadValue<Vector2>();
            currentInputVector = Vector2.SmoothDamp(currentInputVector, targetInput, ref smoothInputVelocity, movementSmoothTime);
            Vector3 move = transform.right * currentInputVector.x + transform.forward * currentInputVector.y;
            planar = move * currentSpeed;
            controller.Move(planar * dt);

            //Jumping (a moment after walking off an edge still counts)
            bool jump = aiDriving ? ExternalInput.Jump : jumpAction != null && jumpAction.action.IsPressed();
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

    private MovingPlatform PlatformBelow(float reach)
    {
        Vector3 origin = transform.TransformPoint(controller.center);
        float radius = controller.radius * 0.95f;
        float toFeet = Mathf.Max(0f, controller.height * 0.5f - radius);
        return Physics.SphereCast(origin, radius, Vector3.down, out var hit, toFeet + reach, ~0, QueryTriggerInteraction.Ignore)
            ? hit.collider.GetComponentInParent<MovingPlatform>() : null;
    }

    private void ApplyKnockback()
    {
        if (knockback.sqrMagnitude < 0.0001f) { knockback = Vector3.zero; return; }
        controller.Move(knockback * Time.deltaTime);
        float drag = grounded ? groundKnockbackDrag : airKnockbackDrag;
        knockback = Vector3.MoveTowards(knockback, Vector3.zero, knockback.magnitude * drag * Time.deltaTime);
    }

    private void TrackVelocity(Vector3 start)
    {
        if (Time.deltaTime > 0) Velocity = (transform.position - start) / Time.deltaTime;
    }
}
