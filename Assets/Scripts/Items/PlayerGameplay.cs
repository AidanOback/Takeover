using Unity.Netcode;
using UnityEngine;

// Per-player gameplay for levels: right-click item use (Feather clutch, cubes and key fragments into sockets,
// weight stones onto pressure plates), taking stones back (E), holding cranks,
// server-driven respawn teleports, the ghost-puzzle requests, and telling a bot to follow or wait.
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

    // Finds the other parts of the player.
    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        controller = GetComponent<CharacterController>();
        inventory = GetComponent<HotbarInventory>();
    }

    // Runs when the player appears on the network. Your own player remembers its camera.
    public override void OnNetworkSpawn()
    {
        if (Team.IsMine(this)) view = GetComponentInChildren<PlayerLook>(true)?.GetComponent<Camera>();
    }

    // Who this body is to the game: its player's client id, or a bot's own id.
    private ulong Me => Team.IdOf(this);
    private bool Ghost => GameplayInput.IsGhost(Me);

    // Every frame, for your own player: check what you can use here (crank, socket, stone, bot) and show the hint for it.
    private void Update()
    {
        if (!Team.IsMine(this) || !IsSpawned) return;
        var hud = LevelHUD.Instance;
        string prompt = "";

        // Slow fall after a feather clutch.
        if (slowFallUntil > 0 && controller != null && controller.isGrounded && Time.time - launchedAt > 0.25f) slowFallUntil = 0;
        if (movement != null) movement.GravityScale = Time.time < slowFallUntil ? FeatherGravityScale : 1f;

        if (!Ghost && !GameplayInput.Blocked && movement != null && movement.enabled)
        {
            prompt = UpdateCrank();
            if (prompt == "") prompt = UpdateTakeStone();
            string itemPrompt = UpdateItemUse();
            if (prompt == "") prompt = itemPrompt;
            string botPrompt = UpdateBotCommand();
            if (prompt == "") prompt = botPrompt;
            string accusePrompt = UpdateAccuse();
            if (accusePrompt != "") prompt = prompt == "" ? accusePrompt : prompt + "      " + accusePrompt;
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
        bool pressing = GameKeys.Held(GameKeys.Action.Use);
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
        return "Hold " + GameKeys.Name(GameKeys.Action.Use);
    }

    // Lets go of the crank you are holding.
    private void ReleaseCrank()
    {
        if (heldCrank >= 0 && IsSpawned) SetCrankHoldServerRpc(heldCrank, false);
        heldCrank = -1;
    }

    // Asks the host to grab or let go of a crank.
    [ServerRpc]
    private void SetCrankHoldServerRpc(int device, bool hold)
    {
        // A possessed body is driven by the AI, not by its (ghost) owner.
        if (GameplayInput.IsGhost(Me)) return;
        if (Level1Course.Instance != null) Level1Course.Instance.ServerSetCrankHold(Me, device, hold);
    }

    // The AI (it runs on this body's owner) holds or lets go of a crank: a possessed body's, or a bot's.
    public void AISetCrankHold(int device, bool hold)
    {
        if (IsOwner && IsSpawned) AICrankHoldServerRpc(device, hold);
    }

    // The same request, but for a body the AI is driving.
    [ServerRpc]
    private void AICrankHoldServerRpc(int device, bool hold)
    {
        // Only a possessed body or a bot is held by the AI. Letting go is always allowed.
        if (hold && !GameplayInput.IsGhost(Me) && !Team.IsBot(this)) return;
        if (Level1Course.Instance != null) Level1Course.Instance.ServerSetCrankHold(Me, device, hold);
    }

    // ---------------- right-click item use ----------------
    private string UpdateItemUse()
    {
        if (inventory == null) return "";
        byte item = inventory.SelectedItem;
        bool click = GameKeys.Pressed(GameKeys.Action.UseItem);

        if (item == HotbarItems.Feather)
        {
            bool airborne = controller != null && !controller.isGrounded;
            if (click && Time.time >= nextFeather) UseFeather();
            return airborne ? GameKeys.Name(GameKeys.Action.UseItem) + "!" : "";
        }

        var socket = TargetSocket();
        if (socket != null)
        {
            var course = Level1Course.Instance;
            if (course != null && course.IsSocketFilled(socket.index)) return "";
            if (item == socket.requiredItem)
            {
                if (click) InsertCubeServerRpc(socket.index);
                return GameKeys.Name(GameKeys.Action.UseItem);
            }
            return "";
        }

        if (item == HotbarItems.WeightStone)
        {
            var plate = NearestPlate(stone: false);
            if (plate != null)
            {
                if (click) PlaceStoneServerRpc(plate.index);
                return GameKeys.Name(GameKeys.Action.UseItem);
            }
        }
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

    // Lets you pick a weight stone up off a plate you are next to. Returns the hint to show.
    private string UpdateTakeStone()
    {
        var plate = NearestPlate(stone: true);
        if (plate == null) return "";
        if (GameKeys.Pressed(GameKeys.Action.Use)) TakeStoneServerRpc(plate.index);
        return GameKeys.Name(GameKeys.Action.Use);
    }

    // Asks the host to put your stone on a plate.
    [ServerRpc]
    private void PlaceStoneServerRpc(int device)
    {
        if (GameplayInput.IsGhost(Me) || Level1Course.Instance == null) return;
        Level1Course.Instance.ServerPlaceStone(Me, device, inventory);
    }

    // Players take a stone with E; the possessed-body AI takes one through AITakeStone (WeightStoneHook).
    [ServerRpc]
    private void TakeStoneServerRpc(int device)
    {
        if (Level1Course.Instance == null) return;
        Level1Course.Instance.ServerTakeStone(Me, device, inventory);
    }

    // The AI takes a stone off a plate (one of its dirty tricks).
    public void AITakeStone(int device)
    {
        if (IsOwner && IsSpawned && Ghost) TakeStoneServerRpc(device);
    }

    // The possessed-body AI (it runs on this body's owner) pulls a key fragment back out of the vault door.
    public void AIPullKey(int socket)
    {
        if (IsOwner && IsSpawned && Ghost) PullKeyServerRpc(socket);
    }

    // Asks the host to take a key back out of a socket (the AI does this).
    [ServerRpc]
    private void PullKeyServerRpc(int socket)
    {
        if (Level1Course.Instance != null) Level1Course.Instance.ServerPullKey(Me, socket, inventory);
    }

    // The socket you are looking at, if you are close enough.
    private CubeSocket TargetSocket()
    {
        if (view == null || Level1Course.Instance == null) return null;
        if (!Physics.Raycast(view.transform.position, view.transform.forward, out var hit, CubeSocket.UseRange, ~0, QueryTriggerInteraction.Ignore))
            return null;
        return hit.collider.GetComponentInParent<CubeSocket>();
    }

    // Asks the host to put the item you hold into a socket.
    [ServerRpc]
    private void InsertCubeServerRpc(int socket)
    {
        if (GameplayInput.IsGhost(Me) || Level1Course.Instance == null || inventory == null) return;
        Level1Course.Instance.ServerTryInsertCube(Me, socket, inventory);
    }

    // Uses the feather: one big jump, then a slow fall.
    private void UseFeather()
    {
        nextFeather = Time.time + 0.5f;
        ApplyFeatherLocally();
        UseFeatherServerRpc();
    }

    // Does the jump on your own machine straight away, so it feels instant.
    private void ApplyFeatherLocally()
    {
        if (movement != null) movement.Launch(FeatherLaunchSpeed);
        launchedAt = Time.time;
        slowFallUntil = Time.time + FeatherSlowFallSeconds;
        Sfx.Play(Sfx.Id.Whoosh, transform.position, 1f);
        RuntimeArt.Burst(transform.position + Vector3.down * 0.9f, new Color(0.85f, 0.95f, 1f), 30, 4f, 0.18f, 1f, 0.3f);
        GameHud.Flash(new Color(0.8f, 0.95f, 1f, 0.35f));
    }

    // Tells the host the feather was used, so it leaves your hotbar.
    [ServerRpc]
    private void UseFeatherServerRpc()
    {
        if (GameplayInput.IsGhost(Me) || inventory == null || inventory.SelectedItem != HotbarItems.Feather) return;
        inventory.Slots[inventory.SelectedSlot.Value] = HotbarItems.Empty;
        FeatherFxRpc(transform.position);
    }

    // Everyone: the whoosh sound and puff of air.
    [Rpc(SendTo.NotOwner)]
    private void FeatherFxRpc(Vector3 position)
    {
        Sfx.Play(Sfx.Id.Whoosh, position, 1f);
        RuntimeArt.Burst(position + Vector3.down * 0.9f, new Color(0.85f, 0.95f, 1f), 30, 4f, 0.18f, 1f, 0.3f);
    }

    // ---------------- accusations (see Accusations.cs) ----------------
    // Look at a teammate and press Accuse to accuse them of being possessed; press it at nobody to take it back.
    private string UpdateAccuse()
    {
        var course = Level1Course.Instance;
        if (course == null || !course.IsSpawned || course.Finished || !Accusations.Open) return "";
        var aimed = Accusations.Aimed(view, transform);
        ulong current = Accusations.TargetOf(course, Me);
        string key = GameKeys.Name(GameKeys.Action.Accuse);
        bool pressed = GameKeys.Pressed(GameKeys.Action.Accuse);
        if (Accusations.Locked(course, out float left))
        {
            if (pressed) Sfx.Play2D(Sfx.Id.Error, 0.4f);
            return aimed != null ? key + "   accusations locked (" + Mathf.CeilToInt(left) + "s)" : "";
        }
        if (aimed == null)
        {
            if (pressed && current != ulong.MaxValue) { AccuseServerRpc(ulong.MaxValue); Sfx.Play2D(Sfx.Id.UiClick, 0.5f); }
            return "";
        }
        var body = aimed.GetComponent<NetworkObject>();
        if (body == null) return "";
        ulong target = Team.IdOf(body);
        if (pressed)
        {
            AccuseServerRpc(target == current ? ulong.MaxValue : target);
            Sfx.Play2D(Sfx.Id.UiClick, 0.5f);
        }
        return key + (target == current ? "   take back accusation" : "   accuse " + Level1Course.NameOf(target));
    }

    [ServerRpc]
    private void AccuseServerRpc(ulong target)
    {
        if (Level1Course.Instance != null) Accusations.ServerAccuse(Level1Course.Instance, Team.IdOf(this), target);
    }

    // ---------------- bots ----------------
    // Look at a bot and press the command key: it follows you, or (if it already does) it waits. A bot told to
    // wait while you are standing at a plate or a crank takes that over from you.
    // Look at a plate or a crank somewhere else and press it: the bot you last called (or, failing that, the
    // nearest one following you) goes there and waits. That works on a bot across the room too: call it, then
    // point.
    public const float CommandRange = 70f;
    private static readonly RaycastHit[] sightHits = new RaycastHit[12];
    private PossessedBodyAI calledBot;      // this computer: the bot this player last told to follow them
    private float calledAt;

    // Lets you give an order to the bot you are looking at. Returns the hint to show.
    private string UpdateBotCommand()
    {
        var bot = AimedBot();
        if (bot == null) return UpdateBotSend();
        bool mine = bot.Following.Value == Me;
        if (GameKeys.Pressed(GameKeys.Action.Command))
        {
            CommandBotServerRpc(bot.NetworkObject);
            calledBot = mine ? null : bot;
            calledAt = Time.time;
            Sfx.Play2D(Sfx.Id.UiClick, 0.5f);
        }
        return GameKeys.Name(GameKeys.Action.Command) + (mine ? "   wait here" : "   follow me");
    }

    // Lets you send the bot that follows you to a device you are looking at. Returns the hint to show.
    private string UpdateBotSend()
    {
        // (A bot it has only just called still counts while the host's answer is on its way.)
        bool called = calledBot != null && calledBot.IsSpawned && (calledBot.Following.Value == Me || Time.time - calledAt < 1f);
        var follower = called ? calledBot : NearestFollower(Me, transform.position);
        if (follower == null) return "";
        var device = AimedDevice();
        if (device == null) return "";
        if (GameKeys.Pressed(GameKeys.Action.Command))
        {
            SendBotServerRpc(follower.NetworkObject, device.index);
            if (follower == calledBot) calledBot = null;
            Sfx.Play2D(Sfx.Id.UiClick, 0.5f);
        }
        var plate = follower.GetComponent<PlayerNameplate>();
        string name = plate != null ? plate.DisplayName.Replace(" (bot)", "") : "bot";
        return GameKeys.Name(GameKeys.Action.Command) + "   send " + name;
    }

    // The bot following that player that is closest to them.
    private static PossessedBodyAI NearestFollower(ulong player, Vector3 from)
    {
        PossessedBodyAI best = null;
        float bestDistance = float.MaxValue;
        foreach (var bot in Team.Bots)
        {
            if (bot == null || !bot.IsSpawned || bot.Following.Value != player) continue;
            float distance = (bot.transform.position - from).sqrMagnitude;
            if (distance < bestDistance) { bestDistance = distance; best = bot; }
        }
        return best;
    }

    // The plate or crank the crosshair is on (or just above, where its sign hangs), if it is somewhere else
    // than where this player stands and no bot is already waiting there.
    private CoopDevice AimedDevice()
    {
        var course = Level1Course.Instance;
        if (view == null || course == null || !course.IsSpawned || course.Finished) return null;
        Vector3 eye = view.transform.position, forward = view.transform.forward;
        CoopDevice best = null;
        float bestAngle = float.MaxValue;
        foreach (var device in course.devices)
        {
            var plate = device as CoopPlate;
            var crank = device as CoopCrank;
            if (plate == null && crank == null) continue;
            if (plate != null ? plate.InStoneRange(transform.position) : crank.InRange(transform.position)) continue;
            Vector3 centre = device.transform.position + Vector3.up * (plate != null ? 0.1f : 0.9f);
            float distance = Vector3.Distance(eye, centre);
            if (distance > CommandRange) continue;
            float allowed = Mathf.Max(3f, Mathf.Atan2(1.3f, distance) * Mathf.Rad2Deg);
            // The thing itself, or the air a little above it (a plate on top of a tower can't be seen from below).
            float angle = Mathf.Min(Vector3.Angle(forward, centre - eye), Vector3.Angle(forward, centre + Vector3.up * 1.4f - eye));
            if (angle > allowed || angle >= bestAngle) continue;
            int waiting = 0;
            foreach (var bot in Team.Bots)
                if (bot != null && bot.IsSpawned && bot.WaitingAt.Value == device.index) waiting++;
            if (waiting >= (plate != null ? Mathf.Max(1, plate.requiredBodies) : 1)) continue;
            bestAngle = angle;
            best = device;
        }
        return best;
    }

    // The bot the crosshair is on. A near one has to be pointed at properly (it is often standing between its
    // player and the plate they want to point at); a far one only within a couple of degrees.
    private PossessedBodyAI AimedBot()
    {
        if (view == null || Team.Bots.Count == 0) return null;
        Vector3 eye = view.transform.position, forward = view.transform.forward;
        PossessedBodyAI best = null;
        float bestAngle = float.MaxValue;
        foreach (var bot in Team.Bots)
        {
            if (bot == null || !bot.IsSpawned) continue;
            Vector3 to = bot.transform.position - eye;
            float distance = to.magnitude;
            if (distance > CommandRange || distance < 0.05f) continue;
            float angle = Vector3.Angle(forward, to);
            float allowed = Mathf.Max(distance > 12f ? 2.5f : 0f, Mathf.Atan2(0.6f, distance) * Mathf.Rad2Deg);
            if (angle > allowed || angle >= bestAngle || !InSight(eye, bot.transform)) continue;
            bestAngle = angle;
            best = bot;
        }
        return best;
    }

    // Nothing solid between the camera and that body (other bodies don't count).
    private bool InSight(Vector3 eye, Transform body)
    {
        Vector3 to = body.position + Vector3.up * 0.4f - eye;
        float length = to.magnitude;
        int count = Physics.RaycastNonAlloc(eye, to / length, sightHits, length, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var hit = sightHits[i].collider;
            if (hit.GetComponentInParent<PlayerMovement>() != null || hit.GetComponentInParent<GhostMovement>() != null) continue;
            return false;
        }
        return true;
    }

    // Asks the host to make a bot follow you, or wait.
    [ServerRpc]
    private void CommandBotServerRpc(NetworkObjectReference reference)
    {
        ulong me = Me;
        if (Team.IsBot(this) || GameplayInput.IsGhost(me) || !reference.TryGet(out var target) || !Team.IsBot(target)) return;
        var bot = target.GetComponent<PossessedBodyAI>();
        if (bot == null || Vector3.Distance(target.transform.position, transform.position) > CommandRange + 10f) return;
        if (bot.Following.Value == me) bot.ServerStay(transform.position);
        else bot.ServerFollow(me);
    }

    // Asks the host to send a bot to a device.
    [ServerRpc]
    private void SendBotServerRpc(NetworkObjectReference reference, int deviceIndex)
    {
        ulong me = Me;
        var course = Level1Course.Instance;
        if (Team.IsBot(this) || GameplayInput.IsGhost(me) || course == null || deviceIndex < 0 || deviceIndex >= course.devices.Length) return;
        var device = course.devices[deviceIndex];
        // Only a bot that is following this player takes their directions.
        var bot = reference.TryGet(out var target) && Team.IsBot(target) ? target.GetComponent<PossessedBodyAI>() : null;
        if (bot == null || bot.Following.Value != me || device == null ||
            Vector3.Distance(device.transform.position, transform.position) > CommandRange + 10f) return;
        bot.ServerSend(device);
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

    // The host moved this player (a respawn or a reset): go there and drop whatever was going on.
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

    // A ghost tells the host it touched a puzzle point.
    [ServerRpc]
    private void ReachPuzzlePointServerRpc(int index, Vector3 ghostPosition)
    {
        if (GhostPuzzleManager.Instance != null) GhostPuzzleManager.Instance.ServerReach(Me, index, ghostPosition);
    }

    // A ghost tells the host it pressed a puzzle switch.
    [ServerRpc]
    private void PressPuzzleSwitchServerRpc(int index, Vector3 eye, Vector3 forward)
    {
        if (GhostPuzzleManager.Instance != null) GhostPuzzleManager.Instance.ServerPressSwitch(Me, index, eye, forward);
    }
}
