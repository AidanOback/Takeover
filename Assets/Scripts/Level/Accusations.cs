using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using UnityEngine;

// Accusations: look at a teammate (a person or a bot) and press the Accuse key (V) to say they're possessed.
// Press it again while looking at nobody to take it back. Normally only while someone is possessed;
// in hard mode (where possessions aren't announced) at any time.
//
// It counts once everyone who could vote accuses the same body: every person in the game who isn't a ghost,
// apart from the accused. (Bots don't vote. The number needed is never shown, so it can't give the ghost away.)
//   Right: "CAUGHT!" The possession ends and the body is handed back (PossessionManager.CaughtByAccusation).
//   Wrong (including when nobody is possessed): "<name> was innocent". Accusations are locked for a while
//   and the AI gets bolder (PossessionManager.FalseAccusation).
//
// The votes live on Level1Course (AccuseFrom / AccuseTo, so every machine can show them); the rules run on the host.
public static class Accusations
{
    public const float LockSeconds = 45f;       // after a wrong accusation
    public const float VoteSeconds = 40f;       // an accusation nobody agrees with fades after this long
    public const float Range = 70f;

    private static readonly Dictionary<ulong, float> placedAt = new Dictionary<ulong, float>();
    private static readonly List<ulong> voters = new List<ulong>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => placedAt.Clear();

    // Can accusations be made right now? Hard mode: always. Otherwise only while a body is possessed.
    public static bool Open
    {
        get
        {
            var possession = PossessionManager.Instance;
            if (possession == null || !possession.IsSpawned) return false;
            return PossessionManager.HardModeOn || possession.Phase.Value == PossessionManager.PossessionPhase.Active;
        }
    }

    public static bool Locked(Level1Course course, out float secondsLeft)
    {
        secondsLeft = 0f;
        if (course == null || !course.IsSpawned) return false;
        secondsLeft = (float)(course.AccuseLockedUntil.Value - course.NetworkManager.ServerTime.Time);
        return secondsLeft > 0f;
    }

    // Who `accuser` is accusing right now, or ulong.MaxValue.
    public static ulong TargetOf(Level1Course course, ulong accuser)
    {
        if (course == null || course.AccuseFrom == null) return ulong.MaxValue;
        for (int i = 0; i < course.AccuseFrom.Count; i++)
            if (course.AccuseFrom[i] == accuser) return course.AccuseTo[i];
        return ulong.MaxValue;
    }

    // ---------------- host ----------------
    // `target` = ulong.MaxValue takes the accusation back.
    public static void ServerAccuse(Level1Course course, ulong accuser, ulong target)
    {
        if (course == null || !course.IsServer || course.Finished || Team.IsBot(accuser) || GameplayInput.IsGhost(accuser)) return;
        if (Team.BodyOf(accuser) == null || Locked(course, out _)) return;
        if (target != ulong.MaxValue && (target == accuser || Team.BodyOf(target) == null || !Open)) return;

        int at = IndexOf(course, accuser);
        if (target == ulong.MaxValue)
        {
            if (at >= 0) { Remove(course, at); course.ToastRpc(Level1Course.NameOf(accuser) + " took back their accusation", 0); }
            return;
        }
        if (at >= 0 && course.AccuseTo[at] == target) return;
        if (at >= 0) Remove(course, at);
        course.AccuseFrom.Add(accuser);
        course.AccuseTo.Add(target);
        placedAt[accuser] = Time.time;
        course.ToastRpc(Level1Course.NameOf(accuser) + " accuses " + Level1Course.NameOf(target) + "!", 2);
        Evaluate(course, target);
    }

    // Host, every frame: drop accusations from people who left or became ghosts, about bodies that are gone,
    // or that nobody agreed with for a while.
    public static void ServerTick(Level1Course course)
    {
        if (course == null || !course.IsServer || course.AccuseFrom == null) return;
        // The possession ended (normal mode): any accusations still standing are dropped.
        if (!Open && course.AccuseFrom.Count > 0) { course.AccuseFrom.Clear(); course.AccuseTo.Clear(); placedAt.Clear(); return; }
        for (int i = course.AccuseFrom.Count - 1; i >= 0; i--)
        {
            ulong from = course.AccuseFrom[i], to = course.AccuseTo[i];
            bool stale = placedAt.TryGetValue(from, out float since) && Time.time - since > VoteSeconds;
            if (course.Finished || stale || Team.BodyOf(from) == null || GameplayInput.IsGhost(from) || Team.BodyOf(to) == null)
                Remove(course, i);
        }
    }

    // Everyone who could vote agrees on `target`: decide.
    private static void Evaluate(Level1Course course, ulong target)
    {
        voters.Clear();
        foreach (var client in course.NetworkManager.ConnectedClientsList)
        {
            ulong id = client.ClientId;
            if (client.PlayerObject == null || id == target || GameplayInput.IsGhost(id)) continue;
            voters.Add(id);
        }
        if (voters.Count == 0) return;
        foreach (ulong voter in voters)
            if (TargetOf(course, voter) != target) return;

        var possession = PossessionManager.Instance;
        bool caught = possession != null && possession.CaughtByAccusation(target);
        if (!caught)
        {
            if (possession != null) possession.FalseAccusation();
            course.AccuseLockedUntil.Value = course.NetworkManager.ServerTime.Time + LockSeconds;
        }
        course.AccuseFrom.Clear();
        course.AccuseTo.Clear();
        placedAt.Clear();
        course.AccusationVerdictRpc(caught, target);
    }

    private static int IndexOf(Level1Course course, ulong accuser)
    {
        for (int i = 0; i < course.AccuseFrom.Count; i++) if (course.AccuseFrom[i] == accuser) return i;
        return -1;
    }

    private static void Remove(Level1Course course, int index)
    {
        placedAt.Remove(course.AccuseFrom[index]);
        course.AccuseFrom.RemoveAt(index);
        course.AccuseTo.RemoveAt(index);
    }

    // ---------------- every machine ----------------
    private static readonly StringBuilder line = new StringBuilder();
    private static readonly List<ulong> shown = new List<ulong>();

    // The status line: who is accused and by whom, or how long accusations are locked.
    public static string StatusLine(Level1Course course)
    {
        if (course == null || !course.IsSpawned || course.Finished || course.AccuseFrom == null) return "";
        if (Locked(course, out float left)) return "Accusations locked for " + Mathf.CeilToInt(left) + "s (the last one was wrong)";
        if (!Open) return "";
        if (course.AccuseFrom.Count == 0) return "";
        line.Clear();
        shown.Clear();
        for (int i = 0; i < course.AccuseTo.Count; i++)
        {
            ulong target = course.AccuseTo[i];
            if (shown.Contains(target)) continue;
            shown.Add(target);
            if (line.Length > 0) line.Append("     ");
            line.Append("ACCUSED: ").Append(Level1Course.NameOf(target)).Append("  (by ");
            bool first = true;
            for (int j = 0; j < course.AccuseFrom.Count; j++)
            {
                if (course.AccuseTo[j] != target) continue;
                if (!first) line.Append(", ");
                line.Append(Level1Course.NameOf(course.AccuseFrom[j]));
                first = false;
            }
            line.Append(")");
        }
        return line.ToString();
    }

    // The body (person or bot) under the crosshair, or null. Same aim rules as giving bots orders.
    public static Transform Aimed(Camera view, Transform self)
    {
        if (view == null) return null;
        Vector3 eye = view.transform.position, forward = view.transform.forward;
        Transform best = null;
        float bestAngle = float.MaxValue;
        foreach (var body in Level1Course.Bodies())
        {
            if (body == null || body == self) continue;
            Vector3 to = body.position - eye;
            float distance = to.magnitude;
            if (distance > Range || distance < 0.05f) continue;
            float angle = Vector3.Angle(forward, to);
            float allowed = Mathf.Max(distance > 12f ? 2.5f : 0f, Mathf.Atan2(0.6f, distance) * Mathf.Rad2Deg);
            if (angle > allowed || angle >= bestAngle || !InSight(eye, body)) continue;
            bestAngle = angle;
            best = body;
        }
        return best;
    }

    private static readonly RaycastHit[] hits = new RaycastHit[12];

    private static bool InSight(Vector3 eye, Transform body)
    {
        Vector3 to = body.position + Vector3.up * 0.4f - eye;
        float length = to.magnitude;
        if (length < 0.05f) return true;
        int count = Physics.RaycastNonAlloc(eye, to / length, hits, length, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var hit = hits[i].collider;
            if (hit.GetComponentInParent<PlayerMovement>() != null || hit.GetComponentInParent<GhostMovement>() != null) continue;
            return false;
        }
        return true;
    }
}
