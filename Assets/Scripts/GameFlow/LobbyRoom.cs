using Unity.Netcode;
using UnityEngine;

// The lobby: where everyone waits after hosting or joining, and between levels.
// The host picks the level (press L). The game starts when every player is standing on the launch pad,
// after a short countdown that stops if someone steps off. The host can also start right away.
public sealed class LobbyRoom : NetworkBehaviour
{
    public static LobbyRoom Instance { get; private set; }
    public const float CountdownSeconds = 5f, HostCountdownSeconds = 3f;

    public BoxCollider launchArea;
    public WorldLabel board, padLabel;
    public Renderer padGlow;
    public Color waitingColor = new Color(0.2f, 0.75f, 1f), readyColor = new Color(0.12f, 0.95f, 0.4f);

    public readonly NetworkVariable<int> Selected = new NetworkVariable<int>(0);
    // Server time the selected level loads at. 0 = not counting down.
    public readonly NetworkVariable<double> LaunchAt = new NetworkVariable<double>(0);
    public readonly NetworkVariable<byte> PlayerCount = new NetworkVariable<byte>(1);
    public readonly NetworkVariable<byte> ReadyCount = new NetworkVariable<byte>(0);
    // The host's "fill empty places with bots" switch, so everyone's lobby sign can say what will happen.
    public readonly NetworkVariable<bool> BotsFill = new NetworkVariable<bool>(false);

    private bool forced, loading;
    private int shownSecond = -1;
    private string shownBoard, shownPad;
    private int shownReady = -1;

    public LevelCatalog.Entry Level => LevelCatalog.Levels[Mathf.Clamp(Selected.Value, 0, LevelCatalog.Levels.Length - 1)];
    public bool CountingDown => IsSpawned && LaunchAt.Value > 0;
    public float SecondsLeft => CountingDown ? Mathf.Max(0f, (float)(LaunchAt.Value - NetworkManager.ServerTime.Time)) : 0f;

    private void Awake() => Instance = this;

    // Runs when the waiting room appears on the network. The host picks the level to suggest.
    public override void OnNetworkSpawn()
    {
        Instance = this;
        if (IsServer)
        {
            int wanted = Mathf.Clamp(LevelCatalog.Suggested, 0, LevelCatalog.Levels.Length - 1);
            Selected.Value = FirstInstalledFrom(wanted);
        }
        if (IsClient) new GameObject("Lobby HUD").AddComponent<LobbyHUD>();
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
    }

    // Clears the "current room" pointer when the room is destroyed.
    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    // The first level from `index` on that is actually in this build.
    private static int FirstInstalledFrom(int index)
    {
        for (int i = 0; i < LevelCatalog.Levels.Length; i++)
        {
            int candidate = (index + i) % LevelCatalog.Levels.Length;
            if (LevelCatalog.Levels[candidate].Installed) return candidate;
        }
        return index;
    }

    // ---------------- host controls ----------------
    public void SelectLevel(int index)
    {
        if (!IsServer || loading || index < 0 || index >= LevelCatalog.Levels.Length || !LevelCatalog.Levels[index].Installed) return;
        Selected.Value = index;
        LevelCatalog.Suggested = index;
        // Changing the level stops a countdown: people agreed to the other one.
        forced = false;
        LaunchAt.Value = 0;
    }

    // Host: start the countdown now, even if not everyone is on the pad.
    public void StartNow()
    {
        if (!IsServer || loading) return;
        forced = true;
        LaunchAt.Value = NetworkManager.ServerTime.Time + HostCountdownSeconds;
    }

    public bool OnPad(Vector3 body) => launchArea != null && launchArea.bounds.Contains(body);

    // Every frame: the host checks who is ready, and everyone updates what they see.
    private void Update()
    {
        if (!IsSpawned) return;
        if (IsServer) ServerUpdate();
        ShowState();
    }

    // Host: count the players on the pad, run the countdown, and load the level when it ends.
    private void ServerUpdate()
    {
        if (loading) return;
        int players = 0, ready = 0;
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (client.PlayerObject == null) continue;
            players++;
            if (OnPad(client.PlayerObject.transform.position)) ready++;
        }
        if (PlayerCount.Value != players) PlayerCount.Value = (byte)Mathf.Clamp(players, 0, 255);
        if (ReadyCount.Value != ready) ReadyCount.Value = (byte)Mathf.Clamp(ready, 0, 255);
        if (BotsFill.Value != BotCrew.Fill) BotsFill.Value = BotCrew.Fill;

        bool everyone = players > 0 && ready == players;
        double now = NetworkManager.ServerTime.Time;
        if (!forced)
        {
            if (everyone && LaunchAt.Value == 0) LaunchAt.Value = now + CountdownSeconds;
            else if (!everyone && LaunchAt.Value != 0) LaunchAt.Value = 0;
        }
        if (LaunchAt.Value > 0 && now >= LaunchAt.Value)
        {
            loading = true;
            LevelCatalog.Suggested = Selected.Value;
            if (!LevelCatalog.ServerLoad(Level.scene)) { loading = false; forced = false; LaunchAt.Value = 0; }
        }
    }

    // ---------------- everyone: signs ----------------
    private void ShowState()
    {
        int ready = ReadyCount.Value, players = Mathf.Max(1, (int)PlayerCount.Value);
        if (padGlow != null && ready != shownReady)
        {
            shownReady = ready;
            padGlow.sharedMaterial = RuntimeArt.Glow(ready >= players ? readyColor : waitingColor, ready > 0 ? 2.6f : 1.4f);
        }
        if (board != null)
        {
            string value = Level.title;
            if (value != shownBoard) { shownBoard = value; board.SetText(value, new Color(1f, 0.85f, 0.35f)); }
        }
        if (padLabel != null)
        {
            string value = CountingDown ? Mathf.CeilToInt(SecondsLeft).ToString() : ready + " / " + players;
            if (value != shownPad) { shownPad = value; padLabel.SetText(value, CountingDown ? readyColor : Color.white); }
        }
        if (CountingDown)
        {
            int second = Mathf.CeilToInt(SecondsLeft);
            if (second != shownSecond) { shownSecond = second; Sfx.Play2D(second <= 0 ? Sfx.Id.Chime : Sfx.Id.Tick, 0.7f); }
        }
        else shownSecond = -1;
    }
}
