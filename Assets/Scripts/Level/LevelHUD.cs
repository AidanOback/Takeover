using UnityEngine;

// A level's lines on the HUD: checkpoint dots and the clock (top right), short notices, the prompt under the
// crosshair, the "who's on the finish pad" count, the level's name when it starts and a full-screen flash.
// It has no canvas of its own: it sends all of it to GameHud, which keeps every line in its own place.
public sealed class LevelHUD : MonoBehaviour
{
    public static LevelHUD Instance { get; private set; }
    public string Prompt { get; set; } = "";
    private bool titled;

    private void Awake() => Instance = this;

    // Clears the "current HUD" pointer when this HUD is destroyed.
    private void OnDestroy() { if (Instance == this) Instance = null; }

    public void Toast(string text, int style) => GameHud.Toast(text, style);

    public void Flash(Color color) => GameHud.Flash(color);

    // Every frame: show the level name once, then keep the checkpoint dots and the clock up to date.
    private void Update()
    {
        var course = Level1Course.Instance;
        if (course == null || !course.IsSpawned) return;
        if (!titled) { titled = true; GameHud.Big(course.levelName, course.titleColor, 4f); }

        int seconds = Mathf.Max(0, Mathf.FloorToInt(course.ElapsedSeconds));
        // Checkpoints as dots (filled = reached), then the clock.
        int last = course.checkpoints.Length - 1;
        string status = WorldLabel.Dots(Mathf.Clamp(course.TeamCheckpoint.Value, 0, last), last) + "   " + (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        int keys = course.FilledInGroup(1, out int keyTotal);
        if (keyTotal > 0) status += "    KEYS " + keys + "/" + keyTotal;
        GameHud.Status(status);

        if (!course.Finished && !string.IsNullOrEmpty(Prompt)) GameHud.Hint(Prompt, 2);

        int onPad = 0, total = 0;
        if (course.finishArea != null && !course.Finished)
        {
            foreach (var body in Level1Course.Bodies())
            {
                // Only people have to be on the pad.
                if (Team.IsBot(body.GetComponent<Unity.Netcode.NetworkObject>())) continue;
                total++;
                if (course.finishArea.bounds.Contains(body.position)) onPad++;
            }
        }
        if (onPad > 0) GameHud.Count(onPad + " / " + total + " on the pad");
    }
}
