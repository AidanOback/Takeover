using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

// Win / game over screen. The host can replay the level; anyone can go back to the title screen.
public sealed class EndScreen : MonoBehaviour
{
    private static EndScreen current;
    private Text waiting;

    public static void Show(bool won, float seconds, int deaths, int livesLeft)
    {
        if (current != null) Destroy(current.gameObject);
        var go = new GameObject(won ? "Win screen" : "Game over screen");
        current = go.AddComponent<EndScreen>();
        current.Build(won, seconds, deaths, livesLeft);
        Sfx.Play2D(won ? Sfx.Id.Fanfare : Sfx.Id.GameOver, 0.8f);
    }

    private void Build(bool won, float seconds, int deaths, int livesLeft)
    {
        var root = UiKit.Canvas(gameObject, 300);
        UiKit.FullScreen("Backdrop", root, won ? new Color(0.02f, 0.06f, 0.05f, 0.85f) : new Color(0.12f, 0.02f, 0.01f, 0.88f)).raycastTarget = true;
        var title = UiKit.Label("Title", root, won ? "YOU MADE IT OUT" : "GAME OVER", new Vector2(0, 170), new Vector2(1000, 90), 64);
        title.color = won ? new Color(0.4f, 1f, 0.6f) : UiKit.Lava; title.fontStyle = FontStyle.Bold;
        title.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(4, -4);
        string subtitle = won ? "The whole team reached the summit. The AI was not impressed." : "The team ran out of lives. The AI wins this time.";
        UiKit.Label("Subtitle", root, subtitle, new Vector2(0, 100), new Vector2(1000, 30), 20).color = new Color(1, 1, 1, 0.8f);
        int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
        string stats = "Time  " + (s / 60).ToString("00") + ":" + (s % 60).ToString("00") + "\nDeaths  " + deaths + (won ? "\nLives left  " + livesLeft : "");
        UiKit.Label("Stats", root, stats, new Vector2(0, 20), new Vector2(400, 110), 24);

        var manager = NetworkManager.Singleton;
        bool host = manager != null && manager.IsServer;
        if (host)
        {
            UiKit.Button("Play again", root, "PLAY AGAIN", new Vector2(-150, -110), new Vector2(260, 56), PlayAgain, 22);
            UiKit.Button("Main menu", root, "MAIN MENU", new Vector2(150, -110), new Vector2(260, 56), () => GameSession.LeaveToTitle(), 22);
        }
        else
        {
            UiKit.Button("Main menu", root, "LEAVE TO MAIN MENU", new Vector2(0, -110), new Vector2(320, 56), () => GameSession.LeaveToTitle(), 22);
            waiting = UiKit.Label("Waiting", root, "Waiting for the host to play again…", new Vector2(0, -175), new Vector2(600, 30), 16);
            waiting.color = new Color(1, 1, 1, 0.6f);
        }
    }

    private void PlayAgain()
    {
        var course = Level1Course.Instance;
        if (course != null) course.RestartLevel();
    }

    private void Update()
    {
        // Keep the cursor free and gameplay input blocked while this is up.
        GameplayInput.OverlayOpen = true;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    private void OnDestroy()
    {
        if (current == this) current = null;
        GameplayInput.OverlayOpen = false;
        // Replaying the level: give the mouse back to the game. (The title screen unlocks it again if we're leaving.)
        Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
    }
}
