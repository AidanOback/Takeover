using System.Collections;
using System.Net;
using System.Net.Sockets;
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
    public const string LevelScene = "Level1";
    public const ushort DefaultPort = 7777;

    // True once the game was started from the title screen. Hides the old network test buttons.
    public static bool LaunchedFromTitle { get; private set; }
    // Shown once on the title screen (e.g. "The host ended the game").
    public static string PendingMessage { get; set; } = "";
    public static bool Busy => runner != null && runner.Busy;
    // True once this copy of the game has successfully joined a host (stops command-line auto-join repeating).
    public static bool EverConnected { get; internal set; }

    private static GameSessionRunner runner;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { LaunchedFromTitle = false; PendingMessage = ""; runner = null; EverConnected = false; }

    public static void Host(ushort port) { LaunchedFromTitle = true; Runner.StartCoroutine(Runner.HostRoutine(port)); }
    public static void Join(string address, ushort port) { LaunchedFromTitle = true; Runner.StartCoroutine(Runner.JoinRoutine(address, port)); }
    public static void LeaveToTitle(string message = "") { Runner.StartCoroutine(Runner.LeaveRoutine(message)); }

    private static GameSessionRunner Runner
    {
        get
        {
            if (runner == null)
            {
                var go = new GameObject("Game Session");
                Object.DontDestroyOnLoad(go);
                runner = go.AddComponent<GameSessionRunner>();
            }
            return runner;
        }
    }

    public static string LocalLanAddress()
    {
        try
        {
            using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
            {
                // No packets are sent; this just asks the OS which interface it would route through.
                socket.Connect("8.8.8.8", 65530);
                if (socket.LocalEndPoint is IPEndPoint endPoint) return endPoint.Address.ToString();
            }
        }
        catch (System.Exception) { }
        try
        {
            foreach (var address in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address)) return address.ToString();
        }
        catch (System.Exception) { }
        return "127.0.0.1";
    }
}
