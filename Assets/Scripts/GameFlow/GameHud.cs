using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Everything written on screen while playing, on one canvas with one place for each thing, so two pieces of
// text can never sit on top of each other at any window size:
//   - top centre: one column. A card (the lobby, the objective or the ghost task), then announcements,
//     short notices, the finish-pad count and the big text (level name, countdown), each under the last.
//   - top left: whose lobby this is.      - top right: the level's progress and clock.
//   - centre: the crosshair, with one line under it for "press this".
// The older classes (LevelHUD, GameMessageHUD, ObjectiveHUD) still exist and send their text here.
public sealed class GameHud : MonoBehaviour
{
    public const int LobbyCard = 0, ObjectiveCard = 1, GhostCard = 2;
    private const float Stale = 0.25f;      // a value nobody refreshed for this long is gone

    private static GameHud instance;
    private static bool quitting;
    private RectTransform root, column;
    private Canvas canvas;
    private Image flash, card, statusPanel, cornerPanel, dot;
    private Text cardTitle, cardBody, cardFoot, announce, toast, count, big, status, corner, cornerSmall, hint;
    private Image[] ticks;
    private readonly string[] cardTitles = new string[3], cardBodies = new string[3], cardFeet = new string[3];
    private readonly Color[] cardTints = new Color[3];
    private float announceUntil, toastUntil, bigUntil, bigSeconds, flashAlpha;
    private Color flashColor, bigColor;
    private string bigText = "", countdownText = "", statusText = "", cornerText = "", cornerSmallText = "", countText = "", hintText = "";
    private float countdownAt = -10f, statusAt = -10f, cornerAt = -10f, countAt = -10f, hintAt = -10f;
    private int hintPriority;

    // Starts fresh when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { instance = null; quitting = false; }

    private static GameHud Instance
    {
        get
        {
            if (instance != null || quitting) return instance;
            var go = new GameObject("Game HUD");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<GameHud>();
            instance.Build();
            return instance;
        }
    }

    // Other screen-space things that follow the world (the ghost's target marker) go on this canvas too.
    public static RectTransform Layer => Instance != null ? Instance.root : null;

    // ---------------- what other scripts call ----------------
    // The card at the top. Each owner has its own slot; the highest slot with something in it shows.
    public static void SetCard(int slot, string title, string body, string foot = "", Color? tint = null)
    {
        var hud = Instance;
        if (hud == null || slot < 0 || slot >= hud.cardTitles.Length) return;
        hud.cardTitles[slot] = title ?? ""; hud.cardBodies[slot] = body ?? ""; hud.cardFeet[slot] = foot ?? "";
        hud.cardTints[slot] = tint ?? UiKit.Accent;
    }

    // Empties one of the info cards.
    public static void ClearCard(int slot)
    {
        if (instance == null || slot < 0 || slot >= instance.cardTitles.Length) return;
        instance.cardTitles[slot] = instance.cardBodies[slot] = instance.cardFeet[slot] = "";
    }

    // style: 0 = info, 1 = warning (possession), 2 = death
    public static void Announce(string text, float seconds, byte style = 0)
    {
        var hud = Instance;
        if (hud == null) return;
        hud.announce.text = text;
        hud.announce.color = style == 2 ? UiKit.Danger : style == 1 ? new Color(0.85f, 0.6f, 1f) : new Color(0.92f, 0.96f, 1f);
        hud.announceUntil = Time.unscaledTime + seconds;
    }

    // style: 0 = plain, 1 = bad, 2 = caution, 3 = good
    public static void Toast(string text, int style = 0)
    {
        var hud = Instance;
        if (hud == null) return;
        hud.toast.text = text;
        hud.toast.color = style == 1 ? UiKit.Danger : style == 2 ? UiKit.Warn : style == 3 ? UiKit.Accent : Color.white;
        hud.toastUntil = Time.unscaledTime + 3f;
    }

    // Flashes the whole screen in a colour for a moment.
    public static void Flash(Color color)
    {
        var hud = Instance;
        if (hud == null) return;
        hud.flashColor = color; hud.flashAlpha = color.a;
    }

    // Large text that fades out by itself (a level's name).
    public static void Big(string text, Color color, float seconds)
    {
        var hud = Instance;
        if (hud == null) return;
        hud.bigText = text ?? ""; hud.bigColor = color; hud.bigSeconds = seconds; hud.bigUntil = Time.unscaledTime + seconds;
    }

    // The following are sent every frame by whoever owns them, and disappear when that stops.
    public static void Countdown(string text) { var hud = Instance; if (hud != null) { hud.countdownText = text ?? ""; hud.countdownAt = Time.unscaledTime; } }
    // Sets the status line. It fades by itself if it is not set again.
    public static void Status(string text) { var hud = Instance; if (hud != null) { hud.statusText = text ?? ""; hud.statusAt = Time.unscaledTime; } }
    // Sets the big countdown number.
    public static void Count(string text) { var hud = Instance; if (hud != null) { hud.countText = text ?? ""; hud.countAt = Time.unscaledTime; } }
    // Sets the text in the corner (a main line and a small line under it).
    public static void Corner(string text, string small)
    {
        var hud = Instance;
        if (hud == null) return;
        hud.cornerText = text ?? ""; hud.cornerSmallText = small ?? ""; hud.cornerAt = Time.unscaledTime;
    }

    // The line under the crosshair ("E", "Hold E"...). When several things ask in a frame, the highest priority wins.
    public static void Hint(string text, int priority = 0)
    {
        var hud = Instance;
        if (hud == null || string.IsNullOrEmpty(text)) return;
        if (Time.unscaledTime - hud.hintAt < Stale && Time.frameCount == hud.hintFrame && priority < hud.hintPriority) return;
        hud.hintText = text; hud.hintPriority = priority; hud.hintAt = Time.unscaledTime; hud.hintFrame = Time.frameCount;
    }
    private int hintFrame = -1;

    // ---------------- building ----------------
    private void Build()
    {
        root = UiKit.Canvas(gameObject, 90);
        canvas = GetComponent<Canvas>();
        GetComponent<GraphicRaycaster>().enabled = false;   // nothing here is clickable
        flash = UiKit.FullScreen("Flash", root, Color.clear);

        // Top centre: everything in one column, each line under the one before.
        var columnObject = new GameObject("Top column", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        columnObject.transform.SetParent(root, false);
        column = (RectTransform)columnObject.transform;
        column.anchorMin = new Vector2(0, 1); column.anchorMax = new Vector2(1, 1); column.pivot = new Vector2(0.5f, 1);
        column.offsetMin = new Vector2(290, 0); column.offsetMax = new Vector2(-290, -14);
        var layout = columnObject.GetComponent<VerticalLayoutGroup>();
        layout.childAlignment = TextAnchor.UpperCenter; layout.spacing = 8;
        layout.childControlWidth = true; layout.childControlHeight = true;
        layout.childForceExpandWidth = false; layout.childForceExpandHeight = false;
        columnObject.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var cardObject = new GameObject("Card", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
        cardObject.transform.SetParent(column, false);
        card = UiKit.Round(cardObject.GetComponent<Image>(), 14f);
        card.color = UiKit.PanelSoft; card.raycastTarget = false;
        cardObject.GetComponent<LayoutElement>().minWidth = 300;
        var cardLayout = cardObject.GetComponent<VerticalLayoutGroup>();
        cardLayout.padding = new RectOffset(22, 22, 9, 10); cardLayout.spacing = 1; cardLayout.childAlignment = TextAnchor.UpperCenter;
        cardLayout.childControlWidth = true; cardLayout.childControlHeight = true;
        cardLayout.childForceExpandWidth = false; cardLayout.childForceExpandHeight = false;
        cardTitle = Line("Title", cardObject.transform, 19, FontStyle.Bold, false);
        cardBody = Line("Body", cardObject.transform, 16, FontStyle.Normal, false);
        cardFoot = Line("Foot", cardObject.transform, 13, FontStyle.Normal, false);
        cardFoot.color = UiKit.Dim;

        announce = Line("Announcement", column, 26, FontStyle.Bold, true);
        toast = Line("Notice", column, 21, FontStyle.Normal, true);
        count = Line("Finish count", column, 18, FontStyle.Bold, true);
        count.color = new Color(0.4f, 1f, 0.55f);
        big = Line("Big text", column, 44, FontStyle.Bold, true);

        // Top right: level progress.
        statusPanel = UiKit.Card("Status", root, UiKit.PanelSoft, Vector2.zero, new Vector2(262, 34), 12f);
        UiKit.Anchor(statusPanel.rectTransform, new Vector2(1, 1), new Vector2(-14, -14));
        status = UiKit.Label("Text", statusPanel.transform, "", Vector2.zero, new Vector2(246, 30), 15);
        status.horizontalOverflow = HorizontalWrapMode.Overflow;

        // Top left: whose lobby.
        cornerPanel = UiKit.Card("Lobby name", root, UiKit.PanelSoft, Vector2.zero, new Vector2(262, 48), 12f);
        UiKit.Anchor(cornerPanel.rectTransform, new Vector2(0, 1), new Vector2(14, -14));
        corner = UiKit.Label("Name", cornerPanel.transform, "", new Vector2(0, 8), new Vector2(238, 22), 16, TextAnchor.MiddleLeft);
        corner.fontStyle = FontStyle.Bold; corner.horizontalOverflow = HorizontalWrapMode.Overflow;
        cornerSmall = UiKit.Label("Detail", cornerPanel.transform, "", new Vector2(0, -11), new Vector2(238, 18), 12, TextAnchor.MiddleLeft);
        cornerSmall.color = UiKit.Dim; cornerSmall.horizontalOverflow = HorizontalWrapMode.Overflow;

        // Centre: crosshair, hit marker, and one line under it.
        dot = UiKit.Card("Crosshair", root, Color.white, Vector2.zero, new Vector2(6, 6), 3f);
        dot.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.55f);
        ticks = new Image[4];
        for (int i = 0; i < 4; i++)
        {
            float angle = 45f + i * 90f;
            Vector2 direction = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
            ticks[i] = UiKit.Image("Hit tick", root, Color.white, direction * 13f, new Vector2(9, 2.5f));
            ticks[i].rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
        }
        hint = UiKit.Label("Hint", root, "", new Vector2(0, -44), new Vector2(620, 28), 17);
        UiKit.Shade(hint, 1.5f, 0.85f);
        SceneManager.activeSceneChanged += OnSceneChanged;
        Refresh();
    }

    // Makes one line of HUD text.
    private static Text Line(string name, Transform parent, int size, FontStyle style, bool shadow)
    {
        var text = UiKit.Label(name, parent, "", Vector2.zero, new Vector2(100, 30), size);
        text.fontStyle = style;
        if (shadow) UiKit.Shade(text, Mathf.Max(1.5f, size * 0.06f), 0.85f);
        return text;
    }

    // Stops listening for scene changes when the HUD is destroyed.
    private void OnDestroy()
    {
        SceneManager.activeSceneChanged -= OnSceneChanged;
        if (instance == this) instance = null;
    }

    private void OnApplicationQuit() => quitting = true;

    // A new scene starts with a clean screen: whatever belongs to it is sent again.
    private void OnSceneChanged(Scene from, Scene to)
    {
        for (int i = 0; i < cardTitles.Length; i++) ClearCard(i);
        bigUntil = toastUntil = 0f;
        bigText = "";
    }

    // ---------------- every frame ----------------
    private void LateUpdate() => Refresh();

    // Shows or hides a line of text and updates what it says, only touching it when something changed.
    private static void Show(Text text, string value, bool visible)
    {
        visible &= !string.IsNullOrEmpty(value);
        if (text.gameObject.activeSelf != visible) text.gameObject.SetActive(visible);
        if (visible && text.text != value) text.text = value;
    }

    // Every frame: decide which HUD lines are showing and what they say.
    private void Refresh()
    {
        float now = Time.unscaledTime;
        var manager = NetworkManager.Singleton;
        bool inGame = manager != null && manager.IsListening && manager.LocalClient != null && manager.LocalClient.PlayerObject != null;
        if (canvas.enabled != inGame) canvas.enabled = inGame;
        if (!inGame) { flashAlpha = 0f; announceUntil = toastUntil = bigUntil = 0f; return; }

        // The face editor fills the screen with its own controls.
        bool clear = FaceEditor.IsOpen;
        if (column.gameObject.activeSelf == clear) column.gameObject.SetActive(!clear);

        int slot = -1;
        for (int i = cardTitles.Length - 1; i >= 0 && slot < 0; i--)
            if (!string.IsNullOrEmpty(cardTitles[i]) || !string.IsNullOrEmpty(cardBodies[i])) slot = i;
        if (card.gameObject.activeSelf != (slot >= 0)) card.gameObject.SetActive(slot >= 0);
        if (slot >= 0)
        {
            Show(cardTitle, cardTitles[slot], true);
            Show(cardBody, cardBodies[slot], true);
            Show(cardFoot, cardFeet[slot], true);
            cardTitle.color = cardTints[slot];
        }

        float announceAlpha = Mathf.Clamp01((announceUntil - now) * 2f);
        Show(announce, announce.text, announceAlpha > 0f);
        var c = announce.color; c.a = announceAlpha; announce.color = c;

        float toastAlpha = Mathf.Clamp01((toastUntil - now) * 2f);
        Show(toast, toast.text, toastAlpha > 0f);
        c = toast.color; c.a = toastAlpha; toast.color = c;

        Show(count, countText, now - countAt < Stale);

        bool counting = now - countdownAt < Stale && countdownText != "";
        float bigAlpha = Mathf.Clamp01(bigUntil - now);
        if (counting)
        {
            Show(big, countdownText, true);
            big.fontSize = 84; big.color = new Color(0.4f, 1f, 0.6f);
        }
        else
        {
            Show(big, bigText, bigAlpha > 0f);
            big.fontSize = 40; big.color = new Color(bigColor.r, bigColor.g, bigColor.b, bigAlpha);
        }

        bool showStatus = now - statusAt < Stale && statusText != "" && !clear;
        if (statusPanel.gameObject.activeSelf != showStatus) statusPanel.gameObject.SetActive(showStatus);
        if (showStatus && status.text != statusText) status.text = statusText;

        bool showCorner = now - cornerAt < Stale && cornerText != "" && !clear;
        if (cornerPanel.gameObject.activeSelf != showCorner) cornerPanel.gameObject.SetActive(showCorner);
        if (showCorner)
        {
            if (corner.text != cornerText) corner.text = cornerText;
            if (cornerSmall.text != cornerSmallText) cornerSmall.text = cornerSmallText;
        }

        // Crosshair: brighter and larger with someone in reach, and a tick mark when a shove lands.
        bool blocked = GameplayInput.Blocked;
        ulong me = manager.LocalClientId;
        bool ghost = GameplayInput.IsGhost(me);
        bool aiming = !blocked && (!ghost || TutorialCourse.Instance != null || GhostPuzzleManager.Instance != null);
        if (dot.gameObject.activeSelf != aiming) dot.gameObject.SetActive(aiming);
        var combat = PlayerCombat.Local;
        bool target = aiming && !ghost && combat != null && combat.HasTarget;
        dot.color = target ? UiKit.Accent : new Color(1f, 1f, 1f, 0.9f);
        dot.rectTransform.sizeDelta = Vector2.one * (target ? 9f : 6f);
        float hit = combat != null ? Mathf.Clamp01(1f - (Time.time - combat.LastHitAt) / 0.28f) : 0f;
        foreach (var tick in ticks)
        {
            if (tick.gameObject.activeSelf != (hit > 0f)) tick.gameObject.SetActive(hit > 0f);
            tick.color = new Color(1f, 1f, 1f, hit);
        }

        Show(hint, hintText, !blocked && now - hintAt < Stale);

        flashAlpha = Mathf.MoveTowards(flashAlpha, 0, Time.unscaledDeltaTime * 0.9f);
        flash.color = new Color(flashColor.r, flashColor.g, flashColor.b, flashAlpha);
    }
}
