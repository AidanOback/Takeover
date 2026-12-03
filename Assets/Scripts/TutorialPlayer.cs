using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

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
    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        ghost = GetComponentInChildren<GhostMovement>(true);
        if (ghost != null) ghostView = ghost.GetComponentInChildren<Camera>(true);
    }
    public override void OnNetworkSpawn()
    {
        if (!IsOwner) return;
        SceneManager.activeSceneChanged += OnSceneChanged;
        placement = StartCoroutine(PlaceForScene());
    }
    public override void OnNetworkDespawn()
    {
        SceneManager.activeSceneChanged -= OnSceneChanged;
        if (placement != null) StopCoroutine(placement);
    }
    private void OnSceneChanged(Scene oldScene, Scene newScene)
    {
        if (!IsOwner) return;
        if (placement != null) StopCoroutine(placement);
        placement = StartCoroutine(PlaceForScene());
    }
    private IEnumerator PlaceForScene()
    {
        yield return null;
        yield return null;
        if (!IsSpawned || !IsOwner) yield break;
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
    private void Update()
    {
        if (!IsOwner || !IsSpawned) return;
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
            if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame)
                UseGhostSwitch();
        }
        else if (transform.position.y < course.fallResetY)
            movement.TeleportPlayer(course.SpawnPosition(OwnerClientId, HasCheckpoint.Value), course.startSpawn.rotation);
    }
    public bool CanUseGhostSwitch
    {
        get
        {
            var course = TutorialCourse.Instance;
            if (!IsOwner || !IsSpawned || GameplayInput.Blocked || course == null || !course.IsSpawned ||
                !course.PossessionTriggered.Value || course.PathRevealed.Value || !GameplayInput.IsGhost(OwnerClientId) ||
                ghostView == null || !ghostView.isActiveAndEnabled) return false;
            return Physics.Raycast(ghostView.transform.position, ghostView.transform.forward, out var hit,
                TutorialCourse.SwitchUseDistance, ~0, QueryTriggerInteraction.Ignore) && hit.collider == course.ghostSwitch;
        }
    }
    public void UseGhostSwitch()
    {
        if (!CanUseGhostSwitch) return;
        GhostLocation.Value = ghostView.transform.position;
        TutorialCourse.Instance.PressGhostSwitchRpc(ghostView.transform.position, ghostView.transform.forward);
    }
}
