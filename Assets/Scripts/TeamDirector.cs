using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Server-only rules for deaths, checkpoints and team resets.
// Rule: if anyone dies while a player is possessed, the AI wins the round and the whole team
// goes back to the last checkpoint. A death with nobody possessed only respawns that player.
public static class TeamDirector
{
    public struct Hit { public ulong attacker; public float time; }

    private static readonly Dictionary<ulong, Hit> lastHits = new Dictionary<ulong, Hit>();
    private static readonly Dictionary<ulong, float> lastDeath = new Dictionary<ulong, float>();
    public static int TeamResets { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { lastHits.Clear(); lastDeath.Clear(); TeamResets = 0; }

    // Level 1: Derek's Level1Course finds the deaths and asks here whether the whole team resets.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void HookCourseDeaths() => PlayerDeaths.OverrideRespawn = OnCourseDeath;

    // Returns true when the team reset replaces the default "respawn only that player".
    // Level1Course has already taken the life and shown the death.
    private static bool OnCourseDeath(ulong client, PlayerDeaths.Cause cause)
    {
        var possession = PossessionManager.Instance;
        var course = Level1Course.Instance;
        if (possession == null || course == null) return false;
        bool possessed = possession.Phase.Value == PossessionManager.PossessionPhase.Active;
        ulong ai = possession.PossessedClientId.Value;
        bool pushedByAI = lastHits.TryGetValue(client, out var hit) && hit.attacker == ai && Time.time - hit.time < 4f;
        lastHits.Remove(client);
        // Nobody possessed, or the AI's own body fell: only that body respawns.
        if (!possessed || client == ai) return false;
        TeamResets++;
        string name = NameOf(client);
        possession.AnnounceRpc(pushedByAI
            ? name + " was pushed to their death. The AI wins this round."
            : name + " died while someone was possessed. The AI wins this round.", 4.5f, 2);
        course.RespawnEveryone();
        possession.OnTeamReset();
        return true;
    }

    public static void ResetForLevel()
    {
        lastHits.Clear();
        lastDeath.Clear();
    }

    public static void RecordHit(ulong victim, ulong attacker) =>
        lastHits[victim] = new Hit { attacker = attacker, time = Time.time };

    public static void OnPlayerDied(ulong client)
    {
        var network = NetworkManager.Singleton;
        var possession = PossessionManager.Instance;
        if (network == null || !network.IsServer || possession == null) return;
        if (lastDeath.TryGetValue(client, out float when) && Time.time - when < 1.5f) return;
        lastDeath[client] = Time.time;

        bool possessed = possession.Phase.Value == PossessionManager.PossessionPhase.Active;
        ulong ai = possession.PossessedClientId.Value;
        string name = NameOf(client);

        if (possessed && client != ai)
        {
            bool pushedByAI = lastHits.TryGetValue(client, out var hit) && hit.attacker == ai && Time.time - hit.time < 4f;
            TeamResets++;
            possession.AnnounceRpc(pushedByAI
                ? name + " was pushed to their death. The AI wins this round."
                : name + " died while someone was possessed. The AI wins this round.", 4.5f, 2);
            RespawnEveryone(possession.TeamCheckpoint.Value);
            possession.OnTeamReset();
        }
        else
        {
            // Nobody possessed, or the AI's own body fell: only that body respawns.
            if (!possessed) possession.AnnounceRpc(name + " fell.", 2f, 0);
            Respawn(client, possession.TeamCheckpoint.Value);
        }
        lastHits.Remove(client);
    }

    public static void OnCheckpointReached(ulong client, int index)
    {
        var possession = PossessionManager.Instance;
        if (possession == null || index <= possession.TeamCheckpoint.Value || GameplayInput.IsGhost(client)) return;
        possession.TeamCheckpoint.Value = index;
        possession.AnnounceRpc("Checkpoint " + index + " reached.", 2.5f, 0);
    }

    private static void RespawnEveryone(int checkpoint)
    {
        foreach (var client in NetworkManager.Singleton.ConnectedClientsList)
            Respawn(client.ClientId, checkpoint);
    }

    private static void Respawn(ulong clientId, int checkpoint)
    {
        if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out var client) || client.PlayerObject == null) return;
        var vitals = client.PlayerObject.GetComponent<PlayerVitals>();
        if (vitals != null) vitals.RespawnRpc(checkpoint);
    }

    public static string NameOf(ulong clientId)
    {
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out var client) &&
            client.PlayerObject != null)
        {
            var plate = client.PlayerObject.GetComponent<PlayerNameplate>();
            if (plate != null) return plate.DisplayName;
        }
        return "Player " + (clientId + 1);
    }
}
