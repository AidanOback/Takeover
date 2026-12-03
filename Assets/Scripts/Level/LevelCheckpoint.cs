using System.Collections.Generic;
using UnityEngine;

// A trigger volume for levels that use LevelRules (the AI test course). When any player who isn't
// possessed stands in it, the whole team's respawn point moves to LevelRules.respawnPoints[index].
// Checkpoints only move forward. Level 1 uses Derek's Checkpoint with Level1Course instead.
[RequireComponent(typeof(BoxCollider))]
public sealed class LevelCheckpoint : MonoBehaviour
{
    public static readonly List<LevelCheckpoint> All = new List<LevelCheckpoint>();

    [Min(1)] public int index = 1;

    private void Reset() => GetComponent<BoxCollider>().isTrigger = true;
    private void OnEnable() => All.Add(this);
    private void OnDisable() => All.Remove(this);
}
