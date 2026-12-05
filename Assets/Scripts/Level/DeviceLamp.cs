using UnityEngine;

// A small lamp that shows whether a plate or crank is on: dim in the device's colour while it is off, bright
// while it is on. Levels put a row of them at the foot of a bridge, one for every device it is wired to.
public sealed class DeviceLamp : MonoBehaviour
{
    public CoopDevice device;
    public Renderer lamp;
    public Color color = Color.white;
    private int shown = -1;

    // Turns the lamp bright while its device is on and dim while it is off.
    private void Update()
    {
        var course = Level1Course.Instance;
        if (device == null || lamp == null || course == null) return;
        int state = course.IsDeviceActive(device.index) ? 1 : 0;
        if (state == shown) return;
        shown = state;
        lamp.sharedMaterial = state == 1 ? RuntimeArt.Glow(color, 2.6f) : RuntimeArt.Lit(Color.Lerp(color, Color.black, 0.45f));
    }
}
