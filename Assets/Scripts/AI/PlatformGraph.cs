using System.Collections.Generic;
using UnityEngine;

namespace Takeover.AI
{
    // How you get from one spot to the next: walk, drop down, or jump.
    public enum EdgeKind : byte { Walk, Drop, Jump }

    // A link from one spot to another, with how hard it is to take.
    public struct GraphEdge
    {
        public int to;
        public float cost;
        public EdgeKind kind;
    }

    // One spot a body can stand on.
    public sealed class GraphNode
    {
        public int id;
        public Vector3 position;     // standing point on top of a surface
        public Collider surface;
        public bool edge;            // at least one horizontal neighbour is missing (a ledge)
        public MovingPlatform platform;  // set for the one node that rides a moving platform; its position is kept current
        public readonly List<GraphEdge> edges = new List<GraphEdge>(8);
        // False while the surface is switched off (a bridge plank that is down).
        public bool Usable => surface != null && surface.enabled && surface.gameObject.activeInHierarchy;
    }

    // The AI's map of a level. It is made by testing the level's floors, not drawn by hand.
    // The map is a grid of spots a body can stand on, plus links between them: walk, drop off a ledge, or
    // jump a gap. A jump link is only added when the player's real jump can make it with nothing in the way.
    // (Unity's built-in path finding cannot jump gaps between platforms, which is why this exists.)
    //
    // Things that change while a level runs:
    // - Bridge planks that come and go (CoopBridge) are mapped as if they were up. Their spots only
    // count while the plank is there, so a route crosses a bridge only while it exists.
    // - A moving platform (MovingPlatform) is one spot that travels with it, linked by jumps to every
    //     ledge it passes close to. The AI waits for it to come within reach before jumping on or off.
    //   - Level 1's gate: the map is rebuilt once it has opened.
    public sealed class PlatformGraph
    {
        public static PlatformGraph Current { get; private set; }
        private static bool dirty = true;
        private static int builtVersion;
        // How much of the theoretical running jump the AI trusts for a timed jump onto or off a moving platform.
        public const float MovingJumpReach = 0.9f;
        // Jump links are only made for ledges the platform passes this close to, so the jump is always within reach.
        private const float MovingEdgeReach = 0.85f;
        private const float PlatformInset = 0.6f;

        public readonly List<int> movingNodes = new List<int>();

        public const float Cell = 1f;
        public const float AgentRadius = 0.45f;
        public const float AgentHeight = 1.9f;
        public static float StepHeight = 0.28f; // set from the CharacterController's stepOffset
        public const float MaxDrop = 5f;
        public const float MaxBounds = 400f;

        public readonly List<GraphNode> nodes = new List<GraphNode>();
        private readonly Dictionary<long, List<int>> columns = new Dictionary<long, List<int>>();
        private Vector3 origin;
        public float BuildMilliseconds { get; private set; }
        public int EdgeCount { get; private set; }

        // Call when platforms appear, disappear or move for good (for example a revealed path).
        public static void Invalidate() => dirty = true;

        // Throws the map away when the game restarts in the editor.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { Current = null; dirty = true; }

        // The map for the current level. It is built the first time and again whenever the level changes.
        public static PlatformGraph Get(float jumpVelocity, float gravity, float runSpeed, float stepOffset)
        {
            StepHeight = Mathf.Max(0.05f, stepOffset - 0.02f);
            int version = WorldVersion();
            if (Current == null || dirty || version != builtVersion)
            {
                Current = new PlatformGraph();
                Current.Build(jumpVelocity, gravity, runSpeed);
                dirty = false;
                builtVersion = version;
            }
            Current.UpdateMoving();
            return Current;
        }

        // Changes with the level, and when something that blocks the way opens or shuts (the cube gate, the vault door).
        private static int WorldVersion()
        {
            var course = Level1Course.Instance;
            int gate = course != null && course.gate != null && course.gate.gameObject.activeSelf ? 1 : 0;
            int vault = course != null && course.vaultDoor != null && course.vaultDoor.gameObject.activeSelf ? 1 : 0;
            return unchecked(UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetHashCode() * 4 + gate * 2 + vault);
        }

        // Keep the nodes that ride moving platforms where their platforms are.
        private void UpdateMoving()
        {
            foreach (int id in movingNodes)
            {
                var node = nodes[id];
                if (node.platform != null) node.position = TopPoint(node.platform, node.surface, node.platform.transform.position);
            }
        }

        // The centre of a platform's top when the platform is at `at`.
        private static Vector3 TopPoint(MovingPlatform platform, Collider surface, Vector3 at)
        {
            Bounds b = surface.bounds;
            Vector3 shift = at - platform.transform.position;
            return new Vector3(b.center.x, b.max.y, b.center.z) + shift;
        }

        // The point on a platform's top closest to `toward`, kept away from the rim, `seconds` from now.
        public static Vector3 TopPointNear(GraphNode node, Vector3 toward, float seconds = 0f)
        {
            Bounds b = node.surface.bounds;
            Vector3 shift = node.platform.PositionIn(seconds) - node.platform.transform.position;
            float insetX = Mathf.Min(PlatformInset, b.extents.x * 0.5f), insetZ = Mathf.Min(PlatformInset, b.extents.z * 0.5f);
            return new Vector3(
                Mathf.Clamp(toward.x, b.min.x + shift.x + insetX, b.max.x + shift.x - insetX),
                b.max.y + shift.y,
                Mathf.Clamp(toward.z, b.min.z + shift.z + insetZ, b.max.z + shift.z - insetZ));
        }

        // The moving-platform node these feet are standing on, if any.
        public GraphNode RidingNode(Vector3 feet)
        {
            foreach (int id in movingNodes)
                if (OnTop(nodes[id], feet)) return nodes[id];
            return null;
        }

        // Feet at this point are standing on the platform's top.
        public static bool OnTop(GraphNode node, Vector3 feet)
        {
            Bounds b = node.surface.bounds;
            return feet.x > b.min.x - 0.2f && feet.x < b.max.x + 0.2f && feet.z > b.min.z - 0.2f && feet.z < b.max.z + 0.2f &&
                   Mathf.Abs(feet.y - b.max.y) < 0.6f;
        }

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
        private (int, int) CellOf(Vector3 p) => (Mathf.FloorToInt((p.x - origin.x) / Cell), Mathf.FloorToInt((p.z - origin.z) / Cell));

        // Moving platforms are left out of the sampled map; each gets its own travelling node instead.
        private static bool Ignored(Collider c) =>
            c == null || c.isTrigger || c.GetComponentInParent<PlayerMovement>() != null || c.GetComponentInParent<CubePickup>() != null ||
            c.GetComponentInParent<MovingPlatform>() != null;

        // Builds the whole map: find the spots to stand on, then link them up.
        private void Build(float jumpVelocity, float gravity, float runSpeed)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            // Map bridges as if they were up; their planks go back to how they were before anyone sees them.
            var raised = new List<GameObject>();
            foreach (var bridge in Object.FindObjectsByType<CoopBridge>())
            {
                if (bridge.planks == null) continue;
                foreach (var plank in bridge.planks)
                    if (plank != null && !plank.activeSelf) { plank.SetActive(true); raised.Add(plank); }
            }
            if (raised.Count > 0) Physics.SyncTransforms();
            try { Sample(jumpVelocity, gravity, runSpeed); }
            finally
            {
                foreach (var plank in raised) plank.SetActive(false);
                if (raised.Count > 0) Physics.SyncTransforms();
            }
            BuildMilliseconds = (float)timer.Elapsed.TotalMilliseconds;
        }

        // Drops test points all over the level to find floor, then links points a body can walk, drop or jump between.
        private void Sample(float jumpVelocity, float gravity, float runSpeed)
        {
            // Level 1 is ringed by cliffs and rock columns nobody can reach: only map around the course itself.
            Transform course = Level1Course.Instance != null ? Level1Course.Instance.transform : null;
            Bounds bounds = default;
            bool any = false;
            foreach (var c in Object.FindObjectsByType<Collider>())
            {
                if (Ignored(c) || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                if (course != null && !c.transform.IsChildOf(course)) continue;
                if (c.bounds.size.x > MaxBounds || c.bounds.size.z > MaxBounds) continue; // skip huge kill floors
                if (!any) { bounds = c.bounds; any = true; } else bounds.Encapsulate(c.bounds);
            }
            if (!any) return;
            origin = new Vector3(bounds.min.x, 0, bounds.min.z);
            int width = Mathf.CeilToInt(bounds.size.x / Cell), depth = Mathf.CeilToInt(bounds.size.z / Cell);
            float top = bounds.max.y + 2f, length = bounds.size.y + 4f;

            // 1. Sample standable points, several per column for stacked platforms.
            var overlap = new Collider[8];
            for (int x = 0; x < width; x++)
            for (int z = 0; z < depth; z++)
            {
                var start = new Vector3(origin.x + (x + 0.5f) * Cell, top, origin.z + (z + 0.5f) * Cell);
                var hits = Physics.RaycastAll(start, Vector3.down, length, ~0, QueryTriggerInteraction.Ignore);
                foreach (var hit in hits)
                {
                    if (Ignored(hit.collider) || hit.normal.y < 0.7f || KillZone.IsKillCollider(hit.collider)) continue;
                    Vector3 p = hit.point;
                    if (p.y < LevelRules.KillHeight + 0.5f || !Clear(p, overlap) || InKillVolume(p, overlap)) continue;
                    var node = new GraphNode { id = nodes.Count, position = p, surface = hit.collider };
                    nodes.Add(node);
                    long key = Key(x, z);
                    if (!columns.TryGetValue(key, out var list)) columns[key] = list = new List<int>(2);
                    list.Add(node.id);
                }
            }

            // 2. Walk, hop-up and drop edges between neighbouring columns.
            float climbLimit = jumpVelocity * jumpVelocity / (-2f * gravity) - 0.3f;
            foreach (var node in nodes)
            {
                var (cx, cz) = CellOf(node.position);
                int walkNeighbours = 0;
                for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    if (!columns.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                    foreach (int otherId in list)
                    {
                        var other = nodes[otherId];
                        float dy = other.position.y - node.position.y;
                        if (Mathf.Abs(dy) <= StepHeight)
                        {
                            if (Blocked(node.position, other.position)) continue;
                            walkNeighbours++;
                            Add(node, other, Flat(node.position, other.position), EdgeKind.Walk);
                        }
                        else if (dy > StepHeight && dy <= climbLimit && !Blocked(node.position + Vector3.up * dy, other.position))
                        {
                            // Too high to walk up, low enough to hop onto.
                            Add(node, other, Flat(node.position, other.position) + 1.5f, EdgeKind.Jump);
                        }
                    }
                }
                node.edge = walkNeighbours < 8;
            }

            // Ledges drop to anything below within reach.
            foreach (var node in nodes)
            {
                if (!node.edge) continue;
                var (cx, cz) = CellOf(node.position);
                for (int dx = -2; dx <= 2; dx++)
                for (int dz = -2; dz <= 2; dz++)
                {
                    if (!columns.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                    foreach (int otherId in list)
                    {
                        var other = nodes[otherId];
                        float drop = node.position.y - other.position.y;
                        if (drop <= StepHeight || drop > MaxDrop || Blocked(node.position + Vector3.up * 0.2f, other.position + Vector3.up * drop)) continue;
                        Add(node, other, Flat(node.position, other.position) + drop * 0.5f + 0.5f, EdgeKind.Drop);
                    }
                }
            }

            // 3. Jump edges between ledges, limited by the player's real jump arc.
            var edgeNodes = nodes.FindAll(n => n.edge);
            float maxReach = MaxJumpDistance(jumpVelocity, gravity, runSpeed, 0f);
            int radius = Mathf.CeilToInt(maxReach / Cell);
            var best = new int[16];
            var bestDistance = new float[16];
            foreach (var a in edgeNodes)
            {
                for (int i = 0; i < 16; i++) { best[i] = -1; bestDistance[i] = float.MaxValue; }
                var (cx, cz) = CellOf(a.position);
                for (int dx = -radius; dx <= radius; dx++)
                for (int dz = -radius; dz <= radius; dz++)
                {
                    if (!columns.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                    foreach (int bId in list)
                    {
                        var b = nodes[bId];
                        if (!b.edge || b == a) continue;
                        float distance = Flat(a.position, b.position);
                        float dy = b.position.y - a.position.y;
                        if (distance < 1.6f || dy < -MaxDrop || distance > MaxJumpDistance(jumpVelocity, gravity, runSpeed, dy)) continue;
                        Vector3 flat = b.position - a.position; flat.y = 0;
                        int bucket = Mathf.FloorToInt((Mathf.Atan2(flat.z, flat.x) + Mathf.PI) / (2 * Mathf.PI) * 16) & 15;
                        if (distance >= bestDistance[bucket] || !IsGap(a.position, b.position)) continue;
                        if (!ArcClear(a.position, b.position, jumpVelocity, gravity)) continue;
                        best[bucket] = bId; bestDistance[bucket] = distance;
                    }
                }
                for (int i = 0; i < 16; i++)
                    if (best[i] >= 0) Add(a, nodes[best[i]], bestDistance[i] * 1.4f + 2f, EdgeKind.Jump);
            }

            // 4. Moving platforms: one travelling node each, with jumps to and from the ledges it passes.
            foreach (var platform in Object.FindObjectsByType<MovingPlatform>())
            {
                var surface = platform.GetComponent<Collider>();
                if (surface == null || surface.isTrigger) continue;
                var node = new GraphNode { id = nodes.Count, surface = surface, platform = platform, edge = true };
                node.position = TopPoint(platform, surface, platform.transform.position);
                nodes.Add(node);
                movingNodes.Add(node.id);
                Bounds b = surface.bounds;
                float insetX = b.extents.x - Mathf.Min(PlatformInset, b.extents.x * 0.5f), insetZ = b.extents.z - Mathf.Min(PlatformInset, b.extents.z * 0.5f);
                Vector3 from = TopPoint(platform, surface, platform.PathStart), to = TopPoint(platform, surface, platform.PathEnd);
                foreach (var ledge in edgeNodes)
                {
                    // The closest the platform's top ever comes to this ledge.
                    Vector3 run = to - from;
                    float t = run.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(ledge.position - from, run) / run.sqrMagnitude) : 0f;
                    Vector3 centre = from + run * t;
                    Vector3 landing = new Vector3(
                        Mathf.Clamp(ledge.position.x, centre.x - insetX, centre.x + insetX), centre.y,
                        Mathf.Clamp(ledge.position.z, centre.z - insetZ, centre.z + insetZ));
                    float gap = Flat(ledge.position, landing);
                    float up = landing.y - ledge.position.y;
                    if (gap < 1.2f || Mathf.Abs(up) > MaxDrop) continue;
                    // The wait for the platform makes these cost more than an ordinary jump.
                    if (gap <= MaxJumpDistance(jumpVelocity, gravity, runSpeed, up) * MovingEdgeReach)
                        Add(ledge, node, gap * 1.4f + 5f, EdgeKind.Jump);
                    if (gap <= MaxJumpDistance(jumpVelocity, gravity, runSpeed, -up) * MovingEdgeReach)
                        Add(node, ledge, gap * 1.4f + 5f, EdgeKind.Jump);
                }
            }
        }

        // Adds a one-way link between two spots.
        private void Add(GraphNode from, GraphNode to, float cost, EdgeKind kind)
        {
            from.edges.Add(new GraphEdge { to = to.id, cost = cost, kind = kind });
            EdgeCount++;
        }

        // Distance along the ground, ignoring height.
        private static float Flat(Vector3 a, Vector3 b) { a.y = 0; b.y = 0; return Vector3.Distance(a, b); }

        // Horizontal distance coverable by a running jump that lands dy higher (negative = lower).
        public static float MaxJumpDistance(float jumpVelocity, float gravity, float runSpeed, float dy)
        {
            float g = -gravity;
            float apex = jumpVelocity * jumpVelocity / (2 * g);
            if (dy > apex - 0.25f) return 0;
            // Time to come back down to height dy after the apex.
            float t = jumpVelocity / g + Mathf.Sqrt(2 * (apex - dy) / g);
            return runSpeed * 0.75f * t; // margin for acceleration smoothing and imperfect takeoff
        }

        // Is there room for a body to stand at this point?
        private static bool Clear(Vector3 p, Collider[] buffer)
        {
            int count = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * (AgentRadius + 0.1f), p + Vector3.up * (AgentHeight - AgentRadius),
                AgentRadius * 0.8f, buffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++) if (!Ignored(buffer[i])) return false;
            return true;
        }

        // Is this point inside something that kills (lava, a pit)?
        private static bool InKillVolume(Vector3 p, Collider[] buffer)
        {
            int count = Physics.OverlapSphereNonAlloc(p + Vector3.up * 0.5f, 0.4f, buffer, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++) if (KillZone.IsKillCollider(buffer[i])) return true;
            return false;
        }

        // Is there a wall between these two points?
        private static bool Blocked(Vector3 a, Vector3 b)
        {
            Vector3 up = Vector3.up * 0.9f;
            foreach (var hit in Physics.RaycastAll(a + up, (b - a).normalized, Vector3.Distance(a, b), ~0, QueryTriggerInteraction.Ignore))
                if (!Ignored(hit.collider)) return true;
            return false;
        }

        // True when the ground between a and b is missing or far below: the two are not just walkable neighbours.
        private static bool IsGap(Vector3 a, Vector3 b)
        {
            for (float t = 0.35f; t <= 0.65f; t += 0.15f)
            {
                Vector3 p = Vector3.Lerp(a, b, t);
                float expected = p.y;
                if (Physics.Raycast(p + Vector3.up * 1f, Vector3.down, out var hit, 1f + StepHeight + 0.3f, ~0, QueryTriggerInteraction.Ignore) &&
                    !Ignored(hit.collider) && !KillZone.IsKillCollider(hit.collider) && hit.point.y > expected - StepHeight - 0.3f)
                    continue;
                return true;
            }
            return false;
        }

        // Sample the parabola for walls and low ceilings.
        private static bool ArcClear(Vector3 a, Vector3 b, float jumpVelocity, float gravity)
        {
            float g = -gravity;
            float dy = b.y - a.y;
            float apex = jumpVelocity * jumpVelocity / (2 * g);
            float flight = jumpVelocity / g + Mathf.Sqrt(Mathf.Max(0, 2 * (apex - dy) / g));
            Vector3 previous = a + Vector3.up * 1f;
            for (int i = 1; i <= 6; i++)
            {
                float t = flight * i / 6f;
                Vector3 p = Vector3.Lerp(a, b, i / 6f);
                p.y = a.y + jumpVelocity * t - 0.5f * g * t * t + 1f;
                if (i == 6) p.y = b.y + 1f;
                foreach (var hit in Physics.SphereCastAll(previous, 0.3f, (p - previous).normalized, Vector3.Distance(previous, p), ~0, QueryTriggerInteraction.Ignore))
                    if (!Ignored(hit.collider)) return false;
                previous = p;
            }
            return true;
        }

        // The spot on the map closest to a position, or -1 if nothing is close.
        public int Nearest(Vector3 position, float maxDistance = 3f)
        {
            // Standing on a moving platform: that is where it is, whatever else is nearby.
            foreach (int id in movingNodes)
                if (OnTop(nodes[id], position)) return id;
            var (cx, cz) = CellOf(position);
            int r = Mathf.CeilToInt(maxDistance / Cell);
            int best = -1;
            float bestScore = float.MaxValue;
            for (int dx = -r; dx <= r; dx++)
            for (int dz = -r; dz <= r; dz++)
            {
                if (!columns.TryGetValue(Key(cx + dx, cz + dz), out var list)) continue;
                foreach (int id in list)
                {
                    var node = nodes[id];
                    if (!node.Usable) continue;
                    Vector3 d = node.position - position;
                    // Prefer the surface under the feet over one overhead or far below.
                    float score = new Vector2(d.x, d.z).sqrMagnitude + (d.y > 0.6f ? 50f : 0f) + Mathf.Abs(d.y) * 2f;
                    if (score < bestScore && d.sqrMagnitude <= maxDistance * maxDistance + 4f) { bestScore = score; best = id; }
                }
            }
            return best;
        }
    }
}
