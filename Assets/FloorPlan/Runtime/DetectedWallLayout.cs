using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    internal static class DetectedWallLayout
    {
        private const float MinimumDoor = 0.65f;
        private const float MaximumDoor = 2.05f;
        private const float MinimumColumn = 0.45f;
        private const float MaximumColumn = 1.5f;
        private const float MinimumWindow = 0.5f;
        private const float MaximumWindow = 4f;
        internal const float WindowSill = 0.9f;
        internal const float WindowTop = 2.1f;

        internal static List<WallSegment> Complete(IReadOnlyList<WallSegment> detected, Texture2D image, float metersPerPixel,
            bool openClosedRooms = true)
        {
            // Diagonal walls take no part in the straight-wall joining below; they are added back at the end.
            var diagonals = detected.Where(wall => wall.Start.x != wall.End.x && wall.Start.y != wall.End.y).ToList();
            var walls = detected.Where(wall => wall.Start.x == wall.End.x || wall.Start.y == wall.End.y).ToList();
            Color32[] pixels = image.GetPixels32();
            while (TryFindJoin(walls, FindSwing, out var join))
            {
                WallSegment first = walls[join.first];
                WallSegment second = walls[join.second];
                bool vertical = Vertical(first);
                float start = Along(first.Start, vertical);
                float near = Along(first.End, vertical) - start;
                float far = Along(second.Start, vertical) - start;
                float axis = Across(first, vertical);
                var openings = first.Openings.ToList();
                openings.Add(new WallOpening((near + far) * 0.5f, far - near, join.swing));
                openings.AddRange(second.Openings.Select(opening => opening.Shifted(far)));
                // Use the existing centerline so an already connected corner stays connected.
                walls[join.first] = new WallSegment(first.Start, Point(Along(second.End, vertical), axis, vertical),
                    first.Thickness, openings.ToArray());
                walls.RemoveAt(join.second);
            }
            for (int i = 0; i < walls.Count; i++)
            {
                AttachCornerDoor(walls, i, atStart: true, FindSwing);
                AttachCornerDoor(walls, i, atStart: false, FindSwing);
            }
            var columnGaps = AddColumns(walls, point => HasInk(point / metersPerPixel));
            AddWindows(walls, columnGaps, point => HasInk(point / metersPerPixel, 1), metersPerPixel);
            walls.AddRange(diagonals);
            if (!openClosedRooms)
                return walls;
            // A room whose door was not recognised would trap the visitor: open the shared wall so it can be entered.
            List<RoomReachability.AutoDoor> autoDoors = RoomReachability.EnsureConnected(walls, out int isolatedRooms);
            foreach (RoomReachability.AutoDoor door in autoDoors)
                Debug.LogWarning($"Floor plan: no door found for a {door.RoomArea:F1} m2 room, so a doorway was added " +
                                 $"at {door.Center:F2} m along wall {door.Wall}.");
            if (isolatedRooms > 0)
                Debug.LogWarning($"Floor plan: {isolatedRooms} closed room(s) have no wall shared with the main space and cannot be entered.");
            return walls;

            DoorSwing FindSwing(Vector2 start, Vector2 end)
            {
                Vector2 a = start / metersPerPixel;
                Vector2 b = end / metersPerPixel;
                Vector2 axis = (b - a).normalized;
                Vector2 normal = Vector2.Perpendicular(axis);
                float radius = Vector2.Distance(a, b);
                if (SwingAt(a, axis, normal, radius)) return DoorSwing.StartLeft;
                if (SwingAt(a, axis, -normal, radius)) return DoorSwing.StartRight;
                if (SwingAt(b, -axis, normal, radius)) return DoorSwing.EndLeft;
                if (SwingAt(b, -axis, -normal, radius)) return DoorSwing.EndRight;
                return DoorSwing.Unspecified;
            }

            bool SwingAt(Vector2 jamb, Vector2 axis, Vector2 normal, float width)
            {
                // The hinge symbol can sit on either face of a thick jamb rather than on the wall centerline.
                float step = 0.035f / metersPerPixel;
                for (int along = -2; along <= 2; along++)
                for (int across = -2; across <= 2; across++)
                {
                    Vector2 hinge = jamb + (axis * along + normal * across) * step;
                    int leaf = 0;
                    for (int sample = 2; sample <= 8; sample++)
                        if (HasInk(hinge + normal * (width * sample / 10f)))
                            leaf++;
                    if (leaf < 5)
                        continue;

                    for (int adjustment = -2; adjustment <= 2; adjustment++)
                    {
                        float radius = width + adjustment * step;
                        int arc = 0;
                        for (int degrees = 16; degrees <= 76; degrees += 10)
                        {
                            float angle = degrees * Mathf.Deg2Rad;
                            if (HasInk(hinge + radius * (axis * Mathf.Cos(angle) + normal * Mathf.Sin(angle))))
                                arc++;
                        }
                        if (arc >= 6)
                            return true;
                    }
                }
                return false;
            }

            bool HasInk(Vector2 point, int radius = -1)
            {
                if (radius < 0)
                    radius = Mathf.Clamp(Mathf.RoundToInt(0.023f / metersPerPixel), 1, 5);
                int x = Mathf.RoundToInt(point.x);
                int y = Mathf.RoundToInt(point.y);
                for (int row = Mathf.Max(0, y - radius); row <= Mathf.Min(image.height - 1, y + radius); row++)
                for (int column = Mathf.Max(0, x - radius); column <= Mathf.Min(image.width - 1, x + radius); column++)
                {
                    Color32 pixel = pixels[row * image.width + column];
                    if (pixel.a > 127 && (pixel.r + pixel.g + pixel.b) / 3 < 195)
                        return true;
                }
                return false;
            }
        }

        // The width of one drawn door leaf at this scale, or 0 when the drawing shows no door.
        internal static float DoorLeafWidth(IReadOnlyList<WallSegment> detected, Texture2D image, float metersPerPixel)
        {
            if (detected.Count == 0)
                return 0f;
            var doors = Complete(detected, image, metersPerPixel, openClosedRooms: false)
                .SelectMany(wall => wall.Openings).Where(opening => !opening.IsWindow).ToArray();
            float[] leaves = doors.Where(door => door.Swing != DoorSwing.Unspecified).Select(door => door.Width).ToArray();
            if (leaves.Length == 0) // A double door has no single swing; each leaf is half of it.
                leaves = doors.Where(door => door.Width >= 1.4f).Select(door => door.Width * 0.5f).ToArray();
            return leaves.Length == 0 ? 0f : leaves.OrderBy(width => width).ElementAt(leaves.Length / 2);
        }

        // A square box crossed by one diagonal marks a column. It sits in a gap of an otherwise straight wall,
        // so the gap must be filled with solid wall instead of being left open like a doorway.
        private static HashSet<(float, float)> AddColumns(List<WallSegment> walls, System.Func<Vector2, bool> hasInk)
        {
            var filled = new HashSet<(float, float)>();
            var columns = new List<WallSegment>();
            for (int i = 0; i < walls.Count; i++)
            for (int j = 0; j < walls.Count; j++)
            {
                if (i == j)
                    continue;
                WallSegment first = walls[i];
                WallSegment second = walls[j];
                bool vertical = Vertical(first);
                if (Vertical(second) != vertical || Mathf.Abs(Across(first, vertical) - Across(second, vertical)) > 0.008f ||
                    Mathf.Abs(first.Thickness - second.Thickness) > 0.008f)
                    continue;
                float from = Along(first.End, vertical);
                float to = Along(second.Start, vertical);
                float width = to - from;
                if (width < MinimumColumn || width > MaximumColumn || CrossesWall(walls, i, j, vertical, from, to))
                    continue;

                float axis = Across(first, vertical);
                float thickness = first.Thickness;
                foreach (float side in new[] { 1f, -1f })
                {
                    // The box starts at the wall's outer face and reaches inward by the same length as the gap is wide.
                    float outer = axis - side * thickness * 0.5f;
                    float inner = outer + side * width;
                    if (!HasDiagonal(from, to, outer, inner, vertical, hasInk))
                        continue;
                    float center = (outer + inner) * 0.5f;
                    columns.Add(new WallSegment(Point(from, center, vertical), Point(to, center, vertical), width));
                    filled.Add((from, to));
                    break;
                }
            }
            walls.AddRange(columns);
            return filled;
        }

        // A gap in a straight wall that is crossed by thin lines running along the wall (the wall faces and the glass
        // line of a window symbol) is a window: the wall stays solid below the sill and above the head.
        private static void AddWindows(List<WallSegment> walls, HashSet<(float, float)> columnGaps, System.Func<Vector2, bool> hasInk, float pixel)
        {
            // Windows sit in the outer walls. A gap with lines inside an inner wall is a sliding or folding door, and
            // it must stay walkable, so it becomes a plain doorway instead of a window.
            float minX = walls.Min(wall => Mathf.Min(wall.Start.x, wall.End.x)), maxX = walls.Max(wall => Mathf.Max(wall.Start.x, wall.End.x));
            float minY = walls.Min(wall => Mathf.Min(wall.Start.y, wall.End.y)), maxY = walls.Max(wall => Mathf.Max(wall.Start.y, wall.End.y));
            bool merged = true;
            while (merged)
            {
                merged = false;
                for (int i = 0; i < walls.Count && !merged; i++)
                for (int j = 0; j < walls.Count && !merged; j++)
                {
                    if (i == j)
                        continue;
                    WallSegment first = walls[i];
                    WallSegment second = walls[j];
                    bool vertical = Vertical(first);
                    if (Vertical(second) != vertical || Mathf.Abs(Across(first, vertical) - Across(second, vertical)) > 0.008f ||
                        Mathf.Abs(first.Thickness - second.Thickness) > 0.008f)
                        continue;
                    float from = Along(first.End, vertical);
                    float to = Along(second.Start, vertical);
                    float width = to - from;
                    if (width < MinimumWindow || width > MaximumWindow || columnGaps.Contains((from, to)) ||
                        CrossesWall(walls, i, j, vertical, from, to))
                        continue;
                    float axis = Across(first, vertical);
                    // Two door leaves standing out from the jambs make a double door, which must stay a walk-through doorway.
                    float low = vertical ? minX : minY, high = vertical ? maxX : maxY;
                    bool exterior = Mathf.Abs(axis - low) < 0.35f || Mathf.Abs(axis - high) < 0.35f;
                    bool doubleDoor = width >= MinimumDoor * 1.5f && HasLeaf(from, 1f, width, axis, vertical, hasInk, pixel) &&
                        HasLeaf(to, -1f, width, axis, vertical, hasInk, pixel);
                    if (!doubleDoor && width > MaximumDoor && !exterior)
                        continue;
                    // A sliding door can also be a single line beside the wall, along which its panel moves.
                    bool sliding = !exterior && width >= MinimumDoor && width <= 1.3f &&
                        CountLines(from, to, axis, first.Thickness + 0.2f, vertical, hasInk, pixel) >= 1;
                    if (!doubleDoor && !sliding && CountLines(from, to, axis, first.Thickness, vertical, hasInk, pixel) < 2)
                        continue;

                    float start = Along(first.Start, vertical);
                    var openings = first.Openings.ToList();
                    openings.Add(doubleDoor || !exterior
                        ? new WallOpening((from + to) * 0.5f - start, width, DoorSwing.Unspecified)
                        : new WallOpening((from + to) * 0.5f - start, width, DoorSwing.Unspecified, WindowSill, WindowTop));
                    openings.AddRange(second.Openings.Select(opening => opening.Shifted(to - start)));
                    walls[i] = new WallSegment(first.Start, Point(Along(second.End, vertical), axis, vertical), first.Thickness, openings.ToArray());
                    walls.RemoveAt(j);
                    merged = true;
                }
            }
        }

        // A door leaf is a line that stands out from the jamb at a right angle, about half the gap long.
        private static bool HasLeaf(float jamb, float direction, float width, float axis, bool vertical, System.Func<Vector2, bool> hasInk, float pixel)
        {
            float leaf = width * 0.5f;
            foreach (float side in new[] { 1f, -1f })
            for (int shift = -3; shift <= 3; shift++)
            {
                // The line may sit on either face of a thick jamb, so try a few offsets along the wall.
                float along = jamb + direction * shift * pixel * 2f;
                int hits = 0;
                for (int sample = 2; sample <= 8; sample++)
                    if (hasInk(Point(along, axis + side * (0.06f + leaf * sample / 10f), vertical)))
                        hits++;
                if (hits >= 6)
                    return true;
            }
            return false;
        }

        // Counts separate thin lines that run along the whole gap, looking across the wall's thickness.
        private static int CountLines(float from, float to, float axis, float thickness, bool vertical, System.Func<Vector2, bool> hasInk, float pixel)
        {
            // One sample row per pixel across the wall (a little beyond both faces), so thin lines stay separate.
            int rows = Mathf.Max(5, Mathf.CeilToInt(thickness / pixel) + 3);
            int steps = Mathf.Max(8, Mathf.CeilToInt((to - from) / 0.03f));
            int lines = 0;
            bool previous = false;
            for (int row = 0; row < rows; row++)
            {
                float across = axis + (row - (rows - 1) * 0.5f) * pixel;
                int hits = 0;
                for (int step = 1; step < steps; step++)
                    if (hasInk(Point(Mathf.Lerp(from, to, step / (float)steps), across, vertical)))
                        hits++;
                bool line = hits >= (steps - 1) * 0.9f;
                if (line && !previous)
                    lines++;
                previous = line;
            }
            return lines;
        }

        private static bool HasDiagonal(float from, float to, float acrossA, float acrossB, bool vertical, System.Func<Vector2, bool> hasInk)
        {
            for (int diagonal = 0; diagonal < 2; diagonal++)
            {
                int hits = 0;
                for (int sample = 1; sample <= 9; sample++)
                {
                    float t = sample / 10f;
                    float along = Mathf.Lerp(from, to, t);
                    float across = diagonal == 0 ? Mathf.Lerp(acrossA, acrossB, t) : Mathf.Lerp(acrossB, acrossA, t);
                    if (hasInk(Point(along, across, vertical)))
                        hits++;
                }
                if (hits >= 8)
                    return true;
            }
            return false;
        }

        private static bool TryFindJoin(List<WallSegment> walls, System.Func<Vector2, Vector2, DoorSwing> findSwing,
            out (int first, int second, DoorSwing swing) join)
        {
            join = (-1, -1, DoorSwing.Unspecified);
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < walls.Count; i++)
            for (int j = 0; j < walls.Count; j++)
            {
                if (i == j)
                    continue;
                WallSegment first = walls[i];
                WallSegment second = walls[j];
                bool vertical = Vertical(first);
                if (Vertical(second) != vertical || Mathf.Abs(Across(first, vertical) - Across(second, vertical)) > 0.008f ||
                    Mathf.Abs(first.Thickness - second.Thickness) > 0.008f)
                    continue;
                float from = Along(first.End, vertical);
                float to = Along(second.Start, vertical);
                float width = to - from;
                if (width < MinimumDoor || width >= nearest || width > MaximumDoor)
                    continue;
                if (CrossesWall(walls, i, j, vertical, from, to))
                    continue;
                DoorSwing swing = findSwing(first.End, second.Start);
                if (swing == DoorSwing.Unspecified)
                    continue;
                nearest = width;
                join = (i, j, swing);
            }
            return join.first >= 0;
        }

        private static void AttachCornerDoor(List<WallSegment> walls, int index, bool atStart, System.Func<Vector2, Vector2, DoorSwing> findSwing)
        {
            WallSegment wall = walls[index];
            bool vertical = Vertical(wall);
            float axis = Across(wall, vertical);
            float jamb = Along(atStart ? wall.Start : wall.End, vertical);
            float direction = atStart ? -1f : 1f;
            for (int i = 0; i < walls.Count; i++)
            {
                WallSegment boundary = walls[i];
                if (Vertical(boundary) == vertical || DistanceFromSpan(boundary, axis, !vertical) > 0.02f)
                    continue;
                float corner = Across(boundary, !vertical);
                float face = corner - direction * boundary.Thickness * 0.5f;
                float width = direction * (face - jamb);
                if (width < MinimumDoor || width > MaximumDoor)
                    continue;

                float low = Mathf.Min(jamb, face);
                float high = Mathf.Max(jamb, face);
                if (CrossesWall(walls, index, i, vertical, low, high))
                    continue;
                DoorSwing swing = findSwing(Point(low, axis, vertical), Point(high, axis, vertical));
                if (swing == DoorSwing.Unspecified)
                    continue;

                float oldStart = Along(wall.Start, vertical);
                float newStart = atStart ? corner : oldStart;
                var openings = wall.Openings.Select(opening => opening.Shifted(oldStart - newStart)).ToList();
                openings.Add(new WallOpening((low + high) * 0.5f - newStart, width, swing));
                walls[index] = new WallSegment(Point(newStart, axis, vertical), atStart ? wall.End : Point(corner, axis, vertical),
                    wall.Thickness, openings.OrderBy(opening => opening.Center).ToArray());
                return;
            }
        }

        private static bool CrossesWall(List<WallSegment> walls, int first, int second, bool vertical, float from, float to)
        {
            float axis = Across(walls[first], vertical);
            for (int i = 0; i < walls.Count; i++)
            {
                if (i == first || i == second)
                    continue;
                WallSegment other = walls[i];
                if (Vertical(other) == vertical)
                {
                    if (Mathf.Abs(Across(other, vertical) - axis) < 0.15f &&
                        Along(other.Start, vertical) < to && Along(other.End, vertical) > from)
                        return true;
                }
                else
                {
                    float station = Across(other, !vertical);
                    if (station > from + 0.03f && station < to - 0.03f && DistanceFromSpan(other, axis, !vertical) <= other.Thickness * 0.5f)
                        return true;
                }
            }
            return false;
        }

        private static float DistanceFromSpan(WallSegment wall, float station, bool vertical) =>
            Mathf.Max(0f, Mathf.Max(Along(wall.Start, vertical) - station, station - Along(wall.End, vertical)));
        private static bool Vertical(WallSegment wall) => wall.Start.x == wall.End.x;
        private static float Across(WallSegment wall, bool vertical) => Along(wall.Start, !vertical);
        private static float Along(Vector2 point, bool vertical) => vertical ? point.y : point.x;
        private static Vector2 Point(float along, float across, bool vertical) => vertical ? new Vector2(across, along) : new Vector2(along, across);
    }
}
