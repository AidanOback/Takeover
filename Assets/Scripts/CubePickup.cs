using Unity.Netcode;
using UnityEngine;

[RequireComponent(typeof(NetworkObject))]
public class CubePickup : NetworkBehaviour
{
    [Range(1, 10)] public byte itemId = 1;
    public override void OnNetworkSpawn() => SetVisible(true);
    public override void OnNetworkDespawn() => SetVisible(false);
    private void SetVisible(bool visible)
    {
        foreach (var renderer in GetComponentsInChildren<Renderer>()) renderer.enabled = visible;
        foreach (var collider in GetComponentsInChildren<Collider>()) collider.enabled = visible;
        foreach (var glow in GetComponentsInChildren<Light>()) glow.enabled = visible;
    }
}
