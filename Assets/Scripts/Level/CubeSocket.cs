using UnityEngine;

// A pedestal that wants one coloured cube. Look at it with the matching cube selected and right-click.
// When every socket in the level is filled, Level1Course opens the gate.
public sealed class CubeSocket : MonoBehaviour
{
    [Range(1, 5)] public byte requiredItem = 1;
    public Collider target;           // what the player aims at
    public Renderer indicator;        // glows in the required colour
    public Transform cubeSlot;        // where the inserted cube appears
    [HideInInspector] public int index;
    public const float UseRange = 4f;
    private GameObject placedCube;
    private bool shownFilled;
    private bool started;

    private void Start()
    {
        if (indicator != null) indicator.sharedMaterial = RuntimeArt.Glow(HotbarItems.Color(requiredItem), 2.2f);
        ShowFilled(shownFilled, true);
        started = true;
    }

    public void ShowFilled(bool filled, bool force = false)
    {
        if (!force && filled == shownFilled) return;
        shownFilled = filled;
        if (filled && placedCube == null && cubeSlot != null)
        {
            // Parented beside the pedestal (not under it) so the pedestal's scale doesn't squash the spinning cube.
            placedCube = RuntimeArt.Visual(PrimitiveType.Cube, transform.parent, Vector3.zero, Vector3.one * 0.6f, RuntimeArt.Glow(HotbarItems.Color(requiredItem), 1.2f));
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
