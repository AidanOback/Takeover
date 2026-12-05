using System.Collections.Generic;
using Takeover.AI;
using Unity.Netcode;
using UnityEngine;

// Host only: gives the bots their jobs, so that nobody has to tell them. (See "Bots" in Documentation/AI.md.)
//
// Twice a second it works out what the team needs up next (a bridge, a flight of stairs, a row of stepping
// stones), and sends bots to the plates and cranks that keep it up: each bot to the one it can walk to
// soonest. What the team needs, most pressing first:
//   1. the one job they have started on, and they stay on it until it is done (a person may have gone to
//      fetch something). It only changes when a person walks right up to another one, or steps on it;
//   2. whatever else a person is walking up to;
//   3. anything else a person could walk to from where they are that still has to be done: stairs with a key
//      at the top, or the next bridge nobody has crossed yet.
// So at the start of a level they go to work straight away. With nothing to hold, a bot follows its player.
//
// With too few bots to finish a job, one plate is left for the people: the one nearest the weight stone.
//
// It only hands out the jobs. Getting there, standing on the plate and holding the crank are the bot's own
// work (PossessedBodyAI.ServerAutoHold), and so is being put there when there is no way to walk.
//
// A bot that a player told to wait is left alone, and what it holds counts as held, like a person or a stone.
public static class BotPlanner
{
    private const float Ahead = 12f;            // a person this close to the first plank wants the bridge
    private const float LaneHalfWidth = 6f;     // ...if they are in front of it, not off to one side
    private const float Beyond = 40f;           // a dead end: wanted while someone still has to come back over it
    private const float BotGrace = 4f;          // how long a bridge is kept up for a bot after the people are off it
    private const float NoWay = 500f;           // added to the cost of a device a bot can't walk to
    private const float ItemReach = 7f;         // a key this close to a bridge's far end is what the bridge is for
    private const float Commit = 3f;            // a person this close to another bridge's first plank has changed their mind
    private const float Nearby = 40f;           // work that is further than this from every person can wait
    private const float FocusSeconds = 90f;     // how long the bridge a person last walked up to is kept in mind

    // One bridge the team has to get across, and what the planner knows about it.
    private sealed class Lane
    {
        public CoopBridge bridge;
        public Vector3 start, axis;
        public float length, lowY, highY;
        public float togo;          // how far the nearest person has to go to reach it (float.MaxValue: nobody wants it)
        public bool inUse;          // somebody is standing on it
        public float peopleAt = -99f;   // when a person last wanted it or stood on it
        public int index;
        public Vector3 end;
        public bool forKey;         // there is, or was, a key at its far end: it is done when the key is taken
        public bool keyThere;
        public bool passed;         // a person has been across it since the level (re)started
        public bool reachable;      // a person can walk to its first plank right now
        public float reachableAt = -99f;
        public CoopDevice spare;    // with too few bots: the device left for the people (and their weight stone)
        public bool served;         // bots were sent for it last time
    }

    // A walking distance worked out earlier, kept for a short while so it is not worked out again every time.
    private struct Cost { public float at, value; public Vector3 from; }

    private static readonly List<Lane> lanes = new List<Lane>();
    private static readonly List<Lane> wanted = new List<Lane>();
    private static readonly List<Lane> plan = new List<Lane>();
    private static readonly List<Vector3> items = new List<Vector3>();      // keys lying about
    private static int progress;        // the furthest bridge a person has crossed
    private static readonly List<Vector3> stones = new List<Vector3>();     // weight stones: lying about, or carried
    private static Lane focus;
    private static float focusAt;
    private static int deathsSeen = -1;
    private static readonly List<NetworkObject> members = new List<NetworkObject>();
    private static readonly List<Vector3> people = new List<Vector3>();
    private static readonly List<PossessedBodyAI> crew = new List<PossessedBodyAI>();
    private static readonly HashSet<PossessedBodyAI> taken = new HashSet<PossessedBodyAI>();
    private static readonly Dictionary<PossessedBodyAI, CoopDevice> jobs = new Dictionary<PossessedBodyAI, CoopDevice>();
    private static readonly List<PossessedBodyAI> pickedBots = new List<PossessedBodyAI>();
    private static readonly List<CoopDevice> pickedDevices = new List<CoopDevice>();
    private static readonly List<CoopDevice> options = new List<CoopDevice>();
    private static readonly List<CoopDevice> open = new List<CoopDevice>();
    private static readonly List<CoopDevice> off = new List<CoopDevice>();      // these would switch off a bridge already dealt with
    private static readonly List<ulong> holders = new List<ulong>();
    private static readonly List<PathStep> route = new List<PathStep>();
    private static readonly List<PossessedBodyAI> counted = new List<PossessedBodyAI>();
    private static readonly Dictionary<long, Cost> costs = new Dictionary<long, Cost>();
    private static Level1Course builtFor;
    private static float nextPlan;

    // Forgets everything when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        lanes.Clear(); wanted.Clear(); members.Clear(); people.Clear(); crew.Clear(); taken.Clear(); jobs.Clear();
        pickedBots.Clear(); pickedDevices.Clear(); options.Clear(); off.Clear(); costs.Clear();
        plan.Clear(); items.Clear(); stones.Clear(); open.Clear();
        builtFor = null; nextPlan = 0f; focus = null; deathsSeen = -1;
    }

    // Host, a few times a second: look at the level and give each bot a job.
    public static void ServerTick(Level1Course course)
    {
        if (Time.time < nextPlan) return;
        nextPlan = Time.time + 0.4f;
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsServer || course == null || !course.IsSpawned) return;
        if (builtFor != course) Build(course);

        crew.Clear();
        foreach (var bot in Team.Bots)
            if (bot != null && bot.TakesJobs) crew.Add(bot);
        if (crew.Count == 0) return;
        Team.ServerMembers(members);
        people.Clear();
        foreach (var member in members)
            if (!Team.IsBot(member)) people.Add(member.transform.position);

        // Where the keys, cubes and weight stones are.
        items.Clear();
        stones.Clear();
        foreach (var pickup in Object.FindObjectsByType<CubePickup>())
        {
            if (pickup == null || !pickup.IsSpawned) continue;
            if (pickup.itemId == HotbarItems.WeightStone) stones.Add(pickup.transform.position);
            else if (HotbarItems.IsKeyFragment(pickup.itemId)) items.Add(pickup.transform.position);
        }
        foreach (var member in members)
        {
            var inventory = member.GetComponent<HotbarInventory>();
            if (inventory == null || inventory.Slots == null) continue;
            foreach (byte slot in inventory.Slots)
                if (slot == HotbarItems.WeightStone) { stones.Add(member.transform.position); break; }
        }
        // The level started over: nothing has been crossed yet.
        if (course.Deaths.Value != deathsSeen)
        {
            deathsSeen = course.Deaths.Value;
            focus = null;
            foreach (var lane in lanes) { lane.passed = false; lane.spare = null; }
        }

        // What do the people want up, and what is somebody standing on?
        wanted.Clear();
        progress = -1;
        foreach (var lane in lanes)
        {
            foreach (var person in people)
                if (Across(lane, person)) lane.passed = true;
            if (lane.passed) progress = lane.index;
            lane.keyThere = false;
            foreach (var item in items)
            {
                Vector3 offset = item - lane.end;
                float beyond = Vector3.Dot(new Vector3(offset.x, 0f, offset.z), lane.axis);
                if (Mathf.Abs(offset.y) < 3f && beyond > -1.5f && new Vector2(offset.x, offset.z).magnitude <= ItemReach) lane.keyThere = true;
            }
            if (lane.keyThere) lane.forKey = true;
            bool personOn = false, botOn = false;
            foreach (var member in members)
            {
                if (!lane.bridge.Contains(member.transform.position)) continue;
                if (Team.IsBot(member)) botOn = true; else personOn = true;
            }
            lane.togo = float.MaxValue;
            foreach (var person in people) lane.togo = Mathf.Min(lane.togo, Togo(lane, person));
            // Stairs whose key is already taken: walking past their foot is not asking for them.
            if (lane.forKey && lane.togo > 1f && lane.togo < float.MaxValue && Done(lane)) lane.togo = float.MaxValue;
            if (personOn || lane.togo < float.MaxValue) lane.peopleAt = Time.time;
            // A bot that is still crossing behind its player gets a few seconds to finish. One that stays on it
            // doesn't keep the others at their plates for ever: it is dropped, put back, and catches up later.
            lane.inUse = personOn || (botOn && Time.time - lane.peopleAt < BotGrace);
            if (lane.togo < float.MaxValue)
            {
                // Stay with the one already being held up when two are about as near.
                if (lane.served) lane.togo -= 2f;
                wanted.Add(lane);
            }
            lane.served = false;
        }
        wanted.Sort((a, b) => a.togo != b.togo ? a.togo.CompareTo(b.togo) : a.index.CompareTo(b.index));

        // The plan: the job in hand, then what else people are at, then whatever else they could get on with.
        // The job in hand is kept while it is still to do, however the people wander about (to fetch a weight
        // stone, say), so the bots don't shuffle from plate to plate. Walking right up to another one changes it.
        bool stale = focus != null && !wanted.Contains(focus) && (!Open(focus) || Time.time - focusAt > FocusSeconds);
        if (stale) focus = null;
        if (wanted.Count > 0 && (focus == null || wanted[0].togo < Commit)) focus = wanted[0];
        if (focus == null)
            foreach (var lane in lanes)
                if (Open(lane) && WithinReach(lane)) { focus = lane; focusAt = Time.time; break; }
        if (focus != null && wanted.Contains(focus)) focusAt = Time.time;
        plan.Clear();
        if (focus != null) plan.Add(focus);
        foreach (var lane in wanted)
            if (lane != focus) plan.Add(lane);
        foreach (var lane in lanes)
            if (!plan.Contains(lane) && Open(lane) && WithinReach(lane)) plan.Add(lane);

        jobs.Clear();
        taken.Clear();
        off.Clear();
        for (int i = 0; i < plan.Count; i++) Serve(plan[i], i == 0);

        foreach (var bot in crew)
        {
            jobs.TryGetValue(bot, out var device);
            // Somebody is still standing on what it holds up: it stays until they are off, whatever comes next.
            var current = bot.AutoDevice;
            if (current != null && current != device && KeepsSomeoneUp(current)) device = current;
            bot.ServerAutoHold(device);
        }
    }

    // Reads the level once: every bridge becomes a lane, with the devices that hold it up.
    private static void Build(Level1Course course)
    {
        builtFor = course;
        lanes.Clear();
        costs.Clear();
        foreach (var bridge in course.bridges)
        {
            if (bridge == null || bridge.drivers == null || bridge.planks == null || bridge.planks.Length == 0) continue;
            var lane = new Lane { bridge = bridge, start = bridge.planks[0].transform.position };
            Vector3 end = bridge.planks[bridge.planks.Length - 1].transform.position;
            Vector3 run = end - lane.start;
            run.y = 0f;
            lane.length = run.magnitude;
            lane.axis = lane.length > 0.01f ? run / lane.length : Vector3.forward;
            lane.lowY = Mathf.Min(lane.start.y, end.y);
            lane.highY = Mathf.Max(lane.start.y, end.y);
            lane.index = lanes.Count;
            lane.end = end;
            lanes.Add(lane);
        }
        focus = null;
        deathsSeen = course.Deaths.Value;
    }

    // Is its job done? Stairs to a key: the key is gone from up there. A bridge on the way: someone has crossed.
    private static bool Done(Lane lane) => lane.forKey ? !lane.keyThere : lane.passed;

    // Still to do, and not behind the team: a bridge that people got past some other way is left alone.
    private static bool Open(Lane lane) => !Done(lane) && (lane.forKey || lane.index > progress);

    // That person is over it: past the last plank, at the height it ends at.
    private static bool Across(Lane lane, Vector3 body)
    {
        Vector3 offset = body - lane.start;
        float feet = body.y - LevelRules.PivotHeight;
        offset.y = 0f;
        float along = Vector3.Dot(offset, lane.axis);
        float lateral = (offset - lane.axis * along).magnitude;
        return along > lane.length + 1f && along < lane.length + 14f && lateral < LaneHalfWidth && Mathf.Abs(feet - lane.end.y) < 2.5f;
    }

    // Can a person walk to its first plank from where they are, and is it not far off? (So the bots don't run
    // off to a room the team hasn't reached.)
    private static bool WithinReach(Lane lane)
    {
        if (Time.time - lane.reachableAt < 1f) return lane.reachable;
        lane.reachableAt = Time.time;
        lane.reachable = false;
        var graph = PlatformGraph.Current;
        int to = graph != null ? graph.Nearest(lane.start - lane.axis * 1.5f, 4f) : -1;
        foreach (var person in people)
        {
            if (Vector3.Distance(person, lane.start) > Nearby) continue;
            if (graph == null) { lane.reachable = true; break; }
            int from = graph.Nearest(person - Vector3.up * LevelRules.PivotHeight);
            if (from < 0 || to < 0) continue;
            if (from == to || AStar.FindPath(graph, from, to, route, 6000)) { lane.reachable = true; break; }
        }
        return lane.reachable;
    }

    // How far that person still has to walk to set foot on the bridge. 0 while they are on it.
    // float.MaxValue when they are not heading for it: off to the side, on another floor, or already across.
    private static float Togo(Lane lane, Vector3 body)
    {
        Vector3 offset = body - lane.start;
        float feet = body.y - LevelRules.PivotHeight;
        offset.y = 0f;
        float along = Vector3.Dot(offset, lane.axis);
        float lateral = (offset - lane.axis * along).magnitude;
        if (lateral > LaneHalfWidth) return float.MaxValue;
        if (along < 0f)
            return along < -Ahead || Mathf.Abs(feet - lane.start.y) > 1.8f ? float.MaxValue : -along + lateral;
        if (along <= lane.length + 1f)
            return feet < lane.lowY - 1.5f || feet > lane.highY + 2.5f ? float.MaxValue : 0f;
        return lane.bridge.returnTrip && along < lane.length + Beyond ? 1f : float.MaxValue;
    }

    // Is this device holding up a bridge that somebody is on right now?
    private static bool KeepsSomeoneUp(CoopDevice device)
    {
        foreach (var lane in lanes)
            if (lane.inUse && lane.bridge.DrivenBy(device)) return true;
        return false;
    }

    // Send bots to the devices this bridge still needs: the cheapest devices first, until it has enough.
    // With too few bots left to finish it they still go: for the job in hand (`first`) the people can see what
    // is missing and do that part themselves, and for a later one the bots are that much ahead when its turn comes.
    private static void Serve(Lane lane, bool first)
    {
        var bridge = lane.bridge;
        int need = bridge.Needed, have = 0;
        options.Clear();
        foreach (var device in bridge.drivers)
        {
            if (device == null) continue;
            if (Missing(device) == 0) have++;       // people, a stone or a bot under orders have it (counted once per listing)
            else if (!options.Contains(device) && !off.Contains(device) && (device is CoopPlate || device is CoopCrank) &&
                     device.GetComponent<CoopDeviceHook>() != null) options.Add(device);
        }
        if (bridge.blockers != null)
            foreach (var blocker in bridge.blockers)
                if (blocker != null && !off.Contains(blocker)) off.Add(blocker);
        if (have >= need) return;

        open.Clear();
        open.AddRange(options);
        int held = have;
        have = Pick(bridge, need, held);
        // Too few bots to finish it: the people have to do one themselves (stand there, or put the weight stone
        // down). Leave them the device that is handiest for that, and always the same one.
        if (first && have < need && open.Count > 1)
        {
            foreach (var bot in pickedBots) taken.Remove(bot);
            options.Clear();
            options.AddRange(open);
            lane.spare = Handiest(lane.spare);
            if (lane.spare != null) options.Remove(lane.spare);
            have = Pick(bridge, need, held);
        }
        else lane.spare = null;
        for (int i = 0; i < pickedBots.Count; i++) jobs[pickedBots[i]] = pickedDevices[i];
        lane.served = pickedBots.Count > 0;
    }

    // Picks bots for the cheapest of `options` until the bridge has enough. Returns how many it then has.
    private static int Pick(CoopBridge bridge, int need, int have)
    {
        pickedBots.Clear();
        pickedDevices.Clear();
        while (have < need && options.Count > 0)
        {
            CoopDevice best = null;
            float bestCost = float.MaxValue;
            foreach (var device in options)
            {
                float cost = Cheapest(device, Missing(device), false);
                if (cost == float.MaxValue) continue;
                cost /= Weight(bridge, device);
                if (cost < bestCost) { bestCost = cost; best = device; }
            }
            if (best == null) break;
            Cheapest(best, Missing(best), true);
            have += Weight(bridge, best);
            options.Remove(best);
        }
        return have;
    }

    // Of the devices still open, the one nearest to a weight stone (lying there, or in someone's hands), or to a
    // person when there is no stone. It keeps the one it chose before unless another is clearly nearer.
    private static CoopDevice Handiest(CoopDevice before)
    {
        var from = stones.Count > 0 ? stones : people;
        CoopDevice best = null;
        float bestDistance = float.MaxValue, beforeDistance = float.MaxValue;
        foreach (var device in options)
        {
            float distance = float.MaxValue;
            foreach (var point in from) distance = Mathf.Min(distance, Vector3.Distance(point, device.transform.position));
            if (device == before) beforeDistance = distance;
            if (distance < bestDistance) { bestDistance = distance; best = device; }
        }
        return beforeDistance < bestDistance + 6f ? before : best;
    }

    // How many more bodies the device needs from the bots: what people, a stone and bots under orders give is
    // taken off first.
    private static int Missing(CoopDevice device)
    {
        device.GetHolders(holders);
        int solid = 0;
        foreach (ulong id in holders)
            if (!OnTheCrew(id)) solid++;
        if (device is CoopPlate plate) return Mathf.Max(0, plate.Needed - solid);
        return solid > 0 ? 0 : 1;
    }

    // Is this id one of the bots the planner may give jobs to?
    private static bool OnTheCrew(ulong id)
    {
        if (!Team.IsBot(id)) return false;
        foreach (var bot in crew)
            if (Team.IdOf(bot) == id) return true;
        return false;
    }

    // A device listed twice among a bridge's drivers counts for two.
    private static int Weight(CoopBridge bridge, CoopDevice device)
    {
        int weight = 0;
        foreach (var driver in bridge.drivers) if (driver == device) weight++;
        return Mathf.Max(1, weight);
    }

    // What it costs to put `bodies` free bots on that device (the nearest ones), or float.MaxValue with too few
    // bots left. With `take`, those bots are picked for it.
    private static float Cheapest(CoopDevice device, int bodies, bool take)
    {
        var hook = device.GetComponent<CoopDeviceHook>();
        Vector3 spot = hook != null ? hook.OperatePosition : device.transform.position;
        float total = 0f;
        int found = 0;
        // (Never more than a few bots: pick the nearest, then the next nearest.)
        counted.Clear();
        while (found < bodies)
        {
            PossessedBodyAI best = null;
            float bestCost = float.MaxValue;
            foreach (var bot in crew)
            {
                if (taken.Contains(bot) || counted.Contains(bot)) continue;
                float cost = bot.AutoDevice == device ? 0f : WalkCost(bot, device, spot);
                if (cost < bestCost) { bestCost = cost; best = bot; }
            }
            if (best == null) return float.MaxValue;
            total += bestCost;
            found++;
            if (take)
            {
                taken.Add(best);
                pickedBots.Add(best);
                pickedDevices.Add(device);
            }
            else counted.Add(best);
        }
        return total;
    }

    // How far the bot has to walk to get there, over the map the AI uses (which knows which bridges are up).
    private static float WalkCost(PossessedBodyAI bot, CoopDevice device, Vector3 spot)
    {
        Vector3 feet = bot.Feet;
        long key = (long)bot.NetworkObjectId * 1024 + device.index;
        if (costs.TryGetValue(key, out var known) && Time.time - known.at < 1.2f && (known.from - feet).sqrMagnitude < 2.25f) return known.value;
        float straight = Vector3.Distance(feet, spot);
        float value = straight;
        var graph = PlatformGraph.Current;
        if (graph != null)
        {
            int from = graph.Nearest(feet), to = graph.Nearest(spot);
            if (from < 0 || to < 0) value = NoWay + straight;
            else if (from != to)
            {
                if (!AStar.FindPath(graph, from, to, route, 6000)) value = NoWay + straight;
                else
                {
                    value = 0f;
                    Vector3 last = feet;
                    foreach (var step in route)
                    {
                        Vector3 next = graph.nodes[step.node].position;
                        value += Vector3.Distance(last, next);
                        last = next;
                    }
                }
            }
        }
        costs[key] = new Cost { at = Time.time, value = value, from = feet };
        return value;
    }
}
