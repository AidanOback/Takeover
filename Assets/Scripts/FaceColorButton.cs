using UnityEngine;
using UnityEngine.UI;

// One colour square in the face editor's palette. Click it to paint with that colour.
public class FaceColorButton : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private Image buttonImage;

    private FaceEditor faceEditor;
    private int paletteIndex;

    private Outline outline;

    // Finds the outline that marks the chosen colour.
    private void Awake()
    {
        outline = GetComponent<Outline>();
    }

    // Tells the button which editor it belongs to, which colour it stands for, and paints it that colour.
    public void Setup(
        FaceEditor editor,
        int index,
        Color color
    )
    {
        faceEditor = editor;
        paletteIndex = index;

        if (buttonImage != null)
        {
            buttonImage.color = color;
        }

        SetSelected(false);
    }

    // Called by the button's click: pick this colour.
    public void SelectColor()
    {
        if (faceEditor == null)
            return;

        faceEditor.SelectPaletteColor(
            paletteIndex
        );
    }

    // Draws a thick outline around the square while its colour is the chosen one.
    public void SetSelected(bool selected)
    {
        if (outline == null)
            return;

        if (selected)
        {
            outline.effectColor =
                Color.white;

            outline.effectDistance =
                new Vector2(
                    3f,
                    -3f
                );
        }
        else
        {
            outline.effectColor =
                new Color(
                    0.1f,
                    0.1f,
                    0.1f,
                    1f
                );

            outline.effectDistance =
                new Vector2(
                    1.5f,
                    -1.5f
                );
        }
    }
}