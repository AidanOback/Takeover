using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The lobby's screen text (who's here, what's next, how to start) and the host's level selector (press L).
public sealed class LobbyHUD : MonoBehaviour
{
    private Text title, next, hint, countdown, note;
    private GameObject selector, banner;
    private Image[] rows;
    private Text selectorNote;
    private bool selectorOpen, wasLocked;

    private static bool IsHost => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;

    private void Awake()
    {
        var root = UiKit.Canvas(gameObject, 95);
        var panel = UiKit.Image("Lobby panel", root, new Color(0.04f, 0.05f, 0.07f, 0.72f), Vector2.zero, new Vector2(420, 62));
        panel.rectTransform.anchorMin = panel.rectTransform.anchorMax = new Vector2(0.5f, 1);
        panel.rectTransform.pivot = new Vector2(0.5f, 1);
        panel.rectTransform.anchoredPosition = new Vector2(0, -34);
        banner = panel.gameObject;
        title = UiKit.Label("Title", panel.transform, "", new Vector2(0, 12), new Vector2(400, 26), 19);
        title.color = UiKit.Accent; title.fontStyle = FontStyle.Bold;
        next = UiKit.Label("Next level", panel.transform, "", new Vector2(0, 4), new Vector2(540, 28), 21);
        next.color = new Color(1f, 0.85f, 0.35f);
        hint = UiKit.Label("Hint", panel.transform, "", new Vector2(0, -15), new Vector2(400, 22), 13);
        hint.color = new Color(1, 1, 1, 0.8f);
        note = UiKit.Label("Note", root, "", new Vector2(0, 150), new Vector2(900, 30), 16);
        note.color = new Color(1f, 0.85f, 0.35f, 0.9f);
        countdown = UiKit.Label("Countdown", root, "", new Vector2(0, 60), new Vector2(900, 110), 84);
        countdown.fontStyle = FontStyle.Bold; countdown.color = new Color(0.4f, 1f, 0.6f);
        countdown.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(4, -4);
        BuildSelector(root);
    }

    private void BuildSelector(RectTransform root)
    {
        selector = new GameObject("Level selector", typeof(RectTransform));
        selector.transform.SetParent(root, false);
        UiKit.Stretch((RectTransform)selector.transform);
        UiKit.FullScreen("Backdrop", selector.transform, new Color(0, 0.015f, 0.03f, 0.8f)).raycastTarget = true;
        var levels = LevelCatalog.Levels;
        float rowHeight = 66, top = (levels.Length - 1) * rowHeight * 0.5f + 30;
        UiKit.Image("Panel", selector.transform, UiKit.Panel, new Vector2(0, 10), new Vector2(820, levels.Length * rowHeight + 210));
        var heading = UiKit.Label("Heading", selector.transform, "CHOOSE A LEVEL", new Vector2(0, top + 76), new Vector2(780, 40), 30);
        heading.color = UiKit.Accent; heading.fontStyle = FontStyle.Bold;
        rows = new Image[levels.Length];
        for (int i = 0; i < levels.Length; i++)
        {
            int index = i;
            var entry = levels[i];
            var button = UiKit.Button("Level " + i, selector.transform, "", new Vector2(0, top - i * rowHeight), new Vector2(760, rowHeight - 8), () => Pick(index));
            rows[i] = button.GetComponent<Image>();
            var name = UiKit.Label("Name", button.transform, entry.title, new Vector2(-70, 12), new Vector2(590, 26), 20, TextAnchor.MiddleLeft);
            name.fontStyle = FontStyle.Bold;
            var summary = UiKit.Label("Summary", button.transform, entry.Installed ? entry.summary : "Not built yet (Takeover > Levels > Build)",
                new Vector2(-70, -13), new Vector2(590, 22), 13, TextAnchor.MiddleLeft);
            summary.color = new Color(1, 1, 1, 0.7f);
            var players = UiKit.Label("Players", button.transform, entry.PlayersText, new Vector2(295, 0), new Vector2(150, 26), 15, TextAnchor.MiddleRight);
            players.color = entry.players >= 4 ? new Color(1f, 0.6f, 0.35f) : UiKit.Accent;
            button.interactable = entry.Installed;
        }
        float bottom = top - levels.Length * rowHeight;
        selectorNote = UiKit.Label("Selector note", selector.transform, "", new Vector2(0, bottom + 12), new Vector2(760, 40), 14);
        selectorNote.color = new Color(1f, 0.85f, 0.35f);
        UiKit.Button("Start now", selector.transform, "START NOW", new Vector2(-135, bottom - 42), new Vector2(250, 50), StartNow, 20);
        UiKit.Button("Close", selector.transform, "CLOSE  (L)", new Vector2(135, bottom - 42), new Vector2(250, 50), () => SetSelector(false), 20);
        selector.SetActive(false);
    }

    private void Pick(int index)
    {
        var lobby = LobbyRoom.Instance;
        if (lobby != null) lobby.SelectLevel(index);
    }

    private void StartNow()
    {
        var lobby = LobbyRoom.Instance;
        if (lobby != null) lobby.StartNow();
        SetSelector(false);
    }

    private void SetSelector(bool open)
    {
        if (open == selectorOpen) return;
        selectorOpen = open;
        selector.SetActive(open);
        if (open)
        {
            wasLocked = Cursor.lockState == CursorLockMode.Locked;
            GameplayInput.OverlayOpen = true;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            return;
        }
        // Leave the cursor alone if the inventory or settings menu took over.
        var hotbar = FindAnyObjectByType<HotbarHUD>();
        if (hotbar != null && (hotbar.InventoryOpen || hotbar.SettingsOpen)) return;
        GameplayInput.OverlayOpen = false;
        Cursor.lockState = wasLocked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = Cursor.lockState != CursorLockMode.Locked;
    }

    private void Update()
    {
        var lobby = LobbyRoom.Instance;
        if (lobby == null || !lobby.IsSpawned) { Destroy(gameObject); return; }
        bool host = IsHost;
        var key = Keyboard.current;
        var hotbar = FindAnyObjectByType<HotbarHUD>();
        bool otherMenu = FaceEditor.IsOpen || (hotbar != null && (hotbar.InventoryOpen || hotbar.SettingsOpen));
        if (selectorOpen && (otherMenu || !host)) SetSelector(false);
        else if (host && key != null && key.lKey.wasPressedThisFrame && !otherMenu) SetSelector(!selectorOpen);
        if (selectorOpen) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        banner.SetActive(!FaceEditor.IsOpen);   // keep the face editor's canvas clear

        int players = Mathf.Max(1, (int)lobby.PlayerCount.Value);
        var level = lobby.Level;
        // One line: what is up next. The host also gets the key that changes it.
        title.text = level.title;
        next.text = "";
        // A level that needs more people than are here can't be finished: say so before anyone starts it.
        string small = level.players > players ? "Needs " + level.players + " players" : "";
        hint.text = small != "" ? small + (host ? "   •   L to change" : "") : host ? "L  •  choose a level" : "";
        hint.color = small != "" ? new Color(1f, 0.6f, 0.35f) : new Color(1, 1, 1, 0.8f);
        note.text = "";
        countdown.text = lobby.CountingDown && !selectorOpen ? Mathf.CeilToInt(lobby.SecondsLeft).ToString() : "";

        if (!selectorOpen) return;
        for (int i = 0; i < rows.Length; i++)
            rows[i].color = i == lobby.Selected.Value ? new Color(0.16f, 0.42f, 0.36f) : UiKit.ButtonColor;
        selectorNote.text = small != "" ? small + ". You have " + players + "." : "Selected:  " + level.title;
    }

    private void OnDestroy()
    {
        if (selectorOpen) SetSelector(false);
    }
}
