using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    public static class WallConnections
    {
        // All distances use the input units. The editor supplies the units per meter for pixel geometry.
        public static bool TryEdit(IReadOnlyList<WallSegment> walls, int selected, WallSegment replacement,
            float unitsPerMeter, float minimumLength, out WallSegment[] result)
        {
            result = walls.ToArray();
            WallSegment source = walls[selected];
            if (!Valid(replacement, minimumLength))
                return false;
            result[selected] = replacement;

            for (int i = 0; i < walls.Count; i++)
            {
                if (i == selected)
                    continue;
                WallSegment neighbor = walls[i];
                Vector2 start = neighbor.Start;
                Vector2 end = neighbor.End;
                if (TryFindJoin(source, replacement, neighbor, unitsPerMeter, out Vector2 join, out bool atStart))
                {
                    if (atStart)
                        start = join;
                    else
                        end = join;
                }
                else if (Mathf.Abs(Cross((source.End - source.Start).normalized, (end - start).normalized)) < 0.1f)
                {
                    float tolerance = 0.01f * unitsPerMeter;
                    start = FollowSharedEnd(start, source, replacement, tolerance);
                    end = FollowSharedEnd(end, source, replacement, tolerance);
                }

                if (start == neighbor.Start && end == neighbor.End)
                    continue;
                if (Vector2.Dot(end - start, neighbor.End - neighbor.Start) <= 0f)
                    return false;

                WallSegment updated = neighbor.WithGeometry(start, end, neighbor.Thickness);
                // Keep doorways measured from the untouched end when the start of their wall moves.
                if (start != neighbor.Start && end == neighbor.End && neighbor.Openings.Count > 0)
                {
                    float lengthChange = Vector2.Distance(start, end) - Vector2.Distance(neighbor.Start, neighbor.End);
                    updated = new WallSegment(start, end, neighbor.Thickness,
                        neighbor.Openings.Select(door => door.Shifted(lengthChange)).ToArray());
                }
                if (!Valid(updated, minimumLength))
                    return false;
                result[i] = updated;
            }
            return true;
        }

        // The selected wall and all walls that continue it end to end in the same direction. Units are meters.
        public static List<int> InLine(IReadOnlyList<WallSegment> walls, int selected)
        {
            const float gap = 0.06f;
            Vector2 axis = (walls[selected].End - walls[selected].Start).normalized;
            var line = new List<int> { selected };
            for (int next = 0; next < line.Count; next++)
            {
                WallSegment wall = walls[line[next]];
                for (int i = 0; i < walls.Count; i++)
                {
                    WallSegment other = walls[i];
                    if (line.Contains(i) || Mathf.Abs(Cross(axis, (other.End - other.Start).normalized)) > 0.02f ||
                        Mathf.Abs(Cross(axis, other.Start - wall.Start)) > (wall.Thickness + other.Thickness) * 0.5f + 0.01f)
                        continue;
                    float a = Vector2.Dot(axis, wall.Start), b = Vector2.Dot(axis, wall.End);
                    float c = Vector2.Dot(axis, other.Start), d = Vector2.Dot(axis, other.End);
                    float apart = Mathf.Max(Mathf.Min(a, b), Mathf.Min(c, d)) - Mathf.Min(Mathf.Max(a, b), Mathf.Max(c, d));
                    if (Mathf.Abs(apart) <= gap)
                        line.Add(i);
                }
            }
            return line;
        }

        private static bool TryFindJoin(WallSegment source, WallSegment replacement, WallSegment neighbor,
            float unitsPerMeter, out Vector2 join, out bool atStart)
        {
            join = default;
            atStart = false;
            Vector2 sourceDelta = source.End - source.Start;
            Vector2 neighborDelta = neighbor.End - neighbor.Start;
            float sourceLength = sourceDelta.magnitude;
            float neighborLength = neighborDelta.magnitude;
            Vector2 sourceAxis = sourceDelta / sourceLength;
            Vector2 neighborAxis = neighborDelta / neighborLength;
            float cross = Cross(sourceAxis, neighborAxis);
            if (Mathf.Abs(cross) < 0.1f)
                return false;

            Vector2 difference = neighbor.Start - source.Start;
            float alongSource = Cross(difference, neighborAxis) / cross;
            float alongNeighbor = Cross(difference, sourceAxis) / cross;
            float sourceReach = neighbor.Thickness * 0.5f + 0.05f * unitsPerMeter;
            float neighborReach = source.Thickness * 0.5f + 0.05f * unitsPerMeter;
            if (alongSource < -sourceReach || alongSource > sourceLength + sourceReach)
                return false;
            atStart = Mathf.Abs(alongNeighbor) <= Mathf.Abs(neighborLength - alongNeighbor);
            float nearEnd = atStart ? 0f : neighborLength;
            if (Mathf.Abs(alongNeighbor - nearEnd) > neighborReach)
                return false;

            // A doorway in the host wall is open space and cannot anchor another wall.
            foreach (WallOpening opening in source.Openings)
                if (alongSource > opening.Start && alongSource < opening.End)
                    return false;

            Vector2 oldJoin = source.Start + sourceAxis * alongSource;
            Vector2 newDelta = replacement.End - replacement.Start;
            float newLength = newDelta.magnitude;
            Vector2 newAxis = newDelta / newLength;
            float alongNew = Vector2.Dot(oldJoin - replacement.Start, newAxis);
            if (alongSource <= sourceReach)
                alongNew = alongSource;
            else if (alongSource >= sourceLength - sourceReach)
                alongNew = newLength + alongSource - sourceLength;
            join = replacement.Start + newAxis * Mathf.Clamp(alongNew, 0f, newLength);
            return Vector2.Distance(oldJoin, join) > 0.00001f * unitsPerMeter;
        }

        private static Vector2 FollowSharedEnd(Vector2 endpoint, WallSegment source, WallSegment replacement, float tolerance)
        {
            if (Vector2.Distance(endpoint, source.Start) <= tolerance)
                return replacement.Start;
            if (Vector2.Distance(endpoint, source.End) <= tolerance)
                return replacement.End;
            return endpoint;
        }

        private static bool Valid(WallSegment wall, float minimumLength)
        {
            float length = Vector2.Distance(wall.Start, wall.End);
            return length >= minimumLength && !float.IsInfinity(length) && wall.OpeningsFit();
        }

        private static float Cross(Vector2 first, Vector2 second) => first.x * second.y - first.y * second.x;
    }
}
