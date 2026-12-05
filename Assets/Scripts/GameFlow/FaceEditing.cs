using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Opens the face editor from anywhere (the title screen and Settings > Character), not only at the lobby's
// face station. In a game it edits your player's face. Before that it edits the face saved on this computer,
// which your player then starts with. It uses the scene's own editor when there is one, and otherwise brings
// its own copy (Resources/FaceEditorCanvas). Done, the "use" key or Esc closes it again.
public sealed class FaceEditing : MonoBehaviour
{
    private const string ResourceName = "FaceEditorCanvas";
    private const int CopySortingOrder = 300;       // above the title screen and every HUD
    private static FaceEditing instance;
    private static PixelFace savedFace;
    private FaceEditor editor, wired;
    private PlayerLook look;
    private bool open;
    private int openedOnFrame = -1;

    // Starts fresh when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { instance = null; savedFace = null; }

    // The face that can be edited right now: your player's in a game, and the one saved on this computer when
    // you aren't in one (the title screen). Null for the moment in between, while a game is starting.
    public static PixelFace CurrentFace()
    {
        var manager = NetworkManager.Singleton;
        if (manager != null && manager.IsListening)
            return manager.LocalClient != null && manager.LocalClient.PlayerObject != null
                ? manager.LocalClient.PlayerObject.GetComponentInChildren<PixelFace>() : null;
        if (savedFace == null && !Application.isBatchMode) savedFace = PixelFace.CreateOffline();
        return savedFace;
    }

    // Opens the face editor for your own face. Returns false if it cannot open right now.
    public static bool Open()
    {
        var face = CurrentFace();
        if (face == null || FaceEditor.IsOpen || (!face.Offline && GameplayInput.IsGhost(face.OwnerClientId))) return false;
        if (instance == null)
        {
            var go = new GameObject("Face editing");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<FaceEditing>();
        }
        return instance.OpenFor(face);
    }

    // Finds or creates the editor window and points it at a face.
    private bool OpenFor(PixelFace face)
    {
        if (editor == null) editor = FindAnyObjectByType<FaceEditor>(FindObjectsInactive.Include);
        if (editor == null)
        {
            var prefab = Resources.Load<GameObject>(ResourceName);
            if (prefab == null) { GameMessageHUD.Show("The face editor isn't available in this level.", 2.5f); return false; }
            var copy = Instantiate(prefab);
            copy.name = prefab.name;
            editor = copy.GetComponentInChildren<FaceEditor>(true);
            if (editor == null) { Destroy(copy); return false; }
            var canvas = copy.GetComponentInChildren<Canvas>(true);
            if (canvas != null) canvas.sortingOrder = CopySortingOrder;
        }
        WireDone(editor);
        UiKit.EnsureEventSystem();
        look = face.GetComponentInChildren<PlayerLook>();
        editor.OpenEditor(face);
        if (!FaceEditor.IsOpen) return false;
        open = true;
        openedOnFrame = Time.frameCount;
        if (look != null) look.SetLookEnabled(false);
        return true;
    }

    // The editor's Done button was wired to the lobby's face station in the scene file. Opened from here,
    // it also has to close this.
    private void WireDone(FaceEditor target)
    {
        if (wired == target) return;
        wired = target;
        foreach (var button in target.GetComponentsInChildren<Button>(true))
        {
            var clicked = button.onClick;
            for (int i = 0; i < clicked.GetPersistentEventCount(); i++)
                if (clicked.GetPersistentMethodName(i) == nameof(FaceCustomizationStation.DoneEditing)) { clicked.AddListener(Close); break; }
        }
    }

    // Closes the editor and gives mouse-look back.
    private void Close()
    {
        if (!open) return;
        open = false;
        if (editor != null && editor.gameObject.activeSelf) editor.CloseEditor();
        if (look != null) look.SetLookEnabled(true);
    }

    // Closing waits for LateUpdate so the same Esc press can't also open the menu again.
    private void LateUpdate()
    {
        if (!open) return;
        if (!FaceEditor.IsOpen) { Close(); return; }
        if (Time.frameCount == openedOnFrame || Keyboard.current == null) return;
        // (Not when "use" is a mouse button: the editor is drawn in with clicks.)
        if (Keyboard.current.escapeKey.wasPressedThisFrame || (!GameKeys.OnMouse(GameKeys.Action.Use) && GameKeys.Pressed(GameKeys.Action.Use))) Close();
    }
}
