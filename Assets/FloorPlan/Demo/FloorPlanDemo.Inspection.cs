using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    internal readonly struct SpaceMetrics
    {
        public readonly float FloorArea, CeilingHeight, OccupiedArea;
        public readonly int FurnitureCount;

        public SpaceMetrics(float floorArea, float ceilingHeight, float occupiedArea, int furnitureCount)
        {
            FloorArea = floorArea;
            CeilingHeight = ceilingHeight;
            OccupiedArea = occupiedArea;
            FurnitureCount = furnitureCount;
        }

        public float OccupancyPercent => FloorArea > 0f ? Mathf.Clamp01(OccupiedArea / FloorArea) * 100f : 0f;
    }

    public sealed partial class FloorPlanDemo
    {
        // Only generated room geometry can be measured, not the controllers, UI or outdoor ground.
        internal bool IsMeasurementSurface(Collider hit)
        {
            Transform target = hit.transform;
            var wall = hit.GetComponentInParent<EditableWall>();
            if (wall != null && walls != null && walls.Contains(wall)) return true;
            return IsInside(floorSurfaces) || IsInside(ceilingSurfaces) || IsInside(furnitureRoot);

            bool IsInside(GameObject root) => root != null && (target == root.transform || target.IsChildOf(root.transform));
        }

        internal SpaceMetrics ReadSpaceMetrics()
        {
            if (footprint == null || footprint.Count == 0) return default;

            // FloorPlanFootprint produces non-overlapping rectangular strips in world X/Z coordinates.
            float floorArea = footprint.Sum(strip => strip.width * strip.height);
            var boxes = new List<Rect>();
            int count = 0;
            foreach (GameObject item in FurnitureItems())
            {
                if (item == null || !item.activeInHierarchy) continue;
                count++;
                var collider = item.GetComponent<BoxCollider>();
                Bounds bounds = collider != null ? collider.bounds : ItemBounds(item);
                if (bounds.size.x > 0f && bounds.size.z > 0f)
                    boxes.Add(Rect.MinMaxRect(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z));
            }

            // Clip the projected outer boxes to the floor and take their union, not their sum.
            // Overlapping furniture is counted only once, and parts outside the floor are excluded.
            float occupied = 0f;
            foreach (Rect strip in footprint)
            {
                var clipped = new List<Rect>();
                foreach (Rect box in boxes)
                {
                    float x0 = Mathf.Max(strip.xMin, box.xMin), x1 = Mathf.Min(strip.xMax, box.xMax);
                    float z0 = Mathf.Max(strip.yMin, box.yMin), z1 = Mathf.Min(strip.yMax, box.yMax);
                    if (x1 > x0 && z1 > z0) clipped.Add(Rect.MinMaxRect(x0, z0, x1, z1));
                }
                occupied += ProjectedUnionArea(clipped);
            }
            return new SpaceMetrics(floorArea, Mathf.Max(0f, ceilingY - floorY), occupied, count);
        }

        internal static float ProjectedUnionArea(IReadOnlyList<Rect> rectangles)
        {
            if (rectangles.Count == 0) return 0f;
            var edges = rectangles.SelectMany(r => new[] { r.xMin, r.xMax }).Distinct().OrderBy(x => x).ToArray();
            float area = 0f;
            for (int i = 1; i < edges.Length; i++)
            {
                float left = edges[i - 1], right = edges[i];
                var spans = rectangles.Where(r => r.xMin < right && r.xMax > left).OrderBy(r => r.yMin);
                float length = 0f, start = 0f, end = 0f;
                bool first = true;
                foreach (Rect span in spans)
                {
                    if (first || span.yMin > end)
                    {
                        if (!first) length += end - start;
                        start = span.yMin;
                        end = span.yMax;
                        first = false;
                    }
                    else end = Mathf.Max(end, span.yMax);
                }
                if (!first) length += end - start;
                area += (right - left) * length;
            }
            return area;
        }
    }
}
