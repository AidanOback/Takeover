using System.Collections.Generic;
using UnityEngine;

// One per level scene (not the tutorial). Holds the respawn points in course order,
// the height below which a player counts as dead, and the level's finish.
// A level without one falls back to SpawnPoint1..8 and a kill height of -20.
public sealed class LevelRules : MonoBehaviour
{
    public static LevelRules Current { get; private set; }

    [Tooltip("Index 0 is the level start. Checkpoint N respawns the team at element N. Place each marker on the floor.")]
    public Transform[] respawnPoints;
    public float killHeight = -20f;
    [Tooltip("Possession cannot start until this many seconds after the level loads.")]
    public float firstPossessionDelay = 30f;
    [Tooltip("Optional. When set, the AI treats it as where the course is heading.")]
    public Transform finish;

    public const float FallbackKillHeight = -20f;
    public const float PivotHeight = 1.05f;

    private void Awake() => Current = this;
    private void OnDestroy() { if (Current == this) Current = null; }

    public static float KillHeight => Current != null ? Current.killHeight :
        TutorialCourse.Instance != null ? TutorialCourse.Instance.fallResetY : FallbackKillHeight;

    public static Vector3 SpawnPosition(int checkpoint, ulong client, out Quaternion rotation)
    {
        rotation = Quaternion.identity;
        var rules = Current;
        if (rules != null && rules.respawnPoints != null && rules.respawnPoints.Length > 0)
        {
            var point = rules.respawnPoints[Mathf.Clamp(checkpoint, 0, rules.respawnPoints.Length - 1)];
            rotation = Quaternion.Euler(0, point.eulerAngles.y, 0);
            // Spread players so they don't spawn inside each other.
            int slot = (int)(client % 8);
            Vector3 offset = new Vector3((slot % 4 - 1.5f) * 1.1f, 0, (slot / 4) * -1.1f);
            // Markers sit on the floor; the player's pivot is at the body's centre.
            return point.position + rotation * offset + Vector3.up * PivotHeight;
        }
        var spawn = GameObject.Find("SpawnPoint" + (client % 8 + 1));
        if (spawn != null)
        {
            rotation = spawn.transform.rotation;
            return spawn.transform.position;
        }
        return new Vector3(0, 2, 0);
    }

    // Where the course goes next from the team's checkpoint; the AI uses this to look like it is making progress.
    public static bool TryGetProgressTarget(int checkpoint, out Vector3 target)
    {
        target = default;
        var rules = Current;
        if (rules == null)
        {
            // Tutorial: head for the possession landing until the path opens, then the exit.
            var course = TutorialCourse.Instance;
            if (course == null) return false;
            target = course.PathRevealed.Value && course.finishArea != null ? course.finishArea.transform.position : course.checkpointSpawn.position;
            return true;
        }
        if (rules.respawnPoints != null && checkpoint + 1 < rules.respawnPoints.Length && rules.respawnPoints[checkpoint + 1] != null)
        {
            target = rules.respawnPoints[checkpoint + 1].position;
            return true;
        }
        if (rules.finish != null) { target = rules.finish.position; return true; }
        return false;
    }

    public static IEnumerable<Checkpoint> Checkpoints => Checkpoint.All;
}
