#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Reflection;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

// Opt-in only: a headless development client that acts as a teammate for testing the AI.
// Launch a development build with:  -batchmode -nographics -takeover-ai-teammate <port>
// The host places it with the named message "Takeover.Probe.Place" (a Vector3 of the feet position)
// and makes it act with "Takeover.Probe.Act" (see Act): spin, hop, strafe, look, walk, or press the
// ghost switch while it is the possessed player in the tutorial.
// Release builds exclude this file, and normal sessions never create it.
public sealed class AITeammateProbe : MonoBehaviour
{
    public const string PlaceMessage = "Takeover.Probe.Place";
    public const string ActMessage = "Takeover.Probe.Act";

    // point and value per action:
    //   Spin        point.x < 0 turns left; value = seconds (default 0.8)
    //   Hops        value = how many
    //   StrafeDance value = how many side changes
    //   LookAt      point = what to face
    //   WalkTo      point = feet position to walk to
    //   GhostSwitch fly the ghost next to the switch, aim a little off-centre and press E
    //   BotOrder    value = which bot (its place in Team.Bots); point.x = 0 for follow / wait, or a device's
    //               index + 1 to send the bot there. Goes through the same requests the Command key makes.
    public enum Act : byte { Stop, Spin, Hops, StrafeDance, LookAt, WalkTo, GhostSwitch, BotOrder }

    // Feeds made-up key presses to the test player's body, as if a person were at the keyboard.
    private sealed class Driver : IBodyInputSource
    {
        public bool IsDriving => true;
        public Vector2 MoveInput { get; set; }
        public bool Jump { get; set; }
        public bool Sprint { get; set; }
    }

    private ushort port = 7777;
    private readonly Driver driver = new Driver();
    private PlayerMovement drivenBody;
    private IBodyInputSource previousInput;
    private Coroutine acting;

    // Starts the test player when the game is launched with -takeover-ai-teammate.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Launch()
    {
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-takeover-ai-teammate");
        if (index < 0) return;
        var probe = new GameObject("AI teammate probe").AddComponent<AITeammateProbe>();
        GameSession.KeepForever(probe.gameObject);
        if (index + 1 < args.Length && ushort.TryParse(args[index + 1], out ushort p)) probe.port = p;
    }

    // Loads the lobby scene if needed, then joins the host as a second player.
    private IEnumerator Start()
    {
        yield return null;
        // The game opens on the title screen; the NetworkManager lives in the lobby scene.
        if (NetworkManager.Singleton == null)
        {
            var load = UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(GameSession.LobbyScene);
            while (load != null && !load.isDone) yield return null;
            yield return null;
        }
        var manager = NetworkManager.Singleton;
        manager.GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", port);
        manager.OnClientConnectedCallback += OnConnected;
        manager.StartClient();
        Debug.Log("PROBE teammate connecting on port " + port);
    }

    // Once connected, listens for the host's test messages (move here, do this).
    private void OnConnected(ulong client)
    {
        var manager = NetworkManager.Singleton;
        if (client != manager.LocalClientId) return;
        Debug.Log("PROBE teammate connected as client " + client);
        manager.CustomMessagingManager.RegisterNamedMessageHandler(PlaceMessage, (sender, reader) =>
        {
            if (sender != NetworkManager.ServerClientId) return;
            reader.ReadValueSafe(out Vector3 feet);
            var body = manager.LocalClient.PlayerObject;
            body.GetComponent<PlayerMovement>().TeleportPlayer(feet + Vector3.up * LevelRules.PivotHeight, Quaternion.identity);
            Debug.Log("PROBE teammate placed at " + feet);
        });
        manager.CustomMessagingManager.RegisterNamedMessageHandler(ActMessage, (sender, reader) =>
        {
            if (sender != NetworkManager.ServerClientId) return;
            reader.ReadValueSafe(out byte act);
            reader.ReadValueSafe(out Vector3 point);
            reader.ReadValueSafe(out float value);
            if (acting != null) StopCoroutine(acting);
            Release();
            acting = StartCoroutine(Perform((Act)act, point, value));
        });
    }

    // What this machine (not the host) shows of the level, every couple of seconds: the log is how a test
    // checks that a level reset looks right for the other players too.
    private float nextReport;
    // Every two seconds: write a line to the log saying what this player sees, so a test can read it.
    private void Update()
    {
        if (Time.unscaledTime < nextReport) return;
        nextReport = Time.unscaledTime + 2f;
        var course = Level1Course.Instance;
        var manager = NetworkManager.Singleton;
        if (course == null || !course.IsSpawned || manager == null || manager.LocalClient == null || manager.LocalClient.PlayerObject == null) return;
        int pickups = 0, shown = 0, filled = 0, up = 0;
        foreach (var pickup in FindObjectsByType<CubePickup>(FindObjectsInactive.Include))
        {
            pickups++;
            var rend = pickup.GetComponentInChildren<Renderer>(true);
            if (pickup.IsSpawned && pickup.gameObject.activeInHierarchy && rend != null && rend.enabled) shown++;
        }
        foreach (var socket in course.sockets) if (socket != null && socket.indicator != null && !socket.indicator.enabled) filled++;
        foreach (var bridge in course.bridges) if (bridge != null && bridge.IsUp) up++;
        var body = manager.LocalClient.PlayerObject;
        var inventory = body.GetComponent<HotbarInventory>();
        string hotbar = "";
        if (inventory != null && inventory.Slots != null) for (int i = 0; i < inventory.Slots.Count; i++) hotbar += inventory.Slots[i];
        string bots = "";
        foreach (var bot in Team.Bots)
        {
            if (bot == null) continue;
            var plate = bot.GetComponent<PlayerNameplate>();
            bots += " [" + (plate != null ? plate.DisplayName : "?") + " | " + bot.OrderText + " | mine=" + Team.IsMine(bot) + " at=" + bot.transform.position.ToString("0.0") + "]";
        }
        int people = 0;
        foreach (var plate in FindObjectsByType<PlayerNameplate>()) if (!Team.IsBot(plate)) people++;
        Debug.Log("PROBE level cp=" + course.TeamCheckpoint.Value + " deaths=" + course.Deaths.Value + " clock=" + course.ElapsedSeconds.ToString("0") +
            " pickups=" + shown + "/" + pickups + " socketsShown=" + filled + " gate=" + (course.gate == null ? "none" : course.gate.gameObject.activeSelf ? "shut" : "open") +
            " bridgesUp=" + up + " devices=" + Convert.ToString(course.ActiveDevices.Value, 2) + " hotbar=" + hotbar + " at=" + body.transform.position.ToString("0.0") +
            " people=" + people + " bots=" + Team.Bots.Count + bots);
    }

    // Host side: move the teammate's body (it owns its transform, so it has to do it itself).
    public static void Place(ulong client, Vector3 feet)
    {
        using var writer = new FastBufferWriter(16, Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe(feet);
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(PlaceMessage, client, writer);
    }

    // Host side: make the teammate do something.
    public static void Send(ulong client, Act act, Vector3 point = default, float value = 0f)
    {
        using var writer = new FastBufferWriter(32, Unity.Collections.Allocator.Temp);
        writer.WriteValueSafe((byte)act);
        writer.WriteValueSafe(point);
        writer.WriteValueSafe(value);
        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(ActMessage, client, writer);
    }

    // Carries out one order from the host: walk, jump, press a key and so on.
    private IEnumerator Perform(Act act, Vector3 point, float value)
    {
        var body = NetworkManager.Singleton.LocalClient.PlayerObject;
        if (act == Act.GhostSwitch)
        {
            yield return GhostSwitch(body);
            acting = null;
            yield break;
        }
        if (act == Act.Stop) { acting = null; yield break; }
        if (act == Act.BotOrder)
        {
            int which = Mathf.RoundToInt(value), device = Mathf.RoundToInt(point.x) - 1;
            var gameplay = body.GetComponent<PlayerGameplay>();
            if (which < 0 || which >= Team.Bots.Count || Team.Bots[which] == null) Debug.LogError("PROBE FAIL bot order: no bot " + which);
            else
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var reference = new NetworkObjectReference(Team.Bots[which].NetworkObject);
                if (device < 0) typeof(PlayerGameplay).GetMethod("CommandBotServerRpc", flags).Invoke(gameplay, new object[] { reference });
                else typeof(PlayerGameplay).GetMethod("SendBotServerRpc", flags).Invoke(gameplay, new object[] { reference, device });
                Debug.Log("PROBE bot order " + which + " device=" + device);
            }
            acting = null;
            yield break;
        }
        if (GameplayInput.IsGhost(body.OwnerClientId))
        {
            Debug.LogWarning("PROBE can't act with the body while possessed: " + act);
            acting = null;
            yield break;
        }
        var movement = body.GetComponent<PlayerMovement>();
        previousInput = movement.ExternalInput;
        movement.ExternalInput = driver;
        drivenBody = movement;
        Transform t = body.transform;
        Debug.Log("PROBE act " + act + " " + point + " " + value);
        switch (act)
        {
            case Act.Spin:
            {
                float start = t.eulerAngles.y, duration = value > 0f ? value : 0.8f, began = Time.time, sign = point.x < 0f ? -1f : 1f;
                while (Time.time - began < duration)
                {
                    float k = (Time.time - began) / duration;
                    t.rotation = Quaternion.Euler(0f, start + sign * 360f * k * k * (3f - 2f * k), 0f);
                    yield return null;
                }
                t.rotation = Quaternion.Euler(0f, start, 0f);
                break;
            }
            case Act.Hops:
            {
                int count = Mathf.Max(1, Mathf.RoundToInt(value));
                for (int i = 0; i < count; i++)
                {
                    float until = Time.time + 2f;
                    while (!movement.IsGrounded && Time.time < until) yield return null;
                    driver.Jump = true;
                    yield return null;
                    yield return null;
                    driver.Jump = false;
                    yield return new WaitForSeconds(0.3f);
                }
                float settle = Time.time + 2f;
                while (!movement.IsGrounded && Time.time < settle) yield return null;
                break;
            }
            case Act.StrafeDance:
            {
                int swaps = Mathf.Max(3, Mathf.RoundToInt(value));
                float side = 1f;
                for (int i = 0; i <= swaps; i++)
                {
                    driver.MoveInput = new Vector2(side, 0f);
                    yield return new WaitForSeconds(0.2f);
                    side = -side;
                }
                driver.MoveInput = Vector2.zero;
                yield return new WaitForSeconds(0.3f);
                break;
            }
            case Act.LookAt:
            {
                Vector3 to = point - t.position; to.y = 0f;
                if (to.sqrMagnitude < 0.01f) break;
                float from = t.eulerAngles.y, goal = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, began = Time.time;
                while (Time.time - began < 0.2f)
                {
                    t.rotation = Quaternion.Euler(0f, Mathf.LerpAngle(from, goal, (Time.time - began) / 0.2f), 0f);
                    yield return null;
                }
                t.rotation = Quaternion.Euler(0f, goal, 0f);
                break;
            }
            case Act.WalkTo:
            {
                float until = Time.time + 8f;
                while (Time.time < until)
                {
                    Vector3 to = point - PossessedBodyAI.FeetOf(t); to.y = 0f;
                    if (to.magnitude < 0.25f) break;
                    t.rotation = Quaternion.LookRotation(to);
                    driver.MoveInput = new Vector2(0f, to.magnitude < 0.9f ? 0.4f : 1f);
                    yield return null;
                }
                driver.MoveInput = Vector2.zero;
                yield return new WaitForSeconds(0.4f);
                Debug.Log("PROBE walked to " + PossessedBodyAI.FeetOf(t));
                break;
            }
        }
        Release();
        acting = null;
    }

    // Lets go of all keys and hands the body back to its normal input.
    private void Release()
    {
        driver.MoveInput = Vector2.zero;
        driver.Jump = driver.Sprint = false;
        if (drivenBody != null && ReferenceEquals(drivenBody.ExternalInput, driver)) drivenBody.ExternalInput = previousInput;
        drivenBody = null;
    }

    // The remote ghost's side of the tutorial: fly up to the switch, look roughly at it and press E.
    private IEnumerator GhostSwitch(NetworkObject player)
    {
        var course = TutorialCourse.Instance;
        var actor = player.GetComponent<TutorialPlayer>();
        if (course == null || !GameplayInput.IsGhost(actor.OwnerClientId))
        {
            Debug.LogError("PROBE FAIL ghost switch: not the ghost in the tutorial");
            yield break;
        }
        var camera = (Camera)typeof(TutorialPlayer).GetField("ghostView", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(actor);
        var ghost = camera.GetComponentInParent<GhostMovement>();
        var controller = ghost.GetComponent<CharacterController>();
        Vector3 center = course.ghostSwitch.bounds.center;
        Vector3 eye = center + new Vector3(0f, 0.5f, -2.2f);
        controller.enabled = false;
        ghost.transform.SetPositionAndRotation(eye - camera.transform.localPosition, Quaternion.identity);
        controller.enabled = true;
        // A little off-centre, the way a person aims.
        camera.transform.rotation = Quaternion.LookRotation(center + new Vector3(0.35f, -0.15f, 0f) - camera.transform.position);
        typeof(GhostMovement).GetField("pitch", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ghost, camera.transform.localEulerAngles.x);
        Physics.SyncTransforms();
        yield return new WaitForSecondsRealtime(0.4f);
        bool usable = actor.CanUseGhostSwitch;
        actor.UseGhostSwitch();
        yield return new WaitForSecondsRealtime(0.8f);
        if (GameplayInput.IsGhost(actor.OwnerClientId)) Debug.LogError("PROBE FAIL remote ghost switch (prompt showed: " + usable + ")");
        else Debug.Log("PROBE PASS remote ghost used the switch and got the body back (prompt showed: " + usable + ")");
    }
}
#endif
