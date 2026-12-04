using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

public class HotbarHUD : MonoBehaviour
{
    public HotbarInventory Inventory { get; private set; }
    public bool InventoryOpen { get; private set; }
    public bool SettingsOpen { get; private set; }
    public int DraggedSlot { get; private set; } = -1;
    private readonly Image[] frames = new Image[HotbarItems.SlotCount];
    private readonly Image[] icons = new Image[HotbarItems.SlotCount];
    private GameObject shade, settings;
    private Text hint, micName, voiceButton, suppressionButton, micStatus, reticle;
    private Image dragIcon, levelBar;
    private RectTransform root, bar;
    private Font font;
    private TutorialPlayer tutorialPlayer;
    private bool wasLocked;
    private string[] devices = new string[0];
    private static readonly Color Panel = new Color(0.055f, 0.075f, 0.105f, 0.97f);
    private static readonly Color Accent = new Color(0.3f, 0.95f, 0.78f);

    public void Initialize(HotbarInventory inventory)
    {
        Inventory = inventory;
        tutorialPlayer = inventory.GetComponent<TutorialPlayer>();
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        root = gameObject.AddComponent<RectTransform>();
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.matchWidthOrHeight = 0.5f;
        gameObject.AddComponent<GraphicRaycaster>();
        if (EventSystem.current == null)
            new GameObject("Gameplay EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

        shade = Image("Menu backdrop", root, new Color(0, 0.015f, 0.03f, 0.8f), Vector2.zero, Vector2.zero).gameObject;
        var shadeRect = (RectTransform)shade.transform;
        shadeRect.anchorMin = Vector2.zero; shadeRect.anchorMax = Vector2.one;
        shadeRect.offsetMin = Vector2.zero; shadeRect.offsetMax = Vector2.zero;
        hint = Label("Pickup action", root, "", new Vector2(0, -32), new Vector2(80, 30), 16);
        reticle = Label("Pickup crosshair", root, "+", Vector2.zero, new Vector2(26, 26), 21);

        bar = (RectTransform)Image("Five slot hotbar", root, Panel, new Vector2(0, 62), new Vector2(534, 94)).transform;
        bar.anchorMin = bar.anchorMax = new Vector2(0.5f, 0);
        for (int i = 0; i < HotbarItems.SlotCount; i++)
        {
            frames[i] = Image("Slot " + (i + 1), bar, Color.gray, new Vector2((i - 2) * 104, 0), new Vector2(96, 78));
            Image("Inset", frames[i].transform, Panel, Vector2.zero, new Vector2(90, 72)).raycastTarget = false;
            icons[i] = Image("Cube", frames[i].transform, Color.white, Vector2.zero, new Vector2(34, 34));
            icons[i].raycastTarget = false;
            Label("Key", frames[i].transform, (i + 1).ToString(), new Vector2(-33, 23), new Vector2(22, 20), 13);
            var slot = frames[i].gameObject.AddComponent<HotbarSlotUI>();
            slot.Hud = this; slot.Index = i;
        }
        settings = Image("Voice settings", root, Panel, Vector2.zero, new Vector2(650, 480)).gameObject;
        Label("Title", settings.transform, "VOICE CHAT", new Vector2(0, 195), new Vector2(570, 40), 29).color = Accent;
        voiceButton = Button("Voice", settings.transform, "", new Vector2(0, 100), new Vector2(550, 44), () =>
        {
            var voice = GameVoiceChat.Instance;
            if (voice != null) voice.SetVoiceEnabled(!voice.VoiceEnabled);
        });
        Label("Input label", settings.transform, "MICROPHONE", new Vector2(0, 49), new Vector2(500, 25), 13).color = Accent;
        micName = Button("Microphone", settings.transform, "", new Vector2(0, 10), new Vector2(450, 44), () => CycleDevice(1));
        Button("Previous device", settings.transform, "<", new Vector2(-258, 10), new Vector2(44, 44), () => CycleDevice(-1));
        Button("Next device", settings.transform, ">", new Vector2(258, 10), new Vector2(44, 44), () => CycleDevice(1));
        suppressionButton = Button("Suppression", settings.transform, "", new Vector2(0, -47), new Vector2(550, 44), () =>
        {
            var voice = GameVoiceChat.Instance;
            if (voice != null) voice.SetNoiseSuppression(!voice.NoiseSuppression);
        });
        Image("Meter track", settings.transform, new Color(0.18f, 0.21f, 0.25f), new Vector2(0, -91), new Vector2(550, 8)).raycastTarget = false;
        levelBar = Image("Input level", settings.transform, Accent, new Vector2(-275, -91), new Vector2(0, 8));
        levelBar.rectTransform.pivot = new Vector2(0, 0.5f);
        levelBar.raycastTarget = false;
        micStatus = Label("Microphone status", settings.transform, "", new Vector2(0, -126), new Vector2(570, 48), 14);
        Button("Refresh microphones", settings.transform, "Refresh devices", new Vector2(-143, -194), new Vector2(264, 44), RefreshDevices);
        Button("Resume", settings.transform, "Resume", new Vector2(143, -194), new Vector2(264, 44), CloseMenus);
        Button("Back to lobby", settings.transform, "Back to lobby (host)", new Vector2(-141, 148), new Vector2(268, 36), () =>
        {
            CloseMenus();
            if (LobbyRoom.Instance != null) return;
            if (!LevelCatalog.ServerReturnToLobby()) GameMessageHUD.Show("Only the host can take everyone back to the lobby.", 2.5f);
        });
        Button("Leave game", settings.transform, "Leave game (main menu)", new Vector2(141, 148), new Vector2(268, 36), () =>
        {
            CloseMenus();
            GameSession.LeaveToTitle();
        });

        dragIcon = Image("Dragged cube", root, Color.white, Vector2.zero, new Vector2(42, 42));
        dragIcon.raycastTarget = false;
        dragIcon.gameObject.SetActive(false);
        shade.SetActive(false); settings.SetActive(false);
    }
    private void Update()
    {
        if (Inventory == null || !Inventory.IsSpawned) { Destroy(gameObject); return; }
        if (EventSystem.current == null)
            new GameObject("Gameplay EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        var key = Keyboard.current;
        bool ghost = GameplayInput.IsGhost(Inventory.OwnerClientId);
        reticle.gameObject.SetActive(!GameplayInput.Blocked && (!ghost || TutorialCourse.Instance != null));
        if (ghost && InventoryOpen) CloseMenus();
        bar.gameObject.SetActive(!FaceEditor.IsOpen);   // the face editor's buttons sit where the hotbar is
        if (!FaceEditor.IsOpen && key != null)
        {
            if (key.escapeKey.wasPressedThisFrame) SetMenus(false, !SettingsOpen);
            else if (key.tabKey.wasPressedThisFrame && !SettingsOpen && !ghost) SetMenus(!InventoryOpen, false);
        }
        for (int i = 0; i < HotbarItems.SlotCount; i++)
        {
            byte item = Inventory.Slots.Count > i ? Inventory.Slots[i] : (byte)0;
            frames[i].color = i == Inventory.SelectedSlot.Value ? Accent : new Color(0.25f, 0.31f, 0.38f);
            icons[i].gameObject.SetActive(item != 0 && DraggedSlot != i);
            icons[i].color = HotbarItems.Color(item);
        }
        if (DraggedSlot >= 0 && Mouse.current != null)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, Mouse.current.position.ReadValue(), null, out var point);
            dragIcon.rectTransform.anchoredPosition = point;
        }
        var voice = GameVoiceChat.Instance;
        bool switchTarget = ghost && tutorialPlayer != null && tutorialPlayer.CanUseGhostSwitch;
        hint.text = !GameplayInput.Blocked && (switchTarget || (!ghost && Inventory.Target != null && HasEmptySlot())) ? "E" : "";
        if (SettingsOpen && voice != null)
        {
            voiceButton.text = "Voice chat: " + (voice.VoiceEnabled ? "ON" : "OFF");
            suppressionButton.text = "Noise suppression: " + (voice.NoiseSuppression ? "NORMAL" : "OFF");
            micName.text = string.IsNullOrEmpty(voice.SelectedDevice) ? "System default" : voice.SelectedDevice;
            micStatus.text = GameVoiceChat.PossessionMuted ? "Muted during possession" : voice.CaptureError;
            levelBar.rectTransform.sizeDelta = new Vector2(Mathf.Clamp01(voice.InputLevel * 6) * 550, 8);
        }
    }
    private bool HasEmptySlot()
    {
        foreach (byte item in Inventory.Slots) if (item == 0) return true;
        return false;
    }
    public void CloseMenus() => SetMenus(false, false);
    private void SetMenus(bool inventory, bool menu)
    {
        bool previouslyOpen = InventoryOpen || SettingsOpen;
        InventoryOpen = inventory; SettingsOpen = menu;
        GameplayInput.OverlayOpen = inventory || menu;
        if (!previouslyOpen && GameplayInput.OverlayOpen) wasLocked = Cursor.lockState == CursorLockMode.Locked;
        EndDrag();
        Cursor.lockState = GameplayInput.OverlayOpen ? CursorLockMode.None : wasLocked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = Cursor.lockState != CursorLockMode.Locked;
        shade.SetActive(GameplayInput.OverlayOpen);
        settings.SetActive(menu);
        if (menu) RefreshDevices();
    }
    private void RefreshDevices() => devices = Microphone.devices;
    private void CycleDevice(int delta)
    {
        var voice = GameVoiceChat.Instance;
        if (voice == null) return;
        RefreshDevices();
        int index = System.Array.IndexOf(devices, voice.SelectedDevice) + 1;
        int next = (index + delta + devices.Length + 1) % (devices.Length + 1);
        voice.SelectMicrophone(next == 0 ? "" : devices[next - 1]);
    }
    public void BeginDrag(int index)
    {
        if (!InventoryOpen || index >= Inventory.Slots.Count || Inventory.Slots[index] == 0) return;
        DraggedSlot = index;
        dragIcon.color = HotbarItems.Color(Inventory.Slots[index]);
        dragIcon.gameObject.SetActive(true);
        dragIcon.transform.SetAsLastSibling();
    }
    public void DropOn(int index)
    {
        if (InventoryOpen && DraggedSlot >= 0) Inventory.SwapSlots(DraggedSlot, index);
        EndDrag();
    }
    public void EndDrag() { DraggedSlot = -1; if (dragIcon != null) dragIcon.gameObject.SetActive(false); }
    private void OnDestroy()
    {
        if (GameplayInput.OverlayOpen)
        {
            GameplayInput.OverlayOpen = false;
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
        }
    }
    private Image Image(string name, Transform parent, Color color, Vector2 position, Vector2 size)
    {
        var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        obj.transform.SetParent(parent, false);
        var rect = (RectTransform)obj.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position; rect.sizeDelta = size;
        var image = obj.GetComponent<Image>(); image.color = color; return image;
    }
    private Text Label(string name, Transform parent, string value, Vector2 position, Vector2 size, int fontSize)
    {
        var obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        obj.transform.SetParent(parent, false);
        var text = obj.GetComponent<Text>();
        text.font = font; text.fontSize = fontSize; text.text = value; text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter; text.raycastTarget = false;
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        text.rectTransform.anchoredPosition = position; text.rectTransform.sizeDelta = size;
        return text;
    }
    private Text Button(string name, Transform parent, string value, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction action)
    {
        var image = Image(name, parent, new Color(0.13f, 0.19f, 0.24f), position, size);
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image; button.onClick.AddListener(action);
        var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
        return Label("Label", image.transform, value, Vector2.zero, size - new Vector2(16, 0), 17);
    }
}
