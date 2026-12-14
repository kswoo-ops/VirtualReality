using System;
using System.Collections.Generic;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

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

        [Header("VR / Environment Options")]
        [SerializeField] private bool buildPreviewEnvironment = true;
        [SerializeField] private bool enableDesktopWalkthrough = false;
        [SerializeField] private XROrigin xrOrigin;
        [SerializeField] private Vector3 spawnOffsetFromCenter = Vector3.zero;

        [Header("VR Furniture Grab & Snap")]
        [SerializeField] private bool makeFurnitureGrabbable = true;
        [SerializeField] private float furnitureMass = 5f;
        [SerializeField]
        private XRBaseInteractable.MovementType grabMovementType =
            XRBaseInteractable.MovementType.VelocityTracking;
        [SerializeField] private float snapDistanceFromFloor = 0.65f;
        [SerializeField] private bool keepUprightWhileGrabbed = true;
        [SerializeField] private bool snapToWallWhenNear = true;
        [SerializeField] private float snapDistanceFromWall = 0.25f;
        [SerializeField] private bool showPlacementGhost = true;
        [SerializeField] private Color ghostColor = new Color(0.35f, 0.80f, 1.0f, 0.35f);

        [Header("Furniture Scale (B: Grow / A: Shrink)")]
        [SerializeField] private InputActionProperty growScaleAction;   // B button (Right Secondary)
        [SerializeField] private InputActionProperty shrinkScaleAction; // A button (Right Primary)
        [SerializeField] private bool enableDemoKeyboardFallback = true;
        [SerializeField] private float scaleStep = 0.05f;
        [SerializeField] private float minScale = 0.1f;
        [SerializeField] private float maxScale = 5f;

        [Header("Lighting")]
        [SerializeField] private float fillLightIntensity = 1.2f;
        [SerializeField] private float ceilingLightIntensity = 3.5f;
        [SerializeField] private float ceilingLightRangeMultiplier = 1.2f;

        private IReadOnlyList<EditableWall> walls;
        private GameObject preview;
        private GameObject furnitureRoot;

        private void Start()
        {
            GenerateDemo();
        }

        private void Update()
        {
            if (!makeFurnitureGrabbable || !enableDemoKeyboardFallback || furnitureRoot == null)
                return;

            Keyboard kb = Keyboard.current;
            if (kb == null)
                return;

            bool growPressed = kb.nKey.wasPressedThisFrame;
            bool shrinkPressed = kb.bKey.wasPressedThisFrame;
            if (!growPressed && !shrinkPressed)
                return;

            float delta = growPressed ? scaleStep : -scaleStep;
            Debug.Log($"[FloorPlanDemo] Keyboard {(growPressed ? "N (Grow)" : "B (Shrink)")} pressed, delta={delta}", this);

            for (int i = 0; i < furnitureRoot.transform.childCount; i++)
            {
                GameObject itemObj = furnitureRoot.transform.GetChild(i).gameObject;
                var grab = itemObj.GetComponent<XRGrabInteractable>();
                if (grab == null || !grab.isSelected)
                    continue;

                Vector3 before = itemObj.transform.localScale;
                float clampedMin = Mathf.Max(0.01f, minScale);
                float clampedMax = Mathf.Max(clampedMin, maxScale);

                Vector3 next = before;
                next.x = Mathf.Clamp(next.x + delta, clampedMin, clampedMax);
                next.y = Mathf.Clamp(next.y + delta, clampedMin, clampedMax);
                next.z = Mathf.Clamp(next.z + delta, clampedMin, clampedMax);

                itemObj.transform.localScale = next;
                Physics.SyncTransforms();

                Debug.Log($"[FloorPlanDemo] Selected furniture '{itemObj.name}' scale: {before} -> {next}", this);
            }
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

            var generator = GetComponent<FloorPlanGenerator>();
            Material slabMaterial = generator != null ? generator.WallMaterial : null;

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
                CreateSlab("Floor", preview.transform, strip, bounds.min.y - 0.06f, new Color(0.55f, 0.46f, 0.38f), slabMaterial);
                CreateSlab("Ceiling panel", ceiling.transform, strip, bounds.max.y + 0.06f, new Color(0.95f, 0.94f, 0.90f), slabMaterial);
            }
            foreach (Renderer renderer in renderers)
                Tint(renderer, new Color(0.84f, 0.80f, 0.72f));

            var fill = new GameObject("Fill Light").AddComponent<Light>();
            fill.transform.SetParent(preview.transform);
            fill.type = LightType.Directional;
            fill.intensity = fillLightIntensity;
            fill.transform.rotation = Quaternion.Euler(47f, -30f, 0f);

            AddInteriorLights(footprint, bounds.max.y);
            Physics.SyncTransforms();

            if (!enableDesktopWalkthrough)
                return;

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

            var walker = new GameObject("Walkthrough").AddComponent<FloorPlanWalkthrough>();
            walker.transform.SetParent(preview.transform);
            walker.Initialize(overview, ceiling, spawn, bounds.size.y);
        }

        private void AlignXrOriginToRoom()
        {
            if (xrOrigin == null || walls == null || walls.Count == 0)
                return;

            var renderers = walls.Select(w => w.GetComponent<Renderer>()).Where(r => r != null).ToArray();
            if (renderers.Length == 0)
                return;

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            float floorTopY = GetFloorTopY();

            Vector3 targetFootPos = new Vector3(
                bounds.center.x + spawnOffsetFromCenter.x,
                floorTopY + spawnOffsetFromCenter.y,
                bounds.center.z + spawnOffsetFromCenter.z
            );

            xrOrigin.MoveCameraToWorldLocation(targetFootPos);
        }

        private float GetFloorTopY()
        {
            if (preview != null)
            {
                Renderer floorRenderer = preview.GetComponentsInChildren<Renderer>()
                    .FirstOrDefault(r => r != null && r.gameObject.name == "Floor");
                if (floorRenderer != null)
                    return floorRenderer.bounds.max.y;
            }

            if (walls != null && walls.Count > 0)
            {
                Renderer[] renderers = walls.Select(w => w.GetComponent<Renderer>()).Where(r => r != null).ToArray();
                if (renderers.Length > 0)
                {
                    Bounds bounds = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++)
                        bounds.Encapsulate(renderers[i].bounds);
                    return bounds.min.y;
                }
            }

            return 0f;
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

        private static void CreateSlab(string name, Transform parent, Rect strip, float y, Color color, Material material)
        {
            GameObject slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.name = name;
            slab.transform.SetParent(parent);
            slab.transform.position = new Vector3(strip.center.x, y, strip.center.y);
            slab.transform.localScale = new Vector3(strip.width, 0.12f, strip.height);

            var renderer = slab.GetComponent<Renderer>();
            if (renderer != null)
            {
                if (material != null)
                    renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                Tint(renderer, color);
            }
        }

        internal static void Tint(Renderer renderer, Color color)
        {
            if (renderer == null)
                return;

            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            properties.SetColor("_Color", color);
            properties.SetColor("_BaseColor", color);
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
                    light.color = new Color(1f, 0.92f, 0.80f);
                    light.intensity = ceilingLightIntensity;
                    light.range = Mathf.Max(8f, ceilingLightRangeMultiplier * strip.width);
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
                if (buildPreviewEnvironment)
                    BuildPreview();
                if (makeFurnitureGrabbable && furnitureRoot != null)
                    EnableFurnitureGrabbing(furnitureRoot.transform);
                AlignXrOriginToRoom();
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
            if (furnitureRoot != null && buildPreviewEnvironment)
                Physics.SyncTransforms();
        }

        private void EnableFurnitureGrabbing(Transform root)
        {
            float floorTopY = GetFloorTopY();

            for (int i = 0; i < root.childCount; i++)
            {
                GameObject itemObj = root.GetChild(i).gameObject;

                var snapper = itemObj.GetComponent<FurnitureFloorSnapper>();
                if (snapper == null)
                    snapper = itemObj.AddComponent<FurnitureFloorSnapper>();

                snapper.ConfigureGrabDefaults(furnitureMass, grabMovementType);
                snapper.ConfigureSnapSettings(
                    snapDistanceFromFloor,
                    keepUprightWhileGrabbed,
                    snapToWallWhenNear,
                    snapDistanceFromWall,
                    showPlacementGhost,
                    ghostColor);
                snapper.ConfigureScaleActions(growScaleAction, shrinkScaleAction, scaleStep);
                snapper.SetFloorHeight(floorTopY);
                snapper.SetReferenceWalls(walls);
            }
        }

        [ContextMenu("Move first wall by 0.5 m in Play Mode")]
        private void MoveFirstWall()
        {
            if (Application.isPlaying && walls != null && walls.Count > 0)
                walls[0].Translate(new Vector2(0f, 0.5f));
        }
    }
}