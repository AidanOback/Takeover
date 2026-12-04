using System.Collections.Generic;
using UnityEngine;

// Base for things one player operates to keep something up for the others (cranks, pressure plates).
// The networked state lives on Level1Course; this component is the device's position, rules and visuals.
// Implements the shared AI hook (ICoopSupport), so Aidan's AI can find sabotage chances.
public abstract class CoopDevice : MonoBehaviour, ICoopSupport
{
    public string displayName = "Device";
    public float operateRange = 2.6f;
    public WorldLabel label;
    [Tooltip("Stays on this long after the last player lets go (timed switches). 0 = off the moment it's let go.")]
    public float lingerSeconds;
    [Tooltip("With the course's smallTeamHelp (testing alone), it stays on longer after being let go.")]
    public bool scalesWithTeam = true;
    [HideInInspector] public int index;

    // Server only: who is keeping it active right now.
    protected readonly List<ulong> holders = new List<ulong>();
    private readonly List<ulong> seenHolders = new List<ulong>();
    private float heldAt = -999f;
    private bool droppedByPossessed;
    protected Level1Course Course => Level1Course.Instance;

    public string DisplayName => displayName;
    public virtual Vector3 OperatePosition => transform.position;
    public float OperateRange => operateRange;
    public abstract bool HeldByStanding { get; }
    public bool IsSupporting => Course != null && Course.IsDeviceActive(index);
    public bool ServerHasHolders => holders.Count > 0;
    public void GetHolders(List<ulong> into) { into.Clear(); into.AddRange(holders); }
    public void GetDependents(List<ulong> into)
    {
        into.Clear();
        if (Course != null) Course.ServerDependentsOf(this, into);
    }
    public virtual bool ServerSetHeld(ulong clientId, bool held) => false;
    public void ServerForget(ulong clientId) => holders.Remove(clientId);
    public virtual void ServerForgetAll() { holders.Clear(); seenHolders.Clear(); heldAt = -999f; droppedByPossessed = false; }
    // The level starts over: back to how it was at the start (locks forget that they were opened).
    public virtual void ServerReset() => ServerForgetAll();

    // How long it stays on after being let go.
    public float Linger => lingerSeconds + (scalesWithTeam && Course != null ? Course.SmallTeamLinger : 0f);

    // Server: enough players are operating it right now.
    protected virtual bool ServerHeld => holders.Count > 0;

    // Server: is it on? Call once per tick, after ServerTick.
    public virtual bool ServerActive
    {
        get
        {
            // A possessed body letting go is the AI's sabotage: it gets no grace time, and it ends grace time
            // that was already running (a small team's plate the AI was still standing on).
            foreach (ulong id in seenHolders)
                if (!holders.Contains(id) && GameplayInput.IsGhost(id)) { droppedByPossessed = true; break; }
            seenHolders.Clear(); seenHolders.AddRange(holders);
            if (ServerHeld)
            {
                heldAt = Time.time; droppedByPossessed = false;
                return true;
            }
            return !droppedByPossessed && Time.time - heldAt < Linger;
        }
    }

    // Server: refresh holders from player positions. bodies = (clientId, body position) for every connected player.
    public abstract void ServerTick(List<KeyValuePair<ulong, Vector3>> bodies);
    // Everyone: show the replicated on/off state.
    public abstract void ShowActive(bool active);

    protected virtual void OnEnable() => CoopSupports.Register(this);
    protected virtual void OnDisable() => CoopSupports.Unregister(this);
}
