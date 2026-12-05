using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// Who is on the team: the people in the game, and the bots that fill a level's empty places.
//
// A bot is another copy of the player body. The host spawns it, the host owns it, and PossessedBodyAI drives it
// all the time (see "Bots" in Documentation/AI.md). It is not anybody's player object, and that is how every
// machine tells a bot from a person: Team.IsBot.
//
// Everything that used to ask "which client is this?" asks Team.IdOf instead. For a person that is still their
// client id. For a bot it is BotBase + its network object id, which no client ever has. PossessionManager's
// PossessedClientId, the devices' holder lists and the hit records all hold these ids.
//
// "This machine's own player" is Team.IsMine: the host owns the bots' bodies too, so IsOwner alone no longer
// means that.
public static class Team
{
    public const ulong BotBase = 1UL << 40;
    private const ulong Reserved = ulong.MaxValue - 16;     // ulong.MaxValue = nobody, MaxValue - 1 = a weight stone

    // Every bot body on this machine.
    public static readonly List<PossessedBodyAI> Bots = new List<PossessedBodyAI>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Bots.Clear();

    public static bool IsBot(ulong id) => id >= BotBase && id < Reserved;
    public static bool IsBot(NetworkObject body) => body != null && body.IsSpawned && !body.IsPlayerObject;
    public static bool IsBot(NetworkBehaviour part) => part != null && part.IsSpawned && !part.NetworkObject.IsPlayerObject;

    // This computer's own player (not a teammate's body, and not a bot the host is running).
    public static bool IsMine(NetworkBehaviour part) => part != null && part.IsOwner && !IsBot(part);

    // The id of a body. Players use their network id. Bots get made-up ids that can never clash with a player's.
    public static ulong IdOf(NetworkObject body) =>
        body == null ? ulong.MaxValue : IsBot(body) ? BotBase + body.NetworkObjectId : body.OwnerClientId;
    // The same, starting from any script on the body.
    public static ulong IdOf(NetworkBehaviour part) =>
        part == null ? ulong.MaxValue : IsBot(part) ? BotBase + part.NetworkObjectId : part.OwnerClientId;

    // The body with that id. People's bodies can only be looked up this way on the host.
    public static NetworkObject ObjectOf(ulong id)
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || id == ulong.MaxValue) return null;
        if (IsBot(id))
            return manager.SpawnManager != null && manager.SpawnManager.SpawnedObjects.TryGetValue(id - BotBase, out var bot) ? bot : null;
        if (manager.IsServer)
            return manager.ConnectedClients.TryGetValue(id, out var client) ? client.PlayerObject : null;
        foreach (var body in Level1Course.Bodies())
        {
            var found = body != null ? body.GetComponent<NetworkObject>() : null;
            if (found != null && IdOf(found) == id) return found;
        }
        return null;
    }

    // The body that belongs to an id.
    public static Transform BodyOf(ulong id)
    {
        var body = ObjectOf(id);
        return body != null ? body.transform : null;
    }

    // The name to show for an id.
    public static string NameOf(ulong id)
    {
        var body = ObjectOf(id);
        var plate = body != null ? body.GetComponent<PlayerNameplate>() : null;
        if (plate != null) return plate.DisplayName;
        return IsBot(id) ? "A bot" : "Player " + (id + 1);
    }

    // Host: every body on the team, people first (in the order they joined), then the bots.
    public static void ServerMembers(List<NetworkObject> into)
    {
        into.Clear();
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer) return;
        foreach (var client in manager.ConnectedClientsList)
            if (client.PlayerObject != null) into.Add(client.PlayerObject);
        foreach (var bot in Bots)
            if (bot != null && bot.IsSpawned) into.Add(bot.NetworkObject);
    }

    // Host: how many people are in the game (with a body).
    public static int ServerHumans
    {
        get
        {
            var manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsServer) return 0;
            int count = 0;
            foreach (var client in manager.ConnectedClientsList) if (client.PlayerObject != null) count++;
            return count;
        }
    }
}

// Host only: keeps a level filled up to the number of players it was built for.
// Level1Course calls ServerTick while its level is being played. Bots are spawned in the level's scene, so
// they go when the level does: there are none in the lobby or the tutorial.
public static class BotCrew
{
    private const string FillKey = "Takeover.Settings.Bots";
    private static readonly string[] Names = { "Bolt", "Rivet", "Cog", "Sprocket", "Gizmo", "Widget", "Diode", "Gasket" };
    private static bool loaded, fill = true;
    private static float nextCheck;

    // Starts fresh when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { loaded = false; nextCheck = 0f; }

    // The host's choice (Esc > Levels), kept on this computer. On: empty places are filled with bots.
    public static bool Fill
    {
        get
        {
            if (!loaded) { loaded = true; fill = PlayerPrefs.GetInt(FillKey, 1) != 0; }
            return fill;
        }
        set
        {
            loaded = true;
            if (fill == value) return;
            fill = value;
            PlayerPrefs.SetInt(FillKey, value ? 1 : 0);
            PlayerPrefs.Save();
            nextCheck = 0f;
        }
    }

    // How many players that level is built for.
    public static int BuiltFor(Level1Course course)
    {
        if (course == null) return 1;
        int index = LevelCatalog.IndexOf(course.gameObject.scene.name);
        return index >= 0 ? LevelCatalog.Levels[index].players : Mathf.Max(1, course.designedPlayers);
    }

    public static int WantedFor(int builtFor, int humans) => Fill ? Mathf.Clamp(builtFor - humans, 0, Names.Length) : 0;

    // Host, twice a second: add bots while the team is short, and take them away when real players join.
    public static void ServerTick(Level1Course course)
    {
        if (Time.time < nextCheck) return;
        nextCheck = Time.time + 0.5f;
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || course == null || !course.IsSpawned) return;
        Team.Bots.RemoveAll(bot => bot == null);
        int humans = Team.ServerHumans;
        if (humans == 0) return;
        int wanted = WantedFor(BuiltFor(course), humans);
        // One at a time: the next check is half a second away.
        if (Team.Bots.Count < wanted) Add(manager, course, humans);
        else if (Team.Bots.Count > wanted) Remove(Team.Bots[Team.Bots.Count - 1]);
    }

    // Adds one bot at the team's checkpoint.
    private static void Add(NetworkManager manager, Level1Course course, int humans)
    {
        var prefab = manager.NetworkConfig.PlayerPrefab;
        var checkpoint = course.checkpoints.Length > 0 ? course.CurrentCheckpoint : null;
        if (prefab == null || checkpoint == null || checkpoint.spawn == null) return;
        int slot = humans + Team.Bots.Count;
        var body = Object.Instantiate(prefab, checkpoint.SpawnFor(slot), checkpoint.spawn.rotation);
        if (body.scene != course.gameObject.scene) SceneManager.MoveGameObjectToScene(body, course.gameObject.scene);
        var network = body.GetComponent<NetworkObject>();
        network.Spawn(true);        // the host's, and gone with the level
        string name = FreeName();
        body.name = "Bot " + name;
        var plate = body.GetComponent<PlayerNameplate>();
        if (plate != null) plate.Username.Value = name + " (bot)";
        var face = body.GetComponent<PixelFace>();
        if (face != null) face.ServerSetBotFace(Random.Range(0, 1000));
    }

    // Picks a bot name nobody is using yet.
    private static string FreeName()
    {
        int start = Random.Range(0, Names.Length);
        for (int i = 0; i < Names.Length; i++)
        {
            string name = Names[(start + i) % Names.Length];
            bool taken = false;
            foreach (var bot in Team.Bots)
            {
                var plate = bot != null ? bot.GetComponent<PlayerNameplate>() : null;
                if (plate != null && plate.Username.Value.ToString().StartsWith(name)) taken = true;
            }
            if (!taken) return name;
        }
        return Names[start];
    }

    // Takes one bot out of the game.
    private static void Remove(PossessedBodyAI bot)
    {
        Team.Bots.Remove(bot);
        if (bot == null || !bot.IsSpawned) return;
        ulong id = Team.IdOf(bot);
        var possession = PossessionManager.Instance;
        if (possession != null && possession.PossessedClientId.Value == id) possession.EndPossession();
        var course = Level1Course.Instance;
        if (course != null) course.ServerForgetBody(id);
        var inventory = bot.GetComponent<HotbarInventory>();
        if (inventory != null) inventory.ServerDropEverything();
        bot.NetworkObject.Despawn(true);
    }

    // Host: the level started over, so the bots go back to following people.
    public static void ServerResetOrders()
    {
        foreach (var bot in Team.Bots)
            if (bot != null && bot.IsSpawned) bot.ServerFollow(ulong.MaxValue);
    }
}
