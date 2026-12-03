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

    public IBodyInputSource ExternalInput { get; set; }
    public bool IsGrounded => controller != null && controller.isGrounded;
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

    private void OnEnable()
    {
        if (moveAction != null) moveAction.action.Enable();
        if (jumpAction != null) jumpAction.action.Enable();
        if (sprintAction != null) sprintAction.action.Enable();
    }

    private void OnDisable()
    {
        if (moveAction != null) moveAction.action.Disable();
        if (jumpAction != null) jumpAction.action.Disable();
        if (sprintAction != null) sprintAction.action.Disable();
    }

    private void Update()
    {
        if (!IsOwner) return;
        Vector3 start = transform.position;
        bool aiDriving = ExternalInput != null && ExternalInput.IsDriving;
        if (!aiDriving && (GameplayInput.Blocked || GameplayInput.MovementFrozen))
        {
            currentInputVector = Vector2.zero;
            if (controller.isGrounded && velocity.y < 0) velocity.y = -2f;
            velocity.y += gravity * GravityScale * Time.deltaTime;
            ApplyKnockback();
            controller.Move(Vector3.up * velocity.y * Time.deltaTime);
            TrackVelocity(start);
            return;
        }

        //Ground Check
        isGrounded = controller.isGrounded;
        if (isGrounded && velocity.y < 0) velocity.y = -2f;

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
        controller.Move(move * currentSpeed * Time.deltaTime);

        //Jumping
        bool jump = aiDriving ? ExternalInput.Jump : jumpAction != null && jumpAction.action.IsPressed();
        if (jump && isGrounded)
        {
            velocity.y = JumpVelocity;
        }

        //Gravity
        velocity.y += gravity * GravityScale * Time.deltaTime;
        ApplyKnockback();
        controller.Move(velocity * Time.deltaTime);
        TrackVelocity(start);
    }

    private void ApplyKnockback()
    {
        if (knockback.sqrMagnitude < 0.0001f) { knockback = Vector3.zero; return; }
        controller.Move(knockback * Time.deltaTime);
        float drag = controller.isGrounded ? groundKnockbackDrag : airKnockbackDrag;
        knockback = Vector3.MoveTowards(knockback, Vector3.zero, knockback.magnitude * drag * Time.deltaTime);
    }

    private void TrackVelocity(Vector3 start)
    {
        if (Time.deltaTime > 0) Velocity = (transform.position - start) / Time.deltaTime;
    }
}
