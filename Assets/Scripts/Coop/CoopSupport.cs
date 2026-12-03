using System.Collections.Generic;
using UnityEngine;

// THE AI HOOK (shared between Derek's level devices and Aidan's AI). Server-side only.
//
// Every holdable thing in a level (cranks, pressure plates) implements ICoopSupport and registers itself in
// CoopSupports.All while its level is loaded. The AI asks one question of it:
//   "is someone relying on this right now, and who?"
//
//   holders    = players currently keeping it up (standing on the plate / holding the crank)
//   dependents = players who would fall if it stopped right now (standing on what it holds up,
//                and no other device is keeping that up)
//
// Sabotage = a possessed body that is the ONLY holder of a support with dependents lets go.
// For a crank, call ServerSetHeld(aiClient, false). For a plate, move the body off it.
public interface ICoopSupport
{
    string DisplayName { get; }
    // Where a body stands to operate it.
    Vector3 OperatePosition { get; }
    // How close (metres, from the body's centre) a body must be to hold it.
    float OperateRange { get; }
    // True for pressure plates: holding = standing on it. False for cranks: holding = an explicit hold.
    bool HeldByStanding { get; }
    // True while the thing it drives is up (or rising).
    bool IsSupporting { get; }
    void GetHolders(List<ulong> into);
    void GetDependents(List<ulong> into);
    // Cranks only (ignored by plates). Lets the AI grab or let go for a possessed body. Returns false if out of range.
    bool ServerSetHeld(ulong clientId, bool held);
}

public static class CoopSupports
{
    public static readonly List<ICoopSupport> All = new List<ICoopSupport>();
    private static readonly List<ulong> scratch = new List<ulong>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => All.Clear();

    public static void Register(ICoopSupport support) { if (!All.Contains(support)) All.Add(support); }
    public static void Unregister(ICoopSupport support) => All.Remove(support);

    // Supports where `client` is the only holder and somebody else is relying on it: the AI's sabotage chances.
    public static void FindSabotageChances(ulong client, List<ICoopSupport> results)
    {
        results.Clear();
        foreach (var support in All)
        {
            if (!support.IsSupporting) continue;
            scratch.Clear(); support.GetHolders(scratch);
            if (scratch.Count != 1 || scratch[0] != client) continue;
            scratch.Clear(); support.GetDependents(scratch);
            scratch.Remove(client);
            if (scratch.Count > 0) results.Add(support);
        }
    }

    // Is `client` currently relying on something, and which support is it? (first match)
    public static bool IsRelyingOnSomething(ulong client, out ICoopSupport support)
    {
        foreach (var candidate in All)
        {
            scratch.Clear(); candidate.GetDependents(scratch);
            if (scratch.Contains(client)) { support = candidate; return true; }
        }
        support = null;
        return false;
    }
}

// Death reporting (server-side). Level1Course detects lava and falls and reports through here.
// Aidan's AI / team-reset code can listen to Died, and can take over respawning with OverrideRespawn.
public static class PlayerDeaths
{
    public enum Cause : byte { Lava, Fall, Other }
    // Raised on the server after a death is detected (before respawn). possessedBody = the AI was driving this body.
    public static event System.Action<ulong, Cause, bool> Died;
    // If set and it returns true, the default "respawn just this player at the team checkpoint" is skipped.
    // Use it for "everyone resets when the AI kills a player": call Level1Course.Instance.RespawnEveryone().
    public static System.Func<ulong, Cause, bool> OverrideRespawn;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { Died = null; OverrideRespawn = null; }

    internal static void RaiseDied(ulong client, Cause cause, bool possessedBody) => Died?.Invoke(client, cause, possessedBody);
}
