using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// Per-player gameplay for levels: right-click item use (Feather clutch, cubes and key fragments into sockets,
// weight stones onto pressure plates), taking stones back (E), holding cranks, riding moving platforms,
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

        // A possessed body is carried by platforms too: the AI is driving it.
        if (movement != null && movement.enabled && (Ghost || !GameplayInput.Blocked)) RidePlatforms();

        if (!Ghost && !GameplayInput.Blocked && movement != null && movement.enabled)
        {
            prompt = UpdateCrank();
            if (prompt == "") prompt = UpdateTakeStone();
            string itemPrompt = UpdateItemUse();
            if (prompt == "") prompt = itemPrompt;
        }
        else if (!Ghost && heldCrank >= 0) ReleaseCrank();

        if (hud != null) hud.Prompt = prompt;
    }

    // ---------------- moving platforms ----------------
    private void RidePlatforms()
    {
        if (controller == null || !controller.enabled) return;
        if (!Physics.Raycast(transform.position, Vector3.down, out var hit, 1.35f, ~0, QueryTriggerInteraction.Ignore)) return;
        var platform = hit.collider.GetComponentInParent<MovingPlatform>();
        if (platform == null) return;
        Vector3 delta = platform.FrameDelta;
        if (delta.sqrMagnitude > 0 && delta.sqrMagnitude < 1f) controller.Move(delta);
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
            return "Holding the crank… keep E pressed";
        }
        if (heldCrank >= 0) ReleaseCrank();
        return "Hold E  •  crank the bridge up";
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
            return airborne ? "Right-click  •  FEATHER CLUTCH!" : "Right-click  •  Feather (save it for a fall)";
        }

        var socket = TargetSocket();
        if (socket != null)
        {
            var course = Level1Course.Instance;
            if (course != null && course.IsSocketFilled(socket.index)) return "";
            if (item == socket.requiredItem)
            {
                if (click) InsertCubeServerRpc(socket.index);
                return "Right-click  •  place the " + HotbarItems.Name(item);
            }
            return "This socket needs the " + HotbarItems.Name(socket.requiredItem);
        }

        if (item == HotbarItems.WeightStone)
        {
            var plate = NearestPlate(stone: false);
            if (plate != null)
            {
                if (click) PlaceStoneServerRpc(plate.index);
                return "Right-click  •  set the weight stone on the plate";
            }
            return "Weight stone  •  right-click next to a pressure plate to hold it down";
        }
        if (HotbarItems.IsKeyFragment(item)) return HotbarItems.Name(item) + "  •  take it to the vault on the summit (lost if you die)";
        return "";
    }

    // ---------------- weight stones ----------------
    // The closest pressure plate in reach that does (stone = true) or doesn't (false) have a stone on it.
    private CoopPlate NearestPlate(bool stone)
    {
        var course = Level1Course.Instance;
        if (course == null || !course.IsSpawned || course.Finished) return null;
        CoopPlate nearest = null;
        float best = float.MaxValue;
        foreach (var device in course.devices)
        {
            if (!(device is CoopPlate plate) || course.HasStone(plate.index) != stone || !plate.InStoneRange(transform.position)) continue;
            float d = (plate.transform.position - transform.position).sqrMagnitude;
            if (d < best) { best = d; nearest = plate; }
        }
        return nearest;
    }

    private string UpdateTakeStone()
    {
        var plate = NearestPlate(stone: true);
        if (plate == null) return "";
        if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame) TakeStoneServerRpc(plate.index);
        return "E  •  take the weight stone";
    }

    [ServerRpc]
    private void PlaceStoneServerRpc(int device)
    {
        if (GameplayInput.IsGhost(OwnerClientId) || Level1Course.Instance == null) return;
        Level1Course.Instance.ServerPlaceStone(OwnerClientId, device, inventory);
    }

    // Players take a stone with E; the possessed-body AI takes one through AITakeStone (WeightStoneHook).
    [ServerRpc]
    private void TakeStoneServerRpc(int device)
    {
        if (Level1Course.Instance == null) return;
        Level1Course.Instance.ServerTakeStone(OwnerClientId, device, inventory);
    }

    public void AITakeStone(int device)
    {
        if (IsOwner && IsSpawned && Ghost) TakeStoneServerRpc(device);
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
        if (GameplayInput.IsGhost(OwnerClientId) || Level1Course.Instance == null || inventory == null) return;
        byte item = inventory.SelectedItem;
        if (Level1Course.Instance.ServerTryInsertCube(OwnerClientId, socket, inventory))
            Level1Course.Instance.ToastRpc(Level1Course.NameOf(OwnerClientId) + " placed the " + HotbarItems.Name(item), 3);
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
    public void TeleportOwnerRpc(Vector3 position, Quaternion rotation)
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
