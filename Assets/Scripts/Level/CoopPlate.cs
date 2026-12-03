using System.Collections.Generic;
using UnityEngine;

// Pressure plate: active while at least one body stands on it.
public sealed class CoopPlate : CoopDevice
{
    public Transform top;           // the visible pad that sinks when pressed
    public Vector2 size = new Vector2(2.4f, 2.4f);
    public Renderer glow;
    public Color idleColor = new Color(0.2f, 0.75f, 1f), activeColor = new Color(1f, 0.85f, 0.25f);
    private bool shownActive;
    private bool started;
    private Vector3 topStart;

    public override bool HeldByStanding => true;

    // Plate surface height = this transform's y.
    public bool BodyOnPlate(Vector3 body)
    {
        Vector3 local = body - transform.position;
        float feet = local.y - 1f;
        return Mathf.Abs(local.x) <= size.x * 0.5f + 0.35f && Mathf.Abs(local.z) <= size.y * 0.5f + 0.35f && feet > -0.4f && feet < 0.8f;
    }

    public override void ServerTick(List<KeyValuePair<ulong, Vector3>> bodies)
    {
        holders.Clear();
        foreach (var body in bodies)
            if (BodyOnPlate(body.Value)) holders.Add(body.Key);
    }

    public override void ShowActive(bool value)
    {
        if (started && shownActive == value) return;
        shownActive = value;
        if (top != null) top.localPosition = topStart + (value ? Vector3.down * 0.07f : Vector3.zero);
        if (glow != null) glow.sharedMaterial = RuntimeArt.Glow(value ? activeColor : idleColor, value ? 3f : 1.6f);
        if (label != null) label.SetText(value ? "" : "STAND HERE", Color.white);
        if (started) Sfx.Play(Sfx.Id.Click, transform.position, 0.7f);
    }

    private void Awake() { if (top != null) topStart = top.localPosition; }
    private void Start() { bool value = shownActive; ShowActive(value); started = true; }
}
