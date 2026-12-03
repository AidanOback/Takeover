using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

// Left click pushes the player in front of you. The possessed-body AI pushes through TryPush.
// The owner picks a target, the server checks range and cooldown, and the target's owner applies the knockback.
public sealed class PlayerCombat : NetworkBehaviour
{
    public const float Range = 2.4f;
    [SerializeField] private float pushForce = 11f;
    [SerializeField] private float pushLift = 4.5f;
    [SerializeField] private float cooldown = 0.7f;
    [SerializeField, Range(10, 90)] private float aimCone = 45f;

    private float nextLocalPush;
    private float nextServerPush;
    private Camera view;

    public bool Ready => Time.time >= nextLocalPush;

    public override void OnNetworkSpawn()
    {
        var look = GetComponentInChildren<PlayerLook>(true);
        view = look != null ? look.GetComponent<Camera>() : null;
    }

    private void Update()
    {
        if (!IsOwner || !IsSpawned || GameplayInput.Blocked || GameplayInput.MovementFrozen || GameplayInput.IsGhost(OwnerClientId)) return;
        if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame) return;
        Vector3 forward = view != null ? view.transform.forward : transform.forward;
        var target = FindTarget(forward);
        if (target != null) TryPush(target);
        else nextLocalPush = Time.time + cooldown * 0.5f;
    }

    // Nearest other player inside the aim cone and range.
    public PlayerMovement FindTarget(Vector3 forward)
    {
        forward.y = 0;
        if (forward.sqrMagnitude < 0.001f) return null;
        forward.Normalize();
        PlayerMovement best = null;
        float bestScore = float.MaxValue;
        foreach (var other in FindObjectsByType<PlayerMovement>())
        {
            if (other == null || other.gameObject == gameObject || !other.IsSpawned) continue;
            Vector3 to = other.transform.position - transform.position;
            if (Mathf.Abs(to.y) > 1.6f) continue;
            to.y = 0;
            float distance = to.magnitude;
            if (distance > Range || distance < 0.01f) continue;
            float angle = Vector3.Angle(forward, to);
            if (angle > aimCone) continue;
            float score = angle + distance * 10f;
            if (score < bestScore) { bestScore = score; best = other; }
        }
        return best;
    }

    public bool TryPush(PlayerMovement target)
    {
        if (!IsOwner || target == null || !Ready) return false;
        nextLocalPush = Time.time + cooldown;
        PushRpc(target.NetworkObject);
        return true;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void PushRpc(NetworkObjectReference targetReference)
    {
        if (Time.time < nextServerPush || !targetReference.TryGet(out var targetObject) || targetObject == NetworkObject) return;
        // Positions on the server lag the owners slightly, so allow some slack.
        Vector3 to = targetObject.transform.position - transform.position;
        if (to.magnitude > Range + 1.5f) return;
        nextServerPush = Time.time + cooldown * 0.8f;
        to.y = 0;
        Vector3 direction = to.sqrMagnitude > 0.001f ? to.normalized : transform.forward;
        var victim = targetObject.GetComponent<PlayerCombat>();
        if (victim == null) return;
        TeamDirector.RecordHit(targetObject.OwnerClientId, OwnerClientId);
        victim.ReceivePushRpc(direction * pushForce + Vector3.up * pushLift);
    }

    [Rpc(SendTo.Owner)]
    private void ReceivePushRpc(Vector3 impulse)
    {
        var movement = GetComponent<PlayerMovement>();
        if (movement != null) movement.AddKnockback(impulse);
        var ai = GetComponent<PossessedBodyAI>();
        if (ai != null) ai.OnPushed(impulse);
    }
}
