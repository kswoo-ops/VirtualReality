using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    internal static class AutomaticFurnitureLayout
    {
        internal static List<(DemoFurniture.Kind kind, Rect area, int turns)> Arrange(
            IReadOnlyList<Rect> floor, IReadOnlyList<EditableWall> walls, IReadOnlyList<Rect> doorwayClearances)
        {
            var result = new List<(DemoFurniture.Kind, Rect, int)>();
            if (floor.Count == 0)
                return result;

            var occupied = walls.Select(wall => OnFloor(wall.GetComponent<Renderer>().bounds)).ToList();
            var bounds = Rect.MinMaxRect(floor.Min(strip => strip.xMin), floor.Min(strip => strip.yMin),
                floor.Max(strip => strip.xMax), floor.Max(strip => strip.yMax));
            var centers = floor.OrderByDescending(Area).Select(strip => strip.center).ToList();
            float step = Mathf.Max(0.45f, Mathf.Max(bounds.width, bounds.height) / 100f);
            for (float z = bounds.yMin + step / 2f; z < bounds.yMax; z += step)
            for (float x = bounds.xMin + step / 2f; x < bounds.xMax; x += step)
                centers.Add(new Vector2(x, z));

            int tableLimit = Mathf.Clamp(Mathf.FloorToInt(floor.Sum(Area) / 12f), 1, 8);
            int tables = 0;
            foreach (Vector2 center in centers)
            {
                if (tables >= tableLimit)
                    break;
                for (int turns = 0; turns < 2; turns++)
                {
                    Vector2 axis = turns == 0 ? Vector2.up : Vector2.right;
                    Vector2 tableSize = turns == 0 ? new Vector2(1.15f, 0.70f) : new Vector2(0.70f, 1.15f);
                    Rect cluster = Centered(center, turns == 0 ? new Vector2(1.15f, 1.95f) : new Vector2(1.95f, 1.15f));
                    if (!Fits(cluster))
                        continue;
                    result.Add((DemoFurniture.Kind.Table, Centered(center, tableSize), turns));
                    result.Add((DemoFurniture.Kind.Chair, Centered(center + axis * 0.72f, Vector2.one * 0.46f), turns + 2));
                    result.Add((DemoFurniture.Kind.Chair, Centered(center - axis * 0.72f, Vector2.one * 0.46f), turns));
                    occupied.Add(cluster);
                    tables++;
                    break;
                }
            }

            // Small rooms may have room for one table even when a full seating group will not fit.
            if (tables == 0)
            {
                foreach (Vector2 center in centers)
                {
                    Rect table = Centered(center, new Vector2(0.85f, 0.60f));
                    if (!Fits(table))
                        continue;
                    result.Add((DemoFurniture.Kind.Table, table, 0));
                    occupied.Add(table);
                    break;
                }
            }

            // Prefer locations beside an existing wall for storage, leaving the clear center for seating.
            Rect[] wallBounds = walls.Select(wall => OnFloor(wall.GetComponent<Renderer>().bounds)).ToArray();
            foreach (Vector2 center in centers.OrderBy(center => wallBounds.Min(wall => DistanceSquared(center, wall))))
            {
                Rect nearest = wallBounds.OrderBy(wall => DistanceSquared(center, wall)).First();
                bool across = nearest.width >= nearest.height;
                Rect counter = Centered(center, across ? new Vector2(1.35f, 0.55f) : new Vector2(0.55f, 1.35f));
                if (!Fits(counter))
                    continue;
                result.Add((DemoFurniture.Kind.Counter, counter, across ? 0 : 1));
                break;
            }
            return result;

            bool Fits(Rect item)
            {
                const float aisle = 0.75f;
                Rect clear = Rect.MinMaxRect(item.xMin - aisle, item.yMin - aisle, item.xMax + aisle, item.yMax + aisle);
                return !occupied.Any(rect => rect.Overlaps(clear)) && !doorwayClearances.Any(rect => rect.Overlaps(item)) &&
                    floor.Sum(strip => OverlapArea(strip, clear)) >= Area(clear) - 0.001f;
            }
        }

        internal static Rect DoorwayClearance(Vector2 start, Vector2 end)
        {
            Vector2 axis = (end - start).normalized;
            Vector2 across = Vector2.Perpendicular(axis);
            Vector2 margin = new Vector2(Mathf.Abs(axis.x), Mathf.Abs(axis.y)) * 0.20f +
                new Vector2(Mathf.Abs(across.x), Mathf.Abs(across.y)) * 1.25f;
            Vector2 min = Vector2.Min(start, end) - margin;
            Vector2 max = Vector2.Max(start, end) + margin;
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Rect OnFloor(Bounds bounds) => Rect.MinMaxRect(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z);
        private static Rect Centered(Vector2 center, Vector2 size) => new Rect(center - size * 0.5f, size);
        private static float Area(Rect rect) => rect.width * rect.height;
        private static float OverlapArea(Rect a, Rect b) =>
            Mathf.Max(0f, Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin)) *
            Mathf.Max(0f, Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin));
        private static float DistanceSquared(Vector2 point, Rect rect) => (point - new Vector2(
            Mathf.Clamp(point.x, rect.xMin, rect.xMax), Mathf.Clamp(point.y, rect.yMin, rect.yMax))).sqrMagnitude;
    }
}
