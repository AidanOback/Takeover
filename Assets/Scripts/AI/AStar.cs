using System.Collections.Generic;
using UnityEngine;

namespace Takeover.AI
{
    // One step of a route: which spot to go to, and how to get there (walk, drop or jump).
    public struct PathStep
    {
        public int node;
        public EdgeKind arriveBy; // how this step is reached from the previous one
    }

    // Finds the shortest route across the map of standing spots (PlatformGraph). This is the well-known
    // "A-star" search: it always tries next the spot that looks closest to the goal.
    public static class AStar
    {
        private static float[] g = new float[0];
        private static int[] parent = new int[0];
        private static EdgeKind[] parentEdge = new EdgeKind[0];
        private static int[] stamp = new int[0];
        private static bool[] closed = new bool[0];
        private static int search;
        private static readonly MinHeap open = new MinHeap();

        public static int LastExpanded { get; private set; }

        // Finds the shortest route between two spots on the map. Returns false if there is none.
        public static bool FindPath(PlatformGraph graph, int start, int goal, List<PathStep> result, int maxExpansions = 30000)
        {
            result.Clear();
            if (graph == null || start < 0 || goal < 0) return false;
            int n = graph.nodes.Count;
            if (g.Length < n)
            {
                g = new float[n]; parent = new int[n]; parentEdge = new EdgeKind[n]; stamp = new int[n]; closed = new bool[n];
            }
            search++;
            open.Clear();
            Vector3 target = graph.nodes[goal].position;
            Touch(start); g[start] = 0; parent[start] = -1;
            open.Push(start, Heuristic(graph.nodes[start].position, target));
            LastExpanded = 0;

            while (open.Count > 0)
            {
                int current = open.Pop();
                if (closed[current]) continue;
                closed[current] = true;
                if (current == goal) { Rebuild(goal, result); return true; }
                if (++LastExpanded > maxExpansions) break;

                foreach (var edge in graph.nodes[current].edges)
                {
                    var next = graph.nodes[edge.to];
                    if (!next.Usable) continue;
                    Touch(edge.to);
                    if (closed[edge.to]) continue;
                    float tentative = g[current] + edge.cost;
                    if (tentative >= g[edge.to]) continue;
                    g[edge.to] = tentative;
                    parent[edge.to] = current;
                    parentEdge[edge.to] = edge.kind;
                    open.Push(edge.to, tentative + Heuristic(next.position, target));
                }
            }
            return false;
        }

        // Gets a spot ready for this search (old numbers from the last search are wiped).
        private static void Touch(int id)
        {
            if (stamp[id] == search) return;
            stamp[id] = search; g[id] = float.MaxValue; closed[id] = false; parent[id] = -1;
        }

        // A rough guess of the distance left: the straight line along the ground.
        private static float Heuristic(Vector3 a, Vector3 b) { a.y = 0; b.y = 0; return Vector3.Distance(a, b); }

        // Walks back from the goal to the start to write the route out in order.
        private static void Rebuild(int goal, List<PathStep> result)
        {
            for (int id = goal; id >= 0; id = parent[id])
                result.Add(new PathStep { node = id, arriveBy = parentEdge[id] });
            result.Reverse();
        }

        // A list that always hands back the entry with the smallest number first.
        private sealed class MinHeap
        {
            private readonly List<(float key, int value)> items = new List<(float, int)>();
            public int Count => items.Count;
            public void Clear() => items.Clear();

            // Adds an entry.
            public void Push(int value, float key)
            {
                items.Add((key, value));
                int i = items.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (items[p].key <= items[i].key) break;
                    (items[p], items[i]) = (items[i], items[p]);
                    i = p;
                }
            }

            // Takes out the entry with the smallest number.
            public int Pop()
            {
                int result = items[0].value;
                int last = items.Count - 1;
                items[0] = items[last];
                items.RemoveAt(last);
                int i = 0;
                while (true)
                {
                    int l = i * 2 + 1, r = l + 1, smallest = i;
                    if (l < items.Count && items[l].key < items[smallest].key) smallest = l;
                    if (r < items.Count && items[r].key < items[smallest].key) smallest = r;
                    if (smallest == i) break;
                    (items[smallest], items[i]) = (items[i], items[smallest]);
                    i = smallest;
                }
                return result;
            }
        }
    }
}
