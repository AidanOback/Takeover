using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// The game's look for every screen built from code (title, menus, settings, HUD): one font, one set of
// colours, rounded panels and buttons, and the few controls the menus need (slider, switch, chooser).
public static class UiKit
{
    // (The game renders in linear colour, where a dark panel has to be nearly opaque to look solid.)
    public static readonly Color Panel = new Color(0.06f, 0.075f, 0.105f, 1f);
    public static readonly Color PanelSoft = new Color(0.03f, 0.04f, 0.06f, 0.93f);
    public static readonly Color Well = new Color(0.025f, 0.032f, 0.048f, 1f);
    public static readonly Color Accent = new Color(0.3f, 0.95f, 0.78f);
    public static readonly Color Lava = new Color(1f, 0.45f, 0.12f);
    public static readonly Color Warn = new Color(1f, 0.85f, 0.35f);
    public static readonly Color Danger = new Color(1f, 0.42f, 0.34f);
    public static readonly Color Dim = new Color(1f, 1f, 1f, 0.62f);
    public static readonly Color ButtonColor = new Color(0.13f, 0.17f, 0.225f);
    public static readonly Color Backdrop = new Color(0f, 0.012f, 0.03f, 0.95f);

    private static Font font;
    private static Sprite rounded;
    private const int CornerPixels = 24;

    // Starts fresh when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { font = null; rounded = null; }

    // A clean system font when the computer has one, Unity's built-in font otherwise.
    public static Font Font
    {
        get
        {
            if (font != null) return font;
            try
            {
                var installed = new System.Collections.Generic.HashSet<string>(Font.GetOSInstalledFontNames());
                foreach (string name in new[] { "Bahnschrift", "Segoe UI", "Helvetica Neue", "Noto Sans", "DejaVu Sans" })
                    if (installed.Contains(name)) { font = Font.CreateDynamicFontFromOSFont(name, 24); break; }
            }
            catch (System.Exception) { }
            return font != null ? font : font = RuntimeArt.Font;
        }
    }

    // A white square with round corners, stretched without squashing the corners (9-slice).
    public static Sprite Rounded
    {
        get
        {
            if (rounded != null) return rounded;
            const int size = CornerPixels * 2 + 16;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave, name = "Rounded UI" };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float dx = Mathf.Max(0f, Mathf.Max(CornerPixels - px, px - (size - CornerPixels)));
                    float dy = Mathf.Max(0f, Mathf.Max(CornerPixels - py, py - (size - CornerPixels)));
                    float alpha = Mathf.Clamp01(CornerPixels - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            rounded = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(CornerPixels, CornerPixels, CornerPixels, CornerPixels));
            rounded.hideFlags = HideFlags.HideAndDontSave;
            return rounded;
        }
    }

    // Give an image round corners of this radius (in canvas units).
    public static Image Round(Image image, float radius)
    {
        image.sprite = Rounded;
        image.type = UnityEngine.UI.Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = CornerPixels / Mathf.Max(1f, radius);
        return image;
    }

    // Turns an object into a screen that scales with the window. Higher sorting order draws on top.
    public static RectTransform Canvas(GameObject host, int sortingOrder)
    {
        var rect = host.GetComponent<RectTransform>();
        if (rect == null) rect = host.AddComponent<RectTransform>();
        var canvas = host.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        var scaler = host.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        // The layout is drawn for 1280 x 720. On any other shape of window the canvas only ever gets larger than
        // that (wider or taller), so nothing built for it is cut off or pushed together.
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        host.AddComponent<GraphicRaycaster>();
        EnsureEventSystem();
        return rect;
    }

    // Makes sure something exists to pass mouse clicks to the buttons.
    public static void EnsureEventSystem()
    {
        if (EventSystem.current == null && Object.FindAnyObjectByType<EventSystem>() == null)
            new GameObject("UI EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
    }

    // An empty box to group other things in.
    public static RectTransform Group(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var obj = new GameObject(name, typeof(RectTransform));
        obj.transform.SetParent(parent, false);
        var rect = (RectTransform)obj.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position; rect.sizeDelta = size;
        return rect;
    }

    // A plain coloured rectangle.
    public static Image Image(string name, Transform parent, Color color, Vector2 position, Vector2 size)
    {
        var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        obj.transform.SetParent(parent, false);
        var rect = (RectTransform)obj.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position; rect.sizeDelta = size;
        var image = obj.GetComponent<Image>(); image.color = color; image.raycastTarget = false;
        return image;
    }

    // A rounded panel.
    public static Image Card(string name, Transform parent, Color color, Vector2 position, Vector2 size, float radius = 14f) =>
        Round(Image(name, parent, color, position, size), radius);

    // A menu window: a rounded panel with a thin lighter edge.
    public static Image Window(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var edge = Card(name, parent, new Color(1f, 1f, 1f, 0.09f), position, size + new Vector2(3, 3), 17f);
        var body = Card("Body", edge.transform, Panel, Vector2.zero, size, 16f);
        body.raycastTarget = true;
        return edge;
    }

    // A rectangle that covers the whole screen.
    public static Image FullScreen(string name, Transform parent, Color color)
    {
        var image = Image(name, parent, color, Vector2.zero, Vector2.zero);
        Stretch(image.rectTransform);
        return image;
    }

    // A piece of text.
    public static Text Label(string name, Transform parent, string value, Vector2 position, Vector2 size, int fontSize,
        TextAnchor alignment = TextAnchor.MiddleCenter)
    {
        var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        obj.transform.SetParent(parent, false);
        var text = obj.GetComponent<Text>();
        text.font = Font; text.fontSize = fontSize; text.text = value; text.color = Color.white;
        text.alignment = alignment; text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Overflow;
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        text.rectTransform.anchoredPosition = position; text.rectTransform.sizeDelta = size;
        return text;
    }

    // A small spaced-out heading in the accent colour.
    public static Text Heading(string name, Transform parent, string value, Vector2 position, Vector2 size, int fontSize = 24,
        TextAnchor alignment = TextAnchor.MiddleCenter)
    {
        var text = Label(name, parent, value, position, size, fontSize, alignment);
        text.color = Accent; text.fontStyle = FontStyle.Bold;
        return text;
    }

    // A button with text that runs `action` when clicked.
    public static Button Button(string name, Transform parent, string value, Vector2 position, Vector2 size, UnityAction action, int fontSize = 20)
    {
        var image = Card(name, parent, ButtonColor, position, size, Mathf.Min(12f, size.y * 0.28f));
        image.raycastTarget = true;
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = Color.white; colors.highlightedColor = new Color(1.5f, 1.75f, 1.65f); colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
        colors.selectedColor = Color.white; colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.45f);
        colors.colorMultiplier = 1.3f; colors.fadeDuration = 0.07f;
        button.colors = colors;
        button.onClick.AddListener(() => Sfx.Play2D(Sfx.Id.UiClick, 0.6f));
        if (action != null) button.onClick.AddListener(action);
        var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
        Label("Label", image.transform, value, Vector2.zero, size - new Vector2(16, 0), fontSize);
        return button;
    }

    // The one button on a screen that is the obvious thing to press.
    public static Button Primary(string name, Transform parent, string value, Vector2 position, Vector2 size, UnityAction action, int fontSize = 20)
    {
        var button = Button(name, parent, value, position, size, action, fontSize);
        button.GetComponent<Image>().color = new Color(0.2f, 0.72f, 0.6f);
        var label = button.GetComponentInChildren<Text>();
        label.color = new Color(0.02f, 0.07f, 0.06f); label.fontStyle = FontStyle.Bold;
        return button;
    }

    public static Text LabelOf(Button button) => button.GetComponentInChildren<Text>();

    // A box to type in.
    public static InputField Input(string name, Transform parent, string value, string placeholder, Vector2 position, Vector2 size)
    {
        var image = Card(name, parent, Well, position, size, 10f);
        image.raycastTarget = true;
        var field = image.gameObject.AddComponent<InputField>();
        var text = Label("Text", image.transform, "", Vector2.zero, size - new Vector2(28, 8), 20, TextAnchor.MiddleLeft);
        text.supportRichText = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        var hint = Label("Placeholder", image.transform, placeholder, Vector2.zero, size - new Vector2(28, 8), 20, TextAnchor.MiddleLeft);
        hint.color = new Color(1, 1, 1, 0.35f);
        field.textComponent = text; field.placeholder = hint; field.targetGraphic = image;
        field.selectionColor = new Color(0.3f, 0.95f, 0.78f, 0.35f);
        field.caretColor = Accent; field.customCaretColor = true;
        field.text = value;
        return field;
    }

    // A slider. `changed` runs whenever it is moved.
    public static Slider Slider(string name, Transform parent, Vector2 position, Vector2 size, float min, float max, float value,
        UnityAction<float> changed)
    {
        var root = Group(name, parent, position, size);
        var slider = root.gameObject.AddComponent<Slider>();
        var track = Card("Track", root, Well, Vector2.zero, new Vector2(size.x, 8), 4f);
        track.raycastTarget = true;
        // A taller invisible strip so the track is easy to grab.
        var grab = Image("Grab", root, Color.clear, Vector2.zero, size);
        grab.raycastTarget = true;
        var fillArea = Group("Fill area", root, Vector2.zero, new Vector2(size.x, 8));
        var fill = Card("Fill", fillArea, Accent, Vector2.zero, Vector2.zero, 4f);
        fill.rectTransform.anchorMin = Vector2.zero; fill.rectTransform.anchorMax = Vector2.one;
        fill.rectTransform.offsetMin = fill.rectTransform.offsetMax = Vector2.zero;
        var handleArea = Group("Handle area", root, Vector2.zero, new Vector2(size.x - 20, 20));
        var handle = Card("Handle", handleArea, Color.white, Vector2.zero, new Vector2(20, 20), 10f);
        handle.raycastTarget = true;
        handle.rectTransform.anchorMin = new Vector2(0, 0.5f); handle.rectTransform.anchorMax = new Vector2(0, 0.5f);
        slider.fillRect = fill.rectTransform; slider.handleRect = handle.rectTransform; slider.targetGraphic = handle;
        slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
        slider.minValue = min; slider.maxValue = max; slider.SetValueWithoutNotify(Mathf.Clamp(value, min, max));
        var navigation = slider.navigation; navigation.mode = Navigation.Mode.None; slider.navigation = navigation;
        if (changed != null) slider.onValueChanged.AddListener(changed);
        return slider;
    }

    // An on/off switch.
    public static Toggle Switch(string name, Transform parent, Vector2 position, bool value, UnityAction<bool> changed)
    {
        var track = Card(name, parent, Well, position, new Vector2(58, 30), 15f);
        track.raycastTarget = true;
        var toggle = track.gameObject.AddComponent<Toggle>();
        var off = Card("Off", track.transform, new Color(1f, 1f, 1f, 0.3f), new Vector2(-13, 0), new Vector2(22, 22), 11f);
        var on = Card("On", track.transform, Accent, Vector2.zero, new Vector2(52, 24), 12f);
        Card("Knob", on.transform, new Color(0.02f, 0.07f, 0.06f), new Vector2(13, 0), new Vector2(18, 18), 9f);
        toggle.targetGraphic = track; toggle.graphic = on;
        toggle.SetIsOnWithoutNotify(value);
        off.gameObject.SetActive(!value);
        toggle.onValueChanged.AddListener(v => { off.gameObject.SetActive(!v); Sfx.Play2D(Sfx.Id.UiClick, 0.5f); });
        var navigation = toggle.navigation; navigation.mode = Navigation.Mode.None; toggle.navigation = navigation;
        if (changed != null) toggle.onValueChanged.AddListener(changed);
        return toggle;
    }

    // "<  value  >": steps through a list. Returns the label that shows the current choice.
    public static Text Chooser(string name, Transform parent, Vector2 position, Vector2 size, UnityAction previous, UnityAction next)
    {
        var root = Group(name, parent, position, size);
        float arrow = size.y;
        Button("Previous", root, "<", new Vector2(-(size.x - arrow) * 0.5f, 0), new Vector2(arrow, size.y), previous, 18);
        Button("Next", root, ">", new Vector2((size.x - arrow) * 0.5f, 0), new Vector2(arrow, size.y), next, 18);
        var well = Card("Value", root, Well, Vector2.zero, new Vector2(size.x - arrow * 2 - 12, size.y), 10f);
        var label = Label("Text", well.transform, "", Vector2.zero, well.rectTransform.sizeDelta - new Vector2(16, 0), 16);
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.resizeTextForBestFit = true; label.resizeTextMinSize = 10; label.resizeTextMaxSize = 16;
        return label;
    }

    // Adds a soft shadow behind text or an image so it reads on any background.
    public static Shadow Shade(Graphic graphic, float distance = 2f, float alpha = 0.7f)
    {
        var shadow = graphic.gameObject.AddComponent<Shadow>();
        shadow.effectDistance = new Vector2(distance, -distance);
        shadow.effectColor = new Color(0, 0, 0, alpha);
        return shadow;
    }

    // Makes a rectangle fill its parent.
    public static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    // Pins a rectangle to a corner or edge of its parent.
    public static void Anchor(RectTransform rect, Vector2 anchor, Vector2 position)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
    }
}
