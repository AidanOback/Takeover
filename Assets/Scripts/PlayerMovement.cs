using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;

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

    [Header("Input Bindings")]
    public InputActionReference moveAction;
    public InputActionReference jumpAction;
    public InputActionReference sprintAction;

    // Multiplies gravity (the Feather clutch lowers it briefly).
    public float GravityScale { get; set; } = 1f;

    private CharacterController controller;
    private Vector3 velocity;
    private bool isGrounded;

    private Vector2 currentInputVector;
    private Vector2 smoothInputVelocity;
    private float currentSpeed;
    private float speedSmoothVelocity;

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
        currentInputVector = smoothInputVelocity = Vector2.zero;
        currentSpeed = speedSmoothVelocity = 0;
        controller.enabled = wasEnabled;
        var networkTransform = GetComponent<Unity.Netcode.Components.NetworkTransform>();
        if (networkTransform != null && IsSpawned) networkTransform.Teleport(position, rotation, transform.localScale);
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
        if (GameplayInput.Blocked)
        {
            currentInputVector = Vector2.zero;
            if (controller.isGrounded && velocity.y < 0) velocity.y = -2f;
            velocity.y += gravity * GravityScale * Time.deltaTime;
            controller.Move(Vector3.up * velocity.y * Time.deltaTime);
            return;
        }

        //Ground Check
        isGrounded = controller.isGrounded;
        if (isGrounded && velocity.y < 0) velocity.y = -2f; 

        //Speed and Sprinting
        float targetSpeed = walkSpeed;
        if (sprintAction != null && sprintAction.action.IsPressed()) targetSpeed = sprintSpeed;
        currentSpeed = Mathf.SmoothDamp(currentSpeed, targetSpeed, ref speedSmoothVelocity, speedSmoothTime);

        //Movement
        Vector2 targetInput = moveAction.action.ReadValue<Vector2>();
        currentInputVector = Vector2.SmoothDamp(currentInputVector, targetInput, ref smoothInputVelocity, movementSmoothTime);
        Vector3 move = transform.right * currentInputVector.x + transform.forward * currentInputVector.y;
        controller.Move(move * currentSpeed * Time.deltaTime);

        //Jumping
        if (jumpAction != null && jumpAction.action.IsPressed() && isGrounded)
        {
            velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
        }

        //Gravity
        velocity.y += gravity * GravityScale * Time.deltaTime;
        controller.Move(velocity * Time.deltaTime);
    }
}
