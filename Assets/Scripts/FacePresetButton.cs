using UnityEngine;
using UnityEngine.UI;

// One face button in the editor: either a ready-made face or one of your save slots. Shows a small preview.
public class FacePresetButton : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private RawImage previewImage;

    [SerializeField] private GameObject emptySlotVisual;

    private Button button;

    private FaceEditor faceEditor;

    private bool isBuiltIn;
    private int presetIndex;

    private Texture2D ownedPreviewTexture;

    // Hooks up the click.
    private void Awake()
    {
        button = GetComponent<Button>();

        if (button != null)
        {
            button.onClick.AddListener(
                HandleClick
            );
        }
    }

    // Frees the preview picture when the button is destroyed.
    private void OnDestroy()
    {
        if (ownedPreviewTexture != null)
        {
            Destroy(
                ownedPreviewTexture
            );
        }
    }

    // Makes this a button for a ready-made face.
    public void SetupBuiltIn(
        FaceEditor editor,
        PixelFace pixelFace,
        int index
    )
    {
        faceEditor = editor;
        isBuiltIn = true;
        presetIndex = index;

        SetPreview(
            pixelFace.CreatePresetPreview(
                index
            )
        );

        if (emptySlotVisual != null)
        {
            emptySlotVisual.SetActive(false);
        }
    }

    // Makes this a button for one of your save slots. Empty slots show no picture.
    public void SetupCustom(
        FaceEditor editor,
        PixelFace pixelFace,
        int slotIndex
    )
    {
        faceEditor = editor;
        isBuiltIn = false;
        presetIndex = slotIndex;

        byte[] data =
            FacePresetStorage.LoadPreset(
                slotIndex
            );

        if (data == null)
        {
            ClearPreview();

            if (emptySlotVisual != null)
            {
                emptySlotVisual.SetActive(true);
            }

            return;
        }

        if (emptySlotVisual != null)
        {
            emptySlotVisual.SetActive(false);
        }

        SetPreview(
            pixelFace.CreatePreviewFromData(
                data
            )
        );
    }

    // Tells the editor which face was clicked.
    private void HandleClick()
    {
        if (faceEditor == null)
            return;

        if (isBuiltIn)
        {
            faceEditor.BuiltInPresetClicked(
                presetIndex
            );
        }
        else
        {
            faceEditor.CustomPresetClicked(
                presetIndex
            );
        }
    }

    // Shows a new preview picture and throws away the old one.
    private void SetPreview(
        Texture2D newTexture
    )
    {
        ClearPreview();

        ownedPreviewTexture =
            newTexture;

        if (previewImage != null)
        {
            previewImage.texture =
                ownedPreviewTexture;

            previewImage.enabled =
                ownedPreviewTexture != null;
        }
    }

    // Removes the preview picture.
    private void ClearPreview()
    {
        if (ownedPreviewTexture != null)
        {
            Destroy(
                ownedPreviewTexture
            );

            ownedPreviewTexture = null;
        }

        if (previewImage != null)
        {
            previewImage.texture = null;
            previewImage.enabled = false;
        }
    }
}