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

    // Is this body close enough to hold the crank?
    public bool InRange(Vector3 body)
    {
        Vector3 delta = body - transform.position;
        float vertical = Mathf.Abs(delta.y);
        delta.y = 0;
        return delta.magnitude <= operateRange && vertical < 2.5f;
    }

    // Server: a player grabs the crank or lets go. Grabbing only works from close by.
    public bool ServerSetHeld(ulong clientId, bool held)
    {
        if (!held) { holders.Remove(clientId); return true; }
        var body = Level1Course.BodyOf(clientId);
        if (body == null || !InRange(body.position)) return false;
        if (!holders.Contains(clientId)) holders.Add(clientId);
        return true;
    }

    // Server: anyone who walked away from the crank stops holding it.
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

    // Shows the crank as on or off: glow colour and the key hint above it.
    public override void ShowActive(bool value)
    {
        active = value;
        if (shownActive == value) return;
        shownActive = value;
        if (glow != null) glow.sharedMaterial = RuntimeArt.Glow(value ? activeColor : idleColor, value ? 3f : 1.6f);
        if (label != null) label.SetText(value ? "" : GameKeys.Name(GameKeys.Action.Use), Color.white);
        if (started) Sfx.Play(Sfx.Id.Click, transform.position, 0.7f);
    }

    // Makes sure the crank looks right when the level starts.
    private void Start() { shownActive = !active; ShowActive(active); started = true; }

    // The sign names the "use" key, which can be changed in Settings while the level is running.
    private void OnEnable() { GameKeys.Changed += RewriteLabel; }
    // Stop listening for key changes when the crank is switched off.
    private void OnDisable() { GameKeys.Changed -= RewriteLabel; }
    // Writes the "use" key above the crank (nothing while it is being held).
    private void RewriteLabel() { if (label != null) label.SetText(active ? "" : GameKeys.Name(GameKeys.Action.Use), Color.white); }

    // Spins the handle while the crank is held.
    private void Update()
    {
        if (handle != null && active) handle.Rotate(Vector3.up, 220f * Time.deltaTime, Space.Self);
    }
}
