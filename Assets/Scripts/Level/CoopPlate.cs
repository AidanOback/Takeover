using System.Collections.Generic;
using UnityEngine;

// Pressure plate: active while enough bodies stand on it (one, unless requiredBodies says more).
// With lingerSeconds it is a timed switch: it stays on for a while after everyone steps off.
public sealed class CoopPlate : CoopDevice
{
    public Transform top;           // the visible pad that sinks when pressed
    public Vector2 size = new Vector2(2.4f, 2.4f);
    public Renderer glow;
    public Color idleColor = new Color(0.2f, 0.75f, 1f), activeColor = new Color(1f, 0.85f, 0.25f);
    [Tooltip("How many bodies must stand on it at once. Never more than the number of players in the game.")]
    public int requiredBodies = 1;
    public string idleText = "STAND HERE";
    private bool shownActive;
    private bool started;
    private Vector3 topStart;
    private float nextLabel, lastFullAt = -999f;
    private string shownText;

    public override bool HeldByStanding => true;
    public int Needed => Course != null ? Course.Required(requiredBodies) : Mathf.Max(1, requiredBodies);
    protected override bool ServerHeld => holders.Count >= Needed;

    // Plate surface height = this transform's y.
    public bool BodyOnPlate(Vector3 body)
    {
        Vector3 local = body - transform.position;
        float feet = local.y - 1f;
        return Mathf.Abs(local.x) <= size.x * 0.5f + 0.35f && Mathf.Abs(local.z) <= size.y * 0.5f + 0.35f && feet > -0.4f && feet < 0.8f;
    }

    // Everyone: how many bodies are on it, from where the bodies are on this machine.
    public int BodiesOnPlate()
    {
        int count = 0;
        foreach (var body in Level1Course.Bodies())
            if (body != null && BodyOnPlate(body.position)) count++;
        return count;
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
        nextLabel = 0;
        if (started) Sfx.Play(Sfx.Id.Click, transform.position, 0.7f);
    }

    private void Awake() { if (top != null) topStart = top.localPosition; }
    private void Start() { bool value = shownActive; ShowActive(value); started = true; }

    // The label, without words: a dot per person it needs (filled as they step on), or the seconds it stays on.
    private void Update()
    {
        if (label == null || Time.time < nextLabel) return;
        nextLabel = Time.time + 0.12f;
        int need = Needed, on = need > 1 || Linger > 0 ? BodiesOnPlate() : 0;
        if (on >= need) lastFullAt = Time.time;
        string text; Color tint = Color.white;
        if (need > 1 && on < need && !(shownActive && on == 0)) { text = WorldLabel.Dots(on, need); if (on > 0) tint = activeColor; }
        else if (shownActive && on < need && Linger > 0)
        {
            text = Mathf.Max(1, Mathf.CeilToInt(Linger - (Time.time - lastFullAt))).ToString();
            tint = activeColor;
        }
        else text = shownActive || need <= 1 ? "" : WorldLabel.Dots(0, need);
        if (text == shownText) return;
        shownText = text;
        label.SetText(text, tint);
    }
}
