using System.Collections.Generic;
using UnityEngine;

// Derek: subclass this for any co-op mechanic the AI can betray (a pressure plate that holds a
// bridge up, a lever, a platform someone has to stand on). The possessed-body AI finds every
// enabled hook through SabotageHook.All.
//
// How the AI treats a hook:
//   - While the team needs an operator (TeamNeedsOperator), it walks to OperatePosition and holds it
//     like a good teammate. It does not wander off: leaving the team's goal would give it away.
//   - It sabotages quietly when nobody is looking: a short step off (QuietSabotageValue > 0), or a hop
//     "copied" from a teammate.
//   - It only blows its cover at a critical moment (IsCriticalMoment): someone would die, or the team
//     is about to succeed. Then it walks off (ReleasedByWalkingAway) or calls Sabotage. Afterwards it
//     comes back as if it was an accident (ReturnAfterRelease) or walks away for good.
//
// Example: a plate that keeps a bridge up while someone stands on it.
//   OperatePosition       = the plate's top centre
//   TeamNeedsOperator     = nobody is standing on the plate and the bridge is needed
//   DangerIfReleased      = 1 if a player other than aiClientId is on the bridge right now, else 0
//   ReleasedByWalkingAway = true (stepping off the plate drops the bridge)
//   ReturnAfterRelease    = false (someone just fell; there's nothing to come back for)
public abstract class SabotageHook : MonoBehaviour
{
    public static readonly List<SabotageHook> All = new List<SabotageHook>();

    // Which body is asking. One machine can run several AIs at once (the host runs every bot, and its own
    // player's body when that is possessed), so each sets these before it looks at any hook: `Asker` is the
    // body's Team id, `AskerGameplay` is how a hook sends that body's actions to the server.
    public static ulong Asker = ulong.MaxValue;
    public static PlayerGameplay AskerGameplay;

    // Forgets who is asking when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetAsker() { Asker = ulong.MaxValue; AskerGameplay = null; }

    protected virtual void OnEnable() => All.Add(this);
    protected virtual void OnDisable() => All.Remove(this);

    // False while the mechanic isn't in play (hidden, finished). The AI ignores it then.
    public virtual bool Available => isActiveAndEnabled;

    // Where a body must stand to operate this.
    public abstract Vector3 OperatePosition { get; }
    public virtual float OperateRadius => 1.2f;

    // True when feet at this point operate the mechanic (stand on the plate). Override for shapes
    // that aren't a circle of OperateRadius around OperatePosition.
    public virtual bool Covers(Vector3 feet)
    {
        Vector3 spot = OperatePosition;
        float dx = feet.x - spot.x, dz = feet.z - spot.z;
        return dx * dx + dz * dz <= OperateRadius * OperateRadius && Mathf.Abs(feet.y - spot.y) < 1f;
    }

    // True while the team needs someone here (the AI volunteers, which builds trust).
    public virtual bool TeamNeedsOperator => false;

    // False when a body at this spot can't get to the mechanic right now (it's across a bridge that is down).
    public virtual bool ReachableFrom(Vector3 feet) => true;

    // Called every frame while the AI's body is on the mechanic and holding it. Mechanics that need
    // more than standing there (hold E on a crank) send their "hold" from here.
    public virtual void Operate(ulong aiClientId) { }

    // 0..1: how likely releasing right now kills someone other than the AI's body.
    public abstract float DangerIfReleased(ulong aiClientId);

    // 0..1: what a quick step off would cost the team right now (0 = pointless, so the AI stays put).
    public virtual float QuietSabotageValue(ulong aiClientId) => 0f;

    // A moment worth blowing cover for: someone would die, or the team is about to succeed.
    public virtual bool IsCriticalMoment(ulong aiClientId, float aggression) =>
        DangerIfReleased(aiClientId) >= Mathf.Lerp(0.8f, 0.4f, aggression);

    // Release by stepping out of OperateRadius instead of calling Sabotage.
    public virtual bool ReleasedByWalkingAway => true;

    // After a critical release: come back as if it was an accident (true), or walk away for good.
    public virtual bool ReturnAfterRelease => false;

    // Runs on the possessed player's machine. Send a server RPC from here for mechanics with an
    // explicit action (letting go of a rope, pulling a lever back).
    public virtual void Sabotage(ulong aiClientId) { }
}
