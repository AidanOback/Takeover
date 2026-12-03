using UnityEngine.EventSystems;

public class HotbarSlotUI : UnityEngine.MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler, IPointerClickHandler
{
    public HotbarHUD Hud;
    public int Index;
    public void OnBeginDrag(PointerEventData data) { if (data.button == PointerEventData.InputButton.Left) Hud.BeginDrag(Index); }
    public void OnDrag(PointerEventData data) { }
    public void OnEndDrag(PointerEventData data) => Hud.EndDrag();
    public void OnDrop(PointerEventData data) => Hud.DropOn(Index);
    public void OnPointerClick(PointerEventData data) { if (Hud.InventoryOpen && data.button == PointerEventData.InputButton.Left) Hud.Inventory.SelectSlot(Index); }
}
