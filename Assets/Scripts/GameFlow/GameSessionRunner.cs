using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

// Does the slow, step-by-step parts of hosting, joining and leaving for GameSession. It stays alive between scenes.
public sealed class GameSessionRunner : MonoBehaviour
{
    public bool Busy { get; private set; }
    public LanDiscovery Discovery { get; set; }
    private bool leaving;
    private bool connecting;
    private string connectingTo = "";
    private NetworkManager hooked;
    private GUIStyle labelStyle, boxStyle;

    // Hosting, step by step: load the lobby scene, start the server, announce it on the network, go to the waiting room.
    public IEnumerator HostRoutine(ushort port)
    {
        if (Busy) yield break;
        Busy = true;
        yield return LoadLobby();
        var manager = NetworkManager.Singleton;
        if (manager == null) { Fail("The lobby scene has no NetworkManager."); yield break; }
        var transport = manager.GetComponent<UnityTransport>();
        // Another copy of the game hosting on this computer already has the usual port: take the next free one.
        port = LanDiscovery.FreeGamePort(port);
        if (transport != null) transport.SetConnectionData("127.0.0.1", port, "0.0.0.0");
        Hook(manager);
        if (!manager.StartHost()) { Fail("Could not start a lobby. Is another copy of the game already hosting?"); yield break; }
        // From here on, friends see "<name>'s lobby" under Join game.
        if (Discovery != null) { Discovery.StopSearching(); Discovery.StartAdvertising(port); }
        // Everyone waits in the lobby; the host picks the level there. (The NetworkManager lives in the tutorial
        // scene, which is why that one loads first.)
        if (LevelCatalog.HasLobby)
        {
            yield return null;
            yield return null;
            if (manager != null && manager.IsListening &&
                manager.SceneManager.LoadScene(LevelCatalog.LobbyScene, LoadSceneMode.Single) == SceneEventProgressStatus.Started)
            {
                float giveUp = Time.unscaledTime + 10f;
                while (SceneManager.GetActiveScene().name != LevelCatalog.LobbyScene && Time.unscaledTime < giveUp) yield return null;
            }
        }
        Busy = false;
    }

    // Joining, step by step: load the lobby scene, connect to the host, and give up after a while if nobody answers.
    public IEnumerator JoinRoutine(string address, ushort port, string lobbyName = "")
    {
        if (Busy) yield break;
        Busy = true;
        if (Discovery != null) Discovery.StopSearching();
        yield return LoadLobby();
        var manager = NetworkManager.Singleton;
        if (manager == null) { Fail("The lobby scene has no NetworkManager."); yield break; }
        var transport = manager.GetComponent<UnityTransport>();
        if (transport != null)
        {
            transport.SetConnectionData(address, port);
            transport.ConnectTimeoutMS = 1000;
            transport.MaxConnectAttempts = 10;
        }
        Hook(manager);
        connecting = true; connectingTo = string.IsNullOrEmpty(lobbyName) ? address + ":" + port : lobbyName;
        if (!manager.StartClient()) { connecting = false; Fail("Could not start connecting to " + connectingTo + "."); yield break; }
        float giveUp = Time.unscaledTime + 15f;
        while (connecting && !manager.IsConnectedClient && manager.IsListening && Time.unscaledTime < giveUp) yield return null;
        bool connected = manager.IsConnectedClient;
        if (connected) GameSession.EverConnected = true;
        connecting = false;
        Busy = false;
        if (!connected && !leaving)
            yield return LeaveRoutine("Couldn't reach " + connectingTo + ". Is it still open?");
    }

    // Leaving, step by step: disconnect, clear out what the game left behind, and load the title screen.
    public IEnumerator LeaveRoutine(string message)
    {
        if (leaving) yield break;
        leaving = true; Busy = true; connecting = false;
        GameSession.PendingMessage = message ?? "";
        if (Discovery != null) { Discovery.StopAdvertising(); Discovery.StopSearching(); }
        var manager = NetworkManager.Singleton;
        Unhook();
        if (manager != null && (manager.IsListening || manager.ShutdownInProgress))
        {
            manager.Shutdown();
            float timeout = Time.unscaledTime + 3f;
            while (manager != null && manager.ShutdownInProgress && Time.unscaledTime < timeout) yield return null;
        }
        // Clear everything that survives scene loads (NetworkManager, PossessionManager, HUDs). This runner stays,
        // and so does whatever was made once for the whole program (GameSession.KeepForever).
        var probe = new GameObject("probe");
        DontDestroyOnLoad(probe);
        foreach (var root in probe.scene.GetRootGameObjects())
            if (root != gameObject && !GameSession.IsKeptForever(root)) Destroy(root);
        yield return null;
        GameplayInput.OverlayOpen = false;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        SceneManager.LoadScene(GameSession.TitleScene);
        yield return null;
        leaving = false; Busy = false;
    }

    // Loads the scene that holds the network manager.
    private IEnumerator LoadLobby()
    {
        var load = SceneManager.LoadSceneAsync(GameSession.LobbyScene, LoadSceneMode.Single);
        while (load != null && !load.isDone) yield return null;
        yield return null;
    }

    // Something went wrong: go back to the title screen and say why.
    private void Fail(string message)
    {
        Busy = false;
        StartCoroutine(LeaveRoutine(message));
    }

    // Starts listening for the connection ending.
    private void Hook(NetworkManager manager)
    {
        Unhook();
        hooked = manager;
        manager.OnClientStopped += OnClientStopped;
    }

    // Stops listening for the connection ending.
    private void Unhook()
    {
        if (hooked != null) hooked.OnClientStopped -= OnClientStopped;
        hooked = null;
    }

    // The connection ended without us asking: go back to the title screen with a reason.
    private void OnClientStopped(bool wasHost)
    {
        if (leaving) return;
        string reason = hooked != null ? hooked.DisconnectReason : "";
        string message = wasHost ? "" : connecting ? "Couldn't connect to " + connectingTo + "." : "Disconnected from the host.";
        if (!string.IsNullOrEmpty(reason)) message += " (" + reason + ")";
        connecting = false;
        StartCoroutine(LeaveRoutine(message));
    }

    // Draws the small "Starting..." or "Joining..." box while a game is being set up.
    private void OnGUI()
    {
        if (labelStyle == null)
        {
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter };
            labelStyle.normal.textColor = Color.white;
            boxStyle = new GUIStyle(GUI.skin.box);
        }
        if (connecting || (Busy && !leaving))
        {
            // Cover the scene the game boots through on its way to the lobby.
            var old = GUI.color;
            GUI.color = new Color(0.02f, 0.02f, 0.03f, 1f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
            var rect = new Rect(Screen.width / 2f - 220, Screen.height / 2f - 40, 440, 80);
            GUI.Box(rect, "", boxStyle); GUI.Box(rect, "", boxStyle);
            GUI.Label(rect, connecting ? "Joining " + connectingTo + "…" : "Starting…", labelStyle);
        }
    }
}
