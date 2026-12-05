using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// Press Play in any scene that can't start a game by itself (for example Level1, which has no NetworkManager)
// and you're sent to the title screen, or to the lobby if the title scene isn't in the build yet.
// Scenes that contain a NetworkManager (SampleScene, test scenes) are left alone.
public static class SceneBootstrap
{
    // Runs after any scene loads. If the scene cannot start a game by itself, go to the title screen.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void RedirectIfNoNetwork()
    {
        if (Object.FindAnyObjectByType<NetworkManager>() != null) return;
        if (SceneManager.GetActiveScene().name == GameSession.TitleScene) return;
        string target = Application.CanStreamedLevelBeLoaded(GameSession.TitleScene) ? GameSession.TitleScene :
            Application.CanStreamedLevelBeLoaded(GameSession.LobbyScene) ? GameSession.LobbyScene : null;
        if (target == null) return;
        Debug.Log("'" + SceneManager.GetActiveScene().name + "' has no NetworkManager, so Play starts from " + target + " instead.");
        SceneManager.LoadScene(target);
    }
}
