using System.Collections.Generic;
using Takeover.AI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

// Shows this machine's player where they are headed, without words, and nothing about how to get there:
//   - in a level and in the lobby: one bobbing arrow over the next checkpoint, the finish or the launch pad.
//     Working out the puzzles in between is the players' job.
//   - in the tutorial only: also a trail of chevrons along the route (it uses the same map and pathfinder as
//     the possessed-body AI) and a chevron on screen when the way on is behind the camera.
// Nothing here is networked and nothing has a collider.
public sealed class GuideArrow : MonoBehaviour
{
    private enum Kind { None, Go, Use }

    public static bool Enabled = true;

    private const float ReplanSeconds = 0.35f;
    private const float Spacing = 1.5f, TrailStart = 1.3f, TrailLength = 15f;
    private const int Chevrons = 11;
    private static readonly Color GoColor = new Color(0.3f, 0.95f, 0.78f);
    private static readonly Color UseColor = new Color(1f, 0.85f, 0.25f);

    private Kind kind;
    private Vector3 target;                 // floor point of what the marker hangs over
    private float markerHeight = 3f;
    private Color color = GoColor;
    private readonly List<Vector3> route = new List<Vector3>();
    private readonly List<PathStep> steps = new List<PathStep>();
    private bool pointerWanted;             // tutorial only
    private float nextPlan;

    private Transform[] chevrons;
    private Renderer[] chevronRenderers;
    private Transform marker;
    private Renderer markerRenderer;
    private Image pointer;
    private Color shownColor = Color.clear;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (Application.isBatchMode) return;
        var go = new GameObject("Guide arrows");
        DontDestroyOnLoad(go);
        go.AddComponent<GuideArrow>();
    }

    private void Awake()
    {
        var chevronMesh = ChevronMesh();
        chevrons = new Transform[Chevrons];
        chevronRenderers = new Renderer[Chevrons];
        for (int i = 0; i < Chevrons; i++)
        {
            chevrons[i] = Part("Chevron", chevronMesh, out chevronRenderers[i]);
        }
        marker = Part("Marker", ArrowMesh(), out markerRenderer);

        var canvas = new GameObject("Guide pointer");
        canvas.transform.SetParent(transform, false);
        var root = UiKit.Canvas(canvas, 80);
        pointer = UiKit.Image("Pointer", root, GoColor, Vector2.zero, new Vector2(44, 44));
        pointer.sprite = PointerSprite();
        Hide();
    }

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

    private void Hide()
    {
        foreach (var chevron in chevrons) chevron.gameObject.SetActive(false);
        marker.gameObject.SetActive(false);
        pointer.enabled = false;
    }

    // ---------------- every frame ----------------
    private void LateUpdate()
    {
        var body = LocalBody();
        if (!Enabled || body == null || GameplayInput.Blocked) { kind = Kind.None; Hide(); return; }
        Vector3 feet = body.position + Vector3.down * LevelRules.PivotHeight;

        if (Time.time >= nextPlan)
        {
            nextPlan = Time.time + ReplanSeconds;
            Plan(body, feet);
        }
        if (kind == Kind.None) { Hide(); return; }
        if (route.Count > 0) route[0] = feet;
        Tint();
        DrawTrail();
        DrawMarker();
        DrawPointer(body, feet);
    }

    private static Transform LocalBody()
    {
        var manager = NetworkManager.Singleton;
        if (manager == null || !manager.IsListening || manager.LocalClient == null || manager.LocalClient.PlayerObject == null) return null;
        return manager.LocalClient.PlayerObject.transform;
    }

    private void Tint()
    {
        if (color == shownColor) return;
        shownColor = color;
        var trail = RuntimeArt.Glow(color, 1.6f);
        foreach (var rend in chevronRenderers) rend.sharedMaterial = trail;
        markerRenderer.sharedMaterial = RuntimeArt.Glow(color, 2.4f);
        pointer.color = color;
    }

    private void DrawTrail()
    {
        float total = 0f;
        for (int i = 1; i < route.Count; i++) total += Vector3.Distance(route[i - 1], route[i]);
        float flow = Time.time * 1.8f % Spacing;
        float end = Mathf.Min(total - 0.6f, TrailStart + TrailLength);
        for (int i = 0; i < Chevrons; i++)
        {
            float d = TrailStart + flow + i * Spacing;
            bool show = route.Count > 1 && d < end;
            chevrons[i].gameObject.SetActive(show);
            if (!show) continue;
            PointAlong(d, out Vector3 at, out Vector3 heading);
            chevrons[i].position = at + Vector3.up * 0.07f;
            heading.y = 0f;
            if (heading.sqrMagnitude > 0.0001f) chevrons[i].rotation = Quaternion.LookRotation(heading);
            // Grow in at the near end and shrink away at the far end, so the flow has no hard edges.
            float edge = Mathf.Min(Mathf.InverseLerp(TrailStart, TrailStart + 1f, d), Mathf.InverseLerp(end, end - 1.5f, d));
            chevrons[i].localScale = Vector3.one * Mathf.Lerp(0.35f, 1f, edge);
        }
    }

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

    private void DrawMarker()
    {
        marker.gameObject.SetActive(true);
        marker.position = target + Vector3.up * (markerHeight + 0.22f * Mathf.Sin(Time.time * 3.2f));
        marker.rotation = Quaternion.Euler(0f, Time.time * 120f, 0f);
    }

    // When the trail and the marker are behind the player, a chevron on screen says which way to turn.
    private void DrawPointer(Transform body, Vector3 feet)
    {
        var view = Camera.main;
        if (view == null || !pointerWanted) { pointer.enabled = false; return; }
        Vector3 focus = target;
        if (route.Count > 1) PointAlong(4f, out focus, out _);
        Vector3 to = focus - feet; to.y = 0f;
        Vector3 forward = view.transform.forward; forward.y = 0f;
        if (to.sqrMagnitude < 4f || forward.sqrMagnitude < 0.0001f) { pointer.enabled = false; return; }
        float angle = Vector3.SignedAngle(forward, to, Vector3.up);
        pointer.enabled = Mathf.Abs(angle) > 55f;
        if (!pointer.enabled) return;
        float radians = angle * Mathf.Deg2Rad;
        pointer.rectTransform.anchoredPosition = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians)) * 150f;
        pointer.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -angle);
    }

    // ---------------- deciding what to show ----------------
    private void Plan(Transform body, Vector3 feet)
    {
        kind = Kind.None;
        route.Clear();
        pointerWanted = false;
        var manager = NetworkManager.Singleton;
        bool ghost = GameplayInput.IsGhost(manager.LocalClientId);

        var tutorial = TutorialCourse.Instance;
        if (tutorial != null)
        {
            pointerWanted = true;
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

    private void Show(Kind what, Vector3 floor, Color tint, float height)
    {
        kind = what; target = floor; color = tint; markerHeight = height;
    }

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

    private void UseRoute(PlatformGraph graph, Vector3 feet, List<PathStep> path, Vector3 goal)
    {
        route.Clear();
        route.Add(feet);
        for (int i = 1; i < path.Count; i++) route.Add(graph.nodes[path[i].node].position);
        route.Add(goal);
    }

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

    // A white chevron pointing up, for the on-screen pointer.
    private static Sprite PointerSprite()
    {
        const int size = 64;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = Mathf.Abs(x - size * 0.5f + 0.5f) / (size * 0.5f), v = y / (float)size;
            float top = 0.92f - u * 0.62f, bottom = top - 0.3f;
            bool inside = v < top && v > bottom && u < 0.95f;
            pixels[y * size + x] = inside ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
        }
        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }
}
