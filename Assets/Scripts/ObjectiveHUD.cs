using UnityEngine;
using UnityEngine.UI;

// The current objective, shown under the announcements until it changes. An empty string hides it.
public sealed class ObjectiveHUD : MonoBehaviour
{
    private static ObjectiveHUD instance;
    private Text label;
    private Image panel;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    public static void Clear() { if (instance != null) instance.Apply(""); }

    public static void Set(string text)
    {
        if (instance == null)
        {
            if (string.IsNullOrEmpty(text)) return;
            var go = new GameObject("Objective");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<ObjectiveHUD>();
            instance.Build();
        }
        instance.Apply(text);
    }

    private void Apply(string text)
    {
        if (label.text == text) return;
        label.text = text;
        panel.enabled = !string.IsNullOrEmpty(text);
    }

    private void Build()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 185;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);

        var back = new GameObject("Panel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        back.transform.SetParent(transform, false);
        panel = back.GetComponent<Image>();
        panel.color = new Color(0, 0, 0, 0.55f);
        panel.raycastTarget = false;
        var rect = panel.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0, -12);
        rect.sizeDelta = new Vector2(820, 78);

        var go = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(back.transform, false);
        label = go.GetComponent<Text>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 18;
        label.alignment = TextAnchor.MiddleCenter;
        label.color = Color.white;
        label.raycastTarget = false;
        var textRect = label.rectTransform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(12, 4);
        textRect.offsetMax = new Vector2(-12, -4);
        panel.enabled = false;
    }
}
