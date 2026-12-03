using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// Makes Derek's co-op devices (CoopPlate, CoopCrank) into something the possessed-body AI can
// operate and betray. One is added to every CoopDevice when a level loads; nothing in the scene
// needs setting up.
//
// Every bridge has a device at each end. The AI plays along like a teammate:
//   - Nobody is keeping the bridge up and people still have to cross: it takes the device on its side.
//   - People are still behind and the far device is free: it goes and holds that one for them.
// While it is the only thing keeping the bridge up and a teammate is out in the middle, that is its
// critical moment: it lets go of the crank or walks off the plate.
//
// It runs on the possessed player's machine, so it only uses what every machine knows: where
// the bodies are, and which devices are active (Level1Course.ActiveDevices).
public sealed class CoopDeviceHook : SabotageHook
{
    private const float PlateInset = 0.1f;      // the AI stands a little inside the plate's real edge
    private const float CrankReach = 1.9f;      // closer than the 2.6 m the server allows, like a person
    private const float EscapeMargin = 3f;      // someone this close to an end can still run off in time

    private CoopDevice device;
    private CoopPlate plate;
    private CoopCrank crank;
    private CoopBridge bridge;
    private Vector3 bridgeStart, bridgeAxis;
    private float bridgeLength;
    private bool nearEnd;                       // this device is at the end of the bridge players reach first
    private Vector3 standSpot;
    private bool hasStandSpot;
    private float lastOperate = -10f, nextSend, releasedAt = -10f;
    private bool aiHolding;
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
            if (found.GetComponent<CoopDeviceHook>() == null) found.gameObject.AddComponent<CoopDeviceHook>();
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
        if (bridge != null) return true;
        foreach (var candidate in course.bridges)
        {
            if (candidate == null || !candidate.DrivenBy(device) || candidate.planks == null || candidate.planks.Length == 0) continue;
            bridge = candidate;
            bridgeStart = candidate.planks[0].transform.position;
            Vector3 span = candidate.planks[candidate.planks.Length - 1].transform.position - bridgeStart;
            span.y = 0f;
            bridgeLength = span.magnitude;
            bridgeAxis = bridgeLength > 0.01f ? span / bridgeLength : Vector3.forward;
            nearEnd = Along(transform.position) < bridgeLength * 0.5f;
            break;
        }
        return bridge != null;
    }

    // Distance along the bridge from its first plank (negative = not on it yet, beyond the length = across).
    private float Along(Vector3 point) => Vector3.Dot(point - bridgeStart, bridgeAxis);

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

    private bool OtherDriverActive()
    {
        foreach (var driver in bridge.drivers)
            if (driver != null && driver != device && Course.IsDeviceActive(driver.index)) return true;
        return false;
    }

    // Someone other than this machine's body is operating the device.
    private bool HeldByOther(ulong me)
    {
        if (plate != null)
        {
            foreach (var body in Bodies())
                if (body.OwnerClientId != me && plate.BodyOnPlate(body.transform.position)) return true;
            return false;
        }
        // Its own release takes a moment to reach the server and come back.
        return Active && !aiHolding && Time.time - releasedAt > 1f;
    }

    // A teammate who hasn't made it across this bridge yet.
    private bool SomeoneStillBehind(ulong me)
    {
        foreach (var body in Bodies())
            if (body.OwnerClientId != me && Along(body.transform.position) < bridgeLength + 1f) return true;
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
            // The near device matters until the far end is held: letting go before then drops the bridge,
            // and whoever is on this side (the AI's own body included) can't cross.
            if (nearEnd) return !OtherDriverActive();
            // The far device matters while someone still has to come across.
            return SomeoneStillBehind(me);
        }
    }

    public override bool TeamNeedsOperator => Available && !HeldByOther(LocalClient);

    public override bool ReachableFrom(Vector3 feet)
    {
        if (!Ready()) return false;
        if (Mathf.Abs(feet.y - transform.position.y) > 4f) return false;
        if (bridge.Progress >= 0.999f) return true;
        // The bridge is down: only from this device's own side.
        float along = Along(feet);
        return nearEnd ? along < 1f : along > bridgeLength - 1f;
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
        Vector3 preferred = Ready() ? bridgeStart + bridgeAxis * (bridgeLength * 0.5f) - transform.position : Vector3.forward;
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

    // How likely letting go right now drops a teammate into the lava.
    public override float DangerIfReleased(ulong aiClientId)
    {
        if (!Ready() || !bridge.IsUp || OtherDriverActive()) return 0f;
        // A teammate sharing the plate keeps it down without the AI.
        if (plate != null && HeldByOther(aiClientId)) return 0f;
        float danger = 0f;
        foreach (var body in Bodies())
        {
            if (body.OwnerClientId == aiClientId || !bridge.Contains(body.transform.position)) continue;
            float along = Along(body.transform.position);
            bool stranded = along > EscapeMargin && along < bridgeLength - EscapeMargin;
            danger = Mathf.Max(danger, stranded ? 1f : 0.45f);
        }
        return danger;
    }

    // Plates: walk off. Cranks: let go.
    public override bool ReleasedByWalkingAway => plate != null;
    public override bool ReturnAfterRelease => false;
    public override void Sabotage(ulong aiClientId) => LetGo();
}
