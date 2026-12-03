using UnityEngine;
using UnityEngine.UI;

public sealed class TutorialFinishedMessage : MonoBehaviour
{
    private void Start()
    {
        var canvas = gameObject.AddComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 200;
        var scale = gameObject.AddComponent<CanvasScaler>(); scale.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scale.referenceResolution = new Vector2(1280, 720);
        var label = new GameObject("tutorial finished", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        label.transform.SetParent(transform, false);
        var text = label.GetComponent<Text>(); text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.text = "tutorial finished"; text.fontSize = 44; text.alignment = TextAnchor.MiddleCenter;
        text.color = new Color(0.3f, 1f, 0.6f); text.raycastTarget = false;
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.7f);
        text.rectTransform.sizeDelta = new Vector2(700, 90);
        Destroy(gameObject, 6f);
    }
}
