using UnityEngine.EventSystems;

// One slot of the hotbar on screen. Passes clicks and drags on to the hotbar HUD.
public class HotbarSlotUI : UnityEngine.MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler, IPointerClickHandler
{
    public HotbarHUD Hud;
    public int Index;
    // Dragging started on this slot.
    public void OnBeginDrag(PointerEventData data) { if (data.button == PointerEventData.InputButton.Left) Hud.BeginDrag(Index); }
    // Nothing to do while dragging, but the method has to exist for drags to work at all.
    public void OnDrag(PointerEventData data) { }
    public void OnEndDrag(PointerEventData data) => Hud.EndDrag();
    public void OnDrop(PointerEventData data) => Hud.DropOn(Index);
    // Clicking a slot while the inventory is open selects it.
    public void OnPointerClick(PointerEventData data) { if (Hud.InventoryOpen && data.button == PointerEventData.InputButton.Left) Hud.Inventory.SelectSlot(Index); }
}
