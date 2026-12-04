using System.Collections.Generic;
using UnityEngine;

// A lock that charges while enough of its source devices are held at the same time, and stays on for good
// once it is full. Use it as a bridge's driver for "everyone hold your plate until it opens" puzzles.
// The charge is counted on the server; every machine estimates it from which sources are on, for the display.
public sealed class CoopLatch : CoopDevice
{
    public CoopDevice[] sources;
    [Tooltip("How many sources must be on at once. -1 = all of them. Never more than the number of players.")]
    public int required = -1;
    public float chargeSeconds = 4f;
    public float drainSeconds = 2.5f;
    public Renderer glow;
    public Transform fill;              // scaled along its local Y from 0 to 1 as it charges
    public Color idleColor = new Color(0.2f, 0.75f, 1f), activeColor = new Color(0.3f, 1f, 0.5f);
    public string idleText = "HOLD EVERY PLATE";
    private float charge;               // server
    private bool locked;                // server
    private float shownCharge;
    private int shownState = -1;
    private string shownText;

    public override bool HeldByStanding => false;
    public override bool ServerActive => locked;
    public bool Locked => Course != null && Course.IsDeviceActive(index);
    // 0..1 as shown on this machine.
    public float Charge => Locked ? 1f : shownCharge;

    public int Needed
    {
        get
        {
            int total = 0;
            foreach (var source in sources) if (source != null) total++;
            int wanted = required < 0 ? total : Mathf.Clamp(required, 1, Mathf.Max(1, total));
            return Course != null ? Mathf.Min(Course.Required(wanted), Mathf.Max(1, total)) : wanted;
        }
    }

    public int ActiveSources(CoopDevice except = null)
    {
        int count = 0;
        if (Course != null) foreach (var source in sources) if (source != null && source != except && Course.IsDeviceActive(source.index)) count++;
        return count;
    }

    public bool HasSource(CoopDevice device) { foreach (var source in sources) if (source == device) return true; return false; }
    public bool Charging => !Locked && ActiveSources() >= Needed;

    public override void ServerTick(List<KeyValuePair<ulong, Vector3>> bodies)
    {
        if (locked) return;
        charge = Step(charge);
        if (charge >= 1f) locked = true;
    }

    private float Step(float value) => ActiveSources() >= Needed
        ? Mathf.MoveTowards(value, 1f, Time.deltaTime / Mathf.Max(0.1f, chargeSeconds))
        : Mathf.MoveTowards(value, 0f, Time.deltaTime / Mathf.Max(0.1f, drainSeconds));

    public override void ServerForgetAll() { }
    public override void ServerReset() { charge = 0f; locked = false; }

    public override void ShowActive(bool value)
    {
        int state = value ? 1 : 0;
        if (state == shownState) return;
        bool first = shownState < 0;
        shownState = state;
        if (glow != null) glow.sharedMaterial = RuntimeArt.Glow(value ? activeColor : idleColor, value ? 3f : 1.2f);
        if (value && !first)
        {
            Sfx.Play(Sfx.Id.Chime, transform.position, 1f);
            RuntimeArt.Burst(transform.position + Vector3.up * 2f, activeColor, 40, 5f, 0.25f, 1.2f, 0.4f);
        }
    }

    private void Update()
    {
        if (Course == null || !Course.IsSpawned) return;
        bool isLocked = Locked;
        shownCharge = isLocked ? 1f : Step(shownCharge);
        if (fill != null)
        {
            var scale = fill.localScale;
            scale.y = Mathf.Max(0.001f, shownCharge);
            fill.localScale = scale;
        }
        if (label == null) return;
        int need = Needed, on = ActiveSources();
        // No words: a dot per plate it needs while it waits, a filling row of dots while it charges.
        string text = isLocked ? "" :
            on >= need ? WorldLabel.Dots(Mathf.FloorToInt(shownCharge * 8f), 8) :
            WorldLabel.Dots(on, need);
        if (text == shownText) return;
        shownText = text;
        label.SetText(text, isLocked ? activeColor : on >= need ? new Color(1f, 0.85f, 0.25f) : Color.white);
    }
}
