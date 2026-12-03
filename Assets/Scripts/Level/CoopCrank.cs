using System.Collections.Generic;
using UnityEngine;

// Hold E next to it to keep its bridge up. Let go (or walk away) and the bridge collapses.
public sealed class CoopCrank : CoopDevice
{
    public Transform handle;
    public Renderer glow;
    public Color idleColor = new Color(0.2f, 0.75f, 1f), activeColor = new Color(1f, 0.85f, 0.25f);
    private bool active;
    private bool shownActive = true;
    private bool started;

    public override bool HeldByStanding => false;

    public bool InRange(Vector3 body)
    {
        Vector3 delta = body - transform.position;
        float vertical = Mathf.Abs(delta.y);
        delta.y = 0;
        return delta.magnitude <= operateRange && vertical < 2.5f;
    }

    public override bool ServerSetHeld(ulong clientId, bool held)
    {
        if (!held) { holders.Remove(clientId); return true; }
        var body = Level1Course.BodyOf(clientId);
        if (body == null || !InRange(body.position)) return false;
        if (!holders.Contains(clientId)) holders.Add(clientId);
        return true;
    }

    public override void ServerTick(List<KeyValuePair<ulong, Vector3>> bodies)
    {
        for (int i = holders.Count - 1; i >= 0; i--)
        {
            bool keep = false;
            foreach (var body in bodies)
                if (body.Key == holders[i]) { keep = InRange(body.Value) || (body.Value - transform.position).magnitude < operateRange + 0.8f; break; }
            if (!keep) holders.RemoveAt(i);
        }
    }

    public override void ShowActive(bool value)
    {
        active = value;
        if (shownActive == value) return;
        shownActive = value;
        if (glow != null) glow.sharedMaterial = RuntimeArt.Glow(value ? activeColor : idleColor, value ? 3f : 1.6f);
        if (label != null) label.SetText(value ? "HOLDING" : "HOLD  E", value ? activeColor : Color.white);
        if (started) Sfx.Play(Sfx.Id.Click, transform.position, 0.7f);
    }

    private void Start() { shownActive = !active; ShowActive(active); started = true; }

    private void Update()
    {
        if (handle != null && active) handle.Rotate(Vector3.up, 220f * Time.deltaTime, Space.Self);
    }
}
