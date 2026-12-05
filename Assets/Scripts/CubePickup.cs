using Unity.Netcode;
using UnityEngine;

// An item lying in the level that a player can pick up (a cube, a key fragment, the feather, a weight stone).
[RequireComponent(typeof(NetworkObject))]
public class CubePickup : NetworkBehaviour
{
    [Range(1, 10)] public byte itemId = 1;
    public override void OnNetworkSpawn() => SetVisible(true);
    public override void OnNetworkDespawn() => SetVisible(false);
    // Shows or hides the item without removing it, so it can come back when the level starts over.
    private void SetVisible(bool visible)
    {
        foreach (var renderer in GetComponentsInChildren<Renderer>()) renderer.enabled = visible;
        foreach (var collider in GetComponentsInChildren<Collider>()) collider.enabled = visible;
        foreach (var glow in GetComponentsInChildren<Light>()) glow.enabled = visible;
    }
}
