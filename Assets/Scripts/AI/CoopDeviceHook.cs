using System.Collections.Generic;
using Takeover.AI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// Makes the co-op devices (CoopPlate, CoopCrank) into something the possessed-body AI can operate
// and betray. One is added to every CoopDevice when a level loads; nothing in the scene needs setting up.
//
// A device can keep bridges up (any number of them), or be one of a lock's sources (CoopLatch):
//   - Bridges. The AI plays along like a teammate: it takes a device while someone still needs what it
//     holds up and it isn't up without that device. Bridges that need several devices at once count each
//     of them. While letting go would drop a teammate, that is its critical moment: it lets go of the
//     crank or walks off the plate.
//   - Locks. It holds a free plate while the lock charges, sneaks steps off when nobody is looking, and
//     steps off openly just before the lock would open.
//
// It runs on the possessed player's machine, so it only uses what every machine knows: where the bodies
// are, and which devices are active (Level1Course.ActiveDevices).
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
    private CoopLatch latch;
    private bool searched;
    private Vector3 standSpot;
    private bool hasStandSpot;
    private float lastOperate = -10f, nextSend, releasedAt = -10f;
    private bool aiHolding;
    private float reachableAt = -10f;
    private bool reachable;
    private Vector3 reachableFrom;
    private static readonly List<PathStep> route = new List<PathStep>();
    private static readonly List<PlayerMovement> bodies = new List<PlayerMovement>();
    private static float bodiesAt = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { bodies.Clear(); bodiesAt = -1f; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void WatchScenes()
    {
        SceneManager.sceneLoaded -= AddToScene;
        SceneManager.sceneLoaded += AddToScene;
    }

    private static void AddToScene(Scene scene, LoadSceneMode mode)
    {
        foreach (var found in FindObjectsByType<CoopDevice>(FindObjectsInactive.Include))
            if ((found is CoopPlate || found is CoopCrank) && found.GetComponent<CoopDeviceHook>() == null)
                found.gameObject.AddComponent<CoopDeviceHook>();
    }

    private void Awake()
    {
        device = GetComponent<CoopDevice>();
        plate = device as CoopPlate;
        crank = device as CoopCrank;
    }

    private Level1Course Course => Level1Course.Instance;

    private bool Ready()
    {
        var course = Course;
        if (device == null || course == null || !course.IsSpawned || course.Finished) return false;
        if (!searched) Find(course);
        return spans.Count > 0 || latch != null;
    }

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
        foreach (var other in course.devices)
            if (other is CoopLatch candidate && candidate.HasSource(device)) { latch = candidate; break; }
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

    private static ulong LocalClient => NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

    private bool Active => Course.IsDeviceActive(device.index);

    // Enough other bodies are operating the device that it stays on without this machine's body.
    private bool HeldByOther(ulong me)
    {
        if (plate != null)
        {
            int others = 0;
            foreach (var body in Bodies())
                if (body.OwnerClientId != me && plate.BodyOnPlate(body.transform.position)) others++;
            return others >= plate.Needed;
        }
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
            if (body.OwnerClientId == me) continue;
            Vector3 p = body.transform.position;
            if (Lateral(span, p) > LaneHalfWidth + 2f || Mathf.Abs(p.y - 1f - span.start.y) > LevelBand) continue;
            float along = Along(span, p);
            if (along > -80f && along < furthest) return true;
        }
        return false;
    }

    private bool SpanNeedsThis(Span span, ulong me)
    {
        if (span.bridge.UpWithout(device)) return false;
        // The device at the near end of its own bridge matters until the far end takes over: letting go before
        // then drops the bridge, and whoever is on this side (the AI's own body included) can't cross.
        if (span.local && span.nearEnd && span.farDriver) return true;
        return SomeoneNeeds(span, me);
    }

    // The lock is still charging and the team is at it.
    private bool LatchNeedsThis(ulong me)
    {
        if (latch == null || latch.Locked) return false;
        foreach (var body in Bodies())
            if (body.OwnerClientId != me && (body.transform.position - latch.transform.position).sqrMagnitude < 40f * 40f) return true;
        return false;
    }

    public override bool Available
    {
        get
        {
            if (!isActiveAndEnabled || !Ready()) return false;
            ulong me = LocalClient;
            // A crank someone else grabbed first.
            if (crank != null && HeldByOther(me)) return false;
            foreach (var span in spans)
                if (SpanNeedsThis(span, me)) return true;
            return LatchNeedsThis(me);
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

    private bool Floor(Vector3 spot)
    {
        if (!Physics.Raycast(spot + Vector3.up * 0.8f, Vector3.down, out var hit, 1.2f, ~0, QueryTriggerInteraction.Ignore)) return false;
        return hit.collider.GetComponentInParent<CoopDevice>() == null && !KillZone.IsKillCollider(hit.collider) &&
               Mathf.Abs(hit.point.y - transform.position.y) < 0.3f;
    }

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
        lastOperate = Time.time;
        if (crank == null || Time.time < nextSend) return;
        nextSend = Time.time + 0.5f;
        aiHolding = true;
        SendCrank(true);
    }

    private void Update()
    {
        // The AI stopped holding (it left, or the possession ended): let go of the crank.
        if (aiHolding && Time.time - lastOperate > 0.6f) LetGo();
    }

    private void LetGo()
    {
        aiHolding = false;
        releasedAt = Time.time;
        nextSend = Time.time + 1f;
        if (crank != null) SendCrank(false);
    }

    private void SendCrank(bool hold)
    {
        var manager = NetworkManager.Singleton;
        var body = manager != null && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
        var gameplay = body != null ? body.GetComponent<PlayerGameplay>() : null;
        if (gameplay != null) gameplay.AISetCrankHold(device.index, hold);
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
                if (body.OwnerClientId == aiClientId || !span.bridge.Contains(body.transform.position)) continue;
                float along = Along(span, body.transform.position);
                bool stranded = along > EscapeMargin && along < span.length - EscapeMargin;
                danger = Mathf.Max(danger, stranded ? 1f : 0.45f);
            }
        }
        return danger;
    }

    // A lock: stepping off only costs the team while it is charging, and more the fuller it is.
    private float LatchValue => latch != null && latch.Charging ? latch.Charge : 0f;

    public override float QuietSabotageValue(ulong aiClientId) => plate != null ? LatchValue : 0f;

    public override bool IsCriticalMoment(ulong aiClientId, float aggression) =>
        base.IsCriticalMoment(aiClientId, aggression) || (plate != null && LatchValue >= Mathf.Lerp(0.92f, 0.75f, aggression));

    // Plates: walk off. Cranks: let go.
    public override bool ReleasedByWalkingAway => plate != null;
    // Nobody dies when a lock loses its charge, so the AI comes back as if it slipped.
    public override bool ReturnAfterRelease => latch != null && LatchValue > 0f && DangerIfReleased(LocalClient) <= 0f;
    public override void Sabotage(ulong aiClientId) => LetGo();
}
