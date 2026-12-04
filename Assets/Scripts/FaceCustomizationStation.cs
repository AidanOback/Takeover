using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Stand next to it and press E to edit your face. Done, E or Esc closes the editor again.
public class FaceCustomizationStation : MonoBehaviour
{
    [Header("Editor")]
    [SerializeField] private FaceEditor faceEditor;

    private PixelFace nearbyPlayerFace;
    private PlayerLook nearbyPlayerLook;

    private readonly HashSet<Collider> localPlayerColliders =
        new HashSet<Collider>();

    private bool editorOpen = false;
    private int openedOnFrame = -1;

    private GameObject promptCanvas;
    private Text prompt;

    private void Awake()
    {
        WireDoneButton();

        promptCanvas = new GameObject("Face station prompt");
        var root = UiKit.Canvas(promptCanvas, 85);
        prompt = UiKit.Label("Prompt", root, "", new Vector2(0, -62), new Vector2(600, 30), 17);
        prompt.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1, -1);
    }

    // The Done button is wired to a station in the scene file. If that link is missing
    // (the editor was copied into another scene), point it at this station.
    private void WireDoneButton()
    {
        if (faceEditor == null) return;
        foreach (var button in faceEditor.GetComponentsInChildren<Button>(true))
        {
            var clicked = button.onClick;
            for (int i = 0; i < clicked.GetPersistentEventCount(); i++)
            {
                if (clicked.GetPersistentMethodName(i) != nameof(DoneEditing)) continue;
                if (clicked.GetPersistentTarget(i) != this) clicked.AddListener(DoneEditing);
                break;
            }
        }
    }

    private void OnDestroy()
    {
        if (promptCanvas != null) Destroy(promptCanvas);
    }

    private void OnDisable()
    {
        if (editorOpen) CloseEditor();
        if (prompt != null) prompt.text = "";
    }

    private void OnTriggerEnter(Collider other)
    {
        PixelFace pixelFace =
            other.GetComponentInParent<PixelFace>();

        if (pixelFace == null)
            return;

        if (!pixelFace.IsOwner)
            return;

        localPlayerColliders.Add(other);

        nearbyPlayerFace = pixelFace;

        nearbyPlayerLook =
            pixelFace.GetComponentInChildren<PlayerLook>();
    }

    private void OnTriggerExit(Collider other)
    {
        PixelFace pixelFace =
            other.GetComponentInParent<PixelFace>();

        if (pixelFace == null)
            return;

        if (!pixelFace.IsOwner)
            return;

        localPlayerColliders.Remove(other);

        if (localPlayerColliders.Count > 0)
            return;

        PlayerLeft();
    }

    private void PlayerLeft()
    {
        localPlayerColliders.Clear();

        if (editorOpen)
        {
            CloseEditor();
        }

        nearbyPlayerFace = null;
        nearbyPlayerLook = null;
    }

    // A respawn or a teleport moves the player without the trigger noticing.
    private bool PlayerStillHere()
    {
        if (nearbyPlayerFace == null) return false;
        foreach (var area in GetComponents<Collider>())
            if (area.isTrigger && area.bounds.SqrDistance(nearbyPlayerFace.transform.position) < 2.25f) return true;
        return false;
    }

    private void Update()
    {
        if (localPlayerColliders.Count > 0 && !PlayerStillHere()) PlayerLeft();

        bool canOpen = nearbyPlayerFace != null && !editorOpen && !GameplayInput.Blocked &&
            !GameplayInput.IsGhost(nearbyPlayerFace.OwnerClientId);
        prompt.text = canOpen ? "Press E to edit your face" : "";

        if (canOpen && Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame)
        {
            OpenEditor();
            openedOnFrame = Time.frameCount;
        }
    }

    // Closing waits for LateUpdate so the same Esc press can't also open the pause menu.
    private void LateUpdate()
    {
        if (!editorOpen || Time.frameCount == openedOnFrame || Keyboard.current == null) return;
        if (Keyboard.current.escapeKey.wasPressedThisFrame || Keyboard.current.eKey.wasPressedThisFrame)
            CloseEditor();
    }

    private void OpenEditor()
    {
        if (nearbyPlayerFace == null || faceEditor == null)
            return;

        if (!nearbyPlayerFace.IsOwner)
            return;

        faceEditor.OpenEditor(
            nearbyPlayerFace
        );

        editorOpen = true;

        if (nearbyPlayerLook != null)
        {
            nearbyPlayerLook.SetLookEnabled(
                false
            );
        }
    }

    private void CloseEditor()
    {
        if (!editorOpen)
            return;

        if (faceEditor != null) faceEditor.CloseEditor();

        editorOpen = false;

        if (nearbyPlayerLook != null)
        {
            nearbyPlayerLook.SetLookEnabled(
                true
            );
        }
    }

    public void DoneEditing()
    {
        CloseEditor();
    }
}
