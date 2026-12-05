using UnityEngine;

// Keeps one object alive across scene changes, and removes any second copy of it.
public class PersistentSystems : MonoBehaviour
{
    private static PersistentSystems instance;

    // Starts fresh when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
    }

    // The first copy stays for good. Any later copy removes itself.
    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;

        DontDestroyOnLoad(gameObject);
    }
}