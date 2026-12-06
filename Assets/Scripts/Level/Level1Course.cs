using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// A level's game rules and shared state: co-op devices, the cube gate, team checkpoints, lava/fall deaths,
// the finish pad and winning. There are no lives: a death starts the level over for the whole team.
// The host decides everything that matters here; the other machines only show it.
// The team is the people in the game plus any bots filling its empty places (Team, BotCrew). Bots stand on
// plates and hold cranks like anyone else, but only people reach checkpoints and the finish, and a bot that
// falls is put back on the floor instead of starting the level over.
// It started as Level 1's and kept the name; every level scene has one (the level builders wire it up).
public sealed class Level1Course : NetworkBehaviour
{
    // The level is either being played, won, or lost.
    public enum GameState : byte { Playing, Won, Lost }
    public static Level1Course Instance { get; private set; }

    [Header("Wiring (set by the Level 1 builder)")]
    public CoopDevice[] devices;
    public CoopBridge[] bridges;
    public CubeSocket[] sockets;
    public Transform gate;
    public Vector3 gateOpenOffset = new Vector3(0, -4.8f, 0);
    public Checkpoint[] checkpoints;      // 0 = start
    public BoxCollider finishArea;

    [Header("Key fragments and the vault (sockets with group 1)")]
    public Transform vaultDoor;
    public Vector3 vaultOpenOffset = new Vector3(0, -4.8f, 0);
    public CubePickup[] keyFragmentPrefabs;   // Key fragment I, II, III
    public Transform[] keyFragmentHomes;      // where each fragment returns when its carrier dies

    [Header("Weight stones (optional helpers)")]
    public CubePickup weightStonePrefab;
    public Transform[] stoneSpawnPoints;      // next to the pressure plates
    [Range(0, 1)] public float stoneSpawnChance = 0.6f;

    [Header("Rules")]
    // Off: bots only follow their player and do what they're told (wait at a plate or crank, or follow).
    // On: BotPlanner also sends idle bots to the plates and cranks the team needs, which makes puzzles too easy.
    public bool botsWorkOnTheirOwn = false;
    [Tooltip("Bots start working on their own once every socket in this group has been filled (-1: never). The Foundry uses 0: after the three cubes are in, the last part can't be done alone with bots that only follow.")]
    public int botsWorkOnTheirOwnAfterGroup = -1;
    public float lavaSurfaceY = -3f;
    public float voidY = -40f;
    public string levelName = "LEVEL 1  •  THE CALDERA";

    [Header("Team size")]
    [Tooltip("How many players the puzzles need.")]
    public int designedPlayers = 2;
    [Tooltip("For testing a level alone. On: a puzzle never asks for more people than are in the game, and devices stay on for a while after being let go.")]
    public bool smallTeamHelp;
    [Tooltip("With smallTeamHelp: seconds a device stays on per missing player after it is let go.")]
    public float lingerPerMissingPlayer = 6f;

    [Header("The possessed body")]
    [Tooltip("On: the AI never shoves anyone here. It costs the team time instead (lets go of plates, stands where it shouldn't, pulls a key back out).")]
    public bool aiMischiefOnly;

    [Header("Atmosphere")]
    public Color fogColor = new Color(0.32f, 0.16f, 0.13f);
    public float fogStart = 45f, fogEnd = 190f;
    public Color titleColor = new Color(1f, 0.5f, 0.15f);

    public readonly NetworkVariable<uint> ActiveDevices = new NetworkVariable<uint>(0);
    public readonly NetworkVariable<byte> SocketsFilled = new NetworkVariable<byte>(0);
    public readonly NetworkVariable<uint> StonesOnPlates = new NetworkVariable<uint>(0);   // bit per device index
    public readonly NetworkVariable<int> TeamCheckpoint = new NetworkVariable<int>(0);
    public readonly NetworkVariable<int> Deaths = new NetworkVariable<int>(0);
    public readonly NetworkVariable<double> StartTime = new NetworkVariable<double>(0);
    public readonly NetworkVariable<float> FinishSeconds = new NetworkVariable<float>(0);
    public readonly NetworkVariable<GameState> State = new NetworkVariable<GameState>(GameState.Playing);
    public readonly NetworkVariable<byte> PlayerCount = new NetworkVariable<byte>(1);
    // Accusations (see Accusations.cs): nobody can accuse again until this server time.
    public readonly NetworkVariable<double> AccuseLockedUntil = new NetworkVariable<double>(0);

    public bool Finished => IsSpawned && State.Value != GameState.Playing;
    public bool GateOpen => GroupOpen(0);
    public bool VaultOpen => GroupOpen(1);
    // Every socket in the group is filled (false if the group has no sockets).
    public bool GroupOpen(int group)
    {
        bool any = false;
        for (int i = 0; i < sockets.Length; i++)
        {
            if (sockets[i] == null || sockets[i].group != group) continue;
            any = true;
            if (!IsSocketFilled(i)) return false;
        }
        return any;
    }
    // Counts how many sockets of one group are filled. `total` is how many sockets the group has.
    public int FilledInGroup(int group, out int total)
    {
        int filled = 0; total = 0;
        for (int i = 0; i < sockets.Length; i++)
            if (sockets[i] != null && sockets[i].group == group) { total++; if (IsSocketFilled(i)) filled++; }
        return filled;
    }
    public int Players => IsSpawned ? Mathf.Max(1, (int)PlayerCount.Value) : 1;
    // A count a puzzle asks for. A team that is too small can't meet it (unless smallTeamHelp is on, for testing).
    public int Required(int designed) => smallTeamHelp ? Mathf.Clamp(designed, 1, Players) : Mathf.Max(1, designed);
    // Testing only: extra time devices stay on after being let go, when the team is smaller than the level needs.
    public float SmallTeamLinger => smallTeamHelp && IsSpawned ? Mathf.Max(0, designedPlayers - Players) * lingerPerMissingPlayer : 0f;
    public float ElapsedSeconds => !IsSpawned ? 0 : State.Value != GameState.Playing ? FinishSeconds.Value :
        (float)(NetworkManager.ServerTime.Time - StartTime.Value);

    private readonly List<KeyValuePair<ulong, Vector3>> bodies = new List<KeyValuePair<ulong, Vector3>>();
    private readonly List<NetworkObject> members = new List<NetworkObject>();
    private readonly Dictionary<ulong, float> deathCooldown = new Dictionary<ulong, float>();
    // A body's feet are about 1.08 m under its centre (the controller's skin keeps it 8 cm off the surface),
    // so a body standing on the lava has its feet this close to it.
    private const float LavaTouch = 0.3f;
    private float gateProgress, vaultProgress;
    private Vector3 gateClosed, vaultClosed;
    private float nextFragmentCheck, quietFragmentReturnUntil;
    private bool restarting;
    private float graceUntil;
    private bool botsFreed;   // host: botsWorkOnTheirOwnAfterGroup's sockets have been filled (stays on until a restart)
    // Server: the pickups the level started with, so a reset can put back the ones that were taken.
    private readonly List<CubePickup> startingPickups = new List<CubePickup>();
    // Server: where this run's weight stones began, for the same reason.
    private readonly List<Pose> stoneStarts = new List<Pose>();

    // Sets this as the current level and makes sure no list is missing.
    private void Awake()
    {
        Instance = this;
        if (devices == null) devices = new CoopDevice[0];
        if (bridges == null) bridges = new CoopBridge[0];
        if (sockets == null) sockets = new CubeSocket[0];
        if (checkpoints == null) checkpoints = new Checkpoint[0];
        for (int i = 0; i < devices.Length; i++) if (devices[i] != null) devices[i].index = i;
        for (int i = 0; i < sockets.Length; i++) if (sockets[i] != null) sockets[i].index = i;
        for (int i = 0; i < checkpoints.Length; i++) if (checkpoints[i] != null) checkpoints[i].index = i;
        if (gate != null) gateClosed = gate.position;
        if (vaultDoor != null) vaultClosed = vaultDoor.position;
        if (keyFragmentPrefabs == null) keyFragmentPrefabs = new CubePickup[0];
        if (keyFragmentHomes == null) keyFragmentHomes = new Transform[0];
        if (stoneSpawnPoints == null) stoneSpawnPoints = new Transform[0];
    }

    // Runs when the level appears on the network. The host sets up the player count, stones and timers here.
    public override void OnNetworkSpawn()
    {
        Instance = this;
        State.OnValueChanged += OnStateChanged;
        TeamCheckpoint.OnValueChanged += OnCheckpointChanged;
        if (IsServer)
        {
            PlayerCount.Value = (byte)Mathf.Clamp(NetworkManager.ConnectedClientsIds.Count, 1, 255);
            StartTime.Value = NetworkManager.ServerTime.Time;
            // Players arrive still standing where they were in the last scene (the tutorial is below the lava's
            // height) and move to their spawn points a moment later. Nothing counts until every player has
            // loaded the level, plus a moment for that move.
            graceUntil = Time.time + 6f;
            NetworkManager.SceneManager.OnLoadEventCompleted += OnEveryoneLoaded;
            // Start the level with empty hotbars so cubes from the tutorial or a previous run don't carry over.
            ServerEmptyHotbars();
            startingPickups.Clear();
            foreach (var pickup in FindObjectsByType<CubePickup>(FindObjectsInactive.Include))
                if (pickup.gameObject.scene == gameObject.scene) startingPickups.Add(pickup);
            ChooseWeightStones();
            SpawnWeightStones();
        }
        if (IsClient)
        {
            new GameObject("Level HUD").AddComponent<LevelHUD>();
            CoopWires.Build(this);
            if (State.Value != GameState.Playing) OnStateChanged(GameState.Playing, State.Value);
        }
        ApplyLevelAtmosphere();
    }

    // Once everyone has loaded the level, give them a short moment before deaths count.
    private void OnEveryoneLoaded(string sceneName, LoadSceneMode mode, List<ulong> completed, List<ulong> timedOut) =>
        graceUntil = Time.time + 1.5f;

    // Runs when the level leaves the network: stop listening to changes.
    public override void OnNetworkDespawn()
    {
        State.OnValueChanged -= OnStateChanged;
        TeamCheckpoint.OnValueChanged -= OnCheckpointChanged;
        if (NetworkManager != null && NetworkManager.SceneManager != null) NetworkManager.SceneManager.OnLoadEventCompleted -= OnEveryoneLoaded;
    }

    // Clears the "current level" pointer when this level is destroyed.
    public override void OnDestroy()
    {
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    public bool IsDeviceActive(int index) => IsSpawned && index >= 0 && index < 32 && (ActiveDevices.Value & (1u << index)) != 0;
    public bool IsSocketFilled(int index) => IsSpawned && (SocketsFilled.Value & (1 << index)) != 0;
    public bool HasStone(int deviceIndex) => IsSpawned && deviceIndex >= 0 && deviceIndex < 32 && (StonesOnPlates.Value & (1u << deviceIndex)) != 0;
    // Every player body on this machine (possessed ones included), refreshed once a frame.
    private static readonly List<Transform> bodyTransforms = new List<Transform>();
    private static int bodiesFrame = -1;
    // Every player body in the level. The list is rebuilt once per frame at most.
    public static List<Transform> Bodies()
    {
        if (Time.frameCount != bodiesFrame)
        {
            bodiesFrame = Time.frameCount;
            bodyTransforms.Clear();
            foreach (var body in FindObjectsByType<PlayerMovement>())
                if (body.IsSpawned) bodyTransforms.Add(body.transform);
        }
        return bodyTransforms;
    }

    // Host: the body of that player or bot (see Team.IdOf).
    public static Transform BodyOf(ulong clientId)
    {
        var manager = NetworkManager.Singleton;
        return manager != null && manager.IsServer ? Team.BodyOf(clientId) : null;
    }

    public Checkpoint CurrentCheckpoint => checkpoints[Mathf.Clamp(TeamCheckpoint.Value, 0, checkpoints.Length - 1)];

    // ---------------- every client: visuals ----------------
    private void Update()
    {
        if (!IsSpawned) return;
        for (int i = 0; i < devices.Length; i++) if (devices[i] != null) devices[i].ShowActive(IsDeviceActive(i));
        for (int i = 0; i < devices.Length; i++) if (devices[i] is CoopPlate plate) plate.ShowStone(HasStone(i));
        for (int i = 0; i < sockets.Length; i++) if (sockets[i] != null) sockets[i].ShowFilled(IsSocketFilled(i));
        for (int i = 0; i < checkpoints.Length; i++) if (checkpoints[i] != null) checkpoints[i].ShowReached(i <= TeamCheckpoint.Value);
        if (gate != null)
        {
            float before = gateProgress;
            gateProgress = Mathf.MoveTowards(gateProgress, GateOpen ? 1 : 0, Time.deltaTime / 2.2f);
            if (before == 0 && gateProgress > 0) Sfx.Play(Sfx.Id.Clunk, gate.position, 1f);
            gate.position = gateClosed + gateOpenOffset * Mathf.SmoothStep(0, 1, gateProgress);
            if (gateProgress >= 1 && gate.gameObject.activeSelf) gate.gameObject.SetActive(false);
            // The level was reset: the gate is shut again, at once.
            else if (!GateOpen && !gate.gameObject.activeSelf)
            {
                gateProgress = 0;
                gate.position = gateClosed;
                gate.gameObject.SetActive(true);
            }
        }
        if (vaultDoor != null)
        {
            float before = vaultProgress;
            vaultProgress = Mathf.MoveTowards(vaultProgress, VaultOpen ? 1 : 0, Time.deltaTime / 2.2f);
            if (before == 0 && vaultProgress > 0) { Sfx.Play(Sfx.Id.Clunk, vaultDoor.position, 1f); Sfx.Play(Sfx.Id.Chime, vaultDoor.position, 1f); }
            vaultDoor.position = vaultClosed + vaultOpenOffset * Mathf.SmoothStep(0, 1, vaultProgress);
            if (vaultProgress >= 1 && vaultDoor.gameObject.activeSelf) vaultDoor.gameObject.SetActive(false);
            // The level was reset: the vault is shut again, at once.
            else if (!VaultOpen && !vaultDoor.gameObject.activeSelf)
            {
                vaultProgress = 0;
                vaultDoor.position = vaultClosed;
                vaultDoor.gameObject.SetActive(true);
            }
        }
        if (IsServer) ServerUpdate();
        GameHud.Status(Accusations.StatusLine(this));
    }

    // ---------------- server: rules ----------------
    private void ServerUpdate()
    {
        bodies.Clear();
        Team.ServerMembers(members);
        foreach (var member in members) bodies.Add(new KeyValuePair<ulong, Vector3>(Team.IdOf(member), member.transform.position));

        if (State.Value != GameState.Playing) return;
        byte count = (byte)Mathf.Clamp(bodies.Count, 1, 255);
        if (PlayerCount.Value != count) PlayerCount.Value = count;

        // For a moment after the level loads, bodies are still where they stood in the last scene.
        // Nothing they touch from there counts: no deaths, checkpoints, plates or finish.
        if (Time.time < graceUntil) return;

        // Fill the empty places with bots, or take bots out again as people join (Esc > Levels switches it off).
        BotCrew.ServerTick(this);
        if (botsWorkOnTheirOwn || BotsFreed()) BotPlanner.ServerTick(this);

        foreach (var body in bodies)
        {
            Vector3 p = body.Value;
            if (deathCooldown.TryGetValue(body.Key, out float until) && Time.time < until) continue;
            if (p.y - 1f < lavaSurfaceY + LavaTouch) { ServerKill(body.Key, p.y < voidY ? PlayerDeaths.Cause.Fall : PlayerDeaths.Cause.Lava); continue; }
            if (GameplayInput.IsGhost(body.Key) || Team.IsBot(body.Key)) continue;
            for (int i = TeamCheckpoint.Value + 1; i < checkpoints.Length; i++)
                if (checkpoints[i] != null && checkpoints[i].Contains(p)) { TeamCheckpoint.Value = i; break; }
        }

        uint bits = 0;
        for (int i = 0; i < devices.Length && i < 32; i++)
        {
            if (devices[i] == null) continue;
            devices[i].ServerTick(bodies);
            if (devices[i].ServerActive) bits |= 1u << i;
        }
        if (ActiveDevices.Value != bits) ActiveDevices.Value = bits;

        if (Time.time >= nextFragmentCheck) { nextFragmentCheck = Time.time + 0.5f; ReturnMissingFragments(); }

        if (finishArea != null && bodies.Count > 0 && (PossessionManager.Instance == null ||
            PossessionManager.Instance.Phase.Value == PossessionManager.PossessionPhase.None))
        {
            // Every person has to be on the pad. Bots don't.
            bool everyone = true, anyone = false;
            foreach (var body in bodies)
            {
                if (Team.IsBot(body.Key)) continue;
                anyone = true;
                if (!finishArea.bounds.Contains(body.Value)) { everyone = false; break; }
            }
            if (everyone && anyone) EndGame(GameState.Won);
        }
    }

    // Server: a player starts or stops holding a crank.
    public void ServerSetCrankHold(ulong clientId, int deviceIndex, bool hold)
    {
        if (!IsServer || State.Value != GameState.Playing || deviceIndex < 0 || deviceIndex >= devices.Length) return;
        if (devices[deviceIndex] is CoopCrank crank) crank.ServerSetHeld(clientId, hold);
    }

    // Server: a player tries to put the item they hold into a socket. Works only for the right item, from close by.
    public bool ServerTryInsertCube(ulong clientId, int socketIndex, HotbarInventory inventory)
    {
        if (!IsServer || State.Value != GameState.Playing || socketIndex < 0 || socketIndex >= sockets.Length || IsSocketFilled(socketIndex)) return false;
        var socket = sockets[socketIndex];
        var body = BodyOf(clientId);
        if (socket == null || body == null || inventory == null || inventory.SelectedItem != socket.requiredItem) return false;
        if (Vector3.Distance(body.position, socket.transform.position) > CubeSocket.UseRange + 1.5f) return false;
        inventory.Slots[inventory.SelectedSlot.Value] = HotbarItems.Empty;
        SocketsFilled.Value = (byte)(SocketsFilled.Value | (1 << socketIndex));
        return true;
    }

    // ---------------- weight stones ----------------
    // Each spot next to a pressure plate has a chance of a stone. Which spots is decided once per run of the
    // level, so a reset after a death puts the same stones back.
    private void ChooseWeightStones()
    {
        stoneStarts.Clear();
        if (weightStonePrefab == null) return;
        foreach (var spot in stoneSpawnPoints)
            if (spot != null && Random.value <= stoneSpawnChance)
                stoneStarts.Add(new Pose(spot.position, Quaternion.Euler(0, Random.Range(0f, 360f), 0)));
    }

    // Server: puts the weight stones in their starting spots.
    private void SpawnWeightStones()
    {
        if (weightStonePrefab == null) return;
        foreach (var start in stoneStarts)
        {
            var stone = Instantiate(weightStonePrefab, start.position, start.rotation);
            stone.NetworkObject.Spawn(true);
        }
    }

    // Server: a player puts the weight stone from their hand onto a plate.
    public bool ServerPlaceStone(ulong clientId, int deviceIndex, HotbarInventory inventory)
    {
        if (!IsServer || State.Value != GameState.Playing || deviceIndex < 0 || deviceIndex >= devices.Length || deviceIndex >= 32) return false;
        if (!(devices[deviceIndex] is CoopPlate plate) || HasStone(deviceIndex)) return false;
        var body = BodyOf(clientId);
        if (body == null || inventory == null || inventory.SelectedItem != HotbarItems.WeightStone || !plate.InStoneRange(body.position)) return false;
        inventory.Slots[inventory.SelectedSlot.Value] = HotbarItems.Empty;
        StonesOnPlates.Value |= 1u << deviceIndex;
        return true;
    }

    // Server: a player picks the weight stone back up off a plate.
    public bool ServerTakeStone(ulong clientId, int deviceIndex, HotbarInventory inventory)
    {
        if (!IsServer || State.Value != GameState.Playing || !HasStone(deviceIndex)) return false;
        if (!(devices[deviceIndex] is CoopPlate plate)) return false;
        var body = BodyOf(clientId);
        if (body == null || inventory == null || !plate.InStoneRange(body.position)) return false;
        if (!inventory.TryAddOnServer(HotbarItems.WeightStone)) return false;
        StonesOnPlates.Value &= ~(1u << deviceIndex);
        return true;
    }

    // The possessed body takes a key back out of the vault door (its AI asks through PlayerGameplay).
    public bool ServerPullKey(ulong clientId, int socketIndex, HotbarInventory inventory = null)
    {
        if (!IsServer || State.Value != GameState.Playing || socketIndex < 0 || socketIndex >= sockets.Length || !IsSocketFilled(socketIndex)) return false;
        var socket = sockets[socketIndex];
        var body = BodyOf(clientId);
        if (socket == null || socket.group != 1 || body == null || !GameplayInput.IsGhost(clientId) || VaultOpen) return false;
        if (Vector3.Distance(body.position, socket.transform.position) > CubeSocket.UseRange + 2f) return false;
        SocketsFilled.Value = (byte)(SocketsFilled.Value & ~(1 << socketIndex));
        ToastRpc(HotbarItems.Name(socket.requiredItem) + " was taken out of the door", 1);
        // It goes into the body's pockets: the team gets it back by freeing the player. With no room there,
        // it goes back to where it was found.
        if (inventory == null || !inventory.TryAddOnServer(socket.requiredItem))
        {
            quietFragmentReturnUntil = Time.time + 2f;
            nextFragmentCheck = Time.time;
        }
        return true;
    }

    // ---------------- key fragments ----------------
    // A fragment that is in nobody's hotbar, not lying anywhere and not in the vault goes back home.
    // (This covers a carrier disconnecting. A death resets the whole level, fragments included.)
    private void ReturnMissingFragments()
    {
        for (int k = 0; k < keyFragmentPrefabs.Length && k < keyFragmentHomes.Length; k++)
        {
            var prefab = keyFragmentPrefabs[k];
            if (prefab == null || keyFragmentHomes[k] == null) continue;
            byte item = prefab.itemId;
            if (FragmentAccountedFor(item)) continue;
            var fragment = Instantiate(prefab, keyFragmentHomes[k].position, Quaternion.identity);
            fragment.NetworkObject.Spawn(true);
            if (Time.time >= quietFragmentReturnUntil) ToastRpc(HotbarItems.Name(item) + " returned to where it was found", 1);
        }
    }

    // Is this key fragment either in its socket or in somebody's hotbar? If not, it is lost and must come back.
    private bool FragmentAccountedFor(byte item)
    {
        for (int i = 0; i < sockets.Length; i++)
            if (sockets[i] != null && sockets[i].requiredItem == item && IsSocketFilled(i)) return true;
        Team.ServerMembers(members);
        foreach (var member in members)
        {
            var inventory = member.GetComponent<HotbarInventory>();
            if (inventory == null || inventory.Slots == null) continue;
            foreach (byte slot in inventory.Slots) if (slot == item) return true;
        }
        foreach (var pickup in FindObjectsByType<CubePickup>())
            if (pickup.IsSpawned && pickup.itemId == item) return true;
        return false;
    }

    // ---------------- deaths and respawns ----------------
    public void ServerKill(ulong clientId, PlayerDeaths.Cause cause)
    {
        if (!IsServer || State.Value != GameState.Playing) return;
        var body = BodyOf(clientId);
        if (body == null) return;
        // A possessed body never dies: the AI must not lose a round by its own mistake. It is put back on the
        // last solid floor it stood on (or the checkpoint, if it has none yet). The same goes for a bot.
        bool possessed = GameplayInput.IsGhost(clientId);
        if (possessed || Team.IsBot(clientId))
        {
            deathCooldown[clientId] = Time.time + 1.5f;
            foreach (var device in devices) if (device != null) device.ServerForget(clientId);
            var checkpoint = CurrentCheckpoint;
            var gameplay = body.GetComponent<PlayerGameplay>();
            if (gameplay != null && checkpoint != null && checkpoint.spawn != null)
                gameplay.RescueOwnerRpc(checkpoint.SpawnFor(SlotOf(clientId)), checkpoint.spawn.rotation);
            // The team knocked it off: that frees its player, who gets the body back where it was put down.
            bool knocked = TeamDirector.KnockedOffByTeam(clientId);
            if (possessed && knocked && PossessionManager.Instance != null)
            {
                DeathFxRpc(body.position, ulong.MaxValue, (byte)cause);
                PossessionManager.Instance.PossessedBodyKnockedOut(clientId);
            }
            else if (!possessed) DeathFxRpc(body.position, ulong.MaxValue, (byte)cause);
            return;
        }
        Deaths.Value++;
        DeathFxRpc(body.position, clientId, (byte)cause);
        ServerResetLevel();
        TeamDirector.OnCourseTeamReset(clientId);
    }

    // Someone died: the level starts over. Everybody goes back to the start with empty hands, every
    // socket, gate and vault is as it was, every pickup (cubes, feathers, key fragments, weight stones) is back
    // where it began, and the clock restarts.
    // Only the count of deaths carries on.
    public void ServerResetLevel()
    {
        if (!IsServer) return;
        foreach (var device in devices) if (device != null) device.ServerReset();
        ActiveDevices.Value = 0;
        SocketsFilled.Value = 0;
        StonesOnPlates.Value = 0;
        TeamCheckpoint.Value = 0;
        botsFreed = false;
        ServerEmptyHotbars();
        // Cubes that were dropped go; the ones the level started with come back.
        foreach (var pickup in FindObjectsByType<CubePickup>())
            if (pickup.IsSpawned && !startingPickups.Contains(pickup)) pickup.NetworkObject.Despawn(true);
        foreach (var pickup in startingPickups)
            if (pickup != null && !pickup.IsSpawned) pickup.NetworkObject.Spawn();
        SpawnWeightStones();
        StartTime.Value = NetworkManager.ServerTime.Time;
        RespawnEveryone();
        BotCrew.ServerResetOrders();
    }

    // Host: that body has left the game (a bot taken out because a person joined).
    public void ServerForgetBody(ulong id)
    {
        foreach (var device in devices) if (device != null) device.ServerForget(id);
        deathCooldown.Remove(id);
    }

    // Server: takes every item out of every player's hotbar (used when the level starts over).
    private void ServerEmptyHotbars()
    {
        Team.ServerMembers(members);
        foreach (var member in members)
        {
            var inventory = member.GetComponent<HotbarInventory>();
            if (inventory == null || inventory.Slots == null) continue;
            for (int i = 0; i < inventory.Slots.Count; i++)
                if (inventory.Slots[i] != HotbarItems.Empty) inventory.Slots[i] = HotbarItems.Empty;
        }
    }

    // Which place in the team this player has (0 = first). Used to spread players out at a spawn point.
    private int SlotOf(ulong clientId)
    {
        Team.ServerMembers(members);
        for (int slot = 0; slot < members.Count; slot++)
            if (Team.IdOf(members[slot]) == clientId) return slot;
        return members.Count;
    }

    // Server: puts one player back at the team's checkpoint.
    public void Respawn(ulong clientId)
    {
        if (!IsServer) return;
        var checkpoint = CurrentCheckpoint;
        if (checkpoint == null || checkpoint.spawn == null) return;
        int slot = SlotOf(clientId);
        deathCooldown[clientId] = Time.time + 1.5f;
        var body = BodyOf(clientId);
        var gameplay = body != null ? body.GetComponent<PlayerGameplay>() : null;
        if (gameplay != null) gameplay.TeleportOwnerRpc(checkpoint.SpawnFor(slot), checkpoint.spawn.rotation);
    }

    // Everyone back to the team checkpoint (the level start, after a reset).
    public void RespawnEveryone()
    {
        if (!IsServer) return;
        Team.ServerMembers(members);
        var ids = new List<ulong>(members.Count);
        foreach (var member in members) ids.Add(Team.IdOf(member));
        foreach (ulong id in ids) Respawn(id);
    }

    // Everyone: shows the burn effect and plays the sound where somebody died.
    [Rpc(SendTo.ClientsAndHost)]
    private void DeathFxRpc(Vector3 position, ulong clientId, byte cause)
    {
        RuntimeArt.Burst(position + Vector3.down * 0.8f, new Color(1f, 0.45f, 0.1f), 50, 6f, 0.35f, 1.2f, 0.6f);
        RuntimeArt.Burst(position, new Color(0.15f, 0.12f, 0.12f), 25, 2.5f, 0.6f, 1.8f, -0.15f);
        Sfx.Play(Sfx.Id.Sizzle, position, 1f);
        if (clientId == ulong.MaxValue) return;      // the possessed body was knocked off: nobody died
        bool me = NetworkManager.LocalClientId == clientId;
        GameHud.Flash(new Color(1f, 0.25f, 0.05f, me ? 0.75f : 0.4f));
        GameHud.Toast(me ? "You fell" : NameOf(clientId) + " fell", 1);
    }

    // Everyone: someone made an accusation. `caught`: the accused really was possessed.
    [Rpc(SendTo.ClientsAndHost)]
    public void AccusationVerdictRpc(bool caught, ulong accuser, ulong accused)
    {
        string name = NameOf(accused), by = NameOf(accuser);
        int cooldown = Mathf.RoundToInt(Accusations.CooldownSeconds);
        if (caught)
        {
            GameHud.Big("CAUGHT!", UiKit.Accent, 2.5f);
            GameHud.Announce(by + " was right: " + name + " was possessed. The AI has been cast out.", 4f, 0);
            GameHud.Flash(new Color(0.4f, 1f, 0.7f, 0.35f));
            Sfx.Play2D(Sfx.Id.Fanfare, 0.6f);
        }
        else
        {
            GameHud.Big("WRONG", UiKit.Danger, 2.5f);
            GameHud.Announce(by + " accused " + name + ", who was innocent. Nobody can accuse for " + cooldown + " seconds.", 4f, 2);
            GameHud.Flash(new Color(1f, 0.2f, 0.15f, 0.35f));
            Sfx.Play2D(Sfx.Id.Error, 0.8f);
        }
    }

    // Everyone: shows a short message on screen.
    // Host: whether the bots now work on their own because the group in botsWorkOnTheirOwnAfterGroup is done.
    // Once the sockets are filled it stays on, even if a cube is pulled out again.
    private bool BotsFreed()
    {
        if (botsFreed) return true;
        int group = botsWorkOnTheirOwnAfterGroup;
        // The Foundry scene may have been built before this setting existed.
        if (group < 0 && gameObject.scene.name == "Foundry") group = 0;
        if (group < 0 || !GroupOpen(group)) return false;
        botsFreed = true;
        if (Team.Bots.Count > 0) ToastRpc("Your bots will now help on their own", 0);
        return true;
    }

    [Rpc(SendTo.ClientsAndHost)]
    public void ToastRpc(string text, byte style)
    {
        GameHud.Toast(text, style);
    }

    // The name to show for a player.
    public static string NameOf(ulong clientId)
    {
        foreach (var plate in FindObjectsByType<PlayerNameplate>())
            if (plate.IsSpawned && Team.IdOf(plate) == clientId) return plate.DisplayName;
        return Team.IsBot(clientId) ? "A bot" : "Player " + (clientId + 1);
    }

    // Plays a chime when the team reaches a new checkpoint.
    private void OnCheckpointChanged(int previous, int current)
    {
        if (current <= previous || current >= checkpoints.Length) return;
        var cp = checkpoints[current];
        if (cp != null) Sfx.Play(Sfx.Id.Chime, cp.transform.position, 1f);
    }

    // ---------------- win / game over ----------------
    private void EndGame(GameState result)
    {
        if (!IsServer || State.Value != GameState.Playing) return;
        FinishSeconds.Value = (float)(NetworkManager.ServerTime.Time - StartTime.Value);
        State.Value = result;
        foreach (var device in devices) if (device != null) device.ServerForgetAll();
        if (PossessionManager.Instance != null && PossessionManager.Instance.Phase.Value != PossessionManager.PossessionPhase.None)
            PossessionManager.Instance.EndPossession();
    }

    // When the level is won or lost, show the end screen.
    private void OnStateChanged(GameState previous, GameState current)
    {
        if (current == GameState.Playing) return;
        EndScreen.Show(current == GameState.Won, ElapsedSeconds, Deaths.Value);
    }

    // Host only: replay the level from the start.
    public void RestartLevel() => LoadScene(gameObject.scene.name);

    // Host only: leave this level for another scene (the next level, or the lobby).
    public void LoadScene(string sceneName)
    {
        if (!IsServer || restarting || string.IsNullOrEmpty(sceneName)) return;
        restarting = true;
        if (PossessionManager.Instance != null) PossessionManager.Instance.EndPossession();
        var status = NetworkManager.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
        if (status != SceneEventProgressStatus.Started) { restarting = false; Debug.LogError("Could not load " + sceneName + ": " + status); }
    }

    // Sets this level's fog and light colours.
    private void ApplyLevelAtmosphere()
    {
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = fogColor;
        RenderSettings.fogStartDistance = fogStart;
        RenderSettings.fogEndDistance = fogEnd;
    }
}
