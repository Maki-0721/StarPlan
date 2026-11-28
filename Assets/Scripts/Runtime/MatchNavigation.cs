using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace StarPlan
{
    // Uses the recovered navigation search over package geometry and the shared movement collider.
    internal sealed class MatchNavigation
    {
        const int PathCacheLimit = 4096;
        static readonly Vector2Int[] Directions =
        {
            new Vector2Int(-1, -1), new Vector2Int(0, -1), new Vector2Int(1, -1),
            new Vector2Int(-1, 0),                         new Vector2Int(1, 0),
            new Vector2Int(-1, 1),  new Vector2Int(0, 1),  new Vector2Int(1, 1)
        };

        readonly TrainingWorld world;
        readonly Vector2 min, max;
        readonly float cell;
        readonly int columns, rows;
        readonly bool[] open;
        readonly Vector2[] points;
        readonly Vector3[] ground;
        readonly int[] state, parent;
        readonly float[] cost;
        readonly byte[] edges;
        readonly bool[] edgesReady;
        readonly int[] neighborOffsets = new int[Directions.Length];
        readonly float[] edgeLength;
        readonly int[] islands;
        readonly Dictionary<(int, int), int[]> paths = new Dictionary<(int, int), int[]>();
        readonly Queue<(int, int)> pathOrder = new Queue<(int, int)>(PathCacheLimit);
        (int Cell, float Priority)[] heap = new (int, float)[64];
        int stamp, heapCount;
        bool islandsReady;

        internal MatchNavigation(TrainingWorld world)
        {
            this.world = world;
            min = world.MapMin;
            max = world.MapMax;
            Vector2 size = max - min;
            cell = Mathf.Max(55, Mathf.Max(size.x, size.y) / 192);
            columns = Mathf.Max(1, Mathf.CeilToInt(size.x / cell));
            rows = Mathf.Max(1, Mathf.CeilToInt(size.y / cell));
            open = new bool[columns * rows];
            points = new Vector2[open.Length];
            ground = new Vector3[open.Length];
            state = new int[open.Length];
            parent = new int[open.Length];
            cost = new float[open.Length];
            edges = new byte[open.Length];
            edgesReady = new bool[open.Length];
            edgeLength = new float[open.Length * Directions.Length];
            islands = new int[open.Length];
            for (int i = 0; i < Directions.Length; i++)
                neighborOffsets[i] = Directions[i].y * columns + Directions[i].x;
            for (int i = 0; i < open.Length; i++)
            {
                Vector2 point = min + new Vector2(i % columns + .5f, i / columns + .5f) * cell;
                points[i] = point;
                islands[i] = -1;
                open[i] = point.x <= max.x && point.y <= max.y && world.IsStandable(point, out ground[i]);
            }
        }

        internal async Task<bool> WarmEdgesAsync()
        {
            var root = world.Root;
            var budget = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < open.Length; i++)
            {
                if (open[i]) OpenEdges(i);
                if ((i & 31) != 31 || budget.ElapsedMilliseconds < 4) continue;
                await Task.Yield();
                if (!root || !root.gameObject.activeInHierarchy) return false;
                budget.Restart();
            }
            islandsReady = true;
            return true;
        }

        internal bool CanReach(Vector2 from, Vector2 target)
        {
            int start = RouteCell(from), end = RouteCell(target);
            return start >= 0 && end >= 0 && Path(start, end).Length != 0;
        }

        internal Vector2 Next(Vector2 from, Vector2 goal)
        {
            goal.x = Mathf.Clamp(goal.x, min.x, max.x);
            goal.y = Mathf.Clamp(goal.y, min.y, max.y);
            if (LineOpen(from, goal)) return goal;

            int start = RouteCell(from, recoverOutside: true), end = RouteCell(goal);
            if (start < 0 || end < 0) return from;
            var route = Path(start, end);
            if (route.Length == 0) return from;
            for (int i = Mathf.Min(6, route.Length - 1); i > 0; i--)
            {
                int candidate = route[i];
                Vector2 point = points[candidate];
                if (LineOpen(from, point, ground[candidate])) return point;
            }
            if (route.Length == 1 && world.WalkSegment(from, goal)) return goal;
            Vector2 initial = points[route[0]];
            return (initial - from).sqrMagnitude > 4 ? initial : from;
        }

        bool LineOpen(Vector2 from, Vector2 to, Vector3? groundedTo = null)
        {
            float distance = Vector2.Distance(from, to);
            int samples = Mathf.Max(1, Mathf.CeilToInt(distance / (cell * .54f)));
            for (int step = 1; step <= samples; step++)
            {
                int index = Cell(Vector2.Lerp(from, to, step / (float)samples));
                if (index < 0 || !open[index]) return false;
            }
            return groundedTo.HasValue ? world.WalkGroundSegment(world.GroundPoint(from), groundedTo.Value)
                : world.WalkSegment(from, to);
        }

        int RouteCell(Vector2 at, bool recoverOutside = false)
        {
            int i = Cell(at);
            if (i < 0 && recoverOutside)
            {
                // A knockback or the wider physical floor can leave a unit outside the grid.
                // Seed the search at the edge, but test entry from the unit's real position.
                var edge = new Vector2(Mathf.Clamp(at.x, min.x, max.x), Mathf.Clamp(at.y, min.y, max.y));
                i = Cell(edge);
            }
            if (i < 0) return -1;
            Vector3 groundedAt = world.GroundPoint(at);
            if (open[i] && world.WalkGroundSegment(groundedAt, ground[i])) return i;
            int cx = i % columns, cy = i / columns, best = -1;
            float distance = float.PositiveInfinity;
            // Snap pack waypoints near an obstacle to the closest cell that can be entered locally.
            for (int zy = -5; zy <= 5; zy++)
            for (int xx = -5; xx <= 5; xx++)
            {
                int x = cx + xx, y = cy + zy;
                if (x < 0 || x >= columns || y < 0 || y >= rows) continue;
                int candidate = y * columns + x;
                if (!open[candidate]) continue;
                Vector2 point = points[candidate];
                float d = (point - at).sqrMagnitude;
                if (d >= distance || !world.WalkGroundSegment(groundedAt, ground[candidate])) continue;
                best = candidate;
                distance = d;
            }
            return best;
        }

        int Cell(Vector2 at)
        {
            if (at.x < min.x || at.y < min.y || at.x > max.x || at.y > max.y) return -1;
            Vector2 offset = (at - min) / cell;
            return Mathf.Min(rows - 1, (int)offset.y) * columns + Mathf.Min(columns - 1, (int)offset.x);
        }

        byte OpenEdges(int index)
        {
            if (edgesReady[index]) return edges[index];
            int cx = index % columns, cy = index / columns;
            byte mask = 0;
            for (int direction = 0; direction < Directions.Length; direction++)
            {
                int dx = Directions[direction].x, dy = Directions[direction].y;
                int x = cx + dx, y = cy + dy;
                if (x < 0 || x >= columns || y < 0 || y >= rows) continue;
                int next = y * columns + x;
                if (!open[next] || dx != 0 && dy != 0 && (!open[cy * columns + x] || !open[y * columns + cx]))
                    continue;
                if (!world.WalkGroundSegment(ground[index], ground[next])) continue;
                mask |= (byte)(1 << direction);
                edgeLength[index * Directions.Length + direction] = Vector2.Distance(points[index], points[next]);
                JoinIslands(index, next);
            }
            edges[index] = mask;
            edgesReady[index] = true;
            return mask;
        }

        int IslandOf(int cellIndex)
        {
            while (islands[cellIndex] >= 0)
            {
                int parentIsland = islands[cellIndex];
                if (islands[parentIsland] >= 0) islands[cellIndex] = islands[parentIsland];
                cellIndex = parentIsland;
            }
            return cellIndex;
        }

        void JoinIslands(int left, int right)
        {
            left = IslandOf(left);
            right = IslandOf(right);
            if (left == right) return;
            if (islands[left] > islands[right]) (left, right) = (right, left);
            islands[left] += islands[right];
            islands[right] = left;
        }

        int[] Path(int start, int goal)
        {
            // Directional edges stay directed in A*. Separate islands cannot have a route either way.
            if (islandsReady && IslandOf(start) != IslandOf(goal)) return Array.Empty<int>();
            var key = (start, goal);
            if (paths.TryGetValue(key, out var cached)) return cached;
            if (paths.Count >= PathCacheLimit) paths.Remove(pathOrder.Dequeue());
            int[] route = FindPath(start, goal);
            paths.Add(key, route);
            pathOrder.Enqueue(key);
            return route;
        }

        int[] FindPath(int start, int goal)
        {
            int mark = ++stamp;
            heapCount = 0;
            state[start] = mark;
            cost[start] = 0;
            parent[start] = -1;
            Push(start, 0);
            Vector2 goalPoint = points[goal];
            while (heapCount != 0)
            {
                int current = Pop();
                if (state[current] == -mark) continue;
                state[current] = -mark;
                if (current == goal)
                {
                    int length = 0;
                    for (int p = goal; p != -1; p = parent[p]) length++;
                    var route = new int[length];
                    for (int p = goal; p != -1; p = parent[p]) route[--length] = p;
                    return route;
                }

                int neighbours = OpenEdges(current);
                int edgeIndex = current * Directions.Length;
                for (int direction = 0; neighbours != 0; direction++, neighbours >>= 1)
                {
                    if ((neighbours & 1) == 0) continue;
                    int next = current + neighborOffsets[direction];
                    if (state[next] == -mark) continue;
                    float distance = cost[current] + edgeLength[edgeIndex + direction];
                    if (state[next] == mark && distance >= cost[next]) continue;
                    state[next] = mark;
                    cost[next] = distance;
                    parent[next] = current;
                    Push(next, distance + Vector2.Distance(points[next], goalPoint));
                }
            }
            return Array.Empty<int>();
        }

        void Push(int cellIndex, float priority)
        {
            if (heapCount == heap.Length) Array.Resize(ref heap, heap.Length * 2);
            int i = heapCount++;
            while (i > 0)
            {
                int previous = (i - 1) / 2;
                if (heap[previous].Priority <= priority) break;
                heap[i] = heap[previous];
                i = previous;
            }
            heap[i] = (cellIndex, priority);
        }

        int Pop()
        {
            int result = heap[0].Cell;
            var last = heap[--heapCount];
            if (heapCount == 0) return result;
            int i = 0;
            while (i * 2 + 1 < heapCount)
            {
                int child = i * 2 + 1;
                if (child + 1 < heapCount && heap[child + 1].Priority < heap[child].Priority) child++;
                if (heap[child].Priority >= last.Priority) break;
                heap[i] = heap[child];
                i = child;
            }
            heap[i] = last;
            return result;
        }
    }
}
