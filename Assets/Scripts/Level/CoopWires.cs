using System.Collections.Generic;
using UnityEngine;

// Shows what each plate and crank is wired to, so the level doesn't have to say it in words: a thin cable
// hangs from every device to the bridge (or lock) it powers, dim while it is off and bright while it is on.
// Level1Course builds these on every machine when a level starts. They are only lines: no colliders.
public sealed class CoopWires : MonoBehaviour
{
    private const int Points = 14;
    private static readonly Color Off = new Color(0.32f, 0.38f, 0.46f);

    private sealed class Wire
    {
        public LineRenderer line;
        public CoopDevice device;
        public Color on;
        public int shown = -1;
    }

    private Level1Course course;
    private readonly List<Wire> wires = new List<Wire>();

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
        }
        // A lock is fed by its plates; a sequence lock by the plates it reads.
        foreach (var device in course.devices)
        {
            if (device is CoopLatch latch && latch.sources != null)
                foreach (var source in latch.sources) if (source != null) built.Add(source, source.transform.position, latch.transform.position);
            if (device is CoopSequence sequence && sequence.inputs != null)
                foreach (var input in sequence.inputs) if (input != null) built.Add(input, input.transform.position, sequence.transform.position);
            if (device is CoopSequence read && read.reader != null) built.Add(read.reader, read.reader.transform.position, read.transform.position);
        }
    }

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

    private void Add(CoopDevice device, Vector3 from, Vector3 to)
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
        // A cable: it leaves the device at floor height and sags a little on the way.
        Vector3 a = from + Vector3.up * 0.1f, b = to + Vector3.up * 0.1f;
        float sag = Mathf.Min(1.2f, Vector3.Distance(a, b) * 0.06f);
        for (int i = 0; i < Points; i++)
        {
            float t = i / (Points - 1f);
            line.SetPosition(i, Vector3.Lerp(a, b, t) + Vector3.down * (sag * 4f * t * (1f - t)));
        }
        Color on = device is CoopPlate plate ? plate.activeColor : device is CoopCrank crank ? crank.activeColor : new Color(1f, 0.85f, 0.25f);
        wires.Add(new Wire { line = line, device = device, on = on });
    }

    private void Update()
    {
        if (course == null || !course.IsSpawned) return;
        foreach (var wire in wires)
        {
            int state = course.IsDeviceActive(wire.device.index) ? 1 : 0;
            if (state == wire.shown) continue;
            wire.shown = state;
            wire.line.sharedMaterial = state == 1 ? RuntimeArt.Glow(wire.on, 2.2f) : RuntimeArt.Lit(Off);
            wire.line.widthMultiplier = state == 1 ? 0.11f : 0.06f;
        }
    }
}
