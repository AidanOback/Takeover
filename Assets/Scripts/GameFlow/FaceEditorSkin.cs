using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The face editor was laid out by hand in the scene before the menus had a look of their own. This gives it
// that look when it opens (colours and rounded corners only; nothing moves): a solid dark panel, dark preset
// tiles, and buttons like the other menus'. The colour swatches and the drawing itself are left alone.
public static class FaceEditorSkin
{
    private static readonly HashSet<GameObject> done = new HashSet<GameObject>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => done.Clear();

    // Restyles the face editor's window so it matches the rest of the menus. Done once per window.
    public static void Apply(GameObject panel)
    {
        if (panel == null || !done.Add(panel)) return;
        var back = panel.GetComponent<Image>();
        if (back != null)
        {
            // A little lighter than the menus' panels, so the black and navy colour swatches still show on it.
            back.color = new Color(0.12f, 0.15f, 0.2f, 1f);
            UiKit.Round(back, 18f);
        }
        foreach (var button in panel.GetComponentsInChildren<Button>(true))
        {
            var image = button.targetGraphic as Image;
            if (image == null) continue;
            var label = button.GetComponentInChildren<TMP_Text>(true);
            bool preset = button.GetComponent<FacePresetButton>() != null;
            // A colour swatch: a button with no words on it.
            if (!preset && label == null) continue;
            bool primary = !preset && button.name.StartsWith("Done");
            image.color = preset ? UiKit.Well : primary ? UiKit.Accent : new Color(0.24f, 0.3f, 0.38f);
            UiKit.Round(image, preset ? 8f : 10f);
            var colors = button.colors;
            colors.normalColor = new Color(0.9f, 0.9f, 0.9f);
            colors.highlightedColor = Color.white;
            colors.selectedColor = new Color(0.9f, 0.9f, 0.9f);
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f);
            button.colors = colors;
            if (label != null) label.color = primary ? new Color(0.02f, 0.07f, 0.08f) : preset ? UiKit.Dim : Color.white;
        }
        // Words that are not on a button (the "pick a slot" line, the confirmation question).
        foreach (var text in panel.GetComponentsInChildren<TMP_Text>(true))
            if (text.GetComponentInParent<Button>() == null) text.color = Color.white;
    }
}
