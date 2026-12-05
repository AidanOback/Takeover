using System.Collections.Generic;
using Takeover.AI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// Makes the co-op devices (CoopPlate, CoopCrank) into something the possessed-body AI can operate
// and betray. One is added to every CoopDevice when a level loads; nothing in the scene needs setting up.
//
// A device keeps bridges up (any number of them). The AI plays along like a teammate: it takes a device
// while someone still needs what it holds up and it isn't up without that device. Bridges that need
// several devices at once count each of them. While letting go would drop a teammate, that is its
// critical moment: it lets go of the crank or walks off the plate.
//
// It runs on the machine of whoever owns the AI's body (the possessed player's, or the host's for a bot), so
// it only uses what every machine knows: where the bodies are, and which devices are active
// (Level1Course.ActiveDevices). "Me" is SabotageHook.Asker, the body that is asking.
// A bot that was told to wait at a device uses the same hook to stand on the plate or hold the crank.
public sealed class CoopDeviceHook : SabotageHook
{
    private const float PlateInset = 0.1f;      // the AI stands a little inside the plate's real edge
    private const float CrankReach = 1.9f;      // closer than the 2.6 m the server allows, like a person
    private const float EscapeMargin = 3f;      // someone this close to an end can still run off in time
    private const float LaneHalfWidth = 8f;     // a body further than this to the side of a bridge isn't using it
    private const float LevelBand = 6f;         // ...and neither is one this far above or below it

    // One bridge this device helps keep up.
    private sealed class Span
    {
        public CoopBridge bridge;
        public Vector3 start, axis;
        public float length;
        public bool nearEnd;        // the device is at the end players reach first
        public bool local;          // the device sits at the bridge (not off in another lane)
        public bool farDriver;      // another device at the far end can take over
    }

    private CoopDevice device;
    private CoopPlate plate;
    private CoopCrank crank;
    private readonly List<Span> spans = new List<Span>();
    private bool searched;
    private Vector3 standSpot;
    private bool hasStandSpot;
    private float lastOperate = -10f, nextSend, releasedAt = -10f;
    private bool aiHolding;
    private ulong holder = ulong.MaxValue;      // which AI body is holding the crank
    private PlayerGameplay holderGameplay;
    private float reachableAt = -10f;
    private bool reachable;
    private Vector3 reachableFrom;
    private static readonly List<PathStep> route = new List<PathStep>();
    private static readonly List<PlayerMovement> bodies = new List<PlayerMovement>();
    private static float bodiesAt = -1f;

    // Forgets the saved list of bodies when the game restarts in the editor.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { bodies.Clear(); bodiesAt = -1f; }

    // Asks to be told whenever a scene loads.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void WatchScenes()
    {
        SceneManager.sceneLoaded -= AddToScene;
        SceneManager.sceneLoaded += AddToScene;
    }

    // When a level loads, adds one of these to every plate and crank in it.
    private static void AddToScene(Scene scene, LoadSceneMode mode)
    {
        foreach (var found in FindObjectsByType<CoopDevice>(FindObjectsInactive.Include))
            if ((found is CoopPlate || found is CoopCrank) && found.GetComponent<CoopDeviceHook>() == null)
                found.gameObject.AddComponent<CoopDeviceHook>();
    }

    // Finds the device this sits on and whether it is a plate or a crank.
    private void Awake()
    {
        device = GetComponent<CoopDevice>();
        plate = device as CoopPlate;
        crank = device as CoopCrank;
    }

    private Level1Course Course => Level1Course.Instance;

    // True once the level is running and this device has at least one bridge to hold up.
    private bool Ready()
    {
        var course = Course;
        if (device == null || course == null || !course.IsSpawned || course.Finished) return false;
        if (!searched) Find(course);
        return spans.Count > 0;
    }

    // Looks up which bridges this device holds up and where each one starts and ends.
    private void Find(Level1Course course)
    {
        searched = true;
        foreach (var candidate in course.bridges)
        {
            if (candidate == null || !candidate.DrivenBy(device) || candidate.planks == null || candidate.planks.Length == 0) continue;
            var span = new Span { bridge = candidate, start = candidate.planks[0].transform.position };
            Vector3 run = candidate.planks[candidate.planks.Length - 1].transform.position - span.start;
            run.y = 0f;
            span.length = run.magnitude;
            span.axis = span.length > 0.01f ? run / span.length : Vector3.forward;
            float along = Along(span, transform.position);
            span.nearEnd = along < span.length * 0.5f;
            span.local = Lateral(span, transform.position) < LaneHalfWidth && Mathf.Abs(transform.position.y - span.start.y) < LevelBand &&
                         along > -14f && along < span.length + 14f;
            foreach (var other in candidate.drivers)
            {
                if (other == null || other == device) continue;
                float otherAlong = Along(span, other.transform.position);
                if (span.nearEnd ? otherAlong > span.length * 0.5f : otherAlong < span.length * 0.5f) span.farDriver = true;
            }
            spans.Add(span);
        }
    }

    // Distance along a bridge from its first plank (negative = not on it yet, beyond the length = across).
    private static float Along(Span span, Vector3 point) => Vector3.Dot(point - span.start, span.axis);

    // Distance to the side of a bridge's line.
    private static float Lateral(Span span, Vector3 point)
    {
        Vector3 offset = point - span.start;
        offset.y = 0f;
        return (offset - span.axis * Vector3.Dot(offset, span.axis)).magnitude;
    }

    // Every player body in the level. The list is rebuilt once per frame at most.
    private static List<PlayerMovement> Bodies()
    {
        if (Time.time != bodiesAt)
        {
            bodiesAt = Time.time;
            bodies.Clear();
            foreach (var body in FindObjectsByType<PlayerMovement>())
                if (body.IsSpawned) bodies.Add(body);
        }
        return bodies;
    }

    private static ulong LocalClient => Asker;

    private bool Active => Course.IsDeviceActive(device.index);

    // Enough other bodies are operating the device that it stays on without this machine's body.
    private bool HeldByOther(ulong me)
    {
        if (plate != null)
        {
            // A weight stone on it does the job.
            if (Course.HasStone(device.index)) return true;
            int others = 0;
            foreach (var body in Bodies())
                if (Team.IdOf(body) != me && plate.BodyOnPlate(body.transform.position)) others++;
            return others >= plate.Needed;
        }
        // Another AI on this machine has it.
        if (aiHolding && holder != me) return Active;
        // Its own release takes a moment to reach the server and come back.
        return Active && !aiHolding && Time.time - releasedAt > 1f;
    }

    // A teammate who still needs this bridge: in its lane and not across yet (or beyond a dead end, with the
    // way back still to come).
    private static bool SomeoneNeeds(Span span, ulong me)
    {
        float furthest = span.length + (span.bridge.returnTrip ? 40f : 1f);
        foreach (var body in Bodies())
        {
            if (Team.IdOf(body) == me) continue;
            Vector3 p = body.transform.position;
            if (Lateral(span, p) > LaneHalfWidth + 2f || Mathf.Abs(p.y - 1f - span.start.y) > LevelBand) continue;
            float along = Along(span, p);
            if (along > -80f && along < furthest) return true;
        }
        return false;
    }

    // Does somebody still need this bridge, and would it come down without this device?
    private bool SpanNeedsThis(Span span, ulong me)
    {
        if (span.bridge.UpWithout(device)) return false;
        // The device at the near end of its own bridge matters until the far end takes over: letting go before
        // then drops the bridge, and whoever is on this side (the AI's own body included) can't cross.
        if (span.local && span.nearEnd && span.farDriver) return true;
        return SomeoneNeeds(span, me);
    }

    // Standing here would switch off a bridge that is up (this device is one of its blockers).
    private bool WouldSwitchOffABridge()
    {
        foreach (var bridge in Course.bridges)
            if (bridge != null && bridge.BlockedBy(device) && bridge.ActiveDrivers() >= bridge.Needed) return true;
        return false;
    }

    public override bool Available
    {
        get
        {
            if (!isActiveAndEnabled || !Ready()) return false;
            ulong me = LocalClient;
            if (WouldSwitchOffABridge()) return false;
            // A crank someone else grabbed first.
            if (crank != null && HeldByOther(me)) return false;
            foreach (var span in spans)
                if (SpanNeedsThis(span, me)) return true;
            return false;
        }
    }

    public override bool TeamNeedsOperator => Available && !HeldByOther(LocalClient);

    // Can a body standing there walk and jump to this device right now? Asked of the AI's route map, which
    // knows which bridges are up.
    public override bool ReachableFrom(Vector3 feet)
    {
        if (!Ready()) return false;
        if (Time.time - reachableAt < 0.5f && (feet - reachableFrom).sqrMagnitude < 1f) return reachable;
        reachableAt = Time.time;
        reachableFrom = feet;
        var graph = PlatformGraph.Current;
        if (graph == null) return reachable = Mathf.Abs(feet.y - transform.position.y) < 4f;
        int from = graph.Nearest(feet), to = graph.Nearest(OperatePosition);
        return reachable = from >= 0 && to >= 0 && (from == to || AStar.FindPath(graph, from, to, route, 6000));
    }

    public override float OperateRadius => plate != null ? Mathf.Min(plate.size.x, plate.size.y) * 0.5f : CrankReach;

    public override Vector3 OperatePosition
    {
        get
        {
            if (plate != null || crank == null) return transform.position;
            if (!hasStandSpot) FindStandSpot();
            return standSpot;
        }
    }

    // A crank is a solid post: stand next to it, on the side facing the bridge when there is floor there.
    private void FindStandSpot()
    {
        hasStandSpot = true;
        standSpot = transform.position;
        Vector3 preferred = Ready() && spans.Count > 0 ? spans[0].start + spans[0].axis * (spans[0].length * 0.5f) - transform.position : Vector3.forward;
        preferred.y = 0f;
        if (preferred.sqrMagnitude < 0.01f) preferred = Vector3.forward;
        preferred.Normalize();
        float best = float.MinValue;
        for (int k = 0; k < 12; k++)
        {
            Vector3 direction = Quaternion.Euler(0f, k * 30f, 0f) * preferred;
            Vector3 spot = transform.position + direction * 1.3f;
            if (!Floor(spot)) continue;
            // Room around it, so the AI isn't standing on a ledge.
            int room = 0;
            for (int j = 0; j < 4; j++)
                if (Floor(spot + Quaternion.Euler(0f, j * 90f, 0f) * Vector3.forward * 0.9f)) room++;
            float score = room * 2f + Vector3.Dot(direction, preferred);
            if (score > best) { best = score; standSpot = spot; }
        }
    }

    // Is there normal floor at this spot (not a device, not a kill zone) at about the plate's height?
    private bool Floor(Vector3 spot)
    {
        if (!Physics.Raycast(spot + Vector3.up * 0.8f, Vector3.down, out var hit, 1.2f, ~0, QueryTriggerInteraction.Ignore)) return false;
        return hit.collider.GetComponentInParent<CoopDevice>() == null && !KillZone.IsKillCollider(hit.collider) &&
               Mathf.Abs(hit.point.y - transform.position.y) < 0.3f;
    }

    // Is a body at this spot holding the device? On the plate for a plate, close enough for a crank.
    public override bool Covers(Vector3 feet)
    {
        if (plate != null)
        {
            Vector3 local = feet - transform.position;
            return Mathf.Abs(local.x) <= plate.size.x * 0.5f - PlateInset && Mathf.Abs(local.z) <= plate.size.y * 0.5f - PlateInset &&
                   local.y > -0.4f && local.y < 0.8f;
        }
        Vector3 flat = feet - transform.position;
        float vertical = Mathf.Abs(flat.y);
        flat.y = 0f;
        return flat.magnitude <= CrankReach && vertical < 1.5f;
    }

    // Cranks need an explicit hold; the server keeps it while the body stays in range.
    public override void Operate(ulong aiClientId)
    {
        if (crank != null && aiHolding && holder != aiClientId) return;    // another AI's hands are on it
        lastOperate = Time.time;
        if (crank == null || Time.time < nextSend) return;
        nextSend = Time.time + 0.5f;
        aiHolding = true;
        holder = aiClientId;
        holderGameplay = AskerGameplay;
        SendCrank(true);
    }

    // Every frame: if the AI has stopped holding, let go of the crank.
    private void Update()
    {
        // The AI stopped holding (it left, or the possession ended): let go of the crank.
        if (aiHolding && Time.time - lastOperate > 0.6f) LetGo();
    }

    // Stops holding. Remembers when, so the AI does not grab it again at once.
    private void LetGo()
    {
        aiHolding = false;
        releasedAt = Time.time;
        nextSend = Time.time + 1f;
        if (crank != null) SendCrank(false);
    }

    // Tells the host that the AI's body grabs or lets go of the crank.
    private void SendCrank(bool hold)
    {
        if (holderGameplay != null && holderGameplay.IsSpawned) holderGameplay.AISetCrankHold(device.index, hold);
        if (!hold) { holder = ulong.MaxValue; holderGameplay = null; }
    }

    // How likely letting go right now drops a teammate.
    public override float DangerIfReleased(ulong aiClientId)
    {
        if (!Ready()) return 0f;
        // A teammate sharing the plate keeps it down without the AI.
        if (plate != null && HeldByOther(aiClientId)) return 0f;
        float danger = 0f;
        foreach (var span in spans)
        {
            if (!span.bridge.IsUp || span.bridge.UpWithout(device)) continue;
            foreach (var body in Bodies())
            {
                // (Dropping a bot gains nothing: it is only put back on the floor.)
                if (Team.IdOf(body) == aiClientId || Team.IsBot(body) || !span.bridge.Contains(body.transform.position)) continue;
                float along = Along(span, body.transform.position);
                bool stranded = along > EscapeMargin && along < span.length - EscapeMargin;
                danger = Mathf.Max(danger, stranded ? 1f : 0.45f);
            }
        }
        return danger;
    }

    // Plates: walk off. Cranks: let go.
    public override bool ReleasedByWalkingAway => plate != null;
    // The AI's dirty trick with this device: it lets go.
    public override void Sabotage(ulong aiClientId) { if (holder == aiClientId || !aiHolding) LetGo(); }
}
