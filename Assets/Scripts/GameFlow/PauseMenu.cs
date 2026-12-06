using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The Esc menu, available everywhere once you're in a game (lobby and levels):
//   Resume  •  Levels (host: pick any level and play it)  •  Settings  •  Back to lobby (host)  •  Leave game
public sealed class PauseMenu : MonoBehaviour
{
    private static PauseMenu instance;
    public static bool IsOpen => instance != null && instance.open;

    private bool open, wasLocked;
    private GameObject canvasObject, mainPage, levelsPage;
    private SettingsPanel settingsPage;
    private Text subtitle, levelsNote, playLabel;
    private Toggle botsSwitch, hardSwitch;
    private Button levelsButton, lobbyButton, playButton;
    private Image[] rows;
    private int picked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    // Creates the pause menu once when the game starts. It stays for the whole session.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (Application.isBatchMode) return;
        var go = new GameObject("Pause menu");
        GameSession.KeepForever(go);
        instance = go.AddComponent<PauseMenu>();
    }

    private static bool IsHost => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;

    private static bool InGame
    {
        get
        {
            var manager = NetworkManager.Singleton;
            return manager != null && manager.IsListening && manager.LocalClient != null && manager.LocalClient.PlayerObject != null;
        }
    }

    // ---------------- building (the first time it is opened) ----------------
    private void Build()
    {
        canvasObject = new GameObject("Pause canvas");
        canvasObject.transform.SetParent(transform, false);
        var root = UiKit.Canvas(canvasObject, 250);
        UiKit.FullScreen("Backdrop", root, UiKit.Backdrop).raycastTarget = true;

        mainPage = UiKit.Window("Menu", root, Vector2.zero, new Vector2(400, 470)).gameObject;
        UiKit.Heading("Heading", mainPage.transform, "PAUSED", new Vector2(0, 190), new Vector2(360, 40), 30);
        subtitle = UiKit.Label("Subtitle", mainPage.transform, "", new Vector2(0, 156), new Vector2(360, 24), 15);
        subtitle.color = UiKit.Dim;
        float y = 100;
        UiKit.Primary("Resume", mainPage.transform, "RESUME", new Vector2(0, y), new Vector2(330, 54), Close, 21); y -= 64;
        levelsButton = UiKit.Button("Levels", mainPage.transform, "LEVELS", new Vector2(0, y), new Vector2(330, 54), () => Show(levelsPage), 21); y -= 64;
        UiKit.Button("Settings", mainPage.transform, "SETTINGS", new Vector2(0, y), new Vector2(330, 54), () => Show(settingsPage.gameObject), 21); y -= 64;
        lobbyButton = UiKit.Button("Lobby", mainPage.transform, "BACK TO LOBBY", new Vector2(0, y), new Vector2(330, 54), BackToLobby, 21); y -= 64;
        var leave = UiKit.Button("Leave", mainPage.transform, "LEAVE GAME", new Vector2(0, y), new Vector2(330, 46), () => { Close(); GameSession.LeaveToTitle(); }, 17);
        UiKit.LabelOf(leave).color = UiKit.Danger;

        BuildLevels(root);
        settingsPage = SettingsPanel.Create(root, () => Show(mainPage), EditFace);
        Show(mainPage);
    }

    // Builds the page that lists the levels.
    private void BuildLevels(RectTransform root)
    {
        var levels = LevelCatalog.Levels;
        float rowHeight = 70, height = levels.Length * rowHeight + 232;
        levelsPage = UiKit.Window("Levels", root, Vector2.zero, new Vector2(840, height)).gameObject;
        float top = height * 0.5f;
        UiKit.Heading("Heading", levelsPage.transform, "LEVELS", new Vector2(0, top - 42), new Vector2(780, 40), 28);
        rows = new Image[levels.Length];
        for (int i = 0; i < levels.Length; i++)
        {
            int index = i;
            var entry = levels[i];
            var button = UiKit.Button("Level " + i, levelsPage.transform, "", new Vector2(0, top - 108 - i * rowHeight), new Vector2(780, rowHeight - 8), () => Pick(index));
            rows[i] = button.GetComponent<Image>();
            var title = UiKit.Label("Name", button.transform, entry.title, new Vector2(-75, 12), new Vector2(590, 26), 20, TextAnchor.MiddleLeft);
            title.fontStyle = FontStyle.Bold;
            var summary = UiKit.Label("Summary", button.transform, entry.Installed ? entry.summary : "Not built yet (Takeover > Levels > Build)",
                new Vector2(-75, -13), new Vector2(590, 22), 13, TextAnchor.MiddleLeft);
            summary.color = UiKit.Dim;
            var players = UiKit.Label("Players", button.transform, entry.PlayersText, new Vector2(300, 0), new Vector2(150, 26), 15, TextAnchor.MiddleRight);
            players.color = entry.minPlayers >= 4 ? UiKit.Lava : UiKit.Accent;
            button.interactable = entry.Installed;
        }
        float bottom = -top;
        // The host's choice: bots take the places of the players a level is short of.
        botsSwitch = UiKit.Switch("Bots", levelsPage.transform, new Vector2(-361, bottom + 138), BotCrew.Fill, value => BotCrew.Fill = value);
        UiKit.Label("Bots label", levelsPage.transform, "Fill empty places with bots", new Vector2(-170, bottom + 138), new Vector2(300, 30), 16, TextAnchor.MiddleLeft);
        // Hard mode: possessions aren't announced, and anyone can be accused at any time.
        hardSwitch = UiKit.Switch("Hard mode", levelsPage.transform, new Vector2(40, bottom + 138), PossessionManager.HardModeSetting,
            value => { if (PossessionManager.Instance != null) PossessionManager.Instance.ServerSetHardMode(value); });
        UiKit.Label("Hard mode label", levelsPage.transform, "Hard mode: possessions are secret", new Vector2(240, bottom + 138), new Vector2(320, 30), 16, TextAnchor.MiddleLeft);
        levelsNote = UiKit.Label("Note", levelsPage.transform, "", new Vector2(0, bottom + 98), new Vector2(780, 26), 14);
        levelsNote.color = UiKit.Warn;
        playButton = UiKit.Primary("Play", levelsPage.transform, "PLAY", new Vector2(120, bottom + 46), new Vector2(300, 50), Play, 20);
        playLabel = UiKit.LabelOf(playButton);
        UiKit.Button("Back", levelsPage.transform, "BACK", new Vector2(-160, bottom + 46), new Vector2(200, 50), () => Show(mainPage), 18);
    }

    // Shows one page of the menu and hides the others.
    private void Show(GameObject page)
    {
        mainPage.SetActive(page == mainPage);
        levelsPage.SetActive(page == levelsPage);
        settingsPage.gameObject.SetActive(page == settingsPage.gameObject);
        if (page == levelsPage)
        {
            var lobby = LobbyRoom.Instance;
            int here = LevelCatalog.IndexOf(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
            picked = lobby != null && lobby.IsSpawned ? lobby.Selected.Value : Mathf.Max(0, here);
        }
    }

    // ---------------- actions ----------------
    private void Pick(int index)
    {
        if (!IsHost) return;
        picked = index;
        var lobby = LobbyRoom.Instance;
        if (lobby != null) lobby.SelectLevel(index);
    }

    // The "Play" button: the host starts the picked level.
    private void Play()
    {
        if (!IsHost || picked < 0 || picked >= LevelCatalog.Levels.Length) return;
        var lobby = LobbyRoom.Instance;
        Close();
        if (lobby != null) { lobby.SelectLevel(picked); lobby.StartNow(); }
        else LevelCatalog.ServerLoad(LevelCatalog.Levels[picked].scene);
    }

    // The "Lobby" button: the host takes everyone back to the waiting room.
    private void BackToLobby()
    {
        Close();
        if (LobbyRoom.Instance != null) return;
        if (!LevelCatalog.ServerReturnToLobby()) GameMessageHUD.Show("Only the host can take everyone back to the lobby.", 2.5f);
    }

    // The "Edit face" button.
    private void EditFace()
    {
        Close();
        FaceEditing.Open();
    }

    // Opens the menu and frees the mouse.
    private void Open()
    {
        if (canvasObject == null) Build();
        open = true;
        wasLocked = Cursor.lockState == CursorLockMode.Locked;
        canvasObject.SetActive(true);
        Show(mainPage);
        GameplayInput.OverlayOpen = true;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        Sfx.Play2D(Sfx.Id.UiClick, 0.5f);
    }

    // Closes the menu and gives the mouse back to the game.
    private void Close()
    {
        if (!open) return;
        open = false;
        if (canvasObject != null) canvasObject.SetActive(false);
        GameplayInput.OverlayOpen = false;
        Cursor.lockState = wasLocked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = Cursor.lockState != CursorLockMode.Locked;
    }

    // ---------------- every frame ----------------
    private void Update()
    {
        if (!InGame) { if (open) { Close(); Cursor.lockState = CursorLockMode.None; Cursor.visible = true; } return; }
        var key = Keyboard.current;
        if (key != null && key.escapeKey.wasPressedThisFrame && !FaceEditor.IsOpen && !EndScreen.Showing && !GameKeys.Capturing)
        {
            var hotbar = FindAnyObjectByType<HotbarHUD>();
            if (hotbar != null && hotbar.InventoryOpen) hotbar.CloseMenus();
            else if (!open) Open();
            else if (!mainPage.activeSelf) Show(mainPage);
            else Close();
        }
        if (!open) return;
        if (EndScreen.Showing) { Close(); return; }
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;

        bool host = IsHost;
        var lobby = LobbyRoom.Instance;
        string place = lobby != null ? "In the lobby" : LevelCatalog.TitleOf(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        subtitle.text = GameSession.LobbyTitle + "   •   " + place;
        levelsButton.interactable = host;
        UiKit.LabelOf(levelsButton).text = host ? "LEVELS" : "LEVELS  (host only)";
        lobbyButton.interactable = host && lobby == null && LevelCatalog.HasLobby;
        UiKit.LabelOf(lobbyButton).text = lobby != null ? "YOU'RE IN THE LOBBY" : host ? "BACK TO LOBBY" : "BACK TO LOBBY  (host only)";

        if (!levelsPage.activeSelf) return;
        if (!host) { Show(mainPage); return; }
        if (lobby != null && lobby.IsSpawned) picked = lobby.Selected.Value;
        for (int i = 0; i < rows.Length; i++)
            rows[i].color = i == picked ? new Color(0.16f, 0.42f, 0.36f) : UiKit.ButtonColor;
        var level = LevelCatalog.Levels[Mathf.Clamp(picked, 0, LevelCatalog.Levels.Length - 1)];
        int players = NetworkManager.Singleton.ConnectedClientsIds.Count;
        if (botsSwitch.isOn != BotCrew.Fill) botsSwitch.SetIsOnWithoutNotify(BotCrew.Fill);
        if (hardSwitch.isOn != PossessionManager.HardModeSetting) hardSwitch.SetIsOnWithoutNotify(PossessionManager.HardModeSetting);
        int bots = BotCrew.WantedFor(level.players, players);
        levelsNote.text = bots > 0 ? (bots == 1 ? "1 bot" : bots + " bots") + " will follow you and only do what you tell them. " +
                GameKeys.Name(GameKeys.Action.Command) + " on one: wait, or follow."
            : level.minPlayers > players ? "Needs at least " + level.minPlayers + " players. You have " + players + "." : "";
        levelsNote.color = bots > 0 ? UiKit.Accent : UiKit.Warn;
        playLabel.text = lobby != null ? "START" : "PLAY THIS LEVEL";
        playButton.interactable = level.Installed;
    }
}
