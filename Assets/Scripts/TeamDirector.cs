using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Server-only rules for deaths, checkpoints and team resets.
// Rule: when a player dies, the whole team goes back together (in a level with a Level1Course that is the
// course's doing, and this is told about it). A possessed body never dies: it is put back on solid floor.
// The lobby is the exception: falling off there only respawns that player.
public static class TeamDirector
{
    public struct Hit { public ulong attacker; public float time; }

    private static readonly Dictionary<ulong, Hit> lastHits = new Dictionary<ulong, Hit>();
    private static readonly Dictionary<ulong, float> lastDeath = new Dictionary<ulong, float>();
    public static int TeamResets { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { lastHits.Clear(); lastDeath.Clear(); TeamResets = 0; }

    // A level's course has sent the whole team back after `victim` died. Say who the AI got, and give the team
    // a breather before the next possession.
    public static void OnCourseTeamReset(ulong victim)
    {
        var possession = PossessionManager.Instance;
        if (possession == null) return;
        bool possessed = possession.Phase.Value == PossessionManager.PossessionPhase.Active;
        ulong ai = possession.PossessedClientId.Value;
        bool pushedByAI = possessed && lastHits.TryGetValue(victim, out var hit) && hit.attacker == ai && Time.time - hit.time < 4f;
        lastHits.Remove(victim);
        TeamResets++;
        if (pushedByAI) possession.AnnounceRpc(NameOf(victim) + " was pushed", 3f, 2);
        possession.OnTeamReset(possessed);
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
        bool wasHit = lastHits.TryGetValue(client, out var hit);
        bool pushedByAI = possessed && wasHit && hit.attacker == ai && Time.time - hit.time < 4f;
        lastHits.Remove(client);

        if (possessed && client == ai)
        {
            // The AI's own body fell: it never dies, it is put back on solid floor.
            Rescue(client, possession.TeamCheckpoint.Value);
        }
        else if (PossessionManager.InLobby)
        {
            Respawn(client, possession.TeamCheckpoint.Value);
        }
        else
        {
            TeamResets++;
            possession.AnnounceRpc(NameOf(client) + (pushedByAI ? " was pushed" : " fell"), 3f, 2);
            possession.TeamCheckpoint.Value = 0;
            RespawnEveryone(0);
            possession.OnTeamReset(possessed);
        }
    }

    public static void OnCheckpointReached(ulong client, int index)
    {
        var possession = PossessionManager.Instance;
        if (possession == null || index <= possession.TeamCheckpoint.Value || GameplayInput.IsGhost(client)) return;
        possession.TeamCheckpoint.Value = index;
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

    private static void Rescue(ulong clientId, int checkpoint)
    {
        if (!NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out var client) || client.PlayerObject == null) return;
        var vitals = client.PlayerObject.GetComponent<PlayerVitals>();
        if (vitals != null) vitals.RescueRpc(checkpoint);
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
