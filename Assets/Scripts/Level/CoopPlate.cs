using System.Collections.Generic;
using UnityEngine;

// Pressure plate: active while at least one body stands on it, or a weight stone sits on it.
public sealed class CoopPlate : CoopDevice
{
    // Stands in for "a stone is holding it" in the server's holder list (never a real client id).
    public const ulong StoneHolder = ulong.MaxValue - 1;
    public const float StoneUseRange = 2.8f;   // how close (body centre to plate centre) to place or take a stone
    public Transform top;           // the visible pad that sinks when pressed
    public Vector2 size = new Vector2(2.4f, 2.4f);
    public Renderer glow;
    public Color idleColor = new Color(0.2f, 0.75f, 1f), activeColor = new Color(1f, 0.85f, 0.25f);
    private bool shownActive;
    private bool started;
    private Vector3 topStart;
    private GameObject stoneVisual;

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
        if (Course != null && Course.HasStone(index)) holders.Add(StoneHolder);
    }

    public bool InStoneRange(Vector3 body)
    {
        Vector3 delta = body - transform.position;
        float vertical = Mathf.Abs(delta.y);
        delta.y = 0;
        return delta.magnitude <= StoneUseRange && vertical < 2.5f;
    }

    // Everyone: show or hide the stone sitting on the plate.
    public void ShowStone(bool present)
    {
        if (present == (stoneVisual != null)) return;
        if (present)
        {
            stoneVisual = RuntimeArt.Visual(PrimitiveType.Sphere, transform, new Vector3(0, 0.4f, 0), new Vector3(0.95f, 0.7f, 0.85f),
                RuntimeArt.Lit(HotbarItems.Color(HotbarItems.WeightStone)));
            if (started)
            {
                Sfx.Play(Sfx.Id.Clunk, transform.position, 0.9f);
                RuntimeArt.Burst(transform.position + Vector3.up * 0.2f, new Color(0.6f, 0.55f, 0.5f), 18, 2f, 0.2f, 0.8f, 1f);
            }
        }
        else
        {
            Destroy(stoneVisual);
            stoneVisual = null;
            if (started) Sfx.Play(Sfx.Id.Pickup, transform.position, 0.8f);
        }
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

    private void Awake()
    {
        if (top != null) topStart = top.localPosition;
        // Lets the possessed-body AI "guard" a stone on this plate and pick it up at the worst moment.
        if (GetComponent<WeightStoneHook>() == null) gameObject.AddComponent<WeightStoneHook>();
    }
    private void Start() { bool value = shownActive; ShowActive(value); started = true; }
}
