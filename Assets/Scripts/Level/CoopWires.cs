using System.Collections.Generic;
using UnityEngine;

// Shows what each plate and crank is wired to, so the level doesn't have to say it in words: a thin cable
// hangs from every device to the bridge it powers, dim while it is off and bright while it is on.
// Level1Course builds these on every machine when a level starts. They are only lines: no colliders.
public sealed class CoopWires : MonoBehaviour
{
    private const int Points = 14;
    private static readonly Color Off = new Color(0.32f, 0.38f, 0.46f);

    // One glowing line from a device to the bridge it works.
    private sealed class Wire
    {
        public LineRenderer line;
        public CoopDevice device;
        public Color on, off;
        public int shown = -1;
    }

    private Level1Course course;
    private readonly List<Wire> wires = new List<Wire>();

    // Draws a wire from every device to each bridge it holds up or blocks. Called once when a level loads.
    public static void Build(Level1Course course)
    {
        var go = new GameObject("Wires");
        go.transform.SetParent(course.transform, false);
        var built = go.AddComponent<CoopWires>();
        built.course = course;
        foreach (var bridge in course.bridges)
        {
            if (bridge == null || bridge.drivers == null || bridge.planks == null || bridge.planks.Length == 0) continue;
            // A driver listed twice (it counts for two) still gets one cable.
            for (int i = 0; i < bridge.drivers.Length; i++)
            {
                var driver = bridge.drivers[i];
                if (driver != null && System.Array.IndexOf(bridge.drivers, driver) == i)
                    built.Add(driver, driver.transform.position, NearestPlank(bridge, driver.transform.position));
            }
            // A red cable: this device switches the bridge off.
            if (bridge.blockers != null)
                foreach (var blocker in bridge.blockers)
                    if (blocker != null) built.Add(blocker, blocker.transform.position, NearestPlank(bridge, blocker.transform.position), true);
        }
    }

    // Finds the plank of a bridge that is closest to a point, so the wire ends there.
    private static Vector3 NearestPlank(CoopBridge bridge, Vector3 from)
    {
        Vector3 best = bridge.planks[0].transform.position; float distance = float.MaxValue;
        foreach (var plank in bridge.planks)
        {
            if (plank == null) continue;
            float d = (plank.transform.position - from).sqrMagnitude;
            if (d < distance) { distance = d; best = plank.transform.position; }
        }
        return best;
    }

    // Makes one wire: a line that sags a little between the device and the bridge.
    private void Add(CoopDevice device, Vector3 from, Vector3 to, bool blocks = false)
    {
        var go = new GameObject("Wire " + device.name);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = Points;
        line.widthMultiplier = 0.07f;
        line.numCapVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        // A cable: it leaves the device at floor height, lies on the floor where there is one and sags a little
        // across the gaps.
        Vector3 a = from + Vector3.up * 0.1f, b = to + Vector3.up * 0.1f;
        float sag = Mathf.Min(1.2f, Vector3.Distance(a, b) * 0.06f);
        for (int i = 0; i < Points; i++)
        {
            float t = i / (Points - 1f);
            Vector3 point = Vector3.Lerp(a, b, t);
            Vector3 hanging = point + Vector3.down * (sag * 4f * t * (1f - t));
            line.SetPosition(i, i > 0 && i < Points - 1 && FloorUnder(point, a.y, b.y, out float floor) ? new Vector3(point.x, floor + 0.06f, point.z) : hanging);
        }
        Color on = device is CoopPlate plate ? plate.activeColor : device is CoopCrank crank ? crank.activeColor : new Color(1f, 0.85f, 0.25f);
        // Off, a cable keeps a hint of its plate's colour, so it can be followed across a room.
        wires.Add(blocks ? new Wire { line = line, device = device, on = new Color(1f, 0.2f, 0.15f), off = new Color(0.42f, 0.12f, 0.1f) }
                         : new Wire { line = line, device = device, on = on, off = Color.Lerp(Off, on, 0.3f) });
    }

    private static readonly RaycastHit[] FloorHits = new RaycastHit[8];

    // Solid, permanent floor between the heights of the cable's two ends (not a bridge, a device or a player).
    // A cable from the top of a tower runs across the top, then down to the floor.
    private static bool FloorUnder(Vector3 point, float endA, float endB, out float floor)
    {
        floor = 0f;
        float best = float.MaxValue;
        float high = Mathf.Max(endA, endB) + 0.6f, low = Mathf.Min(endA, endB) - 1.2f;
        Vector3 origin = new Vector3(point.x, high, point.z);
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, FloorHits, high - low, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var c = FloorHits[i].collider;
            if (FloorHits[i].distance >= best || c.GetComponentInParent<CoopBridge>() != null || c.GetComponentInParent<CoopDevice>() != null ||
                c.GetComponentInParent<Unity.Netcode.NetworkObject>() != null && c.GetComponentInParent<Level1Course>() == null) continue;
            best = FloorHits[i].distance;
            floor = FloorHits[i].point.y;
        }
        return best < float.MaxValue;
    }

    // Every frame: light a wire up while its device is on, dim it while it is off.
    private void Update()
    {
        if (course == null || !course.IsSpawned) return;
        foreach (var wire in wires)
        {
            int state = course.IsDeviceActive(wire.device.index) ? 1 : 0;
            if (state == wire.shown) continue;
            wire.shown = state;
            wire.line.sharedMaterial = state == 1 ? RuntimeArt.Glow(wire.on, 2.2f) : RuntimeArt.Lit(wire.off);
            wire.line.widthMultiplier = state == 1 ? 0.11f : 0.06f;
        }
    }
}
