using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using UnityEngine.Rendering;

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

    private void Awake()
    {
        playerCamera = GetComponent<Camera>();
        audioListener = GetComponent<AudioListener>();
    }

    public override void OnNetworkSpawn()
    {
        if (!IsOwner)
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

    public override void OnNetworkDespawn()
    {
        SetFirstPersonBodyHidden(false);
        bodyRenderers = null;
        originalShadowModes = null;
    }

    private void SetFirstPersonBodyHidden(bool hidden)
    {
        if (bodyRenderers == null) return;
        for (int i = 0; i < bodyRenderers.Length; i++)
            if (bodyRenderers[i] != null)
                bodyRenderers[i].shadowCastingMode = hidden ? ShadowCastingMode.ShadowsOnly : originalShadowModes[i];
    }

    private void OnEnable()
    {
        SetFirstPersonBodyHidden(true);
        if (lookAction != null)
        {
            lookAction.action.Enable();
        }
    }

    private void OnDisable()
    {
        // The detached ghost camera can see the body again.
        SetFirstPersonBodyHidden(false);
        // The look action is shared by every player object on this machine, so it is left on: switching it
        // off here (a teammate's body being removed) would freeze the local player's camera too.
    }

    private void Start()
    {
        if (IsOwner)
        {
            LockCursor();
        }
    }

    private void Update()
    {
        if (!IsOwner)
            return;

        if (!canLook || GameplayInput.Blocked || GameplayInput.LookFrozen)
            return;

        if (!lookAction.action.enabled) lookAction.action.Enable();
        Vector2 lookInput = lookAction.action.ReadValue<Vector2>();

        float mouseX = lookInput.x * mouseSensitivity;
        float mouseY = lookInput.y * mouseSensitivity;

        xRotation -= mouseY;
        xRotation = Mathf.Clamp(xRotation, -90f, 90f);

        transform.localRotation =
            Quaternion.Euler(xRotation, 0f, 0f);

        playerBody.Rotate(
            Vector3.up * mouseX
        );
    }

    //Face Editor

    public void SetLookEnabled(bool enabled)
    {
        if (!IsOwner)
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

    private void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    private void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
