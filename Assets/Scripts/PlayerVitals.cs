using Unity.Netcode;
using UnityEngine;

// Owner-side death and checkpoint detection for a player's body (including a possessed body
// driven by the AI). The owner reports; the server (TeamDirector) decides what happens.
// Inactive in the tutorial, which has its own fall recovery, and in Level 1, where Derek's
// Level1Course detects deaths and checkpoints on the server (TeamDirector plugs the team reset into it).
public sealed class PlayerVitals : NetworkBehaviour
{
    private const float CheckInterval = 0.05f;
    private static readonly Collider[] overlap = new Collider[16];

    private PlayerMovement movement;
    private CharacterController controller;
    private float nextCheck;
    private float deadUntil;

    public bool AwaitingRespawn => Time.time < deadUntil;

    // Finds the body's parts.
    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        controller = GetComponent<CharacterController>();
    }

    // A few times a second, for your own player: did you fall out of the level or touch something deadly?
    private void Update()
    {
        if (!IsOwner || !IsSpawned || PossessionManager.InTutorial || Level1Course.Instance != null || Time.time < nextCheck || AwaitingRespawn) return;
        nextCheck = Time.time + CheckInterval;

        if (transform.position.y < LevelRules.KillHeight) { Die(); return; }

        Vector3 center = transform.TransformPoint(controller.center);
        float half = Mathf.Max(0, controller.height * 0.5f - controller.radius);
        int count = Physics.OverlapCapsuleNonAlloc(center + Vector3.up * half, center - Vector3.up * (half + 0.08f),
            controller.radius + 0.05f, overlap, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < count; i++)
        {
            var hit = overlap[i];
            if (hit == null || hit.transform.IsChildOf(transform)) continue;
            if (KillZone.IsKillCollider(hit)) { Die(); return; }
            var checkpoint = hit.GetComponent<LevelCheckpoint>();
            if (checkpoint != null && !GameplayInput.IsGhost(OwnerClientId) &&
                PossessionManager.Instance != null && checkpoint.index > PossessionManager.Instance.TeamCheckpoint.Value)
                ReachedCheckpointRpc(checkpoint.index);
        }
    }

    // Tells the host you died and holds still until it answers.
    private void Die()
    {
        // Hold still until the server answers; resend if the answer never comes.
        deadUntil = Time.time + 2f;
        DiedRpc();
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void DiedRpc() => TeamDirector.OnPlayerDied(OwnerClientId);

    // Tells the host you walked into a checkpoint. The host checks you are really there.
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void ReachedCheckpointRpc(int index)
    {
        var position = transform.position;
        foreach (var checkpoint in LevelCheckpoint.All)
            if (checkpoint.index == index && checkpoint.GetComponent<Collider>().bounds.SqrDistance(position) < 9f)
            {
                TeamDirector.OnCheckpointReached(OwnerClientId, index);
                return;
            }
    }

    // The AI was driving this body and it fell: back to the last solid floor it stood on.
    [Rpc(SendTo.Owner)]
    public void RescueRpc(int checkpoint)
    {
        var ai = GetComponent<PossessedBodyAI>();
        if (ai == null || !ai.HasSafeSpot) { RespawnRpc(checkpoint); return; }
        movement.TeleportPlayer(ai.SafeSpot, transform.rotation);
        deadUntil = Time.time + 0.3f;
        ai.OnRespawned();
    }

    // The host puts you back at a checkpoint.
    [Rpc(SendTo.Owner)]
    public void RespawnRpc(int checkpoint)
    {
        Vector3 position = LevelRules.SpawnPosition(checkpoint, OwnerClientId, out var rotation);
        movement.TeleportPlayer(position, rotation);
        deadUntil = Time.time + 0.3f;
        var ai = GetComponent<PossessedBodyAI>();
        if (ai != null) ai.OnRespawned();
    }
}
