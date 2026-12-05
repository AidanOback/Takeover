using UnityEngine;
using UnityEngine.EventSystems;

// Sits on the drawing area of the face editor. Passes mouse presses and drags on to the editor so they paint pixels.
public class FaceCanvasInput : MonoBehaviour,
    IPointerDownHandler,
    IDragHandler
{
    [SerializeField] private FaceEditor faceEditor;

    // The mouse was pressed on the drawing area: paint there.
    public void OnPointerDown(
        PointerEventData eventData
    )
    {
        faceEditor.DrawAtScreenPosition(
            eventData
        );
    }

    // The mouse is being dragged across the drawing area: keep painting.
    public void OnDrag(
        PointerEventData eventData
    )
    {
        faceEditor.DrawAtScreenPosition(
            eventData
        );
    }
}