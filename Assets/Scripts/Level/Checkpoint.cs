using System.Collections.Generic;
using UnityEngine;

// A trigger volume. When any player who isn't possessed stands in it, the whole team's
// respawn point moves to LevelRules.respawnPoints[index]. Checkpoints only move forward.
[RequireComponent(typeof(BoxCollider))]
public sealed class Checkpoint : MonoBehaviour
{
    public static readonly List<Checkpoint> All = new List<Checkpoint>();

    [Min(1)] public int index = 1;

    private void Reset() => GetComponent<BoxCollider>().isTrigger = true;
    private void OnEnable() => All.Add(this);
    private void OnDisable() => All.Remove(this);
}
