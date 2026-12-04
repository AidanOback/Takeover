using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// The title screen: host, join, how to play, credits and quit. Built from code like the in-game HUD.
public sealed class TitleScreen : MonoBehaviour
{
    private const string AddressKey = "Takeover.JoinAddress", PortKey = "Takeover.Port";
    public Transform cameraPivot;
    public float cameraOrbitSpeed = 4f;
    private GameObject mainPanel, joinPanel, howToPanel, creditsPanel;
    private InputField addressField, portField;
    private Text message;

    private void Start()
    {
        Time.timeScale = 1;
        GameplayInput.OverlayOpen = false;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        var root = UiKit.Canvas(gameObject, 50);

        var vignette = UiKit.FullScreen("Shade", root, new Color(0, 0, 0, 0.35f));
        vignette.raycastTarget = false;
        var title = UiKit.Label("Title", root, "ARTIFICIAL\nINCOMPETENCE", new Vector2(-300, 170), new Vector2(620, 200), 64, TextAnchor.MiddleLeft);
        title.color = UiKit.Lava; title.fontStyle = FontStyle.Bold; title.lineSpacing = 0.85f;
        var shadow = title.gameObject.AddComponent<Shadow>(); shadow.effectDistance = new Vector2(4, -4); shadow.effectColor = new Color(0, 0, 0, 0.8f);
        var tagline = UiKit.Label("Tagline", root, "Work together. Trust no one. One of you is not who they seem.",
            new Vector2(-300, 52), new Vector2(620, 30), 18, TextAnchor.MiddleLeft);
        tagline.color = new Color(1, 1, 1, 0.8f);

        message = UiKit.Label("Message", root, GameSession.PendingMessage, new Vector2(0, -320), new Vector2(1100, 40), 18);
        message.color = new Color(1f, 0.75f, 0.45f);
        GameSession.PendingMessage = "";

        mainPanel = Panel(root, "Main menu", new Vector2(-420, -110), new Vector2(380, 330));
        BuildMain();
        BuildJoin(root);
        BuildHowTo(root);
        BuildCredits(root);
        Show(mainPanel);
        if (!autoStartDone) StartCoroutine(AutoStart());
    }

    // Command-line testing: "-takeover-host" hosts, "-takeover-join <ip>" joins (retrying while the host starts up).
    // Used by Takeover > Test > Build + launch 2nd player.
    private static bool autoStartDone;
    private static int autoJoinAttempts;
    private IEnumerator AutoStart()
    {
        string[] args = System.Environment.GetCommandLineArgs();
        int hostIndex = System.Array.IndexOf(args, "-takeover-host");
        int joinIndex = System.Array.IndexOf(args, "-takeover-join");
        if (hostIndex < 0 && joinIndex < 0) { autoStartDone = true; yield break; }
        yield return null;
        if (hostIndex >= 0)
        {
            autoStartDone = true;
            Host();
            yield break;
        }
        if (GameSession.EverConnected || autoJoinAttempts >= 8) { autoStartDone = true; yield break; }
        string address = joinIndex + 1 < args.Length && !args[joinIndex + 1].StartsWith("-") ? args[joinIndex + 1] : "127.0.0.1";
        autoJoinAttempts++;
        if (autoJoinAttempts > 1)
        {
            message.text = "Waiting for the host… (attempt " + autoJoinAttempts + " of 8)";
            yield return new WaitForSeconds(2f);
        }
        if (GameSession.Busy) yield break;
        addressField.text = address;
        Join();
    }

    private void BuildMain()
    {
        UiKit.Button("Host", mainPanel.transform, "HOST GAME", new Vector2(0, 112), new Vector2(330, 52), Host, 22);
        UiKit.Button("Join", mainPanel.transform, "JOIN GAME", new Vector2(0, 50), new Vector2(330, 52), () => Show(joinPanel), 22);
        UiKit.Button("How to play", mainPanel.transform, "HOW TO PLAY", new Vector2(0, -12), new Vector2(330, 52), () => Show(howToPanel), 22);
        UiKit.Button("Credits", mainPanel.transform, "CREDITS", new Vector2(0, -74), new Vector2(330, 52), () => Show(creditsPanel), 22);
        UiKit.Button("Quit", mainPanel.transform, "QUIT", new Vector2(0, -136), new Vector2(330, 44), Quit, 18);
    }

    private void BuildJoin(RectTransform root)
    {
        joinPanel = Panel(root, "Join", new Vector2(-330, -110), new Vector2(560, 330));
        Heading(joinPanel.transform, "JOIN A GAME", 128);
        UiKit.Label("Address label", joinPanel.transform, "Host's address (shown in the corner of the host's screen)", new Vector2(0, 82), new Vector2(500, 24), 15).color = UiKit.Accent;
        addressField = UiKit.Input("Address", joinPanel.transform, PlayerPrefs.GetString(AddressKey, "127.0.0.1"), "e.g. 192.168.1.20",
            new Vector2(-60, 44), new Vector2(380, 46));
        portField = UiKit.Input("Port", joinPanel.transform, PlayerPrefs.GetInt(PortKey, GameSession.DefaultPort).ToString(), "7777",
            new Vector2(195, 44), new Vector2(110, 46));
        portField.contentType = InputField.ContentType.IntegerNumber;
        UiKit.Label("Help", joinPanel.transform, "Playing on one computer? Leave it as 127.0.0.1.\nEveryone must be on the same network (or use a VPN like Hamachi/ZeroTier).",
            new Vector2(0, -22), new Vector2(500, 60), 14).color = new Color(1, 1, 1, 0.6f);
        UiKit.Button("Connect", joinPanel.transform, "CONNECT", new Vector2(80, -112), new Vector2(240, 52), Join, 22);
        UiKit.Button("Back", joinPanel.transform, "BACK", new Vector2(-170, -112), new Vector2(160, 52), () => Show(mainPanel), 18);
    }

    private void BuildHowTo(RectTransform root)
    {
        howToPanel = Panel(root, "How to play", new Vector2(0, -60), new Vector2(1060, 520));
        Heading(howToPanel.transform, "HOW TO PLAY", 225);
        string goal =
            "<b>THE GOAL</b>\n" +
            "Cross the lava together and get <b>everyone</b> onto the green pad at the summit. Talk constantly: voice chat is always on.\n\n" +
            "<b>THE TWIST</b>\n" +
            "Every so often the AI <b>possesses</b> one of you. Everyone's microphone goes silent and nobody is told who it is. " +
            "The possessed body keeps playing as if nothing happened, waiting for the perfect moment to shove someone or let go of a platform.\n\n" +
            "<b>IF YOU'RE POSSESSED</b>\n" +
            "You become a ghost. Solve the ghost puzzle (rings, switches or wisps) to take your body back before it ruins everything.\n\n" +
            "<b>WORKING TOGETHER</b>\n" +
            "Some bridges only stay up while a teammate <b>holds a crank</b> or <b>stands on a plate</b>. Choose who you trust. " +
            "Carry the coloured cubes to the gate sockets. Grab feathers: they can save you from a fall. If anyone falls, the whole team starts the level again.";
        var left = UiKit.Label("Rules", howToPanel.transform, goal, new Vector2(-170, -20), new Vector2(660, 420), 15, TextAnchor.UpperLeft);
        left.supportRichText = true;
        string controls =
            "<b>CONTROLS</b>\n\n" +
            "WASD  move\nMouse  look\nSpace  jump\nShift  sprint\n" +
            "E  pick up / hold crank\nG  drop item\nRight-click  use item\n1–5, wheel  hotbar\nTab  inventory\nEsc  menu / voice\n\n" +
            "<b>AS A GHOST</b>\nWASD + Space/Ctrl  fly\nE  press a switch";
        var right = UiKit.Label("Controls", howToPanel.transform, controls, new Vector2(345, -20), new Vector2(300, 420), 15, TextAnchor.UpperLeft);
        right.supportRichText = true;
        UiKit.Button("Back", howToPanel.transform, "BACK", new Vector2(0, -225), new Vector2(200, 46), () => Show(mainPanel), 18);
    }

    private void BuildCredits(RectTransform root)
    {
        creditsPanel = Panel(root, "Credits", new Vector2(0, -60), new Vector2(640, 460));
        Heading(creditsPanel.transform, "CREDITS", 195);
        string credits =
            "<b>ARTIFICIAL INCOMPETENCE</b>\nA co-op parkour game about trust\n\n" +
            "<b>Aidan Oback</b>\nPossessed-body AI, possession, movement, multiplayer,\nvoice chat, face editor\n\n" +
            "<b>Derek</b>\nGame flow and menus, Level 1, co-op devices,\nghost puzzles, items, sound and polish\n\n" +
            "Built with Unity 6 and Netcode for GameObjects\nAll sounds generated in code";
        var text = UiKit.Label("Credits text", creditsPanel.transform, credits, new Vector2(0, 0), new Vector2(560, 320), 17);
        text.supportRichText = true;
        UiKit.Button("Back", creditsPanel.transform, "BACK", new Vector2(0, -195), new Vector2(200, 46), () => Show(mainPanel), 18);
    }

    private static GameObject Panel(RectTransform root, string name, Vector2 position, Vector2 size)
    {
        var panel = UiKit.Image(name, root, UiKit.Panel, position, size);
        var outline = panel.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 0.45f, 0.12f, 0.35f); outline.effectDistance = new Vector2(2, -2);
        return panel.gameObject;
    }

    private static void Heading(Transform parent, string text, float y)
    {
        var label = UiKit.Label("Heading", parent, text, new Vector2(0, y), new Vector2(500, 40), 26);
        label.color = UiKit.Accent; label.fontStyle = FontStyle.Bold;
    }

    private void Show(GameObject panel)
    {
        foreach (var p in new[] { mainPanel, joinPanel, howToPanel, creditsPanel })
            if (p != null) p.SetActive(p == panel);
    }

    private void Host()
    {
        if (GameSession.Busy) return;
        ushort port = ParsePort(portField != null ? portField.text : "");
        message.text = "Starting game…";
        GameSession.Host(port);
    }

    private void Join()
    {
        if (GameSession.Busy) return;
        string address = addressField.text.Trim();
        if (string.IsNullOrEmpty(address)) address = "127.0.0.1";
        if (address.Equals("localhost", System.StringComparison.OrdinalIgnoreCase)) address = "127.0.0.1";
        if (!System.Net.IPAddress.TryParse(address, out var parsed) || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            message.text = "That doesn't look like an IP address (example: 192.168.1.20).";
            return;
        }
        ushort port = ParsePort(portField.text);
        PlayerPrefs.SetString(AddressKey, address); PlayerPrefs.SetInt(PortKey, port); PlayerPrefs.Save();
        message.text = "Connecting…";
        GameSession.Join(address, port);
    }

    private static ushort ParsePort(string text) =>
        ushort.TryParse(text, out var port) && port > 1024 ? port : GameSession.DefaultPort;

    private void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void Update()
    {
        if (cameraPivot != null) cameraPivot.Rotate(Vector3.up, cameraOrbitSpeed * Time.deltaTime, Space.World);
    }
}
