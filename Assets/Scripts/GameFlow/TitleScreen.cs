using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// The title screen: your name and face, host (online with a join code, or on your network), join (a list of the
// lobbies on your network, a code, or an address), settings, how to play, credits and quit. Built from code with UiKit, like every other screen.
public sealed class TitleScreen : MonoBehaviour
{
    private const string AddressKey = "Takeover.JoinAddress", PortKey = "Takeover.Port";
    private const int LobbyRows = 5;
    public Transform cameraPivot;
    public float cameraOrbitSpeed = 4f;

    private enum JoinMode { List, Code, Address }
    private GameObject home, joinPanel, howToPanel, creditsPanel, overlayShade, lobbyList, addressBox, codeBox;
    private SettingsPanel settingsPanel;
    private InputField nameField, addressField, portField, codeField;
    private Text message, searching, modeLabel, codeModeButton, addressModeButton;
    private readonly GameObject[] rows = new GameObject[LobbyRows];
    private readonly Text[] rowTitles = new Text[LobbyRows], rowDetails = new Text[LobbyRows];
    private readonly Button[] rowButtons = new Button[LobbyRows];
    private readonly LanDiscovery.Lobby[] shown = new LanDiscovery.Lobby[LobbyRows];
    private float searchingSince;
    private JoinMode mode;
    private RawImage facePreview;
    private Text controlsText;
    private GameObject returnTo;        // where the face editor was opened from (null = the home screen)
    private bool editingFace;

    // Builds the whole title screen when the scene opens.
    private void Start()
    {
        Time.timeScale = 1;
        GameplayInput.OverlayOpen = false;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        var root = UiKit.Canvas(gameObject, 50);
        UiKit.FullScreen("Shade", root, new Color(0, 0, 0, 0.42f));

        home = UiKit.Group("Home", root, Vector2.zero, Vector2.zero).gameObject;
        var title = UiKit.Label("Title", home.transform, "ARTIFICIAL\nINCOMPETENCE", new Vector2(-290, 232), new Vector2(620, 160), 62, TextAnchor.MiddleLeft);
        title.color = UiKit.Lava; title.fontStyle = FontStyle.Bold; title.lineSpacing = 0.84f;
        UiKit.Shade(title, 4f, 0.8f);
        var tagline = UiKit.Label("Tagline", home.transform, "Work together. Trust no one. One of you is not who they seem.",
            new Vector2(-290, 136), new Vector2(620, 28), 17, TextAnchor.MiddleLeft);
        tagline.color = new Color(1, 1, 1, 0.8f);

        BuildMenu(home.transform);
        BuildJoin(home.transform);

        message = UiKit.Label("Message", root, GameSession.PendingMessage, Vector2.zero, new Vector2(1100, 34), 17);
        message.rectTransform.anchorMin = message.rectTransform.anchorMax = new Vector2(0.5f, 0);
        message.rectTransform.anchoredPosition = new Vector2(0, 26);
        message.color = UiKit.Warn;
        UiKit.Shade(message, 1.5f, 0.9f);
        GameSession.PendingMessage = "";

        overlayShade = UiKit.FullScreen("Overlay shade", root, new Color(0, 0.01f, 0.03f, 0.6f)).gameObject;
        overlayShade.GetComponent<Image>().raycastTarget = true;
        BuildHowTo(root);
        BuildCredits(root);
        settingsPanel = SettingsPanel.Create(root, ShowHome, EditFace);
        ShowHome();
        if (!autoStartDone) StartCoroutine(AutoStart());
    }

    // Command-line testing: "-takeover-host" hosts, "-takeover-join <ip>" joins (retrying while the host starts up).
    // Used by Takeover > Test > Build + launch 2nd player.
    private static bool autoStartDone;
    private static int autoJoinAttempts;
    // Lets a command line start or join a game straight away (used by tests and the second-player launcher).
    private IEnumerator AutoStart()
    {
        string[] args = System.Environment.GetCommandLineArgs();
        int hostIndex = System.Array.IndexOf(args, "-takeover-host");
        int joinIndex = System.Array.IndexOf(args, "-takeover-join");
        if (hostIndex < 0 && joinIndex < 0) { autoStartDone = true; yield break; }
        yield return null;
        if (hostIndex >= 0)
        {
            autoStartDone = true;
            Host();
            yield break;
        }
        if (GameSession.EverConnected || autoJoinAttempts >= 8) { autoStartDone = true; yield break; }
        string address = joinIndex + 1 < args.Length && !args[joinIndex + 1].StartsWith("-") ? args[joinIndex + 1] : "127.0.0.1";
        autoJoinAttempts++;
        if (autoJoinAttempts > 1)
        {
            message.text = "Waiting for the host… (attempt " + autoJoinAttempts + " of 8)";
            yield return new WaitForSeconds(2f);
        }
        if (GameSession.Busy) yield break;
        addressField.text = address;
        JoinAddress();
    }

    // ---------------- building ----------------
    private void BuildMenu(Transform parent)
    {
        const float x = -430f;
        UiKit.Label("Name label", parent, "PLAYING AS", new Vector2(x, 110), new Vector2(340, 20), 12, TextAnchor.MiddleLeft).color = UiKit.Accent;

        // Who the others will see: your face (click it, or EDIT FACE, to draw it) and your name beside it.
        var frame = UiKit.Button("Face", parent, "", new Vector2(x - 118, 56), new Vector2(104, 82), EditFace);
        frame.GetComponent<Image>().color = UiKit.Well;
        var picture = new GameObject("Picture", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        picture.transform.SetParent(frame.transform, false);
        facePreview = picture.GetComponent<RawImage>();
        facePreview.raycastTarget = false;
        facePreview.rectTransform.sizeDelta = new Vector2(96, 72);      // faces are 32 x 24
        facePreview.color = new Color(1, 1, 1, 0.06f);

        nameField = UiKit.Input("Name", parent, PlayerProfile.Name, "Your name", new Vector2(x + 56, 76), new Vector2(228, 40));
        nameField.characterLimit = PlayerProfile.MaxLength;
        nameField.onEndEdit.AddListener(value => SaveName());
        UiKit.Button("Random name", parent, "RANDOM NAME", new Vector2(x - 3, 34), new Vector2(110, 34), () =>
        {
            PlayerProfile.Name = PlayerProfile.RandomName();
            nameField.SetTextWithoutNotify(PlayerProfile.Name);
        }, 12);
        UiKit.Button("Edit face", parent, "EDIT FACE", new Vector2(x + 115, 34), new Vector2(110, 34), EditFace, 12);

        // Online: anyone anywhere joins with a code. On your network: they find it in their list.
        UiKit.Primary("Host online", parent, "HOST ONLINE", new Vector2(x - 87, -28), new Vector2(166, 54), HostOnline, 18);
        UiKit.Button("Host", parent, "HOST ON LAN", new Vector2(x + 87, -28), new Vector2(166, 54), Host, 18);
        UiKit.Button("Join", parent, "JOIN GAME", new Vector2(x, -90), new Vector2(340, 54), () => ShowJoin(true), 22);
        UiKit.Button("Settings", parent, "SETTINGS", new Vector2(x, -152), new Vector2(340, 48), () => ShowOverlay(settingsPanel.gameObject), 19);
        UiKit.Button("How to play", parent, "HOW TO PLAY", new Vector2(x, -208), new Vector2(340, 48), () => ShowOverlay(howToPanel), 19);
        UiKit.Button("Credits", parent, "CREDITS", new Vector2(x - 87, -262), new Vector2(166, 42), () => ShowOverlay(creditsPanel), 16);
        UiKit.Button("Quit", parent, "QUIT", new Vector2(x + 87, -262), new Vector2(166, 42), Quit, 16);
    }

    // Builds the "join a game" window.
    private void BuildJoin(Transform parent)
    {
        joinPanel = UiKit.Window("Join", parent, new Vector2(300, -70), new Vector2(600, 470)).gameObject;
        var panel = joinPanel.transform;
        UiKit.Heading("Heading", panel, "JOIN A GAME", new Vector2(0, 196), new Vector2(540, 36), 26);
        modeLabel = UiKit.Label("Mode", panel, "", new Vector2(0, 164), new Vector2(540, 22), 14);
        modeLabel.color = UiKit.Dim;

        // The lobbies found on this network.
        lobbyList = UiKit.Group("Lobbies", panel, new Vector2(0, -8), new Vector2(560, 310)).gameObject;
        for (int i = 0; i < LobbyRows; i++)
        {
            int index = i;
            var row = UiKit.Card("Lobby " + i, lobbyList.transform, UiKit.ButtonColor, new Vector2(0, 122 - i * 61), new Vector2(548, 54), 12f);
            rows[i] = row.gameObject;
            rowTitles[i] = UiKit.Label("Name", row.transform, "", new Vector2(-68, 9), new Vector2(380, 26), 19, TextAnchor.MiddleLeft);
            rowTitles[i].fontStyle = FontStyle.Bold; rowTitles[i].horizontalOverflow = HorizontalWrapMode.Overflow;
            rowDetails[i] = UiKit.Label("Detail", row.transform, "", new Vector2(-68, -13), new Vector2(380, 20), 13, TextAnchor.MiddleLeft);
            rowDetails[i].color = UiKit.Dim; rowDetails[i].horizontalOverflow = HorizontalWrapMode.Overflow;
            rowButtons[i] = UiKit.Primary("Join", row.transform, "JOIN", new Vector2(206, 0), new Vector2(116, 40), () => JoinLobby(index), 17);
        }
        searching = UiKit.Label("Searching", lobbyList.transform, "", new Vector2(0, 10), new Vector2(480, 120), 16);
        searching.color = UiKit.Dim;

        // The old way, for a game this computer can't see by itself.
        addressBox = UiKit.Group("Address", panel, new Vector2(0, -8), new Vector2(560, 310)).gameObject;
        UiKit.Label("Address label", addressBox.transform, "HOST'S ADDRESS", new Vector2(-70, 96), new Vector2(380, 20), 12, TextAnchor.MiddleLeft).color = UiKit.Accent;
        UiKit.Label("Port label", addressBox.transform, "PORT", new Vector2(205, 96), new Vector2(110, 20), 12, TextAnchor.MiddleLeft).color = UiKit.Accent;
        addressField = UiKit.Input("Address", addressBox.transform, PlayerPrefs.GetString(AddressKey, "127.0.0.1"), "e.g. 192.168.1.20",
            new Vector2(-70, 62), new Vector2(380, 46));
        portField = UiKit.Input("Port", addressBox.transform, PlayerPrefs.GetInt(PortKey, GameSession.DefaultPort).ToString(), "7777",
            new Vector2(205, 62), new Vector2(110, 46));
        portField.contentType = InputField.ContentType.IntegerNumber;
        UiKit.Label("Help", addressBox.transform,
            "Only needed when the game doesn't show up in the list, for example when you are joined through a VPN that hides it.",
            new Vector2(0, 0), new Vector2(520, 50), 14).color = UiKit.Dim;
        UiKit.Primary("Connect", addressBox.transform, "CONNECT", new Vector2(0, -66), new Vector2(240, 50), JoinAddress, 20);

        // An online game: the code its host got from HOST ONLINE.
        codeBox = UiKit.Group("Code", panel, new Vector2(0, -8), new Vector2(560, 310)).gameObject;
        UiKit.Label("Code label", codeBox.transform, "JOIN CODE", new Vector2(0, 96), new Vector2(300, 20), 12, TextAnchor.MiddleLeft).color = UiKit.Accent;
        codeField = UiKit.Input("Code", codeBox.transform, "", "e.g. K7F2QX", new Vector2(0, 62), new Vector2(300, 46));
        codeField.characterLimit = 12;
        codeField.onValueChanged.AddListener(value =>
        {
            string upper = value.ToUpperInvariant();
            if (upper != value) codeField.SetTextWithoutNotify(upper);
        });
        UiKit.Label("Help", codeBox.transform,
            "The host presses HOST ONLINE and reads you the code in the top corner of their screen. Works from any network.",
            new Vector2(0, 0), new Vector2(520, 50), 14).color = UiKit.Dim;
        UiKit.Primary("Connect", codeBox.transform, "CONNECT", new Vector2(0, -66), new Vector2(240, 50), JoinCode, 20);

        UiKit.Button("Back", panel, "BACK", new Vector2(-205, -196), new Vector2(150, 46), () => ShowJoin(false), 17);
        codeModeButton = UiKit.LabelOf(UiKit.Button("Code mode", panel, "", new Vector2(-25, -196), new Vector2(190, 46),
            () => SetMode(mode == JoinMode.Code ? JoinMode.List : JoinMode.Code), 15));
        addressModeButton = UiKit.LabelOf(UiKit.Button("Address mode", panel, "", new Vector2(180, -196), new Vector2(190, 46),
            () => SetMode(mode == JoinMode.Address ? JoinMode.List : JoinMode.Address), 15));
        joinPanel.SetActive(false);
    }

    // Builds the "how to play" window.
    private void BuildHowTo(RectTransform root)
    {
        howToPanel = UiKit.Window("How to play", root, new Vector2(0, -10), new Vector2(1060, 560)).gameObject;
        UiKit.Heading("Heading", howToPanel.transform, "HOW TO PLAY", new Vector2(0, 240), new Vector2(600, 40), 28);
        string goal =
            "<b>THE GOAL</b>\n" +
            "Get <b>everyone</b> onto the green pad at the end of each level. Talk constantly: voice chat is always on.\n\n" +
            "<b>THE TWIST</b>\n" +
            "Every so often the AI <b>possesses</b> one of you. Everyone's microphone goes silent and nobody is told who it is. " +
            "Sometimes the possessed body just plays along. Sometimes it waits for the moment that hurts most.\n\n" +
            "<b>IF YOU'RE POSSESSED</b>\n" +
            "You become a ghost. Finish the ghost task to take your body back.\n\n" +
            "<b>IF YOU SPOT IT</b>\n" +
            "Shove the possessed body off the edge and its player is free again, back on solid ground. Shove the wrong person and the whole team starts over. " +
            "Or <b>accuse</b> them while someone is possessed: look at them and press the Accuse key. If you're right, the AI is cast out. Right or wrong, nobody can accuse again for a minute, so make it count. " +
            "In <b>hard mode</b> nobody is told when a possession starts, and you can accuse at any time.\n\n" +
            "<b>WORKING TOGETHER</b>\n" +
            "Plates, cranks and bridges need several of you at once. A <b>weight stone</b> can hold a plate down for you. " +
            "If anyone falls, the level starts again for everybody.";
        var left = UiKit.Label("Rules", howToPanel.transform, goal, new Vector2(-170, -10), new Vector2(660, 430), 15, TextAnchor.UpperLeft);
        left.supportRichText = true;
        controlsText = UiKit.Label("Controls", howToPanel.transform, ControlsText(), new Vector2(345, -10), new Vector2(300, 430), 15, TextAnchor.UpperLeft);
        controlsText.supportRichText = true;
        UiKit.Button("Back", howToPanel.transform, "BACK", new Vector2(0, -240), new Vector2(220, 46), ShowHome, 18);
    }

    // The keys as they are set right now (Settings > Keys can change them).
    private static string ControlsText()
    {
        string Key(GameKeys.Action action) => GameKeys.Name(action);
        return "<b>CONTROLS</b>\n\n" +
            GameKeys.MoveName + "  move\nMouse  look\n" + Key(GameKeys.Action.Jump) + "  jump\n" + Key(GameKeys.Action.Sprint) + "  sprint\n" +
            Key(GameKeys.Action.Shove) + "  shove\n" + Key(GameKeys.Action.Use) + "  pick up / hold a crank\n" + Key(GameKeys.Action.Drop) + "  drop item\n" +
            Key(GameKeys.Action.UseItem) + "  use item\n1–5, wheel  hotbar\n" + Key(GameKeys.Action.Inventory) + "  inventory\n" +
            Key(GameKeys.Action.Accuse) + "  accuse who you look at\nEsc  menu\n\n" +
            "<b>AS A GHOST</b>\n" + GameKeys.MoveName + "  fly\n" + Key(GameKeys.Action.Jump) + " / " + Key(GameKeys.Action.FlyDown) + "  up / down\n" +
            Key(GameKeys.Action.Use) + "  press a switch";
    }

    // Builds the credits window.
    private void BuildCredits(RectTransform root)
    {
        creditsPanel = UiKit.Window("Credits", root, new Vector2(0, -10), new Vector2(640, 480)).gameObject;
        UiKit.Heading("Heading", creditsPanel.transform, "CREDITS", new Vector2(0, 200), new Vector2(500, 40), 28);
        string credits =
            "<b>ARTIFICIAL INCOMPETENCE</b>\nA co-op parkour game about trust\n\n" +
            "<b>Aidan Oback</b>\nPossessed-body AI, possession, movement, multiplayer,\nvoice chat, face editor, lobby and levels\n\n" +
            "<b>Derek</b>\nGame flow and menus, co-op devices,\nghost puzzles, items, sound and polish\n\n" +
            "Built with Unity 6 and Netcode for GameObjects\nAll sounds generated in code";
        var text = UiKit.Label("Credits text", creditsPanel.transform, credits, new Vector2(0, 0), new Vector2(560, 320), 17);
        text.supportRichText = true;
        UiKit.Button("Back", creditsPanel.transform, "BACK", new Vector2(0, -200), new Vector2(220, 46), ShowHome, 18);
    }

    // ---------------- which part is showing ----------------
    private void ShowHome() => ShowOverlay(null);

    // Shows one of the windows on top of the title screen, or none.
    private void ShowOverlay(GameObject panel)
    {
        SaveName();
        if (panel != null) ShowJoin(false);
        home.SetActive(panel == null);
        overlayShade.SetActive(panel != null);
        howToPanel.SetActive(panel == howToPanel);
        creditsPanel.SetActive(panel == creditsPanel);
        settingsPanel.gameObject.SetActive(panel == settingsPanel.gameObject);
        if (panel == null) nameField.SetTextWithoutNotify(PlayerProfile.Name);     // it may have been changed in Settings
        if (panel == howToPanel) controlsText.text = ControlsText();               // and so may the keys
    }

    // Draw your face before you host or join. It is saved on this computer, like the name, and your player
    // starts every game with it. Everything else steps aside until the editor is closed.
    private void EditFace()
    {
        if (GameSession.Busy || editingFace) return;
        var from = settingsPanel.gameObject.activeSelf ? settingsPanel.gameObject : null;
        SaveName();
        if (!FaceEditing.Open()) return;
        editingFace = true;
        returnTo = from;
        ShowJoin(false);
        home.SetActive(false);
        settingsPanel.gameObject.SetActive(false);
        overlayShade.SetActive(true);
    }

    // Shows or hides the join window, and starts or stops looking for games.
    private void ShowJoin(bool show)
    {
        if (joinPanel.activeSelf == show) return;
        joinPanel.SetActive(show);
        var discovery = GameSession.Discovery;
        if (show)
        {
            SaveName();
            searchingSince = Time.unscaledTime;
            SetMode(JoinMode.List);
            if (discovery != null) discovery.StartSearching();
        }
        else if (discovery != null && !GameSession.Busy) discovery.StopSearching();
    }

    // Switches the join window between the list of games, typing a join code and typing an address.
    private void SetMode(JoinMode value)
    {
        mode = value;
        lobbyList.SetActive(value == JoinMode.List);
        codeBox.SetActive(value == JoinMode.Code);
        addressBox.SetActive(value == JoinMode.Address);
        modeLabel.text = value == JoinMode.Code ? "Type the code the host gives you" :
            value == JoinMode.Address ? "Type the address the host gives you" : "Games on your network show up here by themselves";
        codeModeButton.text = value == JoinMode.Code ? "BACK TO THE LIST" : "ENTER A CODE";
        addressModeButton.text = value == JoinMode.Address ? "BACK TO THE LIST" : "ENTER AN ADDRESS";
    }

    // Saves the name typed in the name box.
    private void SaveName()
    {
        if (nameField == null) return;
        PlayerProfile.Name = nameField.text;
        nameField.SetTextWithoutNotify(PlayerProfile.Name);
    }

    // ---------------- hosting and joining ----------------
    private void Host()
    {
        if (GameSession.Busy) return;
        SaveName();
        message.text = "Opening " + PlayerProfile.Name + "'s lobby…";
        GameSession.Host(GameSession.DefaultPort);
    }

    // Hosts an online game: Unity Relay gives it a join code that works from any network.
    private void HostOnline()
    {
        if (GameSession.Busy) return;
        SaveName();
        message.text = "Opening " + PlayerProfile.Name + "'s online lobby…";
        GameSession.Host(GameSession.DefaultPort, true);
    }

    // Joins the online game with the typed code.
    private void JoinCode()
    {
        if (GameSession.Busy) return;
        SaveName();
        string code = RelayCodes.Clean(codeField.text);
        if (code.Length < 4) { message.text = "Type the code the host gave you (example: K7F2QX)."; return; }
        message.text = "Joining game " + code + "…";
        GameSession.JoinWithCode(code);
    }

    // Joins the game in a row of the list.
    private void JoinLobby(int row)
    {
        if (GameSession.Busy || row < 0 || row >= LobbyRows || !rows[row].activeSelf) return;
        SaveName();
        var lobby = shown[row];
        message.text = "Joining " + lobby.Title + "…";
        GameSession.Join(lobby.address, lobby.port, lobby.Title);
    }

    // Joins the game at the typed address.
    private void JoinAddress()
    {
        if (GameSession.Busy) return;
        SaveName();
        string address = addressField.text.Trim();
        if (string.IsNullOrEmpty(address)) address = "127.0.0.1";
        if (address.Equals("localhost", System.StringComparison.OrdinalIgnoreCase)) address = "127.0.0.1";
        if (!System.Net.IPAddress.TryParse(address, out var parsed) || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            message.text = "That doesn't look like an address (example: 192.168.1.20).";
            return;
        }
        ushort port = ParsePort(portField.text);
        PlayerPrefs.SetString(AddressKey, address); PlayerPrefs.SetInt(PortKey, port); PlayerPrefs.Save();
        message.text = "Connecting…";
        GameSession.Join(address, port);
    }

    // Reads a port number. Anything odd falls back to the default.
    private static ushort ParsePort(string text) =>
        ushort.TryParse(text, out var port) && port > 1024 ? port : GameSession.DefaultPort;

    // The "Quit" button.
    private void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // Every frame: slowly turn the camera, keep the face preview and the list of games up to date.
    private void Update()
    {
        if (cameraPivot != null) cameraPivot.Rotate(Vector3.up, cameraOrbitSpeed * Time.deltaTime, Space.World);
        if (editingFace && !FaceEditor.IsOpen) { editingFace = false; ShowOverlay(returnTo); }
        if (facePreview != null && home.activeSelf)
        {
            var face = FaceEditing.CurrentFace();
            if (face != null) { facePreview.texture = face.GetTexture(); facePreview.color = Color.white; }
        }
        if (joinPanel == null || !joinPanel.activeInHierarchy || mode != JoinMode.List) return;

        var lobbies = LanDiscovery.Lobbies;
        for (int i = 0; i < LobbyRows; i++)
        {
            bool has = i < lobbies.Count;
            if (rows[i].activeSelf != has) rows[i].SetActive(has);
            if (!has) continue;
            var lobby = shown[i] = lobbies[i];
            bool full = lobby.players >= LanDiscovery.MaxPlayers;
            rowTitles[i].text = lobby.Title;
            rowDetails[i].text = (lobby.players == 1 ? "1 player" : lobby.players + " players") + "   •   " + lobby.place;
            rowButtons[i].interactable = !full && !GameSession.Busy;
            UiKit.LabelOf(rowButtons[i]).text = full ? "FULL" : "JOIN";
        }
        var discovery = GameSession.Discovery;
        string problem = discovery != null ? discovery.Problem : "";
        if (lobbies.Count > 0) searching.text = "";
        else if (problem != "") searching.text = problem;
        else
        {
            float waited = Time.unscaledTime - searchingSince;
            string dots = new string('.', 1 + Mathf.FloorToInt(waited * 2f) % 3);
            searching.text = waited < 4f ? "Looking for games" + dots :
                "Looking for games" + dots + "\n\nNothing yet. Whoever is hosting presses HOST ON LAN, and their lobby appears here. For an online game, use ENTER A CODE.";
        }
    }

}
