using System.Collections.Generic;
using UnityEngine;

// Lava, spikes, the void: touching any collider with this component kills the player.
// Works with trigger or solid colliders. The AI also avoids landing on and pushes people toward these.
public sealed class KillZone : MonoBehaviour
{
    public static readonly List<KillZone> All = new List<KillZone>();

    private void OnEnable() => All.Add(this);
    private void OnDisable() => All.Remove(this);

    // Derek's lava (LavaSurface) kills by height in Level1Course; for the AI it is a kill surface like any other.
    public static bool IsKillCollider(Collider collider) =>
        collider != null && (collider.GetComponentInParent<KillZone>() != null || collider.GetComponentInParent<LavaSurface>() != null);
}
