using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Unity.Netcode;
using UnityEngine;

// Finds games without anyone typing an address.
//   - A host answers "who is hosting?" questions on a fixed UDP port with its name, player count and game port.
//   - Someone looking for a game asks that question on every network this computer is on, once a second, and
//     lists the answers ("Aidan's lobby").
// It works wherever joining by address worked: the same Wi-Fi or wired network, or a virtual one (Hamachi,
// ZeroTier). Nothing is sent outside those networks. Lives on the GameSession object.
public sealed class LanDiscovery : MonoBehaviour
{
    public const int Port = 47777;
    public const int MaxPlayers = 8;
    private const string Question = "TAKEOVER1?", Answer = "TAKEOVER1!";
    private const float AskEvery = 1f, ForgetAfter = 3.5f;

    // A game somebody on the network is hosting: its name, address and how full it is.
    public struct Lobby
    {
        public string id, host, address, place;
        public ushort port;
        public int players;
        public float seenAt;
        public string Title => host + "'s lobby";
    }

    // Lobbies heard from in the last few seconds, oldest first.
    public static readonly List<Lobby> Lobbies = new List<Lobby>();
    // Empty, or why searching can't work on this computer.
    public string Problem { get; private set; } = "";

    private UdpClient responder, asker;
    private string sessionId = "";
    private ushort gamePort;
    private float nextAsk;
    private readonly List<IPEndPoint> targets = new List<IPEndPoint>();
    private float targetsAt = -100f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Lobbies.Clear();

    // ---------------- hosting ----------------
    public void StartAdvertising(ushort port)
    {
        StopAdvertising();
        gamePort = port;
        sessionId = System.Guid.NewGuid().ToString("N").Substring(0, 12);
        try
        {
            responder = new UdpClient();
            // Several copies of the game on one computer can all listen.
            responder.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            responder.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
            responder.Client.Blocking = false;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Lobby discovery could not listen on UDP " + Port + ": " + e.Message);
            Close(ref responder);
        }
    }

    public void StopAdvertising() => Close(ref responder);

    // ---------------- searching ----------------
    public void StartSearching()
    {
        if (asker != null) return;
        Lobbies.Clear();
        Problem = "";
        try
        {
            asker = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
            asker.Client.Blocking = false;
            nextAsk = 0f;
        }
        catch (System.Exception e)
        {
            Problem = "Can't search this network (" + e.Message + ")";
            Close(ref asker);
        }
    }

    // Stop looking for games.
    public void StopSearching()
    {
        Close(ref asker);
        Lobbies.Clear();
    }

    // Closes a network socket safely.
    private static void Close(ref UdpClient socket)
    {
        if (socket == null) return;
        try { socket.Close(); } catch (System.Exception) { }
        socket = null;
    }

    // Closes both sockets when this goes away.
    private void OnDestroy() { Close(ref responder); Close(ref asker); }

    // Every frame: answer anyone who is looking for games, and ask around now and then if we are looking.
    private void Update()
    {
        if (responder != null) Respond();
        if (asker == null) return;
        if (Time.unscaledTime >= nextAsk)
        {
            nextAsk = Time.unscaledTime + AskEvery;
            Ask();
        }
        Listen();
        for (int i = Lobbies.Count - 1; i >= 0; i--)
            if (Time.unscaledTime - Lobbies[i].seenAt > ForgetAfter) Lobbies.RemoveAt(i);
    }

    // ---------------- host: answer questions ----------------
    private void Respond()
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || !manager.IsServer) return;
        try
        {
            while (responder != null && responder.Available > 0)
            {
                var from = new IPEndPoint(IPAddress.Any, 0);
                byte[] data = responder.Receive(ref from);
                if (data.Length != Question.Length || Encoding.UTF8.GetString(data) != Question) continue;
                string place = LobbyRoom.Instance != null ? "In the lobby" :
                    LevelCatalog.TitleOf(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
                // Fields are separated by a character a username can't contain.
                string reply = string.Join("|", Answer, sessionId, PlayerProfile.Name, gamePort.ToString(),
                    manager.ConnectedClientsIds.Count.ToString(), place.Replace('|', ' '));
                byte[] bytes = Encoding.UTF8.GetBytes(reply);
                responder.Send(bytes, bytes.Length, from);
            }
        }
        catch (SocketException) { }   // a question from a computer that has already gone away
    }

    // ---------------- searcher: ask and listen ----------------
    private void Ask()
    {
        if (Time.unscaledTime - targetsAt > 5f) RefreshTargets();
        byte[] bytes = Encoding.UTF8.GetBytes(Question);
        foreach (var target in targets)
        {
            try { asker.Send(bytes, bytes.Length, target); }
            catch (System.Exception) { }   // a network that is down
        }
    }

    // This computer itself, plus the "everyone" address of every network it is on.
    private void RefreshTargets()
    {
        targetsAt = Time.unscaledTime;
        targets.Clear();
        targets.Add(new IPEndPoint(IPAddress.Loopback, Port));
        targets.Add(new IPEndPoint(IPAddress.Broadcast, Port));
        try
        {
            foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (network.OperationalStatus != OperationalStatus.Up || network.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var info in network.GetIPProperties().UnicastAddresses)
                {
                    if (info.Address.AddressFamily != AddressFamily.InterNetwork || info.IPv4Mask == null) continue;
                    byte[] address = info.Address.GetAddressBytes(), mask = info.IPv4Mask.GetAddressBytes();
                    if (mask.Length != 4 || (mask[0] == 0 && mask[1] == 0 && mask[2] == 0 && mask[3] == 0)) continue;
                    var everyone = new byte[4];
                    for (int i = 0; i < 4; i++) everyone[i] = (byte)(address[i] | ~mask[i]);
                    var endPoint = new IPEndPoint(new IPAddress(everyone), Port);
                    if (!targets.Contains(endPoint)) targets.Add(endPoint);
                }
            }
        }
        catch (System.Exception) { }   // the plain broadcast address still covers the main network
    }

    // Reads the answers that came in and adds the games to the list.
    private void Listen()
    {
        try
        {
            while (asker != null && asker.Available > 0)
            {
                var from = new IPEndPoint(IPAddress.Any, 0);
                byte[] data = asker.Receive(ref from);
                if (data.Length > 300) continue;
                string[] parts = Encoding.UTF8.GetString(data).Split('|');
                if (parts.Length < 6 || parts[0] != Answer) continue;
                if (!ushort.TryParse(parts[3], out ushort port) || !int.TryParse(parts[4], out int players)) continue;
                string host = PlayerProfile.Clean(parts[2]);
                if (host == "") host = "Someone";
                Note(new Lobby
                {
                    id = parts[1], host = host, address = from.Address.ToString(), port = port,
                    players = Mathf.Clamp(players, 1, 99), place = Plain(parts[5], 40), seenAt = Time.unscaledTime,
                });
            }
        }
        catch (SocketException) { }
    }

    // Text from another computer, made safe to show: no rich-text tags, not too long.
    private static string Plain(string text, int max)
    {
        text = (text ?? "").Replace("<", "").Replace(">", "").Trim();
        return text.Length <= max ? text : text.Substring(0, max);
    }

    // Adds a game to the list, or updates it if it is already there.
    private static void Note(Lobby lobby)
    {
        for (int i = 0; i < Lobbies.Count; i++)
        {
            if (Lobbies[i].id != lobby.id) continue;
            // A game on this computer answers on several addresses: keep the one that always works.
            if (Lobbies[i].address == "127.0.0.1") lobby.address = "127.0.0.1";
            Lobbies[i] = lobby;
            return;
        }
        Lobbies.Add(lobby);
    }

    // A UDP port nothing is using, starting from `wanted` (a second game hosted on the same computer gets the next one).
    public static ushort FreeGamePort(ushort wanted)
    {
        for (int port = wanted; port < wanted + 10; port++)
        {
            try
            {
                using (var probe = new UdpClient(new IPEndPoint(IPAddress.Any, port))) { }
                return (ushort)port;
            }
            catch (SocketException) { }
        }
        return wanted;
    }
}
