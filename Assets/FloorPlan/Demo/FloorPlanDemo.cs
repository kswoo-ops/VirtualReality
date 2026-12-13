using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    // This scene driver is only for testing. The production UI can call FloorPlanGenerator directly.
    [RequireComponent(typeof(FloorPlanGenerator))]
    public sealed class FloorPlanDemo : MonoBehaviour
    {
        [SerializeField] private Texture2D plan;
        [SerializeField] private Vector2 referenceStart = new Vector2(85f, 70f);
        [SerializeField] private Vector2 referenceEnd = new Vector2(485f, 70f);
        [SerializeField] private float referenceMeters = 8f;
        [SerializeField] private float wallHeight = 2.8f;
        [SerializeField] private List<DemoFurniture> furniture = new List<DemoFurniture>();
        private IReadOnlyList<EditableWall> walls;
        private bool ownsPreview;
        private GameObject preview;
        private GameObject furnitureRoot;

        private void Start()
        {
            ownsPreview = FindAnyObjectByType<Camera>() == null;
            GenerateDemo();
        }

        private void OnDestroy()
        {
            if (preview != null)
                Destroy(preview);
        }

        private void BuildPreview()
        {
            if (preview != null)
            {
                preview.SetActive(false);
                Destroy(preview);
            }
            preview = new GameObject("Demo Interior");

            var renderers = walls.Select(wall => wall.GetComponent<Renderer>()).ToArray();
            var wallBounds = renderers.Select(renderer => renderer.bounds).ToArray();
            Bounds bounds = wallBounds[0];
            for (int i = 1; i < wallBounds.Length; i++)
                bounds.Encapsulate(wallBounds[i]);

            var ceiling = new GameObject("Ceiling");
            ceiling.transform.SetParent(preview.transform);
            List<Rect> footprint = GetFootprint(wallBounds);
            foreach (Rect strip in footprint)
            {
                CreateSlab("Floor", preview.transform, strip, bounds.min.y - 0.06f, new Color(0.45f, 0.37f, 0.30f));
                CreateSlab("Ceiling panel", ceiling.transform, strip, bounds.max.y + 0.06f, new Color(0.88f, 0.86f, 0.80f));
            }
            foreach (Renderer renderer in renderers)
                Tint(renderer, new Color(0.76f, 0.72f, 0.64f));

            var fill = new GameObject("Fill Light").AddComponent<Light>();
            fill.transform.SetParent(preview.transform);
            fill.type = LightType.Directional;
            fill.intensity = 0.55f;
            fill.transform.rotation = Quaternion.Euler(47f, -30f, 0f);

            var overview = new GameObject("Overview Camera").AddComponent<Camera>();
            overview.transform.SetParent(preview.transform);
            overview.orthographic = true;
            overview.clearFlags = CameraClearFlags.SolidColor;
            overview.backgroundColor = new Color(0.15f, 0.18f, 0.22f);
            FrameOverview(overview, bounds);

            var obstacles = furnitureRoot == null ? wallBounds : wallBounds.Concat(
                furnitureRoot.GetComponentsInChildren<BoxCollider>().Where(collider => collider.enabled)
                    .Select(collider => collider.bounds)).ToArray();
            if (bounds.size.y < 1.2f || !TryFindSpawn(footprint, obstacles, bounds.min.y, out Vector3 spawn))
            {
                ceiling.SetActive(false);
                Debug.LogWarning("Walkthrough needs a clear interior and a wall height of at least 1.2 m.", this);
                return;
            }
            AddInteriorLights(footprint, bounds.max.y);
            var walker = new GameObject("Walkthrough").AddComponent<FloorPlanWalkthrough>();
            walker.transform.SetParent(preview.transform);
            walker.Initialize(overview, ceiling, spawn, bounds.size.y);
        }

        private static List<Rect> GetFootprint(Bounds[] walls)
        {
            // A wall opening can interrupt a span in one direction. Use the crossing spans to cover it.
            float[] xCuts = walls.SelectMany(wall => new[] { wall.min.x, wall.max.x }).Distinct().OrderBy(x => x).ToArray();
            var columns = new List<Rect>();
            for (int i = 1; i < xCuts.Length; i++)
            {
                float x = (xCuts[i] + xCuts[i - 1]) * 0.5f;
                float front = float.PositiveInfinity;
                float back = float.NegativeInfinity;
                foreach (Bounds wall in walls)
                {
                    if (x < wall.min.x || x > wall.max.x)
                        continue;
                    front = Mathf.Min(front, wall.min.z);
                    back = Mathf.Max(back, wall.max.z);
                }
                if (back > front)
                    columns.Add(Rect.MinMaxRect(xCuts[i - 1], front, xCuts[i], back));
            }

            float[] cuts = walls.SelectMany(wall => new[] { wall.min.z, wall.max.z }).Distinct().OrderBy(z => z).ToArray();
            var strips = new List<Rect>();
            for (int i = 1; i < cuts.Length; i++)
            {
                float z = (cuts[i] + cuts[i - 1]) * 0.5f;
                float left = float.PositiveInfinity;
                float right = float.NegativeInfinity;
                foreach (Bounds wall in walls)
                {
                    if (z < wall.min.z || z > wall.max.z)
                        continue;
                    left = Mathf.Min(left, wall.min.x);
                    right = Mathf.Max(right, wall.max.x);
                }
                foreach (Rect column in columns)
                {
                    if (z < column.yMin || z > column.yMax)
                        continue;
                    left = Mathf.Min(left, column.xMin);
                    right = Mathf.Max(right, column.xMax);
                }
                if (right <= left)
                    continue;
                if (strips.Count > 0)
                {
                    Rect previous = strips[strips.Count - 1];
                    if (previous.yMax == cuts[i - 1] && previous.xMin == left && previous.xMax == right)
                    {
                        previous.yMax = cuts[i];
                        strips[strips.Count - 1] = previous;
                        continue;
                    }
                }
                strips.Add(Rect.MinMaxRect(left, cuts[i - 1], right, cuts[i]));
            }
            return strips;
        }

        private static bool TryFindSpawn(List<Rect> footprint, Bounds[] walls, float floorY, out Vector3 spawn)
        {
            const float clearance = 0.33f;
            foreach (Rect strip in footprint.OrderByDescending(rect => rect.width * rect.height))
            {
                if (strip.width < 2f * clearance || strip.height < 2f * clearance)
                    continue;
                foreach (float zFraction in new[] { 0.25f, 0.5f, 0.75f })
                foreach (float xFraction in new[] { 0.5f, 0.25f, 0.75f })
                {
                    float x = Mathf.Clamp(Mathf.Lerp(strip.xMin, strip.xMax, xFraction), strip.xMin + clearance, strip.xMax - clearance);
                    float z = Mathf.Clamp(Mathf.Lerp(strip.yMin, strip.yMax, zFraction), strip.yMin + clearance, strip.yMax - clearance);
                    if (walls.Any(wall => x > wall.min.x - clearance && x < wall.max.x + clearance &&
                                          z > wall.min.z - clearance && z < wall.max.z + clearance))
                        continue;
                    spawn = new Vector3(x, floorY + 0.03f, z);
                    return true;
                }
            }
            spawn = default;
            return false;
        }

        private static void CreateSlab(string name, Transform parent, Rect strip, float y, Color color)
        {
            GameObject slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.name = name;
            slab.transform.SetParent(parent);
            slab.transform.position = new Vector3(strip.center.x, y, strip.center.y);
            slab.transform.localScale = new Vector3(strip.width, 0.12f, strip.height);
            Tint(slab.GetComponent<Renderer>(), color);
        }

        internal static void Tint(Renderer renderer, Color color)
        {
            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            properties.SetColor("_Color", color);
            properties.SetFloat("_Glossiness", 0.1f);
            renderer.SetPropertyBlock(properties);
        }

        private void AddInteriorLights(List<Rect> footprint, float ceilingY)
        {
            foreach (Rect strip in footprint.Where(rect => rect.width >= 0.7f && rect.height >= 0.7f))
            {
                int count = Mathf.Clamp(Mathf.CeilToInt(strip.height / 3.5f), 1, 6);
                for (int i = 0; i < count; i++)
                {
                    var light = new GameObject("Ceiling Light").AddComponent<Light>();
                    light.transform.SetParent(preview.transform);
                    light.transform.position = new Vector3(strip.center.x, ceilingY - 0.22f, strip.yMin + (i + 0.5f) * strip.height / count);
                    light.type = LightType.Point;
                    light.color = new Color(1f, 0.87f, 0.71f);
                    light.intensity = 1.05f;
                    light.range = Mathf.Max(4.5f, 0.65f * strip.width);
                }
            }
        }

        private static void FrameOverview(Camera camera, Bounds bounds)
        {
            Vector3 view = new Vector3(0.65f, 1f, -0.9f).normalized;
            float radius = bounds.extents.magnitude;
            camera.transform.position = bounds.center + view * (2f * radius + 1f);
            camera.transform.LookAt(bounds.center);
            camera.farClipPlane = Mathf.Max(1000f, 4f * radius + 1f);
            Vector3 right = camera.transform.right;
            Vector3 up = camera.transform.up;
            float halfWidth = Vector3.Dot(bounds.extents, new Vector3(Mathf.Abs(right.x), Mathf.Abs(right.y), Mathf.Abs(right.z)));
            float halfHeight = Vector3.Dot(bounds.extents, new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z)));
            camera.orthographicSize = 1.08f * Mathf.Max(halfHeight, halfWidth / camera.aspect);
        }

        [ContextMenu("Regenerate walls in Play Mode")]
        private void GenerateDemo()
        {
            if (!Application.isPlaying || plan == null)
                return;
            try
            {
                walls = GetComponent<FloorPlanGenerator>().Generate(
                    plan.EncodeToPNG(), referenceStart, referenceEnd, referenceMeters, wallHeight);
                BuildFurniture();
                if (ownsPreview)
                    BuildPreview();
                Debug.Log($"Generated {walls.Count} editable walls.", this);
            }
            catch (Exception error)
            {
                Debug.LogError(error.Message, this);
            }
        }

        private void BuildFurniture()
        {
            if (furnitureRoot != null)
            {
                furnitureRoot.SetActive(false);
                Destroy(furnitureRoot);
                furnitureRoot = null;
            }

            float metersPerPixel = referenceMeters / Vector2.Distance(referenceStart, referenceEnd);
            foreach (DemoFurniture item in furniture)
            {
                if (item == null || item.image != plan)
                    continue;
                if (furnitureRoot == null)
                {
                    furnitureRoot = new GameObject("Generated Furniture");
                    furnitureRoot.transform.SetParent(transform, false);
                }
                item.Create(furnitureRoot.transform, metersPerPixel);
            }
            if (furnitureRoot != null && ownsPreview)
                Physics.SyncTransforms();
        }

        [ContextMenu("Move first wall by 0.5 m in Play Mode")]
        private void MoveFirstWall()
        {
            if (Application.isPlaying && walls != null && walls.Count > 0)
                walls[0].Translate(new Vector2(0f, 0.5f));
        }
    }
}
