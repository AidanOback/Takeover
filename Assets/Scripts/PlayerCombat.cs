using Unity.Netcode;
using UnityEngine;

// Left click shoves the player under the crosshair. The possessed-body AI shoves through TryPush.
//   - Aim is a real hitbox test: the line from the camera through the crosshair against each body's capsule
//     (the same capsule that collides with the world, plus a small margin), with pitch, and blocked by walls.
//   - The owner picks the target, the server checks distance and cooldown, the target's owner takes the knockback,
//     and everyone sees the arm swing and the hit.
public sealed class PlayerCombat : NetworkBehaviour
{
    // Body centre to body centre: the AI pushes when it is this close.
    public const float Range = 2.4f;
    // From the camera to the middle of the target's body, along the crosshair.
    public const float Reach = 3.1f;
    private const float BodyRadius = 0.5f, BodyHalfLength = 0.5f, AimMargin = 0.14f;
    private const float PushSpeed = 12f, PushLift = 3.4f;
    private const float Cooldown = 0.55f, MissCooldown = 0.3f;

    public static PlayerCombat Local { get; private set; }
    // This machine's player has someone under the crosshair and in reach (the crosshair shows it).
    public bool HasTarget { get; private set; }
    // When this machine's player last landed a hit (for the hit marker).
    public float LastHitAt { get; private set; } = -10f;
    public bool Ready => Time.time >= nextLocalPush;

    private float nextLocalPush;
    private float nextServerPush;
    private Camera view;
    private PlayerAnimator animator;

    // Runs when the player appears on the network. Your own player remembers its camera.
    public override void OnNetworkSpawn()
    {
        var look = GetComponentInChildren<PlayerLook>(true);
        view = look != null ? look.GetComponent<Camera>() : null;
        animator = GetComponent<PlayerAnimator>();
        if (Team.IsMine(this)) Local = this;
    }

    // Forgets the local player when it leaves the network.
    public override void OnNetworkDespawn() { if (Local == this) Local = null; }

    // Every frame, for your own player: find who you are looking at, and shove them on the key press.
    private void Update()
    {
        if (!Team.IsMine(this) || !IsSpawned) return;
        HasTarget = false;
        if (GameplayInput.Blocked || GameplayInput.MovementFrozen || GameplayInput.IsGhost(OwnerClientId) || view == null) return;
        var target = AimedTarget();
        HasTarget = target != null;
        if (!GameKeys.Pressed(GameKeys.Action.Shove) || !Ready) return;
        if (target != null) TryPush(target);
        else
        {
            // A swing at nothing still shows, and costs a moment.
            nextLocalPush = Time.time + MissCooldown;
            Swing();
            SwingRpc();
        }
    }

    // The other player whose body the crosshair is on, nearest first. Null if none is in reach or a wall is in the way.
    public PlayerMovement AimedTarget()
    {
        if (view == null) return null;
        Vector3 origin = view.transform.position, direction = view.transform.forward;
        PlayerMovement best = null;
        float bestAlong = float.MaxValue;
        foreach (var body in Level1Course.Bodies())
        {
            if (body == null || body == transform) continue;
            Vector3 centre = body.position;
            float miss = RayToSegment(origin, direction, centre - Vector3.up * BodyHalfLength, centre + Vector3.up * BodyHalfLength,
                out float along, out Vector3 onBody);
            if (miss > BodyRadius + AimMargin || along <= 0f || along > Reach || along >= bestAlong) continue;
            if (Blocked(origin, onBody, body)) continue;
            bestAlong = along;
            best = body.GetComponent<PlayerMovement>();
        }
        return best;
    }

    // Shortest distance between a ray and a line segment. `along` is how far down the ray that happens.
    private static float RayToSegment(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, out float along, out Vector3 onSegment)
    {
        Vector3 segment = b - a, w = origin - a;
        float ss = Vector3.Dot(segment, segment), ds = Vector3.Dot(direction, segment);
        float sw = Vector3.Dot(segment, w), dw = Vector3.Dot(direction, w);
        float denominator = ss - ds * ds;
        float t = denominator > 0.0001f ? Mathf.Clamp01((sw - ds * dw) / denominator) : 0.5f;
        onSegment = a + segment * t;
        along = Mathf.Max(0f, Vector3.Dot(onSegment - origin, direction));
        // The ray's closest point may want a different spot on the segment once `along` was clamped.
        t = ss > 0.0001f ? Mathf.Clamp01(Vector3.Dot(origin + direction * along - a, segment) / ss) : 0.5f;
        onSegment = a + segment * t;
        along = Mathf.Max(0f, Vector3.Dot(onSegment - origin, direction));
        return Vector3.Distance(origin + direction * along, onSegment);
    }

    // Solid level geometry between the camera and the target's body (other players don't block).
    private bool Blocked(Vector3 from, Vector3 to, Transform target)
    {
        Vector3 delta = to - from;
        float length = delta.magnitude;
        if (length < 0.05f) return false;
        foreach (var hit in Physics.RaycastAll(from, delta / length, length, ~0, QueryTriggerInteraction.Ignore))
        {
            var t = hit.transform;
            if (t == transform || t.IsChildOf(transform) || t == target || t.IsChildOf(target)) continue;
            if (hit.collider.GetComponentInParent<PlayerMovement>() != null || hit.collider.GetComponentInParent<GhostMovement>() != null) continue;
            return true;
        }
        return false;
    }

    // Shoves a player (used by the AI as well). Returns false if the shove is not ready yet.
    public bool TryPush(PlayerMovement target)
    {
        if (!IsOwner || target == null || !Ready) return false;
        nextLocalPush = Time.time + Cooldown;
        Swing();
        PushRpc(target.NetworkObject);
        return true;
    }

    // Plays the arm swing and the whoosh.
    private void Swing()
    {
        if (animator != null) animator.Punch();
        Sfx.Play(Sfx.Id.Whoosh, transform.position, 0.35f);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void SwingRpc() => SwingFxRpc();

    [Rpc(SendTo.NotOwner)]
    private void SwingFxRpc() => Swing();

    // Host: checks the shove is fair (close enough, not too soon) and passes it to the player who was hit.
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void PushRpc(NetworkObjectReference targetReference)
    {
        SwingFxRpc();
        if (Time.time < nextServerPush || !targetReference.TryGet(out var targetObject) || targetObject == NetworkObject) return;
        // Positions on the server lag the owners slightly, so allow some slack.
        Vector3 to = targetObject.transform.position - transform.position;
        if (to.magnitude > Reach + 1.8f) return;
        nextServerPush = Time.time + Cooldown * 0.8f;
        to.y = 0;
        Vector3 direction = to.sqrMagnitude > 0.001f ? to.normalized : transform.forward;
        var victim = targetObject.GetComponent<PlayerCombat>();
        if (victim == null) return;
        TeamDirector.RecordHit(Team.IdOf(targetObject), Team.IdOf(this));
        victim.ReceivePushRpc(direction * PushSpeed + Vector3.up * PushLift);
        victim.HitFxRpc(Team.IdOf(this));
    }

    // The player who was hit gets thrown back.
    [Rpc(SendTo.Owner)]
    private void ReceivePushRpc(Vector3 impulse)
    {
        var movement = GetComponent<PlayerMovement>();
        if (movement != null) movement.AddKnockback(impulse);
        var ai = GetComponent<PossessedBodyAI>();
        if (ai != null) ai.OnPushed(impulse);
    }

    // Runs on the victim's body on every machine.
    [Rpc(SendTo.ClientsAndHost)]
    private void HitFxRpc(ulong attacker)
    {
        Sfx.Play(Sfx.Id.Clunk, transform.position, 0.8f);
        RuntimeArt.Burst(transform.position + Vector3.up * 0.3f, new Color(1f, 0.95f, 0.8f), 12, 3.5f, 0.14f, 0.35f, 0.6f);
        if (animator != null) animator.Flinch();
        var manager = NetworkManager.Singleton;
        if (manager == null) return;
        if (attacker == manager.LocalClientId && Local != null) Local.LastHitAt = Time.time;
        // The one who was hit (unless the AI is driving that body: its player is a ghost somewhere else).
        if (Team.IsMine(this) && !GameplayInput.IsGhost(OwnerClientId)) GameHud.Flash(new Color(1f, 1f, 1f, 0.18f));
    }
}
