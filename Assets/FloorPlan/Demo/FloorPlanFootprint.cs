using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    internal sealed class FloorPlanFootprint
    {
        private const float CornerTolerance = 0.12f;
        private const float MaximumDoorGap = 2.5f;
        private const float EdgeTolerance = 0.0001f;
        private readonly List<(int first, int second)> corners = new();
        private readonly List<(int first, int second)> doorGaps = new();

        internal FloorPlanFootprint(IReadOnlyList<EditableWall> walls)
        {
            Span[] spans = ReadSpans(walls);
            var connected = new bool[spans.Length * 2];
            for (int a = 0; a < spans.Length; a++)
            for (int b = a + 1; b < spans.Length; b++)
            {
                Span first = spans[a];
                Span second = spans[b];
                if (!Intersect(first, second, out float alongA, out float alongB))
                    continue;
                float tolerance = CornerTolerance + (first.Width + second.Width) * 0.5f;
                if (alongA < -tolerance || alongA > first.Length + tolerance ||
                    alongB < -tolerance || alongB > second.Length + tolerance)
                    continue;
                corners.Add((a, b));
                MarkConnected(a, alongA, first.Length, tolerance);
                MarkConnected(b, alongB, second.Length, tolerance);
            }

            for (int end = 0; end < connected.Length; end++)
            {
                if (connected[end])
                    continue;
                Span first = spans[end / 2];
                Vector2 point = Endpoint(first, end);
                Vector2 outward = (end & 1) == 0 ? -first.Direction : first.Direction;
                float nearest = MaximumDoorGap;
                int partner = -1;
                for (int other = end + 1; other < connected.Length; other++)
                {
                    if (connected[other] || end / 2 == other / 2)
                        continue;
                    Span second = spans[other / 2];
                    Vector2 otherOutward = (other & 1) == 0 ? -second.Direction : second.Direction;
                    if (Vector2.Dot(outward, otherOutward) > -0.97f)
                        continue;
                    Vector2 gap = Endpoint(second, other) - point;
                    float along = Vector2.Dot(gap, outward);
                    float across = Mathf.Abs(Cross(gap, outward));
                    if (along < -0.03f || gap.magnitude >= nearest || across > Mathf.Max(CornerTolerance, (first.Width + second.Width) / 2f))
                        continue;
                    partner = other;
                    nearest = gap.magnitude;
                }
                if (partner < 0)
                    continue;
                connected[partner] = true;
                doorGaps.Add((end, partner));
            }

            void MarkConnected(int wall, float along, float length, float tolerance)
            {
                if (along <= tolerance)
                    connected[wall * 2] = true;
                if (along >= length - tolerance)
                    connected[wall * 2 + 1] = true;
            }
        }

        internal List<Rect> Calculate(IReadOnlyList<EditableWall> walls)
        {
            Span[] spans = ReadSpans(walls);
            var minimum = new float[spans.Length];
            var maximum = spans.Select(span => span.Length).ToArray();
            foreach (var (first, second) in corners)
            {
                if (!Intersect(spans[first], spans[second], out float a, out float b))
                    continue;
                minimum[first] = Mathf.Min(minimum[first], a);
                maximum[first] = Mathf.Max(maximum[first], a);
                minimum[second] = Mathf.Min(minimum[second], b);
                maximum[second] = Mathf.Max(maximum[second], b);
            }

            var barriers = new List<Span>(spans.Length + doorGaps.Count);
            for (int i = 0; i < spans.Length; i++)
            {
                Span span = spans[i];
                barriers.Add(new Span(span.Start + span.Direction * minimum[i], span.Start + span.Direction * maximum[i], span.Width));
            }
            foreach (var (first, second) in doorGaps)
            {
                Span a = spans[first / 2];
                Span b = spans[second / 2];
                Vector2 start = Endpoint(a, first);
                Vector2 end = Endpoint(b, second);
                if ((end - start).sqrMagnitude > 0.000001f)
                    barriers.Add(new Span(start, end, Mathf.Min(a.Width, b.Width)));
            }

            if (barriers.Count == 0)
                return new List<Rect>();

            Rect[] bounds = barriers.Select(span => span.Bounds()).ToArray();
            float left = bounds.Min(rect => rect.xMin) - 0.2f;
            float right = bounds.Max(rect => rect.xMax) + 0.2f;
            float bottom = bounds.Min(rect => rect.yMin) - 0.2f;
            float top = bounds.Max(rect => rect.yMax) + 0.2f;
            float[] xs = Edges(bounds.SelectMany(rect => new[] { rect.xMin, rect.xMax }).Append(left).Append(right));
            float[] zs = Edges(bounds.SelectMany(rect => new[] { rect.yMin, rect.yMax }).Append(bottom).Append(top));
            bool raster = barriers.Any(span => !span.IsAxisAligned) || (long)xs.Length * zs.Length > 260000;
            if (raster)
            {
                float step = Mathf.Max(0.05f, Mathf.Max(right - left, top - bottom) / 420f);
                xs = Grid(left, right, step);
                zs = Grid(bottom, top, step);
            }

            int columns = xs.Length - 1;
            int rows = zs.Length - 1;
            var blocked = new bool[columns * rows];
            for (int i = 0; i < barriers.Count; i++)
            {
                Rect rect = bounds[i];
                int xStart = CellAt(xs, rect.xMin);
                int xEnd = CellAt(xs, rect.xMax);
                int zStart = CellAt(zs, rect.yMin);
                int zEnd = CellAt(zs, rect.yMax);
                for (int z = zStart; z <= zEnd; z++)
                for (int x = xStart; x <= xEnd; x++)
                {
                    var center = new Vector2((xs[x] + xs[x + 1]) * 0.5f, (zs[z] + zs[z + 1]) * 0.5f);
                    if (raster ? barriers[i].Contains(center) : rect.Contains(center))
                        blocked[z * columns + x] = true;
                }
            }

            var outside = new bool[blocked.Length];
            var pending = new Queue<int>();
            MarkOutside(0, 0);
            // With a coarse grid a wall can occupy a perimeter cell, so also seed the other edges.
            for (int x = 0; x < columns; x++) { MarkOutside(x, 0); MarkOutside(x, rows - 1); }
            for (int z = 0; z < rows; z++) { MarkOutside(0, z); MarkOutside(columns - 1, z); }
            while (pending.Count > 0)
            {
                int index = pending.Dequeue();
                int x = index % columns;
                int z = index / columns;
                MarkOutside(x - 1, z);
                MarkOutside(x + 1, z);
                MarkOutside(x, z - 1);
                MarkOutside(x, z + 1);
            }

            // Extend the slabs through the wall thickness, even when another wall splits it into several cells.
            var wallCoverage = new bool[blocked.Length];
            if (!raster)
            {
                for (int i = 0; i < barriers.Count; i++)
                {
                    Rect rect = bounds[i];
                    int xStart = CellAt(xs, rect.xMin);
                    int xEnd = CellAt(xs, rect.xMax) - 1;
                    int zStart = CellAt(zs, rect.yMin);
                    int zEnd = CellAt(zs, rect.yMax) - 1;
                    if (barriers[i].Direction.y == 0f)
                    {
                        for (int x = xStart; x <= xEnd; x++)
                        {
                            if (!Interior(x, zStart - 1) && !Interior(x, zEnd + 1))
                                continue;
                            for (int z = zStart; z <= zEnd; z++)
                                wallCoverage[z * columns + x] = true;
                        }
                    }
                    else
                    {
                        for (int z = zStart; z <= zEnd; z++)
                        {
                            if (!Interior(xStart - 1, z) && !Interior(xEnd + 1, z))
                                continue;
                            for (int x = xStart; x <= xEnd; x++)
                                wallCoverage[z * columns + x] = true;
                        }
                    }
                }
            }

            var strips = new List<Rect>();
            var prior = new Dictionary<(int start, int end), int>();
            var current = new Dictionary<(int start, int end), int>();
            for (int z = 0; z < rows; z++)
            {
                int x = 0;
                while (x < columns)
                {
                    if (!Covered(x, z)) { x++; continue; }
                    int start = x++;
                    while (x < columns && Covered(x, z))
                        x++;
                    var span = (start, x);
                    if (prior.TryGetValue(span, out int index))
                    {
                        Rect strip = strips[index];
                        strip.yMax = zs[z + 1];
                        strips[index] = strip;
                    }
                    else
                    {
                        index = strips.Count;
                        strips.Add(Rect.MinMaxRect(xs[start], zs[z], xs[x], zs[z + 1]));
                    }
                    current.Add(span, index);
                }
                (prior, current) = (current, prior);
                current.Clear();
            }
            return strips;

            void MarkOutside(int x, int z)
            {
                if (!InGrid(x, z))
                    return;
                int index = z * columns + x;
                if (outside[index] || blocked[index])
                    return;
                outside[index] = true;
                pending.Enqueue(index);
            }

            bool InGrid(int x, int z) => x >= 0 && x < columns && z >= 0 && z < rows;
            bool Interior(int x, int z) => InGrid(x, z) && !outside[z * columns + x] && !blocked[z * columns + x];
            bool Covered(int x, int z) => Interior(x, z) || wallCoverage[z * columns + x] || (blocked[z * columns + x] &&
                (Interior(x - 1, z) || Interior(x + 1, z) || Interior(x, z - 1) || Interior(x, z + 1) ||
                 Interior(x - 1, z - 1) || Interior(x - 1, z + 1) || Interior(x + 1, z - 1) || Interior(x + 1, z + 1)));
        }

        internal List<Rect> DoorwayClearances(IReadOnlyList<EditableWall> walls)
        {
            Span[] spans = ReadSpans(walls);
            var clearances = new List<Rect>();
            foreach (var (first, second) in doorGaps)
                clearances.Add(AutomaticFurnitureLayout.DoorwayClearance(Endpoint(spans[first / 2], first), Endpoint(spans[second / 2], second)));
            for (int i = 0; i < walls.Count; i++)
            {
                Span span = spans[i];
                foreach (WallOpening opening in walls[i].Openings)
                    clearances.Add(AutomaticFurnitureLayout.DoorwayClearance(
                        Vector2.Lerp(span.Start, span.End, opening.Start / walls[i].Length),
                        Vector2.Lerp(span.Start, span.End, opening.End / walls[i].Length)));
            }
            return clearances;
        }

        private static Span[] ReadSpans(IReadOnlyList<EditableWall> walls)
        {
            return walls.Select(wall =>
            {
                Transform transform = wall.transform;
                Vector3 start = transform.TransformPoint(Vector3.back * 0.5f);
                Vector3 end = transform.TransformPoint(Vector3.forward * 0.5f);
                var a = new Vector2(start.x, start.z);
                var b = new Vector2(end.x, end.z);
                return new Span(a, b, transform.TransformVector(Vector3.right).magnitude);
            }).ToArray();
        }

        private static Vector2 Endpoint(Span span, int index) => (index & 1) == 0 ? span.Start : span.End;
        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static bool Intersect(Span a, Span b, out float alongA, out float alongB)
        {
            float cross = Cross(a.Direction, b.Direction);
            if (Mathf.Abs(cross) < 0.5f)
            {
                alongA = alongB = 0f;
                return false;
            }
            Vector2 delta = b.Start - a.Start;
            alongA = Cross(delta, b.Direction) / cross;
            alongB = Cross(delta, a.Direction) / cross;
            return true;
        }

        private static float[] Grid(float minimum, float maximum, float step)
        {
            int count = Mathf.CeilToInt((maximum - minimum) / step);
            var edges = new float[count + 1];
            for (int i = 0; i <= count; i++)
                edges[i] = minimum + i * step;
            return edges;
        }

        private static float[] Edges(IEnumerable<float> values)
        {
            var edges = new List<float>();
            foreach (float value in values.OrderBy(value => value))
                if (edges.Count == 0 || value - edges[^1] > EdgeTolerance)
                    edges.Add(value);
            return edges.ToArray();
        }

        private static int CellAt(float[] edges, float value)
        {
            int index = System.Array.BinarySearch(edges, value);
            if (index < 0)
            {
                index = ~index;
                if (index == edges.Length || edges[index] - value > EdgeTolerance)
                    index--;
            }
            return Mathf.Clamp(index, 0, edges.Length - 2);
        }

        private readonly struct Span
        {
            internal readonly Vector2 Start;
            internal readonly Vector2 End;
            internal readonly Vector2 Direction;
            internal readonly float Width;
            internal readonly float Length;

            internal Span(Vector2 start, Vector2 end, float width)
            {
                if (Mathf.Abs(start.x - end.x) < 0.001f) end.x = start.x;
                if (Mathf.Abs(start.y - end.y) < 0.001f) end.y = start.y;
                Start = start;
                End = end;
                Width = width;
                Vector2 delta = end - start;
                Length = delta.magnitude;
                Direction = Length > 0.0001f ? delta / Length : Vector2.right;
            }

            internal bool IsAxisAligned => Direction.x == 0f || Direction.y == 0f;

            internal Rect Bounds()
            {
                // Square ends close junctions to the outside face of the intersecting wall.
                Vector2 padding = new Vector2(Mathf.Abs(Direction.x) + Mathf.Abs(Direction.y),
                    Mathf.Abs(Direction.x) + Mathf.Abs(Direction.y)) * (Width / 2f);
                Vector2 min = Vector2.Min(Start, End) - padding;
                Vector2 max = Vector2.Max(Start, End) + padding;
                return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            }

            internal bool Contains(Vector2 point)
            {
                Vector2 delta = point - Start;
                float along = Vector2.Dot(delta, Direction);
                float halfWidth = Width * 0.5f;
                return along >= -halfWidth && along <= Length + halfWidth && Mathf.Abs(Cross(delta, Direction)) <= halfWidth;
            }
        }
    }
}
