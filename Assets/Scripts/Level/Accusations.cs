using UnityEngine;

// Accusations: look at a teammate (a person or a bot) and press the Accuse key (V) to say they're possessed.
// Normally only while someone is possessed; in hard mode (where possessions aren't announced) at any time.
//
// One accusation decides it on the spot, whoever makes it:
//   Right: "CAUGHT!" The possession ends and the body is handed back (PossessionManager.CaughtByAccusation).
//   Wrong (including when nobody is possessed): "<name> was innocent", and the AI gets bolder
//   (PossessionManager.FalseAccusation).
// Either way, nobody on the team can accuse again for a minute, so a group can't take turns guessing.
//
// The cooldown lives on Level1Course (AccuseLockedUntil, so every machine can show it); the rules run on the host.
public static class Accusations
{
    public const float CooldownSeconds = 60f;    // after any accusation, for everyone
    public const float Range = 70f;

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

    // Is the team's accusation on cooldown, and for how much longer?
    public static bool Locked(Level1Course course, out float secondsLeft)
    {
        secondsLeft = 0f;
        if (course == null || !course.IsSpawned) return false;
        secondsLeft = (float)(course.AccuseLockedUntil.Value - course.NetworkManager.ServerTime.Time);
        return secondsLeft > 0f;
    }

    // ---------------- host ----------------
    public static void ServerAccuse(Level1Course course, ulong accuser, ulong target)
    {
        if (course == null || !course.IsServer || course.Finished || !Open) return;
        if (Team.IsBot(accuser) || GameplayInput.IsGhost(accuser) || Team.BodyOf(accuser) == null) return;
        if (target == accuser || Team.BodyOf(target) == null || Locked(course, out _)) return;

        // The cooldown starts now, for everyone, whatever the answer.
        course.AccuseLockedUntil.Value = course.NetworkManager.ServerTime.Time + CooldownSeconds;
        var possession = PossessionManager.Instance;
        bool caught = possession != null && possession.CaughtByAccusation(target);
        if (!caught && possession != null) possession.FalseAccusation();
        course.AccusationVerdictRpc(caught, accuser, target);
    }

    // ---------------- every machine ----------------
    // The status line while the team waits to accuse again.
    public static string StatusLine(Level1Course course)
    {
        if (course == null || !course.IsSpawned || course.Finished) return "";
        if (Locked(course, out float left)) return "Next accusation in " + Mathf.CeilToInt(left) + "s";
        return "";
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
