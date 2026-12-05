using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using UnityEngine.Rendering;

// Looking around with the mouse in first person. Only runs for your own player.
public class PlayerLook : NetworkBehaviour
{
    [Header("Look Settings")]
    public float mouseSensitivity = 0.2f;
    public Transform playerBody;

    [Header("Input Bindings")]
    public InputActionReference lookAction;

    private float xRotation = 0f;
    private Camera playerCamera;
    private AudioListener audioListener;

    private bool canLook = true;
    private Renderer[] bodyRenderers;
    private ShadowCastingMode[] originalShadowModes;

    // Finds the camera and the ears.
    private void Awake()
    {
        playerCamera = GetComponent<Camera>();
        audioListener = GetComponent<AudioListener>();
    }

    // Runs when the player appears on the network. Other players' cameras are switched off on this machine.
    public override void OnNetworkSpawn()
    {
        // Somebody else's body, or a bot's: nobody on this computer looks out of it.
        if (!Team.IsMine(this))
        {
            playerCamera.enabled = false;
            audioListener.enabled = false;
        }
        else
        {
            bodyRenderers = GetComponentInParent<NetworkObject>().GetComponentsInChildren<Renderer>(true);
            originalShadowModes = new ShadowCastingMode[bodyRenderers.Length];
            for (int i = 0; i < bodyRenderers.Length; i++) originalShadowModes[i] = bodyRenderers[i].shadowCastingMode;
            SetFirstPersonBodyHidden(true);
        }
    }

    // Shows the body again when the player leaves the network.
    public override void OnNetworkDespawn()
    {
        SetFirstPersonBodyHidden(false);
        bodyRenderers = null;
        originalShadowModes = null;
    }

    // Hides your own body from your own camera, so you do not see the inside of your head.
    private void SetFirstPersonBodyHidden(bool hidden)
    {
        if (bodyRenderers == null) return;
        for (int i = 0; i < bodyRenderers.Length; i++)
            if (bodyRenderers[i] != null)
                bodyRenderers[i].shadowCastingMode = hidden ? ShadowCastingMode.ShadowsOnly : originalShadowModes[i];
    }

    // Looking is switched on.
    private void OnEnable()
    {
        SetFirstPersonBodyHidden(true);
        if (lookAction != null)
        {
            lookAction.action.Enable();
        }
    }

    // Looking is switched off (you became a ghost, or a menu is open).
    private void OnDisable()
    {
        // The detached ghost camera can see the body again.
        SetFirstPersonBodyHidden(false);
        // The look action is shared by every player object on this machine, so it is left on: switching it
        // off here (a teammate's body being removed) would freeze the local player's camera too.
    }

    // Captures the mouse when the game starts.
    private void Start()
    {
        if (Team.IsMine(this))
        {
            LockCursor();
        }
    }

    // Every frame: turn the body left and right and tilt the camera up and down with the mouse.
    private void Update()
    {
        if (!Team.IsMine(this))
            return;

        if (!canLook || GameplayInput.Blocked || GameplayInput.LookFrozen)
            return;

        if (!lookAction.action.enabled) lookAction.action.Enable();
        Vector2 lookInput = lookAction.action.ReadValue<Vector2>();

        float mouseX = lookInput.x * mouseSensitivity * GameSettings.Sensitivity;
        float mouseY = lookInput.y * mouseSensitivity * GameSettings.Sensitivity * GameSettings.LookY;
        if (playerCamera != null && !Mathf.Approximately(playerCamera.fieldOfView, GameSettings.Fov)) playerCamera.fieldOfView = GameSettings.Fov;

        xRotation -= mouseY;
        xRotation = Mathf.Clamp(xRotation, -90f, 90f);

        transform.localRotation =
            Quaternion.Euler(xRotation, 0f, 0f);

        playerBody.Rotate(
            Vector3.up * mouseX
        );
    }

    //Face Editor

    // Switches mouse-look on or off and frees or captures the mouse to match.
    public void SetLookEnabled(bool enabled)
    {
        if (!Team.IsMine(this))
            return;

        canLook = enabled;

        if (enabled)
        {
            LockCursor();
        }
        else
        {
            UnlockCursor();
        }
    }

    // Captures the mouse for looking around.
    private void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    // Frees the mouse for menus.
    private void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
