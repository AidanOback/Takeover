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

    // Hooks up the editor's "Done" button.
    private void Awake()
    {
        WireDoneButton();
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

    // If the station is switched off while the editor is open, close the editor.
    private void OnDisable()
    {
        if (editorOpen) CloseEditor();
    }

    // A player walked up to the station. If it is the player on this machine, remember their face.
    private void OnTriggerEnter(Collider other)
    {
        PixelFace pixelFace =
            other.GetComponentInParent<PixelFace>();

        if (pixelFace == null)
            return;

        if (!Team.IsMine(pixelFace))
            return;

        localPlayerColliders.Add(other);

        nearbyPlayerFace = pixelFace;

        nearbyPlayerLook =
            pixelFace.GetComponentInChildren<PlayerLook>();
    }

    // A player walked away from the station.
    private void OnTriggerExit(Collider other)
    {
        PixelFace pixelFace =
            other.GetComponentInParent<PixelFace>();

        if (pixelFace == null)
            return;

        if (!Team.IsMine(pixelFace))
            return;

        localPlayerColliders.Remove(other);

        if (localPlayerColliders.Count > 0)
            return;

        PlayerLeft();
    }

    // The local player is gone: close the editor and forget them.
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

    // Every frame: show the "press to edit" hint when you are close, and open the editor on the key press.
    private void Update()
    {
        if (localPlayerColliders.Count > 0 && !PlayerStillHere()) PlayerLeft();

        bool canOpen = nearbyPlayerFace != null && !editorOpen && !GameplayInput.Blocked &&
            !GameplayInput.IsGhost(nearbyPlayerFace.OwnerClientId);
        if (canOpen) GameHud.Hint(GameKeys.Name(GameKeys.Action.Use) + "   •   edit your face", 3);

        if (canOpen && GameKeys.Pressed(GameKeys.Action.Use))
        {
            OpenEditor();
            openedOnFrame = Time.frameCount;
        }
    }

    // Closing waits for LateUpdate so the same Esc press can't also open the pause menu.
    private void LateUpdate()
    {
        if (!editorOpen || Time.frameCount == openedOnFrame || Keyboard.current == null) return;
        // (Not when "use" is a mouse button: the editor is drawn in with clicks.)
        if (Keyboard.current.escapeKey.wasPressedThisFrame || (!GameKeys.OnMouse(GameKeys.Action.Use) && GameKeys.Pressed(GameKeys.Action.Use)))
            CloseEditor();
    }

    // Opens the face editor and stops the player from moving or looking around meanwhile.
    private void OpenEditor()
    {
        if (nearbyPlayerFace == null || faceEditor == null)
            return;

        if (!Team.IsMine(nearbyPlayerFace))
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

    // Closes the face editor and gives control back.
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

    // Called by the "Done" button.
    public void DoneEditing()
    {
        CloseEditor();
    }
}
