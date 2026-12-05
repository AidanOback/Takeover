using Unity.Netcode;
using UnityEngine;

// The lobby's lines on the HUD: whose lobby it is (top left), the level that is up next (the card at the top)
// and the countdown. Choosing the level is in the Esc menu (PauseMenu).
public sealed class LobbyHUD : MonoBehaviour
{
    private string lobbyTitle = "";
    private float nextTitle;

    private static bool IsHost => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;

    // Every frame: show the lobby's name, how many players are here, and the countdown.
    private void Update()
    {
        var lobby = LobbyRoom.Instance;
        if (lobby == null || !lobby.IsSpawned) { Destroy(gameObject); return; }
        if (Time.unscaledTime >= nextTitle) { nextTitle = Time.unscaledTime + 0.5f; lobbyTitle = GameSession.LobbyTitle; }

        int players = Mathf.Max(1, (int)lobby.PlayerCount.Value);
        var level = lobby.Level;
        // A level that needs more people than are here can't be finished: say so before anyone starts it.
        // ...unless the host has bots filling the empty places.
        int bots = lobby.BotsFill.Value ? Mathf.Max(0, level.players - players) : 0;
        bool small = level.minPlayers > players && bots == 0;
        string body = small ? "Needs at least " + level.minPlayers + " players"
            : bots > 0 ? (bots == 1 ? "1 bot" : bots + " bots") + " will fill in"
            : IsHost ? "Esc   •   choose a level" : "";
        GameHud.SetCard(GameHud.LobbyCard, level.title, body, bots > 0 && IsHost ? "Esc   •   choose a level" : "", small ? UiKit.Lava : UiKit.Warn);
        GameHud.Corner(lobbyTitle, players == 1 ? "1 player" : players + " players");
        if (lobby.CountingDown && !PauseMenu.IsOpen) GameHud.Countdown(Mathf.CeilToInt(lobby.SecondsLeft).ToString());
    }

    private void OnDestroy() => GameHud.ClearCard(GameHud.LobbyCard);
}
