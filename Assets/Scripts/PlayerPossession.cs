using Unity.Netcode;
using UnityEngine;

// Switches your own player between normal play and ghost mode when the AI takes or returns your body.
public class PlayerPossession : NetworkBehaviour
{
    [Header("Ghost")]
    [SerializeField] private GhostMovement ghostMovement;
    [SerializeField] private Transform ghostRig;

    [Header("Normal Player")]
    [SerializeField] private Camera normalPlayerCamera;

    [Tooltip("Put your normal movement/look scripts here.")]
    [SerializeField] private Behaviour[] disableWhileGhost;

    [Header("Ghost Spawn")]
    [SerializeField] private Vector3 ghostSpawnOffset =
        new Vector3(0f, 1.5f, -1f);

    private PossessionManager manager;

    private Transform originalGhostParent;

    private bool isGhost;

    // Every frame: make sure we are listening to the possession manager, which can appear after the player does.
    private void Update()
    {
        // The possession manager is spawned by the host when the game starts, which can be after this player.
        if (IsSpawned && manager != PossessionManager.Instance) Bind();
        if (manager == null) return;
        if (TutorialCourse.Instance == null && GhostPuzzleManager.Instance == null && Team.IsMine(this) && isGhost && !GameplayInput.Blocked &&
            UnityEngine.InputSystem.Keyboard.current != null &&
            UnityEngine.InputSystem.Keyboard.current.fKey.wasPressedThisFrame)
            manager.FinishGhostTaskRpc();
    }

    // Runs when the player appears on the network: remember where the ghost camera normally sits.
    public override void OnNetworkSpawn()
    {
        if (ghostRig != null)
            originalGhostParent = ghostRig.parent;

        if (ghostMovement != null)
            ghostMovement.SetGhostEnabled(false);

        manager = null;
        Bind();
    }

    // Listen to the current possession manager (and stop listening to an old one).
    private void Bind()
    {
        Unbind();
        manager = PossessionManager.Instance;
        if (manager == null) return;
        manager.Phase.OnValueChanged += OnPossessionPhaseChanged;
        manager.PossessedClientId.OnValueChanged += OnPossessedPlayerChanged;
        CheckPossessionState();
    }

    // Stops listening to the possession manager.
    private void Unbind()
    {
        if (manager != null)
        {
            manager.Phase.OnValueChanged -= OnPossessionPhaseChanged;
            manager.PossessedClientId.OnValueChanged -= OnPossessedPlayerChanged;
        }
        manager = null;
    }

    public override void OnNetworkDespawn() => Unbind();

    // The possession moved to a new stage (countdown, possessed, over).
    private void OnPossessionPhaseChanged(
        PossessionManager.PossessionPhase previous,
        PossessionManager.PossessionPhase current)
    {
        CheckPossessionState();
    }

    // The possessed player changed.
    private void OnPossessedPlayerChanged(
        ulong previous,
        ulong current)
    {
        CheckPossessionState();
    }

    // Works out whether this player should be a ghost right now, and switches if needed.
    private void CheckPossessionState()
    {
        // Only control ghost mode for THIS computer's player.
        if (!Team.IsMine(this) || manager == null)
            return;

        bool shouldBeGhost =
            manager.Phase.Value == PossessionManager.PossessionPhase.Active &&
            manager.PossessedClientId.Value == OwnerClientId;

        if (shouldBeGhost && !isGhost)
        {
            EnterGhostMode();
        }
        else if (!shouldBeGhost && isGhost)
        {
            ExitGhostMode();
        }
    }

    // Become a ghost: the camera lifts out of the body and you fly it around.
    private void EnterGhostMode()
    {
        if (FaceEditor.IsOpen)
            foreach (var station in FindObjectsByType<FaceCustomizationStation>()) station.DoneEditing();
        isGhost = true;

        Debug.Log("YOU HAVE BEEN POSSESSED.");

        // Place ghost where body currently is.
        ghostRig.position =
            transform.TransformPoint(ghostSpawnOffset);

        ghostRig.rotation =
            Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

        // Detach so later the body can move independently.
        ghostRig.SetParent(null, true);

        SetNormalControls(false);

        if (normalPlayerCamera != null)
            normalPlayerCamera.gameObject.SetActive(false);

        ghostMovement.SetGhostEnabled(true);
    }

    // Back in the body: the camera returns and normal controls come back.
    private void ExitGhostMode()
    {
        isGhost = false;

        ghostMovement.SetGhostEnabled(false);

        // Put ghost object back underneath player.
        ghostRig.SetParent(originalGhostParent, true);

        ghostRig.localPosition = Vector3.zero;
        ghostRig.localRotation = Quaternion.identity;

        if (normalPlayerCamera != null)
            normalPlayerCamera.gameObject.SetActive(true);

        SetNormalControls(true);
    }

    // Switches walking and looking on or off.
    private void SetNormalControls(bool enabled)
    {
        // With an AI brain on the body, movement stays on and the AI drives it instead of the keyboard.
        bool aiDrivesBody = GetComponent<PossessedBodyAI>() != null;
        foreach (Behaviour component in disableWhileGhost)
        {
            if (component == null || (aiDrivesBody && component is PlayerMovement))
                continue;
            component.enabled = enabled;
        }
    }
}
