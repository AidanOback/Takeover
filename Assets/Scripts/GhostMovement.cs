using UnityEngine;
using UnityEngine.InputSystem;

// Flying around as a ghost while the AI has your body. Same keys as walking, plus up and down.
public class GhostMovement : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Camera ghostCamera;
    [SerializeField] private CharacterController controller;

    [Header("Movement")]
    [SerializeField] private float moveSpeed = 12f;

    [Header("Look")]
    [SerializeField] private float mouseSensitivity = 0.15f;

    private float pitch;
    private bool ghostEnabled;
    private float nextIgnoreBodies;

    // Finds the ghost's parts and starts with the ghost switched off.
    private void Awake()
    {
        if (controller == null)
            controller = GetComponent<CharacterController>();

        ghostEnabled = false;

        if (controller != null)
            controller.enabled = false;

        if (ghostCamera != null)
            ghostCamera.enabled = false;
    }

    // Every frame while you are a ghost: fly and look around.
    private void Update()
    {
        if (!ghostEnabled)
            return;

        // Refreshed now and then: a teleport re-enables a body's controller, which forgets ignored pairs.
        if (Time.unscaledTime >= nextIgnoreBodies)
            IgnoreBodies();

        if (GameplayInput.Blocked)
            return;

        HandleLook();
        HandleMovement();
    }

    // A ghost passes through bodies. Otherwise the possessed body (driven by the AI on this machine)
    // walks into its own invisible ghost and gets stuck on thin air.
    private void IgnoreBodies()
    {
        nextIgnoreBodies = Time.unscaledTime + 0.5f;
        if (controller == null || !controller.enabled)
            return;
        foreach (var body in FindObjectsByType<PlayerMovement>())
        {
            var bodyCollider = body.GetComponent<CharacterController>();
            if (bodyCollider != null && bodyCollider.enabled)
                Physics.IgnoreCollision(controller, bodyCollider, true);
        }
    }

    // Switches the ghost on or off.
    public void SetGhostEnabled(bool enabled)
    {
        ghostEnabled = enabled;

        if (controller != null)
            controller.enabled = enabled;

        if (enabled)
            IgnoreBodies();

        if (ghostCamera != null)
            ghostCamera.enabled = enabled;

        if (enabled)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    // Flies in the direction of the keys held.
    private void HandleMovement()
    {
        // The same movement keys as the body. Jump flies up; "fly down" has a key of its own.
        Vector2 keys = GameKeys.Move;
        Vector3 movement = transform.forward * keys.y + transform.right * keys.x;

        if (GameKeys.Held(GameKeys.Action.Jump))
            movement += Vector3.up;

        if (GameKeys.Held(GameKeys.Action.FlyDown))
            movement -= Vector3.up;

        movement.Normalize();

        controller.Move(
            movement * moveSpeed * Time.deltaTime
        );
    }

    // Turns the ghost's view with the mouse.
    private void HandleLook()
    {
        if (Mouse.current == null || ghostCamera == null)
            return;

        Vector2 mouseDelta = Mouse.current.delta.ReadValue();

        float yaw =
            mouseDelta.x * mouseSensitivity * GameSettings.Sensitivity;

        float lookPitch =
            mouseDelta.y * mouseSensitivity * GameSettings.Sensitivity * GameSettings.LookY;

        if (!Mathf.Approximately(ghostCamera.fieldOfView, GameSettings.Fov)) ghostCamera.fieldOfView = GameSettings.Fov;

        transform.Rotate(Vector3.up * yaw);

        pitch -= lookPitch;
        pitch = Mathf.Clamp(pitch, -89f, 89f);

        ghostCamera.transform.localRotation =
            Quaternion.Euler(pitch, 0f, 0f);
    }
}
