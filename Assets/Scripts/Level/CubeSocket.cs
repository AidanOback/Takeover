using UnityEngine;

// A pedestal that wants one item (a coloured cube or a key fragment). Look at it with the matching item selected
// and right-click. When every socket in a group is filled, Level1Course opens that group's door
// (group 0 = the cube gate, group 1 = the summit vault).
public sealed class CubeSocket : MonoBehaviour
{
    [Range(1, 10)] public byte requiredItem = 1;
    public int group;
    public Collider target;           // what the player aims at
    public Renderer indicator;        // glows in the required colour
    public Transform cubeSlot;        // where the inserted cube appears
    [HideInInspector] public int index;
    public const float UseRange = 4f;
    private GameObject placedCube;
    private bool shownFilled;
    private bool started;

    // Colours the socket to match the item it wants and shows it empty or filled.
    private void Start()
    {
        if (indicator != null) indicator.sharedMaterial = RuntimeArt.Glow(HotbarItems.Color(requiredItem), 2.2f);
        ShowFilled(shownFilled, true);
        started = true;
    }

    // Shows or hides the item sitting in the socket.
    public void ShowFilled(bool filled, bool force = false)
    {
        if (!force && filled == shownFilled) return;
        shownFilled = filled;
        if (filled && placedCube == null && cubeSlot != null)
        {
            // Parented beside the pedestal (not under it) so the pedestal's scale doesn't squash the spinning cube.
            bool key = HotbarItems.IsKeyFragment(requiredItem);
            placedCube = RuntimeArt.Visual(key ? PrimitiveType.Cylinder : PrimitiveType.Cube, transform.parent, Vector3.zero,
                key ? new Vector3(0.5f, 0.08f, 0.5f) : Vector3.one * 0.6f, RuntimeArt.Glow(HotbarItems.Color(requiredItem), key ? 2.4f : 1.2f));
            if (key) placedCube.transform.rotation = Quaternion.Euler(90, 0, 0);
            placedCube.transform.position = cubeSlot.position;
            placedCube.AddComponent<Bobber>().height = 0.05f;
            if (started)
            {
                Sfx.Play(Sfx.Id.Clunk, transform.position);
                RuntimeArt.Burst(cubeSlot.position, HotbarItems.Color(requiredItem), 24, 3f, 0.2f);
            }
        }
        else if (!filled && placedCube != null) { Destroy(placedCube); placedCube = null; }
        if (indicator != null) indicator.enabled = !filled;
    }
}
