using System.Collections.Generic;
using UnityEngine;

// Pressure plate: active while enough bodies stand on it (one, unless requiredBodies says more).
// With lingerSeconds it is a timed switch: it stays on for a while after everyone steps off.
// A weight stone sitting on it counts as one body.
public sealed class CoopPlate : CoopDevice
{
    // Stands in for "a stone is holding it" in the server's holder list (never a real client id).
    public const ulong StoneHolder = ulong.MaxValue - 1;
    public const float StoneUseRange = 2.8f;   // how close (body centre to plate centre) to place or take a stone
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
    private GameObject stoneVisual;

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

    // Server: whoever stands on the plate is holding it. A weight stone on it counts as one more.
    public override void ServerTick(List<KeyValuePair<ulong, Vector3>> bodies)
    {
        holders.Clear();
        foreach (var body in bodies)
            if (BodyOnPlate(body.Value)) holders.Add(body.Key);
        if (Course != null && Course.HasStone(index)) holders.Add(StoneHolder);
    }

    // Is this body close enough to put a stone on the plate or take it off?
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

    // Shows the plate as pressed or not: the top sinks a little and the glow changes.
    public override void ShowActive(bool value)
    {
        if (started && shownActive == value) return;
        shownActive = value;
        if (top != null) top.localPosition = topStart + (value ? Vector3.down * 0.07f : Vector3.zero);
        if (glow != null) glow.sharedMaterial = RuntimeArt.Glow(value ? activeColor : idleColor, value ? 3f : 1.6f);
        nextLabel = 0;
        if (started) Sfx.Play(Sfx.Id.Click, transform.position, 0.7f);
    }

    // Remembers where the top of the plate sits when nothing is on it.
    private void Awake()
    {
        if (top != null) topStart = top.localPosition;
        // Lets the possessed-body AI "guard" a stone on this plate and pick it up at the worst moment.
        if (GetComponent<WeightStoneHook>() == null) gameObject.AddComponent<WeightStoneHook>();
    }
    // Makes sure the plate looks right when the level starts.
    private void Start() { bool value = shownActive; ShowActive(value); started = true; }

    // The label, without words: a dot per person it needs (filled as they step on), or the seconds it stays on.
    private void Update()
    {
        if (label == null || Time.time < nextLabel) return;
        nextLabel = Time.time + 0.12f;
        int need = Needed, on = need > 1 || Linger > 0 ? BodiesOnPlate() + (Course != null && Course.HasStone(index) ? 1 : 0) : 0;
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
