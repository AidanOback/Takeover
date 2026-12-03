using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// Small helpers for building uGUI screens from code (title, end screens, level HUD), in the same style as HotbarHUD.
public static class UiKit
{
    public static readonly Color Panel = new Color(0.055f, 0.075f, 0.105f, 0.94f);
    public static readonly Color Accent = new Color(0.3f, 0.95f, 0.78f);
    public static readonly Color Lava = new Color(1f, 0.45f, 0.12f);
    public static readonly Color ButtonColor = new Color(0.13f, 0.19f, 0.24f);
    public static readonly Color ButtonHover = new Color(0.2f, 0.32f, 0.38f);

    public static RectTransform Canvas(GameObject host, int sortingOrder)
    {
        var rect = host.GetComponent<RectTransform>();
        if (rect == null) rect = host.AddComponent<RectTransform>();
        var canvas = host.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        var scaler = host.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.matchWidthOrHeight = 0.5f;
        host.AddComponent<GraphicRaycaster>();
        EnsureEventSystem();
        return rect;
    }

    public static void EnsureEventSystem()
    {
        if (EventSystem.current == null && Object.FindAnyObjectByType<EventSystem>() == null)
            new GameObject("UI EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
    }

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

    public static Image FullScreen(string name, Transform parent, Color color)
    {
        var image = Image(name, parent, color, Vector2.zero, Vector2.zero);
        var rect = image.rectTransform;
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return image;
    }

    public static Text Label(string name, Transform parent, string value, Vector2 position, Vector2 size, int fontSize,
        TextAnchor alignment = TextAnchor.MiddleCenter)
    {
        var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        obj.transform.SetParent(parent, false);
        var text = obj.GetComponent<Text>();
        text.font = RuntimeArt.Font; text.fontSize = fontSize; text.text = value; text.color = Color.white;
        text.alignment = alignment; text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Overflow;
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        text.rectTransform.anchoredPosition = position; text.rectTransform.sizeDelta = size;
        return text;
    }

    public static Button Button(string name, Transform parent, string value, Vector2 position, Vector2 size, UnityAction action, int fontSize = 20)
    {
        var image = Image(name, parent, ButtonColor, position, size);
        image.raycastTarget = true;
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = Color.white; colors.highlightedColor = new Color(1.5f, 1.7f, 1.6f); colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
        colors.colorMultiplier = 1.3f;
        button.colors = colors;
        button.onClick.AddListener(() => Sfx.Play2D(Sfx.Id.UiClick, 0.6f));
        if (action != null) button.onClick.AddListener(action);
        var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
        Label("Label", image.transform, value, Vector2.zero, size - new Vector2(16, 0), fontSize);
        return button;
    }

    public static InputField Input(string name, Transform parent, string value, string placeholder, Vector2 position, Vector2 size)
    {
        var image = Image(name, parent, new Color(0.03f, 0.04f, 0.06f, 1f), position, size);
        image.raycastTarget = true;
        var field = image.gameObject.AddComponent<InputField>();
        var text = Label("Text", image.transform, "", Vector2.zero, size - new Vector2(24, 8), 20, TextAnchor.MiddleLeft);
        text.supportRichText = false;
        var hint = Label("Placeholder", image.transform, placeholder, Vector2.zero, size - new Vector2(24, 8), 20, TextAnchor.MiddleLeft);
        hint.color = new Color(1, 1, 1, 0.35f);
        field.textComponent = text; field.placeholder = hint; field.targetGraphic = image;
        field.text = value;
        return field;
    }

    public static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}
