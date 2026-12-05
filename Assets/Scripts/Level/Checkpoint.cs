using UnityEngine;

// A team checkpoint. When any (non-possessed) player enters `area`, the whole team respawns here from then on.
public sealed class Checkpoint : MonoBehaviour
{
    public BoxCollider area;
    public Transform spawn;
    public Renderer beacon;
    public Light beaconLight;
    [HideInInspector] public int index;
    private static readonly Color Unreached = new Color(0.55f, 0.6f, 0.7f), Reached = new Color(1f, 0.8f, 0.25f);
    private int shown = -1;

    public bool Contains(Vector3 body) => area != null && area.bounds.Contains(body);

    // Spread players around the spawn point so they don't stack.
    public Vector3 SpawnFor(int slot)
    {
        int column = slot % 4, row = slot / 4 % 2;
        Vector3 right = spawn.right, forward = spawn.forward;
        return spawn.position + right * ((column - 1.5f) * 1.4f) - forward * (row * 1.4f);
    }

    // Lights the checkpoint up when the team has reached it, and dims it when they have not.
    public void ShowReached(bool reached)
    {
        int value = reached ? 1 : 0;
        if (value == shown) return;
        shown = value;
        if (beacon != null) beacon.sharedMaterial = RuntimeArt.Glow(reached ? Reached : Unreached, reached ? 3f : 0.8f);
        if (beaconLight != null) { beaconLight.color = reached ? Reached : Unreached; beaconLight.intensity = reached ? 3f : 0.6f; }
    }
}
