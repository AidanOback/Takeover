using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

// Hosting, joining and leaving, driven by the title screen. The NetworkManager lives in the lobby/tutorial scene
// (SampleScene), so hosting or joining first loads that scene locally, then starts Netcode, exactly like pressing
// the old test buttons. Leaving shuts Netcode down, clears everything kept between scenes, and loads the title.
public static class GameSession
{
    public const string TitleScene = "Title";
    // The scene that holds the NetworkManager. It is also the tutorial. Hosting loads it, starts the game, then
    // takes everyone to the waiting room (LevelCatalog.LobbyScene), where the host picks a level.
    public const string LobbyScene = "SampleScene";
    public const ushort DefaultPort = 7777;

    // True once the game was started from the title screen. Hides the old network test buttons.
    public static bool LaunchedFromTitle { get; private set; }
    // Shown once on the title screen (e.g. "The host ended the game").
    public static string PendingMessage { get; set; } = "";
    public static bool Busy => runner != null && runner.Busy;
    // True once this copy of the game has successfully joined a host (stops command-line auto-join repeating).
    public static bool EverConnected { get; internal set; }

    private static GameSessionRunner runner;
    private static readonly System.Collections.Generic.HashSet<GameObject> keptForever = new System.Collections.Generic.HashSet<GameObject>();

    // Starts fresh when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { LaunchedFromTitle = false; PendingMessage = ""; runner = null; EverConnected = false; keptForever.Clear(); }

    // For things that are made once when the program starts and are needed in every game after that (the Esc
    // menu, the guide arrows). Leaving a game throws away everything else that outlives a scene, and nothing
    // would ever make these again.
    public static void KeepForever(GameObject go)
    {
        Object.DontDestroyOnLoad(go);
        keptForever.Add(go);
    }
    public static bool IsKeptForever(GameObject go) => keptForever.Contains(go);

    // Start a game as the host. `online`: through Unity Relay, with a join code anyone can use (RelayCodes);
    // otherwise only people on this network (or a virtual one) can join, from the list or by address.
    public static void Host(ushort port = DefaultPort, bool online = false)
    { LaunchedFromTitle = true; Runner.StartCoroutine(Runner.HostRoutine(port, online)); }
    // `lobbyName`: what to call it while connecting ("Aidan's lobby"); empty shows the address.
    public static void Join(string address, ushort port, string lobbyName = "")
    { LaunchedFromTitle = true; Runner.StartCoroutine(Runner.JoinRoutine(address, port, lobbyName)); }
    // Join an online game by the code its host was given ("K7F2QX").
    public static void JoinWithCode(string code)
    { LaunchedFromTitle = true; Runner.StartCoroutine(Runner.JoinRoutine("", 0, "", code)); }
    // Leave the game and go back to the title screen. The message, if any, is shown there.
    public static void LeaveToTitle(string message = "") { Runner.StartCoroutine(Runner.LeaveRoutine(message)); }

    // Finds lobbies on the network (title screen) and announces the one this computer hosts.
    public static LanDiscovery Discovery => Runner.Discovery;
    // "Aidan's lobby": whose game this is, on every computer in it. Empty when not in a game.
    public static string LobbyTitle
    {
        get
        {
            var manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening) return "";
            foreach (var plate in Object.FindObjectsByType<PlayerNameplate>())
                if (plate.IsSpawned && !Team.IsBot(plate) && plate.OwnerClientId == NetworkManager.ServerClientId) return plate.DisplayName + "'s lobby";
            return "";
        }
    }

    private static GameSessionRunner Runner
    {
        get
        {
            if (runner == null)
            {
                var go = new GameObject("Game Session");
                Object.DontDestroyOnLoad(go);
                runner = go.AddComponent<GameSessionRunner>();
                runner.Discovery = go.AddComponent<LanDiscovery>();
            }
            return runner;
        }
    }
}
