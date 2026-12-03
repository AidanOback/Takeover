using UnityEngine;
using UnityEngine.UI;

// One line of text near the top of the screen for game announcements.
public sealed class GameMessageHUD : MonoBehaviour
{
    private static GameMessageHUD instance;
    private Text label;
    private CanvasGroup group;
    private float hideAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    // style: 0 = info, 1 = warning, 2 = death
    public static void Show(string text, float seconds, byte style = 0)
    {
        if (instance == null)
        {
            var go = new GameObject("Game messages");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<GameMessageHUD>();
            instance.Build();
        }
        instance.label.text = text;
        instance.label.color = style == 2 ? new Color(1f, 0.35f, 0.3f) : style == 1 ? new Color(0.85f, 0.55f, 1f) : new Color(0.9f, 0.95f, 1f);
        instance.hideAt = Time.unscaledTime + seconds;
        instance.group.alpha = 1;
    }

    private void Build()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 190;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        group = gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        var go = new GameObject("Message", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text), typeof(Outline));
        go.transform.SetParent(transform, false);
        label = go.GetComponent<Text>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 30;
        label.alignment = TextAnchor.MiddleCenter;
        label.raycastTarget = false;
        go.GetComponent<Outline>().effectColor = new Color(0, 0, 0, 0.8f);
        var rect = label.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.82f);
        rect.sizeDelta = new Vector2(1100, 80);
    }

    private void Update()
    {
        float remaining = hideAt - Time.unscaledTime;
        group.alpha = Mathf.Clamp01(remaining / 0.5f);
    }
}
