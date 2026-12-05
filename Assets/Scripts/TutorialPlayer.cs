using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// The tutorial's part of a player: puts you at the right spot in each scene and handles the ghost switch.
public sealed class TutorialPlayer : NetworkBehaviour
{
    public readonly NetworkVariable<bool> HasCheckpoint = new NetworkVariable<bool>(false);
    public readonly NetworkVariable<bool> Grounded = new NetworkVariable<bool>(false,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    public readonly NetworkVariable<Vector3> GhostLocation = new NetworkVariable<Vector3>(Vector3.zero,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    public bool ShowCompletionOnNextScene { get; set; }
    private GhostMovement ghost;
    private Camera ghostView;
    private PlayerMovement movement;
    private float nextGhostReport;
    private Coroutine placement;
    // Finds the body's parts.
    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        ghost = GetComponentInChildren<GhostMovement>(true);
        if (ghost != null) ghostView = ghost.GetComponentInChildren<Camera>(true);
    }
    // Runs when your own player appears on the network: start listening for scene changes.
    public override void OnNetworkSpawn()
    {
        // (A bot is put in its place by the level that spawned it.)
        if (!Team.IsMine(this)) return;
        SceneManager.activeSceneChanged += OnSceneChanged;
        placement = StartCoroutine(PlaceForScene());
    }
    // Stops listening when the player leaves the network.
    public override void OnNetworkDespawn()
    {
        SceneManager.activeSceneChanged -= OnSceneChanged;
        if (placement != null) StopCoroutine(placement);
    }
    // A new scene opened: move to the right starting spot.
    private void OnSceneChanged(Scene oldScene, Scene newScene)
    {
        if (!Team.IsMine(this)) return;
        if (placement != null) StopCoroutine(placement);
        placement = StartCoroutine(PlaceForScene());
    }
    // Waits a moment for the scene to settle, then puts the player on its spawn point.
    private IEnumerator PlaceForScene()
    {
        yield return null;
        yield return null;
        if (!IsSpawned || !Team.IsMine(this)) yield break;
        var course = TutorialCourse.Instance;
        if (course != null)
            movement.TeleportPlayer(course.SpawnPosition(OwnerClientId, HasCheckpoint.Value), course.startSpawn.rotation);
        else
        {
            var spawn = GameObject.Find("SpawnPoint" + (OwnerClientId % 8 + 1));
            if (spawn != null) movement.TeleportPlayer(spawn.transform.position, spawn.transform.rotation);
            if (ShowCompletionOnNextScene)
            {
                ShowCompletionOnNextScene = false;
                new GameObject("Tutorial finished message").AddComponent<TutorialFinishedMessage>();
            }
        }
        placement = null;
    }
    // Every frame, for your own player: tell the host whether you are on the ground, and handle the ghost switch key.
    private void Update()
    {
        if (!Team.IsMine(this) || !IsSpawned) return;
        var course = TutorialCourse.Instance;
        if (course == null) return;
        Grounded.Value = GetComponent<CharacterController>().isGrounded;
        if (GameplayInput.IsGhost(OwnerClientId))
        {
            if (ghostView != null && Time.unscaledTime >= nextGhostReport)
            {
                nextGhostReport = Time.unscaledTime + 0.05f;
                GhostLocation.Value = ghostView.transform.position;
            }
            if (GameKeys.Pressed(GameKeys.Action.Use) && !GameplayInput.Blocked)
                UseGhostSwitch();
        }
        // Also while possessed: the AI drives the body and can fall too.
        if (transform.position.y < course.fallResetY)
            movement.TeleportPlayer(course.SpawnPosition(OwnerClientId, HasCheckpoint.Value), course.startSpawn.rotation);
    }
    public bool CanUseGhostSwitch
    {
        get
        {
            var course = TutorialCourse.Instance;
            if (!Team.IsMine(this) || !IsSpawned || GameplayInput.Blocked || course == null || !course.IsSpawned ||
                !GameplayInput.IsGhost(OwnerClientId) || ghostView == null || !ghostView.isActiveAndEnabled) return false;
            return course.AimsAtSwitch(ghostView.transform.position, ghostView.transform.forward);
        }
    }

    private float nextSwitchHint;
    // Presses the tutorial's ghost switch if you are a ghost and looking at it.
    public void UseGhostSwitch()
    {
        var course = TutorialCourse.Instance;
        if (course == null || ghostView == null || !GameplayInput.IsGhost(OwnerClientId)) return;
        if (!CanUseGhostSwitch)
        {
            // Say why instead of silently ignoring the key.
            if (Time.unscaledTime < nextSwitchHint || course.ghostSwitch == null) return;
            nextSwitchHint = Time.unscaledTime + 1f;
            float distance = Vector3.Distance(ghostView.transform.position, course.ghostSwitch.ClosestPoint(ghostView.transform.position));
            GameMessageHUD.Show(distance > TutorialCourse.SwitchUseDistance
                ? "Too far away. Fly to the green switch by the exit (follow the purple beam)."
                : "Look at the switch, then press " + GameKeys.Name(GameKeys.Action.Use) + ".", 2f);
            return;
        }
        GhostLocation.Value = ghostView.transform.position;
        course.PressGhostSwitchRpc(ghostView.transform.position, ghostView.transform.forward);
    }
}
