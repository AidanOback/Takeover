using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

// Win / game over screen. The host can go on to the next level, replay this one or take everyone back to
// the lobby; anyone can leave to the title screen.
public sealed class EndScreen : MonoBehaviour
{
    private static EndScreen current;
    public static bool Showing => current != null;
    private Text waiting;

    // Puts the win or game-over screen up. Any older one is removed first.
    public static void Show(bool won, float seconds, int deaths)
    {
        if (current != null) Destroy(current.gameObject);
        var go = new GameObject(won ? "Win screen" : "Game over screen");
        current = go.AddComponent<EndScreen>();
        current.Build(won, seconds, deaths);
        Sfx.Play2D(won ? Sfx.Id.Fanfare : Sfx.Id.GameOver, 0.8f);
    }

    // Builds the screen: title, time, deaths and the buttons.
    private void Build(bool won, float seconds, int deaths)
    {
        var root = UiKit.Canvas(gameObject, 300);
        UiKit.FullScreen("Backdrop", root, won ? new Color(0.02f, 0.06f, 0.05f, 0.85f) : new Color(0.12f, 0.02f, 0.01f, 0.88f)).raycastTarget = true;
        var title = UiKit.Label("Title", root, won ? "YOU MADE IT OUT" : "GAME OVER", new Vector2(0, 170), new Vector2(1000, 90), 64);
        title.color = won ? new Color(0.4f, 1f, 0.6f) : UiKit.Lava; title.fontStyle = FontStyle.Bold;
        title.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(4, -4);
        int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
        string stats = "Time  " + (s / 60).ToString("00") + ":" + (s % 60).ToString("00") + "\nDeaths  " + deaths;
        UiKit.Label("Stats", root, stats, new Vector2(0, 20), new Vector2(400, 110), 24);

        var manager = NetworkManager.Singleton;
        bool host = manager != null && manager.IsServer;
        string here = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
        string nextScene = won ? LevelCatalog.NextAfter(here) : null;
        if (host)
        {
            var buttons = new System.Collections.Generic.List<(string, UnityEngine.Events.UnityAction)>();
            if (nextScene != null) buttons.Add(("NEXT LEVEL", () => LevelCatalog.ServerLoad(nextScene)));
            buttons.Add(("PLAY AGAIN", PlayAgain));
            if (LevelCatalog.HasLobby) buttons.Add(("LOBBY", () => LevelCatalog.ServerReturnToLobby()));
            buttons.Add(("MAIN MENU", () => GameSession.LeaveToTitle()));
            float width = 230, gap = 16, x = -(buttons.Count - 1) * (width + gap) * 0.5f;
            foreach (var (text, action) in buttons)
            {
                UiKit.Button(text, root, text, new Vector2(x, -110), new Vector2(width, 56), action, 21);
                x += width + gap;
            }
            if (nextScene != null)
                UiKit.Label("Next", root, "Next:  " + LevelCatalog.TitleOf(nextScene), new Vector2(0, -165), new Vector2(900, 28), 16).color = new Color(1, 1, 1, 0.7f);
        }
        else
        {
            UiKit.Button("Main menu", root, "LEAVE TO MAIN MENU", new Vector2(0, -110), new Vector2(320, 56), () => GameSession.LeaveToTitle(), 22);
            waiting = UiKit.Label("Waiting", root, "Waiting for the host to pick what's next…", new Vector2(0, -175), new Vector2(600, 30), 16);
            waiting.color = new Color(1, 1, 1, 0.6f);
        }
    }

    // The "play again" button: the host starts the level over.
    private void PlayAgain()
    {
        var course = Level1Course.Instance;
        if (course != null) course.RestartLevel();
    }

    // While the screen is up, keep the mouse free and the game from reading keys.
    private void Update()
    {
        // Keep the cursor free and gameplay input blocked while this is up.
        GameplayInput.OverlayOpen = true;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    // When the screen goes away, hand the mouse back to the game.
    private void OnDestroy()
    {
        if (current == this) current = null;
        GameplayInput.OverlayOpen = false;
        // Replaying the level: give the mouse back to the game. (The title screen unlocks it again if we're leaving.)
        Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
    }
}
