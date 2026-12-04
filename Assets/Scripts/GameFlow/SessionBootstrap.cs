using Unity.Netcode;
using UnityEngine;

// Lives on the NetworkManager's object (in the tutorial scene, which is the scene the game boots through).
//   - When a game starts, the host spawns the systems that stay for the whole session (the possession manager).
//     They are spawned from a prefab rather than placed in a scene so that players who join later, when the host
//     is in the lobby or a level, still receive them.
//   - When this scene is loaded again during a game (the tutorial picked in the lobby), the copy of the
//     NetworkManager that comes with it removes itself before it can do anything.
[DefaultExecutionOrder(-32000)]
public sealed class SessionBootstrap : MonoBehaviour
{
    public PossessionManager possessionManagerPrefab;
    private NetworkManager manager;

    private void Awake()
    {
        manager = GetComponent<NetworkManager>();
        if (NetworkManager.Singleton != null && NetworkManager.Singleton != manager)
        {
            // Switched off first so the other components on this object never wake up.
            manager = null;
            gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }

    private void Start()
    {
        if (manager != null) manager.OnServerStarted += SpawnSystems;
    }

    private void OnDestroy()
    {
        if (manager != null) manager.OnServerStarted -= SpawnSystems;
    }

    private void SpawnSystems()
    {
        if (PossessionManager.Instance != null || possessionManagerPrefab == null) return;
        var systems = Instantiate(possessionManagerPrefab);
        systems.NetworkObject.Spawn(false);
    }
}
