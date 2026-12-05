using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// A debug shortcut: the host can jump to another level with a key while testing.
public class LevelLoader : MonoBehaviour
{
    // Checks for the shortcut keys every frame (never in the tutorial or the waiting room).
    private void Update()
    {
        if (Keyboard.current == null || GameplayInput.Blocked || TutorialCourse.Instance != null || LobbyRoom.Instance != null)
            return;

        // Host test key: K loads Aidan's AI test course.
        if (Keyboard.current.kKey.wasPressedThisFrame && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            NetworkManager.Singleton.SceneManager.LoadScene("AITestCourse", LoadSceneMode.Single);
    }
}
