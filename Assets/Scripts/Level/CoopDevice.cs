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
    [HideInInspector] public int index;

    // Server only: who is keeping it active right now.
    protected readonly List<ulong> holders = new List<ulong>();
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
    public void ServerForgetAll() => holders.Clear();

    // Server: refresh holders from player positions. bodies = (clientId, body position) for every connected player.
    public abstract void ServerTick(List<KeyValuePair<ulong, Vector3>> bodies);
    // Everyone: show the replicated on/off state.
    public abstract void ShowActive(bool active);

    protected virtual void OnEnable() => CoopSupports.Register(this);
    protected virtual void OnDisable() => CoopSupports.Unregister(this);
}
