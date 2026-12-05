using System.Collections.Generic;
using Takeover.AI;
using Unity.Netcode;
using UnityEngine;

// Shows this machine's player where they are headed, without words, and nothing about how to get there:
//   - in a level and in the lobby: one bobbing arrow over the next checkpoint, the finish or the launch pad.
//     Working out the puzzles in between is the players' job.
//   - in the tutorial: one small arrow on the floor a couple of steps ahead, pointing the way on (it uses the
//     same map and pathfinder as the possessed-body AI). No trail and nothing on screen.
// It can be switched off in Settings. Nothing here is networked and nothing has a collider.
public sealed class GuideArrow : MonoBehaviour
{
    // What the arrow is showing: nothing, "go here", or "use this".
    private enum Kind { None, Go, Use }

    public static bool Enabled = true;

    private const float ReplanSeconds = 0.35f;
    private const float NudgeAhead = 2.3f, NudgeTravel = 0.7f;
    private static readonly Color GoColor = new Color(0.3f, 0.95f, 0.78f);
    private static readonly Color UseColor = new Color(1f, 0.85f, 0.25f);

    private Kind kind;
    private Vector3 target;                 // floor point of what the marker hangs over
    private float markerHeight = 3f;
    private Color color = GoColor;
    private readonly List<Vector3> route = new List<Vector3>();
    private readonly List<PathStep> steps = new List<PathStep>();
    private bool floorArrow;                // tutorial: the small arrow on the floor instead of the marker
    private float nextPlan;

    private Transform nudge;
    private Renderer nudgeRenderer;
    private Transform marker;
    private Renderer markerRenderer;
    private Color shownColor = Color.clear;

    // Creates the arrows once when the game starts. They stay for the whole session.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (Application.isBatchMode) return;
        var go = new GameObject("Guide arrows");
        GameSession.KeepForever(go);
        go.AddComponent<GuideArrow>();
    }

    // Builds the two shapes: the arrow on the floor and the marker that floats over the goal.
    private void Awake()
    {
        nudge = Part("Floor arrow", ChevronMesh(), out nudgeRenderer);
        marker = Part("Marker", ArrowMesh(), out markerRenderer);
        Hide();
    }

    // Makes one arrow shape as its own object.
    private Transform Part(string name, Mesh mesh, out Renderer rend)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(transform, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        rend = go.GetComponent<MeshRenderer>();
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        rend.receiveShadows = false;
        return go.transform;
    }

    // Hides both arrows.
    private void Hide()
    {
        nudge.gameObject.SetActive(false);
        marker.gameObject.SetActive(false);
    }

    // ---------------- every frame ----------------
    private void LateUpdate()
    {
        var body = LocalBody();
        if (!Enabled || !GameSettings.GuideArrow || body == null || GameplayInput.Blocked) { kind = Kind.None; Hide(); return; }
        Vector3 feet = body.position + Vector3.down * LevelRules.PivotHeight;

        if (Time.time >= nextPlan)
        {
            nextPlan = Time.time + ReplanSeconds;
            Plan(body, feet);
        }
        if (kind == Kind.None) { Hide(); return; }
        if (route.Count > 0) route[0] = feet;
        Tint();
        bool onFloor = floorArrow && kind == Kind.Go;
        if (onFloor) DrawNudge(feet); else nudge.gameObject.SetActive(false);
        if (onFloor) marker.gameObject.SetActive(false); else DrawMarker();
    }

    // The body of the player on this machine, or nothing if no game is running.
    private static Transform LocalBody()
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || manager.LocalClient == null || manager.LocalClient.PlayerObject == null) return null;
        return manager.LocalClient.PlayerObject.transform;
    }

    // Recolours both arrows when the colour changes.
    private void Tint()
    {
        if (color == shownColor) return;
        shownColor = color;
        nudgeRenderer.sharedMaterial = RuntimeArt.Glow(color, 0.9f);
        markerRenderer.sharedMaterial = RuntimeArt.Glow(color, 2.4f);
    }

    // One small arrow on the floor, a couple of steps ahead along the way on. It drifts forward a little and
    // starts again, which reads as "this way" without a trail.
    private void DrawNudge(Vector3 feet)
    {
        Vector3 toGoal = target - feet; toGoal.y = 0f;
        if (toGoal.magnitude < NudgeAhead + 0.6f) { nudge.gameObject.SetActive(false); return; }
        float cycle = Time.time * 0.55f % 1f;
        float distance = NudgeAhead + cycle * NudgeTravel;
        Vector3 at, heading;
        if (route.Count > 1) PointAlong(distance, out at, out heading);
        else { heading = toGoal; at = feet + toGoal.normalized * distance; }
        heading.y = 0f;
        if (heading.sqrMagnitude < 0.0001f) { nudge.gameObject.SetActive(false); return; }
        nudge.gameObject.SetActive(true);
        nudge.position = at + Vector3.up * 0.06f;
        nudge.rotation = Quaternion.LookRotation(heading);
        // Grows in at the start of each drift and shrinks away at the end.
        float edge = Mathf.Min(Mathf.InverseLerp(0f, 0.25f, cycle), Mathf.InverseLerp(1f, 0.7f, cycle));
        nudge.localScale = Vector3.one * Mathf.Lerp(0.3f, 0.72f, edge);
    }

    // Finds the point a given distance along the route, and which way the route heads there.
    private void PointAlong(float distance, out Vector3 point, out Vector3 heading)
    {
        point = route[0]; heading = Vector3.forward;
        for (int i = 1; i < route.Count; i++)
        {
            Vector3 leg = route[i] - route[i - 1];
            float length = leg.magnitude;
            if (length < 0.001f) continue;
            heading = leg;
            if (distance <= length) { point = route[i - 1] + leg * (distance / length); return; }
            distance -= length;
            point = route[i];
        }
    }

    // Bobs and spins the marker above the goal.
    private void DrawMarker()
    {
        marker.gameObject.SetActive(true);
        marker.position = target + Vector3.up * (markerHeight + 0.22f * Mathf.Sin(Time.time * 3.2f));
        marker.rotation = Quaternion.Euler(0f, Time.time * 120f, 0f);
    }

    // ---------------- deciding what to show ----------------
    private void Plan(Transform body, Vector3 feet)
    {
        kind = Kind.None;
        route.Clear();
        floorArrow = false;
        var manager = NetworkManager.Singleton;
        bool ghost = GameplayInput.IsGhost(manager.LocalClientId);

        var tutorial = TutorialCourse.Instance;
        if (tutorial != null)
        {
            floorArrow = true;
            // The ghost's job in the tutorial is the switch; everyone else follows the course.
            if (ghost) { if (tutorial.ghostSwitch != null) Show(Kind.Use, tutorial.ghostSwitch.bounds.center + Vector3.down * 0.5f, UseColor, 1.6f); return; }
            if (LevelRules.TryGetProgressTarget(out Vector3 next)) GoTo(body, feet, next, true);
            return;
        }
        if (ghost) return;   // a ghost follows its puzzle, not the course

        var lobby = LobbyRoom.Instance;
        if (lobby != null)
        {
            if (lobby.launchArea == null || lobby.OnPad(body.position)) return;
            var pad = lobby.launchArea.bounds;
            Show(Kind.Go, new Vector3(pad.center.x, pad.min.y, pad.center.z), GoColor, 4.2f);
            return;
        }

        // A level: only where the team is headed next. No route, and nothing about plates, cranks or cubes.
        var course = Level1Course.Instance;
        if (course != null && course.IsSpawned && !course.Finished &&
            LevelRules.TryGetProgressTarget(course.TeamCheckpoint.Value, out Vector3 onward))
            Show(Kind.Go, onward, GoColor, 3.2f);
    }

    // Remembers what to show, where, and in what colour.
    private void Show(Kind what, Vector3 floor, Color tint, float height)
    {
        kind = what; target = floor; color = tint; markerHeight = height;
    }

    // The map of walkable platforms for this body.
    private PlatformGraph Graph(Transform body)
    {
        var movement = body.GetComponent<PlayerMovement>();
        var controller = body.GetComponent<CharacterController>();
        if (movement == null || controller == null) return null;
        return PlatformGraph.Get(movement.JumpVelocity, movement.gravity, movement.sprintSpeed, controller.stepOffset);
    }

    // The route from the player to `goal` over the level's map. False if there is no way there right now.
    private bool Route(PlatformGraph graph, Vector3 feet, Vector3 goal, List<PathStep> into, out float length)
    {
        length = 0f;
        if (graph == null) return false;
        int from = graph.Nearest(feet, 3f), to = graph.Nearest(goal, 3f);
        if (from < 0 || to < 0) return false;
        if (from == to) { into.Clear(); return true; }
        if (!AStar.FindPath(graph, from, to, into, 12000)) return false;
        Vector3 last = feet;
        foreach (var step in into) { Vector3 p = graph.nodes[step.node].position; length += Vector3.Distance(last, p); last = p; }
        return true;
    }

    // Turns a found path into the list of points the floor arrow follows.
    private void UseRoute(PlatformGraph graph, Vector3 feet, List<PathStep> path, Vector3 goal)
    {
        route.Clear();
        route.Add(feet);
        for (int i = 1; i < path.Count; i++) route.Add(graph.nodes[path[i].node].position);
        route.Add(goal);
    }

    // Points the arrows at a goal. Returns false when there is no way to walk there.
    private bool GoTo(Transform body, Vector3 feet, Vector3 goal, bool evenWithoutRoute)
    {
        var graph = Graph(body);
        if (Route(graph, feet, goal, steps, out _)) { UseRoute(graph, feet, steps, goal); Show(Kind.Go, goal, GoColor, 3.2f); return true; }
        if (evenWithoutRoute) Show(Kind.Go, goal, GoColor, 3.2f);
        return evenWithoutRoute;
    }

    // ---------------- shapes ----------------
    private static Mesh Flat(Vector3[] points, int[] triangles)
    {
        // Two faces with their own corners and normals, so it is lit properly from either side.
        // (Sharing corners between the two faces averages their normals to zero, which renders as black.)
        int n = points.Length;
        Vector3 normal = Vector3.Cross(points[triangles[1]] - points[triangles[0]], points[triangles[2]] - points[triangles[0]]).normalized;
        var corners = new Vector3[n * 2];
        var normals = new Vector3[n * 2];
        for (int i = 0; i < n; i++)
        {
            corners[i] = corners[n + i] = points[i];
            normals[i] = normal; normals[n + i] = -normal;
        }
        var both = new int[triangles.Length * 2];
        for (int i = 0; i < triangles.Length; i += 3)
        {
            both[i] = triangles[i]; both[i + 1] = triangles[i + 1]; both[i + 2] = triangles[i + 2];
            both[triangles.Length + i] = n + triangles[i]; both[triangles.Length + i + 1] = n + triangles[i + 2]; both[triangles.Length + i + 2] = n + triangles[i + 1];
        }
        var mesh = new Mesh { vertices = corners, normals = normals, triangles = both };
        mesh.RecalculateBounds();
        return mesh;
    }

    // A "V" lying flat, pointing along +Z.
    private static Mesh ChevronMesh() => Flat(new[]
    {
        new Vector3(0, 0, 0.38f), new Vector3(0.48f, 0, -0.1f), new Vector3(0.48f, 0, -0.38f),
        new Vector3(0, 0, 0.1f), new Vector3(-0.48f, 0, -0.38f), new Vector3(-0.48f, 0, -0.1f)
    }, new[] { 0, 1, 3, 1, 2, 3, 0, 3, 5, 5, 3, 4 });

    // An upright arrow pointing down.
    private static Mesh ArrowMesh() => Flat(new[]
    {
        new Vector3(-0.17f, 0.75f, 0), new Vector3(0.17f, 0.75f, 0), new Vector3(0.17f, 0.1f, 0), new Vector3(-0.17f, 0.1f, 0),
        new Vector3(-0.46f, 0.1f, 0), new Vector3(0.46f, 0.1f, 0), new Vector3(0, -0.5f, 0)
    }, new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6 });
}
