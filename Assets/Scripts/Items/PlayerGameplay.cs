using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// Per-player gameplay for levels: right-click item use (Feather clutch, cubes into sockets), holding cranks,
// server-driven respawn teleports, and the ghost-puzzle requests.
[RequireComponent(typeof(PlayerMovement))]
public sealed class PlayerGameplay : NetworkBehaviour
{
    public const float FeatherLaunchSpeed = 10.5f;
    public const float FeatherSlowFallSeconds = 1.4f;
    public const float FeatherGravityScale = 0.33f;

    private PlayerMovement movement;
    private CharacterController controller;
    private HotbarInventory inventory;
    private Camera view;
    private int heldCrank = -1;
    private float nextHoldResend;
    private float slowFallUntil, launchedAt;
    private float nextFeather;

    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        controller = GetComponent<CharacterController>();
        inventory = GetComponent<HotbarInventory>();
    }

    public override void OnNetworkSpawn()
    {
        if (IsOwner) view = GetComponentInChildren<PlayerLook>(true)?.GetComponent<Camera>();
    }

    private bool Ghost => GameplayInput.IsGhost(OwnerClientId);

    private void Update()
    {
        if (!IsOwner || !IsSpawned) return;
        var hud = LevelHUD.Instance;
        string prompt = "";

        // Slow fall after a feather clutch.
        if (slowFallUntil > 0 && controller != null && controller.isGrounded && Time.time - launchedAt > 0.25f) slowFallUntil = 0;
        if (movement != null) movement.GravityScale = Time.time < slowFallUntil ? FeatherGravityScale : 1f;

        if (!Ghost && !GameplayInput.Blocked && movement != null && movement.enabled)
        {
            prompt = UpdateCrank();
            string itemPrompt = UpdateItemUse();
            if (prompt == "") prompt = itemPrompt;
        }
        else if (!Ghost && heldCrank >= 0) ReleaseCrank();

        if (hud != null) hud.Prompt = prompt;
    }

    // ---------------- cranks ----------------
    private string UpdateCrank()
    {
        var course = Level1Course.Instance;
        if (course == null || !course.IsSpawned || course.Finished) { if (heldCrank >= 0) ReleaseCrank(); return ""; }
        CoopCrank nearest = null;
        float best = float.MaxValue;
        foreach (var device in course.devices)
        {
            if (!(device is CoopCrank crank) || !crank.InRange(transform.position)) continue;
            float d = (crank.transform.position - transform.position).sqrMagnitude;
            if (d < best) { best = d; nearest = crank; }
        }
        bool pressing = Keyboard.current != null && Keyboard.current.eKey.isPressed;
        if (nearest == null) { if (heldCrank >= 0) ReleaseCrank(); return ""; }
        if (pressing)
        {
            if (heldCrank != nearest.index || Time.time >= nextHoldResend)
            {
                if (heldCrank >= 0 && heldCrank != nearest.index) SetCrankHoldServerRpc(heldCrank, false);
                heldCrank = nearest.index;
                nextHoldResend = Time.time + 0.5f;
                SetCrankHoldServerRpc(heldCrank, true);
            }
            return "";
        }
        if (heldCrank >= 0) ReleaseCrank();
        return "Hold E";
    }

    private void ReleaseCrank()
    {
        if (heldCrank >= 0 && IsSpawned) SetCrankHoldServerRpc(heldCrank, false);
        heldCrank = -1;
    }

    [ServerRpc]
    private void SetCrankHoldServerRpc(int device, bool hold)
    {
        // A possessed body is driven by the AI, not by its (ghost) owner.
        if (GameplayInput.IsGhost(OwnerClientId)) return;
        if (Level1Course.Instance != null) Level1Course.Instance.ServerSetCrankHold(OwnerClientId, device, hold);
    }

    // The possessed-body AI (it runs on this body's owner) holds or lets go of a crank.
    public void AISetCrankHold(int device, bool hold)
    {
        if (IsOwner && IsSpawned) AICrankHoldServerRpc(device, hold);
    }

    [ServerRpc]
    private void AICrankHoldServerRpc(int device, bool hold)
    {
        // Only a possessed body is held by the AI. Letting go is always allowed.
        if (hold && !GameplayInput.IsGhost(OwnerClientId)) return;
        if (Level1Course.Instance != null) Level1Course.Instance.ServerSetCrankHold(OwnerClientId, device, hold);
    }

    // ---------------- right-click item use ----------------
    private string UpdateItemUse()
    {
        if (inventory == null) return "";
        byte item = inventory.SelectedItem;
        bool click = Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;

        if (item == HotbarItems.Feather)
        {
            bool airborne = controller != null && !controller.isGrounded;
            if (click && Time.time >= nextFeather) UseFeather();
            return airborne ? "Right-click!" : "";
        }

        var socket = TargetSocket();
        if (socket != null)
        {
            var course = Level1Course.Instance;
            if (course != null && course.IsSocketFilled(socket.index)) return "";
            if (item == socket.requiredItem)
            {
                if (click) InsertCubeServerRpc(socket.index);
                return "Right-click";
            }
            return "";
        }
        return "";
    }

    private CubeSocket TargetSocket()
    {
        if (view == null || Level1Course.Instance == null) return null;
        if (!Physics.Raycast(view.transform.position, view.transform.forward, out var hit, CubeSocket.UseRange, ~0, QueryTriggerInteraction.Ignore))
            return null;
        return hit.collider.GetComponentInParent<CubeSocket>();
    }

    [ServerRpc]
    private void InsertCubeServerRpc(int socket)
    {
        if (GameplayInput.IsGhost(OwnerClientId) || Level1Course.Instance == null) return;
        Level1Course.Instance.ServerTryInsertCube(OwnerClientId, socket, inventory);
    }

    private void UseFeather()
    {
        nextFeather = Time.time + 0.5f;
        ApplyFeatherLocally();
        UseFeatherServerRpc();
    }

    private void ApplyFeatherLocally()
    {
        if (movement != null) movement.Launch(FeatherLaunchSpeed);
        launchedAt = Time.time;
        slowFallUntil = Time.time + FeatherSlowFallSeconds;
        Sfx.Play(Sfx.Id.Whoosh, transform.position, 1f);
        RuntimeArt.Burst(transform.position + Vector3.down * 0.9f, new Color(0.85f, 0.95f, 1f), 30, 4f, 0.18f, 1f, 0.3f);
        if (LevelHUD.Instance != null) LevelHUD.Instance.Flash(new Color(0.8f, 0.95f, 1f, 0.35f));
    }

    [ServerRpc]
    private void UseFeatherServerRpc()
    {
        if (GameplayInput.IsGhost(OwnerClientId) || inventory == null || inventory.SelectedItem != HotbarItems.Feather) return;
        inventory.Slots[inventory.SelectedSlot.Value] = HotbarItems.Empty;
        FeatherFxRpc(transform.position);
    }

    [Rpc(SendTo.NotOwner)]
    private void FeatherFxRpc(Vector3 position)
    {
        Sfx.Play(Sfx.Id.Whoosh, position, 1f);
        RuntimeArt.Burst(position + Vector3.down * 0.9f, new Color(0.85f, 0.95f, 1f), 30, 4f, 0.18f, 1f, 0.3f);
    }

    // ---------------- respawn ----------------
    [Rpc(SendTo.Owner)]
    public void TeleportOwnerRpc(Vector3 position, Quaternion rotation) => TeleportHere(position, rotation);

    // The AI was driving this body and it fell. A possessed body never dies: it goes back to the last solid
    // floor the AI stood on, or to `fallback` (the checkpoint) if it has none.
    [Rpc(SendTo.Owner)]
    public void RescueOwnerRpc(Vector3 fallback, Quaternion fallbackRotation)
    {
        var ai = GetComponent<PossessedBodyAI>();
        if (ai != null && ai.HasSafeSpot) TeleportHere(ai.SafeSpot, transform.rotation);
        else TeleportHere(fallback, fallbackRotation);
    }

    private void TeleportHere(Vector3 position, Quaternion rotation)
    {
        slowFallUntil = 0;
        if (movement != null) { movement.GravityScale = 1f; movement.TeleportPlayer(position, rotation); }
        ReleaseCrank();
        // If the AI is driving this body, it starts over from the new spot.
        var ai = GetComponent<PossessedBodyAI>();
        if (ai != null) ai.OnRespawned();
    }

    // ---------------- ghost puzzles (sent by GhostPuzzleView on the ghost's computer) ----------------
    public void ReportPuzzlePoint(int index, Vector3 ghostPosition) => ReachPuzzlePointServerRpc(index, ghostPosition);
    public void ReportPuzzleSwitch(int index, Vector3 eye, Vector3 forward) => PressPuzzleSwitchServerRpc(index, eye, forward);

    [ServerRpc]
    private void ReachPuzzlePointServerRpc(int index, Vector3 ghostPosition)
    {
        if (GhostPuzzleManager.Instance != null) GhostPuzzleManager.Instance.ServerReach(OwnerClientId, index, ghostPosition);
    }

    [ServerRpc]
    private void PressPuzzleSwitchServerRpc(int index, Vector3 eye, Vector3 forward)
    {
        if (GhostPuzzleManager.Instance != null) GhostPuzzleManager.Instance.ServerPressSwitch(OwnerClientId, index, eye, forward);
    }
}
