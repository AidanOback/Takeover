using UnityEngine;
using UnityEngine.UI;

// Level HUD: checkpoint dots and timer (top right), short toasts, an interaction prompt under the crosshair,
// a "who's on the finish pad" counter, and a full-screen flash for deaths and the clutch.
public sealed class LevelHUD : MonoBehaviour
{
    public static LevelHUD Instance { get; private set; }
    public string Prompt { get; set; } = "";
    private Text status, toast, prompt, finishCount, levelTitle, smallTeam;
    private Image flash;
    private float toastUntil, flashAlpha;
    private Color flashColor;
    private float titleUntil;

    private void Awake()
    {
        Instance = this;
        var root = UiKit.Canvas(gameObject, 90);
        flash = UiKit.FullScreen("Flash", root, Color.clear);
        var panel = UiKit.Image("Status panel", root, new Color(0.04f, 0.05f, 0.07f, 0.7f), new Vector2(0, 0), new Vector2(430, 34));
        panel.rectTransform.anchorMin = panel.rectTransform.anchorMax = new Vector2(1, 1);
        panel.rectTransform.pivot = new Vector2(1, 1);
        panel.rectTransform.anchoredPosition = new Vector2(-10, -10);
        status = UiKit.Label("Status", panel.transform, "", Vector2.zero, new Vector2(420, 30), 16);
        smallTeam = UiKit.Label("Small team note", root, "", Vector2.zero, new Vector2(520, 22), 13, TextAnchor.MiddleRight);
        smallTeam.rectTransform.anchorMin = smallTeam.rectTransform.anchorMax = new Vector2(1, 1);
        smallTeam.rectTransform.pivot = new Vector2(1, 1);
        smallTeam.rectTransform.anchoredPosition = new Vector2(-14, -48);
        smallTeam.color = new Color(1f, 0.85f, 0.35f, 0.9f);
        toast = UiKit.Label("Toast", root, "", new Vector2(0, 230), new Vector2(900, 50), 28);
        toast.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(2, -2);
        prompt = UiKit.Label("Prompt", root, "", new Vector2(0, -62), new Vector2(600, 30), 17);
        prompt.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1, -1);
        finishCount = UiKit.Label("Finish count", root, "", new Vector2(0, 180), new Vector2(700, 30), 20);
        finishCount.color = new Color(0.4f, 1f, 0.55f);
        levelTitle = UiKit.Label("Level title", root, "", new Vector2(0, 120), new Vector2(1000, 60), 40);
        levelTitle.fontStyle = FontStyle.Bold;
        levelTitle.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(3, -3);
        titleUntil = Time.time + 4f;
    }

    private void OnDestroy() { if (Instance == this) Instance = null; }

    public void Toast(string text, int style)
    {
        toast.text = text;
        toast.color = style == 1 ? new Color(1f, 0.55f, 0.35f) : style == 2 ? new Color(1f, 0.85f, 0.35f) : style == 3 ? UiKit.Accent : Color.white;
        toastUntil = Time.time + 3f;
    }

    public void Flash(Color color) { flashColor = color; flashAlpha = color.a; }

    private void Update()
    {
        var course = Level1Course.Instance;
        if (course == null || !course.IsSpawned) { status.text = ""; return; }
        int seconds = Mathf.Max(0, Mathf.FloorToInt(course.ElapsedSeconds));
        // Checkpoints as dots (filled = reached), then the clock.
        int last = course.checkpoints.Length - 1;
        status.text = WorldLabel.Dots(Mathf.Clamp(course.TeamCheckpoint.Value, 0, last), last) + "   " + (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        int keys = course.FilledInGroup(1, out int keyTotal);
        if (keyTotal > 0) status.text += "    KEYS " + keys + "/" + keyTotal;

        float titleAlpha = Mathf.Clamp01(titleUntil - Time.time);
        levelTitle.text = course.levelName;
        var tint = course.titleColor;
        levelTitle.color = new Color(tint.r, tint.g, tint.b, titleAlpha);

        smallTeam.text = "";

        float toastAlpha = Mathf.Clamp01((toastUntil - Time.time) * 2f);
        var c = toast.color; c.a = toastAlpha; toast.color = c;

        bool blocked = GameplayInput.Blocked || course.Finished;
        prompt.text = blocked ? "" : Prompt;

        int onPad = 0, total = 0;
        if (course.finishArea != null && !course.Finished)
        {
            foreach (var player in FindObjectsByType<PlayerGameplay>())
            {
                if (!player.IsSpawned) continue;
                total++;
                if (course.finishArea.bounds.Contains(player.transform.position)) onPad++;
            }
        }
        finishCount.text = onPad > 0 ? onPad + " / " + total : "";

        flashAlpha = Mathf.MoveTowards(flashAlpha, 0, Time.deltaTime * 0.9f);
        flash.color = new Color(flashColor.r, flashColor.g, flashColor.b, flashAlpha);
    }
}
