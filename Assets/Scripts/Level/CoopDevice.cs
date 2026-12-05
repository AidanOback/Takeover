using System.Collections.Generic;
using UnityEngine;

// Base for things one player operates to keep something up for the others (cranks, pressure plates).
// The networked state lives on Level1Course; this component is the device's position, rules and visuals.
public abstract class CoopDevice : MonoBehaviour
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
    // Copies the list of players holding this device into `into`.
    public void GetHolders(List<ulong> into) { into.Clear(); into.AddRange(holders); }
    public void ServerForget(ulong clientId) => holders.Remove(clientId);
    // Server: forget everyone who was holding it, as if nobody ever touched it.
    public virtual void ServerForgetAll() { holders.Clear(); seenHolders.Clear(); heldAt = -999f; droppedByPossessed = false; }
    // The level starts over: back to how it was at the start.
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
    // Everyone: show the device as on or off, as the host says it is.
    public abstract void ShowActive(bool active);
}
