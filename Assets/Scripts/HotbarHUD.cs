using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The five-slot hotbar at the bottom of the screen, and the inventory view (Tab) for rearranging it.
// The menu that used to live here (voice settings, leaving) is the Esc menu now: see PauseMenu.
public class HotbarHUD : MonoBehaviour
{
    public HotbarInventory Inventory { get; private set; }
    public bool InventoryOpen { get; private set; }
    public int DraggedSlot { get; private set; } = -1;
    private readonly Image[] frames = new Image[HotbarItems.SlotCount];
    private readonly Image[] icons = new Image[HotbarItems.SlotCount];
    private GameObject shade;
    private Text inventoryNote;
    private Image dragIcon;
    private RectTransform root, bar;
    private TutorialPlayer tutorialPlayer;
    private bool wasLocked;
    private static readonly Color SlotIdle = new Color(0.22f, 0.27f, 0.33f);

    // Builds the row of item slots at the bottom of the screen for one player.
    public void Initialize(HotbarInventory inventory)
    {
        Inventory = inventory;
        tutorialPlayer = inventory.GetComponent<TutorialPlayer>();
        root = UiKit.Canvas(gameObject, 100);

        shade = UiKit.FullScreen("Inventory backdrop", root, UiKit.Backdrop).gameObject;
        shade.GetComponent<Image>().raycastTarget = true;
        inventoryNote = UiKit.Label("Inventory note", root, "Drag to rearrange   •   Tab to close", Vector2.zero, new Vector2(600, 26), 15);
        inventoryNote.rectTransform.anchorMin = inventoryNote.rectTransform.anchorMax = new Vector2(0.5f, 0);
        inventoryNote.rectTransform.anchoredPosition = new Vector2(0, 128);
        inventoryNote.color = UiKit.Dim;

        var panel = UiKit.Card("Five slot hotbar", root, UiKit.PanelSoft, new Vector2(0, 60), new Vector2(548, 92), 18f);
        bar = panel.rectTransform;
        bar.anchorMin = bar.anchorMax = new Vector2(0.5f, 0);
        for (int i = 0; i < HotbarItems.SlotCount; i++)
        {
            frames[i] = UiKit.Card("Slot " + (i + 1), bar, SlotIdle, new Vector2((i - 2) * 106, 0), new Vector2(96, 76), 13f);
            frames[i].raycastTarget = true;     // slots are dragged, dropped on and clicked
            UiKit.Card("Inset", frames[i].transform, UiKit.Well, Vector2.zero, new Vector2(90, 70), 11f);
            icons[i] = UiKit.Card("Item", frames[i].transform, Color.white, Vector2.zero, new Vector2(34, 34), 7f);
            var number = UiKit.Label("Key", frames[i].transform, (i + 1).ToString(), new Vector2(-33, 22), new Vector2(22, 20), 12);
            number.color = UiKit.Dim;
            var slot = frames[i].gameObject.AddComponent<HotbarSlotUI>();
            slot.Hud = this; slot.Index = i;
        }
        dragIcon = UiKit.Card("Dragged item", root, Color.white, Vector2.zero, new Vector2(42, 42), 8f);
        dragIcon.gameObject.SetActive(false);
        shade.SetActive(false);
        inventoryNote.gameObject.SetActive(false);
    }

    // Every frame: update the slots, the highlighted one, and open or close the inventory on its key.
    private void Update()
    {
        if (Inventory == null || !Inventory.IsSpawned) { Destroy(gameObject); return; }
        if (EventSystem.current == null) UiKit.EnsureEventSystem();
        bool ghost = GameplayInput.IsGhost(Inventory.OwnerClientId);
        if (InventoryOpen && (ghost || PauseMenu.IsOpen || EndScreen.Showing || FaceEditor.IsOpen)) CloseMenus();
        bar.gameObject.SetActive(!FaceEditor.IsOpen);   // the face editor's buttons sit where the hotbar is
        if (GameKeys.Pressed(GameKeys.Action.Inventory) && !FaceEditor.IsOpen && !PauseMenu.IsOpen && !EndScreen.Showing && !ghost)
            SetInventory(!InventoryOpen);
        for (int i = 0; i < HotbarItems.SlotCount; i++)
        {
            byte item = Inventory.Slots.Count > i ? Inventory.Slots[i] : (byte)0;
            frames[i].color = i == Inventory.SelectedSlot.Value ? UiKit.Accent : SlotIdle;
            icons[i].gameObject.SetActive(item != 0 && DraggedSlot != i);
            icons[i].color = HotbarItems.Color(item);
        }
        if (DraggedSlot >= 0 && Mouse.current != null)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, Mouse.current.position.ReadValue(), null, out var point);
            dragIcon.rectTransform.anchoredPosition = point;
        }
        bool switchTarget = ghost && tutorialPlayer != null && tutorialPlayer.CanUseGhostSwitch;
        if (switchTarget || (!ghost && Inventory.Target != null && HasEmptySlot())) GameHud.Hint(GameKeys.Name(GameKeys.Action.Use), 1);
    }

    // Is at least one slot free?
    private bool HasEmptySlot()
    {
        foreach (byte item in Inventory.Slots) if (item == 0) return true;
        return false;
    }

    public void CloseMenus() => SetInventory(false);

    // Opens or closes the inventory (the mode where you can drag items between slots).
    private void SetInventory(bool openNow)
    {
        if (openNow == InventoryOpen) return;
        InventoryOpen = openNow;
        EndDrag();
        shade.SetActive(openNow);
        inventoryNote.gameObject.SetActive(openNow);
        if (openNow) inventoryNote.text = "Drag to rearrange   •   " + GameKeys.Name(GameKeys.Action.Inventory) + " to close";
        // Another menu taking over (Esc, the end screen) looks after the cursor itself.
        if (!openNow && (PauseMenu.IsOpen || EndScreen.Showing)) return;
        GameplayInput.OverlayOpen = openNow;
        if (openNow) wasLocked = Cursor.lockState == CursorLockMode.Locked;
        Cursor.lockState = openNow ? CursorLockMode.None : wasLocked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = Cursor.lockState != CursorLockMode.Locked;
    }

    // Starts dragging the item out of a slot.
    public void BeginDrag(int index)
    {
        if (!InventoryOpen || index >= Inventory.Slots.Count || Inventory.Slots[index] == 0) return;
        DraggedSlot = index;
        dragIcon.color = HotbarItems.Color(Inventory.Slots[index]);
        dragIcon.gameObject.SetActive(true);
        dragIcon.transform.SetAsLastSibling();
    }

    // Drops the dragged item on a slot: the two slots swap.
    public void DropOn(int index)
    {
        if (InventoryOpen && DraggedSlot >= 0) Inventory.SwapSlots(DraggedSlot, index);
        EndDrag();
    }

    // Stops dragging.
    public void EndDrag() { DraggedSlot = -1; if (dragIcon != null) dragIcon.gameObject.SetActive(false); }

    // If the inventory was open when the HUD goes away, give the keys back to the game.
    private void OnDestroy()
    {
        if (InventoryOpen && GameplayInput.OverlayOpen && !PauseMenu.IsOpen && !EndScreen.Showing)
        {
            GameplayInput.OverlayOpen = false;
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
        }
    }
}
