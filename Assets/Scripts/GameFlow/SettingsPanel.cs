using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// The Settings window, used by the title screen and the Esc menu: your character (name and face), controls,
// sound and voice chat, the picture, and which key does what. Everything is saved on this computer as soon as
// it is changed.
public sealed class SettingsPanel : MonoBehaviour
{
    private const float LabelX = -215f, ControlX = 185f, RowStep = 56f, FirstRow = 108f;
    private static readonly string[] TabNames = { "CHARACTER", "CONTROLS", "SOUND", "PICTURE", "KEYS" };

    private readonly GameObject[] pages = new GameObject[TabNames.Length];
    private readonly Image[] tabs = new Image[TabNames.Length];
    private int page;
    private UnityAction editFace;

    private InputField nameField;
    private RawImage facePreview;
    private Text faceNote;
    private Button faceButton;
    private Slider sensitivity, fov, volume;
    private Text sensitivityValue, fovValue, volumeValue, micName, micStatus, resolutionName, qualityName;
    private Toggle invert, arrow, voice, suppression, fullscreen, vSync;
    private Image micLevel;
    private List<Vector2Int> resolutions = new List<Vector2Int>();
    private int resolutionIndex;
    private string[] microphones = new string[0];

    // Keys: one button per action. Clicking one makes it wait for the next key or mouse button.
    private const int KeyRowsLeft = 8;   // 8 left, 6 right plus the two keys that can't be changed
    private readonly Text[] keyNames = new Text[GameKeys.Count];
    private Text keyNote;
    private Button keyReset;
    private GameObject keyCatcher;
    private int listening = -1, listeningSince;

    // `back` closes the window. `editFace` opens the face editor.
    public static SettingsPanel Create(Transform parent, UnityAction back, UnityAction editFace = null)
    {
        var window = UiKit.Window("Settings", parent, Vector2.zero, new Vector2(880, 580));
        var panel = window.gameObject.AddComponent<SettingsPanel>();
        panel.editFace = editFace;
        panel.Build(window.transform, back);
        return panel;
    }

    // Builds the settings window: the tabs along the top and one page for each.
    private void Build(Transform root, UnityAction back)
    {
        UiKit.Heading("Heading", root, "SETTINGS", new Vector2(0, 250), new Vector2(600, 40), 28);
        float width = 156, gap = 8, x = -(TabNames.Length - 1) * (width + gap) * 0.5f;
        for (int i = 0; i < TabNames.Length; i++)
        {
            int index = i;
            var tab = UiKit.Button("Tab " + TabNames[i], root, TabNames[i], new Vector2(x, 196), new Vector2(width, 40), () => Show(index), 15);
            tabs[i] = tab.GetComponent<Image>();
            x += width + gap;
            pages[i] = UiKit.Group(TabNames[i], root, new Vector2(0, -20), new Vector2(840, 400)).gameObject;
        }
        UiKit.Image("Rule", root, new Color(1, 1, 1, 0.08f), new Vector2(0, 168), new Vector2(820, 1));
        BuildCharacter(pages[0].transform);
        BuildControls(pages[1].transform);
        BuildSound(pages[2].transform);
        BuildPicture(pages[3].transform);
        BuildKeys(pages[4].transform);
        UiKit.Button("Back", root, "BACK", new Vector2(0, -250), new Vector2(220, 46), back, 18);
        // While a key is being chosen this lies over the whole window, so the click that picks a mouse button
        // can't also press whatever is under it.
        var catcher = UiKit.Image("Key catcher", root, new Color(0, 0, 0, 0), Vector2.zero, Vector2.zero);
        UiKit.Stretch(catcher.rectTransform);
        catcher.raycastTarget = true;
        keyCatcher = catcher.gameObject;
        keyCatcher.SetActive(false);
        Show(0);
    }

    // Adds one row to a page: a label on the left, with an optional small note under it.
    private static Text Row(Transform parent, int row, string label, string note = "")
    {
        float y = FirstRow - row * RowStep;
        var text = UiKit.Label(label, parent, label, new Vector2(LabelX, note == "" ? y : y + 8), new Vector2(330, 26), 18, TextAnchor.MiddleLeft);
        if (note != "")
            UiKit.Label(label + " note", parent, note, new Vector2(LabelX, y - 13), new Vector2(330, 20), 12, TextAnchor.MiddleLeft).color = UiKit.Dim;
        return text;
    }

    private static float RowY(int row) => FirstRow - row * RowStep;

    // ---------------- pages ----------------
    private void BuildCharacter(Transform parent)
    {
        Row(parent, 0, "Name", "Shown over your head and as your lobby's name");
        nameField = UiKit.Input("Name", parent, PlayerProfile.Name, "Your name", new Vector2(ControlX - 52, RowY(0)), new Vector2(236, 42));
        nameField.characterLimit = PlayerProfile.MaxLength;
        nameField.onEndEdit.AddListener(value => { PlayerProfile.Name = value; nameField.SetTextWithoutNotify(PlayerProfile.Name); });
        UiKit.Button("Random name", parent, "RANDOM", new Vector2(ControlX + 122, RowY(0)), new Vector2(96, 42), () =>
        {
            PlayerProfile.Name = PlayerProfile.RandomName();
            nameField.SetTextWithoutNotify(PlayerProfile.Name);
        }, 14);

        Row(parent, 1, "Face", "Drawn on your screen for everyone to see");
        var frame = UiKit.Card("Face frame", parent, UiKit.Well, new Vector2(ControlX - 90, RowY(1) - 58), new Vector2(160, 124), 12f);
        var picture = new GameObject("Face", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        picture.transform.SetParent(frame.transform, false);
        facePreview = picture.GetComponent<RawImage>();
        facePreview.raycastTarget = false;
        facePreview.rectTransform.sizeDelta = new Vector2(140, 105);      // faces are 32 x 24
        faceButton = UiKit.Primary("Edit face", parent, "EDIT FACE", new Vector2(ControlX + 90, RowY(1) - 30), new Vector2(160, 46), () => editFace?.Invoke(), 17);
        faceNote = UiKit.Label("Face note", parent, "", new Vector2(ControlX + 90, RowY(1) - 108), new Vector2(170, 96), 13, TextAnchor.UpperLeft);
        faceNote.color = UiKit.Dim;
    }

    // Builds the Controls page (mouse and view).
    private void BuildControls(Transform parent)
    {
        Row(parent, 0, "Mouse sensitivity");
        sensitivity = UiKit.Slider("Sensitivity", parent, new Vector2(ControlX - 35, RowY(0)), new Vector2(270, 26),
            GameSettings.MinSensitivity, GameSettings.MaxSensitivity, GameSettings.Sensitivity, value =>
            {
                GameSettings.Sensitivity = Mathf.Round(value * 20f) / 20f;
                sensitivityValue.text = GameSettings.Sensitivity.ToString("0.00") + "×";
            });
        sensitivityValue = UiKit.Label("Value", parent, "", new Vector2(ControlX + 140, RowY(0)), new Vector2(70, 26), 16, TextAnchor.MiddleRight);

        Row(parent, 1, "Invert look", "Pushing the mouse forward looks down");
        invert = UiKit.Switch("Invert", parent, new Vector2(ControlX - 141, RowY(1)), GameSettings.InvertY, value => GameSettings.InvertY = value);

        Row(parent, 2, "Field of view");
        fov = UiKit.Slider("Field of view", parent, new Vector2(ControlX - 35, RowY(2)), new Vector2(270, 26),
            GameSettings.MinFov, GameSettings.MaxFov, GameSettings.Fov, value =>
            {
                GameSettings.Fov = Mathf.Round(value);
                fovValue.text = Mathf.RoundToInt(GameSettings.Fov) + "°";
            });
        fovValue = UiKit.Label("Value", parent, "", new Vector2(ControlX + 140, RowY(2)), new Vector2(70, 26), 16, TextAnchor.MiddleRight);

        Row(parent, 3, "Guide arrow", "The arrow that marks where the team is headed");
        arrow = UiKit.Switch("Guide arrow", parent, new Vector2(ControlX - 141, RowY(3)), GameSettings.GuideArrow, value => GameSettings.GuideArrow = value);
    }

    // Builds the Sound page (volume, voice chat, microphone).
    private void BuildSound(Transform parent)
    {
        Row(parent, 0, "Volume");
        volume = UiKit.Slider("Volume", parent, new Vector2(ControlX - 35, RowY(0)), new Vector2(270, 26), 0f, 1f, GameSettings.Volume, value =>
        {
            GameSettings.Volume = value;
            volumeValue.text = Mathf.RoundToInt(GameSettings.Volume * 100f) + "%";
        });
        volumeValue = UiKit.Label("Value", parent, "", new Vector2(ControlX + 140, RowY(0)), new Vector2(70, 26), 16, TextAnchor.MiddleRight);

        Row(parent, 1, "Voice chat", "Hear your team and be heard");
        voice = UiKit.Switch("Voice", parent, new Vector2(ControlX - 141, RowY(1)), GameSettings.VoiceEnabled, value => GameSettings.VoiceEnabled = value);

        Row(parent, 2, "Microphone");
        micName = UiKit.Chooser("Microphone", parent, new Vector2(ControlX, RowY(2)), new Vector2(340, 40), () => CycleMicrophone(-1), () => CycleMicrophone(1));

        Row(parent, 3, "Noise suppression", "Cuts background noise from your microphone");
        suppression = UiKit.Switch("Suppression", parent, new Vector2(ControlX - 141, RowY(3)), GameSettings.NoiseSuppression,
            value => GameSettings.NoiseSuppression = value);

        Row(parent, 4, "Microphone level");
        UiKit.Card("Meter track", parent, UiKit.Well, new Vector2(ControlX, RowY(4)), new Vector2(340, 10), 5f);
        micLevel = UiKit.Card("Meter", parent, UiKit.Accent, new Vector2(ControlX - 170, RowY(4)), new Vector2(0, 10), 5f);
        micLevel.rectTransform.pivot = new Vector2(0, 0.5f);
        micStatus = UiKit.Label("Microphone status", parent, "", new Vector2(ControlX, RowY(4) - 26), new Vector2(340, 22), 13, TextAnchor.MiddleLeft);
        micStatus.color = UiKit.Dim;
    }

    // Builds the Picture page (fullscreen, resolution, quality).
    private void BuildPicture(Transform parent)
    {
        Row(parent, 0, "Fullscreen");
        fullscreen = UiKit.Switch("Fullscreen", parent, new Vector2(ControlX - 141, RowY(0)), GameSettings.Fullscreen, value =>
        {
            GameSettings.Fullscreen = value;
            Invoke(nameof(SyncPicture), 0.3f);      // the window changes size a moment later
        });

        Row(parent, 1, "Resolution");
        resolutionName = UiKit.Chooser("Resolution", parent, new Vector2(ControlX, RowY(1)), new Vector2(340, 40), () => StepResolution(-1), () => StepResolution(1));

        Row(parent, 2, "Quality");
        qualityName = UiKit.Chooser("Quality", parent, new Vector2(ControlX, RowY(2)), new Vector2(340, 40), () => StepQuality(-1), () => StepQuality(1));

        Row(parent, 3, "V-sync", "Stops the picture tearing");
        vSync = UiKit.Switch("V-sync", parent, new Vector2(ControlX - 141, RowY(3)), GameSettings.VSync, value => GameSettings.VSync = value);
    }

    // Builds the Keys page: one button per action that shows its key.
    private void BuildKeys(Transform parent)
    {
        // Left: moving. Right: doing things, then the two that can't be changed.
        for (int i = 0; i < GameKeys.Count; i++)
        {
            int index = i;
            bool left = i < KeyRowsLeft;
            float x = left ? -205f : 205f, y = 150f - (left ? i : i - KeyRowsLeft) * 40f;
            var button = UiKit.Button("Key " + (GameKeys.Action)i, parent, "", new Vector2(x - 120, y), new Vector2(150, 34), () => Listen(index), 14);
            keyNames[i] = UiKit.LabelOf(button);
            UiKit.Label("Does", parent, GameKeys.Label((GameKeys.Action)i), new Vector2(x + 85, y), new Vector2(240, 34), 14, TextAnchor.MiddleLeft);
        }
        string[,] kept = { { "1 – 5, wheel", "Choose a hotbar slot" }, { "Esc", "Menu" } };
        for (int i = 0; i < kept.GetLength(0); i++)
        {
            float y = 150f - (GameKeys.Count - KeyRowsLeft + i) * 40f;
            var key = UiKit.Card("Kept key", parent, UiKit.Well, new Vector2(85, y), new Vector2(150, 34), 9f);
            UiKit.Label("Name", key.transform, kept[i, 0], Vector2.zero, new Vector2(140, 30), 14).color = UiKit.Dim;
            UiKit.Label("Does", parent, kept[i, 1], new Vector2(290, y), new Vector2(240, 34), 14, TextAnchor.MiddleLeft).color = UiKit.Dim;
        }
        keyNote = UiKit.Label("Key note", parent, "", new Vector2(-110, -172), new Vector2(580, 26), 14, TextAnchor.MiddleLeft);
        keyReset = UiKit.Button("Reset keys", parent, "RESET KEYS", new Vector2(310, -172), new Vector2(180, 38), () => { GameKeys.ResetAll(); SyncKeys(); }, 14);
    }

    // Starts waiting for the player to press the new key for an action.
    private void Listen(int index)
    {
        listening = index;
        listeningSince = Time.frameCount;
        GameKeys.BeginCapture();
        keyCatcher.SetActive(true);
        // Nothing stays selected, or Space and Enter would press the button again as well as being the new key.
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        SyncKeys();
    }

    // Stops waiting for a key.
    private void StopListening()
    {
        if (listening < 0) return;
        listening = -1;
        GameKeys.EndCapture();
        if (keyCatcher != null) keyCatcher.SetActive(false);
        SyncKeys();
    }

    // Updates the key names on the Keys page.
    private void SyncKeys()
    {
        if (keyNote == null) return;
        for (int i = 0; i < GameKeys.Count; i++)
        {
            bool waiting = i == listening;
            keyNames[i].text = waiting ? "PRESS A KEY" : GameKeys.Name((GameKeys.Action)i);
            keyNames[i].color = waiting ? UiKit.Warn : UiKit.Accent;
        }
        keyReset.interactable = !GameKeys.IsDefault;
        keyNote.text = listening >= 0 ? "Press a key or a mouse button   •   Esc cancels" : "Click a key to change it";
        keyNote.color = listening >= 0 ? UiKit.Warn : UiKit.Dim;
    }

    // ---------------- behaviour ----------------
    private void Show(int index)
    {
        StopListening();
        page = index;
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i].SetActive(i == index);
            tabs[i].color = i == index ? new Color(0.16f, 0.42f, 0.36f) : UiKit.ButtonColor;
        }
        Sync();
    }

    // When the window is shown again, refresh every value on it.
    private void OnEnable() { if (sensitivity != null) Sync(); }
    private void OnDisable() => StopListening();

    // Put what is saved on the controls (without that counting as a change).
    private void Sync()
    {
        if (sensitivity == null) return;
        nameField.SetTextWithoutNotify(PlayerProfile.Name);
        sensitivity.SetValueWithoutNotify(GameSettings.Sensitivity);
        sensitivityValue.text = GameSettings.Sensitivity.ToString("0.00") + "×";
        invert.SetIsOnWithoutNotify(GameSettings.InvertY); Knob(invert);
        fov.SetValueWithoutNotify(GameSettings.Fov);
        fovValue.text = Mathf.RoundToInt(GameSettings.Fov) + "°";
        arrow.SetIsOnWithoutNotify(GameSettings.GuideArrow); Knob(arrow);
        volume.SetValueWithoutNotify(GameSettings.Volume);
        volumeValue.text = Mathf.RoundToInt(GameSettings.Volume * 100f) + "%";
        voice.SetIsOnWithoutNotify(GameSettings.VoiceEnabled); Knob(voice);
        suppression.SetIsOnWithoutNotify(GameSettings.NoiseSuppression); Knob(suppression);
        microphones = Microphone.devices;
        micName.text = string.IsNullOrEmpty(GameSettings.Microphone) ? "System default" : GameSettings.Microphone;
        vSync.SetIsOnWithoutNotify(GameSettings.VSync); Knob(vSync);
        SyncPicture();
        SyncKeys();
    }

    // Updates the Picture page to match the real window.
    private void SyncPicture()
    {
        if (fullscreen == null) return;
        fullscreen.SetIsOnWithoutNotify(GameSettings.Fullscreen); Knob(fullscreen);
        resolutions = GameSettings.Resolutions();
        resolutionIndex = Mathf.Max(0, resolutions.IndexOf(new Vector2Int(Screen.width, Screen.height)));
        resolutionName.text = Screen.width + " × " + Screen.height;
        string[] names = QualitySettings.names;
        qualityName.text = names.Length > 0 ? names[Mathf.Clamp(GameSettings.Quality, 0, names.Length - 1)] : "";
    }

    // A switch shows its "off" dot only when it is off.
    private static void Knob(Toggle toggle)
    {
        var off = toggle.transform.Find("Off");
        if (off != null) off.gameObject.SetActive(!toggle.isOn);
    }

    // Switches to the next or previous microphone.
    private void CycleMicrophone(int step)
    {
        microphones = Microphone.devices;
        int index = System.Array.IndexOf(microphones, GameSettings.Microphone) + 1;      // 0 = system default
        int next = (index + step + microphones.Length + 1) % (microphones.Length + 1);
        GameSettings.Microphone = next == 0 ? "" : microphones[next - 1];
        micName.text = next == 0 ? "System default" : microphones[next - 1];
    }

    // Switches to the next or previous screen size.
    private void StepResolution(int step)
    {
        if (resolutions.Count == 0) return;
        resolutionIndex = Mathf.Clamp(resolutionIndex + step, 0, resolutions.Count - 1);
        var size = resolutions[resolutionIndex];
        GameSettings.SetResolution(size);
        resolutionName.text = size.x + " × " + size.y;
    }

    // Switches to the next or previous quality level.
    private void StepQuality(int step)
    {
        string[] names = QualitySettings.names;
        if (names.Length == 0) return;
        GameSettings.Quality = Mathf.Clamp(GameSettings.Quality + step, 0, names.Length - 1);
        qualityName.text = names[GameSettings.Quality];
    }

    // Every frame: move the microphone level bar and catch the key press when waiting for a new key.
    private void Update()
    {
        if (page == 2 && micLevel != null)
        {
            var chat = GameVoiceChat.Instance;
            float level = chat != null && chat.VoiceEnabled ? Mathf.Clamp01(chat.InputLevel * 6f) : 0f;
            micLevel.rectTransform.sizeDelta = new Vector2(level * 340f, 10f);
            micStatus.text = chat == null ? "The meter works once you're in a game" :
                GameVoiceChat.PossessionMuted ? "Everyone is muted during a possession" : chat.CaptureError;
        }
        if (page == 0 && facePreview != null)
        {
            // Your player's face in a game; before that, the one saved on this computer.
            var face = FaceEditing.CurrentFace();
            var texture = face != null ? face.GetTexture() : null;
            facePreview.texture = texture;
            facePreview.color = texture != null ? Color.white : new Color(1, 1, 1, 0.06f);
            bool ghost = face != null && !face.Offline && GameplayInput.IsGhost(face.OwnerClientId);
            faceButton.interactable = face != null && editFace != null && !ghost;
            faceNote.text = ghost ? "You can't edit your face while you're possessed." :
                face == null ? "Your face shows up here once you're in the game." :
                "Your face is saved on this computer and comes with you to every game.";
        }
        if (listening >= 0 && Time.frameCount != listeningSince && GameKeys.TryCapture(out int code, out bool cancelled))
        {
            if (cancelled || GameKeys.Set((GameKeys.Action)listening, code)) StopListening();
            else
            {
                // Still waiting: say why that one didn't take.
                keyNote.text = "That one is kept for the menu, the hotbar or a test key. Press another   •   Esc cancels";
                keyNote.color = UiKit.Danger;
            }
        }
    }
}
