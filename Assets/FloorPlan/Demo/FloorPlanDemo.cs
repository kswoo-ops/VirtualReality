using System;
using System.Collections.Generic;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

namespace FloorPlanVR
{
    // This scene driver is only for testing. The production UI can call FloorPlanGenerator directly.
    [RequireComponent(typeof(FloorPlanGenerator))]
    public sealed partial class FloorPlanDemo : MonoBehaviour
    {
        [SerializeField] private Texture2D plan;
        [SerializeField] private Vector2 referenceStart = new Vector2(85f, 70f);
        [SerializeField] private Vector2 referenceEnd = new Vector2(485f, 70f);
        [SerializeField] private float referenceMeters = 8f;
        [SerializeField, HideInInspector] private bool estimatedScale;
        [SerializeField, HideInInspector] private bool suggestFurniture;
        [SerializeField] private float wallHeight = 2.8f;
        [SerializeField] private string walkthroughTitle = "Floor Plan Demo";
        [SerializeField] private Texture2D cafeReference;
        [SerializeField] private List<DemoFurniture> furniture = new List<DemoFurniture>();
        [SerializeField, HideInInspector] private Texture2D correctedWallImage;
        [SerializeField, HideInInspector] private Vector2Int correctedWallImageSize;
        [SerializeField, HideInInspector] private List<WallSegment> correctedWalls = new List<WallSegment>();

        [Header("VR / Environment Options")]
        [SerializeField] private bool buildPreviewEnvironment = true;
        // The XR rig supplies the camera and locomotion, so the desktop walkthrough is off unless a scene asks for it.
        [SerializeField] private bool enableDesktopWalkthrough = false;
        [SerializeField] private XROrigin xrOrigin;
        [SerializeField] private Vector3 spawnOffsetFromCenter = Vector3.zero;

        [Header("VR Furniture Grab & Snap")]
        [SerializeField] private bool makeFurnitureGrabbable = true;
        [SerializeField] private float furnitureMass = 5f;
        [SerializeField]
        private XRBaseInteractable.MovementType grabMovementType =
            XRBaseInteractable.MovementType.Instantaneous;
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
        private bool ownsPreview;
        private GameObject preview;
        private GameObject furnitureRoot;
        private DemoFinishes finishes;
        private FloorPlanFootprint footprintSolver;
        private List<Rect> footprint;
        private Matrix4x4[] wallTransforms;
        private GameObject[] baseboards;
        private GameObject floorSurfaces;
        private float floorY;
        private GameObject ceiling;
        private float ceilingY;
        private GameObject ceilingSurfaces;
        private readonly List<(Transform panel, Vector3 home)> ceilingPanels = new();
        private GameObject ceilingFixtures;
        private GameObject interiorLights;
        private Camera overview;
        private FloorPlanWalkthrough walker;

        private void Start()
        {
            ownsPreview = buildPreviewEnvironment;
            if (!builtFromImage)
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

            foreach (GameObject itemObj in FurnitureItems())
            {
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
            finishes?.Release();
        }

        private void BuildPreview()
        {
            if (preview != null)
            {
                preview.SetActive(false);
                Destroy(preview);
            }
            preview = new GameObject("Demo Interior");
            footprintSolver = new FloorPlanFootprint(walls);
            wallTransforms = walls.Select(wall => wall.transform.localToWorldMatrix).ToArray();
            baseboards = new GameObject[walls.Count];
            walker = null;
            ceiling = NewGroup("Ceiling", preview.transform);

            var renderers = walls.Select(wall => wall.GetComponent<Renderer>()).ToArray();
            for (int i = 0; i < walls.Count; i++)
            {
                DemoFinishes.Paint(renderers[i], new Color(0.86f, 0.79f, 0.67f), 0.04f);
                baseboards[i] = AddWallTrim(walls[i]);
            }

            float lightScale = fillLightIntensity / 1.2f;
            var key = AddDirectionalLight("Soft key", new Color(1f, 0.96f, 0.85f), 0.67f * lightScale, Quaternion.Euler(62f, -30f, 0f));
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.66f;
            key.shadowBias = 0.025f;
            key.shadowNormalBias = 0.15f;
            AddDirectionalLight("Wall fill", new Color(0.87f, 0.92f, 1f), 0.22f * lightScale, Quaternion.Euler(14f, 40f, 0f));

            overview = null;
            if (enableDesktopWalkthrough)
            {
                overview = new GameObject("Overview Camera").AddComponent<Camera>();
                overview.transform.SetParent(preview.transform);
                overview.orthographic = true;
                overview.clearFlags = CameraClearFlags.SolidColor;
                overview.backgroundColor = new Color(0.105f, 0.132f, 0.123f);
            }
            RefreshInterior(true, suggestFurniture && furnitureRoot == null);
            if (plan == cafeReference && furnitureRoot != null && walls.Max(wall => wall.Height) >= 2.4f)
                CafeDressing.Add(preview.transform, ceiling.transform, furnitureRoot.transform, walls,
                    walls.Max(wall => wall.GetComponent<Renderer>().bounds.max.y));

            Light AddDirectionalLight(string name, Color color, float intensity, Quaternion rotation)
            {
                var light = new GameObject(name).AddComponent<Light>();
                light.transform.SetParent(preview.transform);
                light.transform.rotation = rotation;
                light.type = LightType.Directional;
                light.color = color;
                light.intensity = intensity;
                return light;
            }
        }

        private void LateUpdate()
        {
            HandleSavedEditsKeys();
            if (preview == null)
                return;
            ApplyCeilingMove();
            bool changed = false;
            bool changedFootprint = false;
            for (int i = 0; i < walls.Count; i++)
            {
                Matrix4x4 transform = walls[i].transform.localToWorldMatrix;
                Matrix4x4 before = wallTransforms[i];
                changed |= before != transform;
                changedFootprint |= before.GetColumn(0) != transform.GetColumn(0) || before.GetColumn(2) != transform.GetColumn(2) ||
                    before.m03 != transform.m03 || before.m23 != transform.m23;
                if (!Mathf.Approximately(before.GetColumn(0).sqrMagnitude, transform.GetColumn(0).sqrMagnitude) ||
                    !Mathf.Approximately(before.GetColumn(1).sqrMagnitude, transform.GetColumn(1).sqrMagnitude) ||
                    !Mathf.Approximately(before.GetColumn(2).sqrMagnitude, transform.GetColumn(2).sqrMagnitude))
                {
                    Retire(baseboards[i]);
                    baseboards[i] = AddWallTrim(walls[i]);
                }
                wallTransforms[i] = transform;
            }
            if (changed)
                RefreshInterior(changedFootprint);
        }

        private void ApplyCeilingMove()
        {
            float requestedY = ceiling.transform.position.y;
            // The Scene view can move an individual panel. Apply its offset to the shared ceiling instead.
            foreach (var (panel, home) in ceilingPanels)
            {
                Vector3 position = panel.localPosition;
                if (Mathf.Approximately(requestedY, ceilingY))
                    requestedY = ceilingY + (position.y - home.y);
                if (position != home)
                    panel.localPosition = home;
            }
            if (Mathf.Approximately(requestedY, ceilingY) || float.IsNaN(requestedY) || float.IsInfinity(requestedY))
            {
                PositionCeiling(ceilingY);
                return;
            }

            // Keep enough room below the ceiling for the walkthrough and any existing doorways.
            float targetY = requestedY;
            foreach (EditableWall wall in walls)
            {
                Vector3 bottom = wall.transform.TransformPoint(Vector3.down * 0.5f);
                float clearance = wall.Openings.Count > 0 ? EditableWall.DoorwayHeight : 1.9f;
                float top = wall.transform.TransformPoint(Vector3.up * 0.5f).y;
                float minimum = bottom.y + wall.transform.parent.TransformVector(Vector3.up * clearance).y;
                targetY = Mathf.Max(targetY, Mathf.Min(top, minimum));
            }

            foreach (EditableWall wall in walls)
            {
                Vector3 bottom = wall.transform.TransformPoint(Vector3.down * 0.5f);
                Vector3 top = new Vector3(bottom.x, targetY, bottom.z);
                Transform parent = wall.transform.parent;
                float baseY = parent.InverseTransformPoint(bottom).y;
                float height = parent.InverseTransformPoint(top).y - baseY;
                if (Mathf.Approximately(height, wall.Height))
                    continue;
                wall.SetDimensions(height, wall.Thickness);
                Vector3 center = wall.transform.localPosition;
                center.y = baseY + height * 0.5f;
                wall.transform.localPosition = center;
            }
            PositionCeiling(targetY);
        }

        private void PositionCeiling(float y)
        {
            ceilingY = y;
            Vector3 position = new Vector3(0f, y, 0f);
            if (ceiling.transform.position != position)
                ceiling.transform.position = position;
            if (interiorLights != null && interiorLights.transform.position != position)
                interiorLights.transform.position = position;
        }

        private void RefreshInterior(bool rebuildFootprint, bool arrangeFurniture = false)
        {
            var wallBounds = walls.Select(wall => wall.GetComponent<Renderer>().bounds).ToArray();
            Bounds bounds = wallBounds[0];
            for (int i = 1; i < wallBounds.Length; i++)
                bounds.Encapsulate(wallBounds[i]);
            if (overview != null)
                FrameOverview(overview, bounds);
            PositionCeiling(bounds.max.y);
            // Retain the selected panel across height-only changes so a drag stays attached.
            rebuildFootprint |= Mathf.Abs(floorY - bounds.min.y) > 0.0001f;
            if (rebuildFootprint)
                RebuildSurfaces(bounds.min.y);
            if (arrangeFurniture)
                BuildAutomaticFurniture();

            if (!enableDesktopWalkthrough)
            {
                // The XR rig is placed by AlignXrOriginToRoom, so only the room lighting is needed here.
                if (interiorLights.transform.childCount == 0)
                    AddInteriorLights(footprint, ceilingFixtures.transform, ceilingY);
                Physics.SyncTransforms();
                return;
            }

            var obstacles = furnitureRoot == null ? wallBounds : wallBounds.Concat(
                furnitureRoot.GetComponentsInChildren<BoxCollider>().Where(collider => collider.enabled)
                    .Select(collider => collider.bounds)).ToArray();
            if (bounds.size.y < 1.2f || !TryFindSpawn(footprint, obstacles, bounds.min.y, out Vector3 spawn))
            {
                if (walker != null)
                    Retire(walker.gameObject);
                walker = null;
                overview.enabled = true;
                ceiling.SetActive(false);
                Debug.LogWarning("Walkthrough needs a closed floor boundary, a clear interior and walls at least 1.2 m high.", this);
                return;
            }

            if (interiorLights.transform.childCount == 0)
                AddInteriorLights(footprint, ceilingFixtures.transform, ceilingY);
            if (walker == null)
            {
                walker = NewGroup("Walkthrough", preview.transform).AddComponent<FloorPlanWalkthrough>();
                string title = estimatedScale ? $"{walkthroughTitle} (estimated scale)" : walkthroughTitle;
                walker.Initialize(overview, ceiling, spawn, bounds, title);
            }
            else
            {
                Vector3 position = walker.transform.position;
                bool onFloor = footprint.Any(strip => strip.Contains(new Vector2(position.x, position.z)));
                walker.UpdateRoom(bounds, spawn, onFloor);
            }
            Physics.SyncTransforms();
        }

        private void RebuildSurfaces(float baseY)
        {
            floorY = baseY;
            footprint = footprintSolver.Calculate(walls);
            Retire(floorSurfaces);
            Retire(ceilingSurfaces);
            Retire(ceilingFixtures);
            Retire(interiorLights);
            floorSurfaces = NewGroup("Floor surfaces", preview.transform);
            ceilingSurfaces = NewGroup("Ceiling surfaces", ceiling.transform);
            ceilingFixtures = NewGroup("Ceiling fixtures", ceiling.transform);
            interiorLights = NewGroup("Interior lights", preview.transform);
            PositionCeiling(ceilingY);
            ceilingPanels.Clear();

            foreach (Rect strip in footprint)
            {
                var size = new Vector3(strip.width, 0.12f, strip.height);
                var floor = CreateBox("Floor", floorSurfaces.transform, new Vector3(strip.center.x, floorY - 0.06f, strip.center.y), size);
                DemoFinishes.Paint(floor, new Color(0.71f, 0.59f, 0.45f), 0.19f, finishes.Planks,
                    new Vector4(strip.width / 3.6f, strip.height / 1.44f, strip.xMin / 3.6f, strip.yMin / 1.44f));
                var panel = CreateBox("Ceiling panel", ceilingSurfaces.transform, new Vector3(strip.center.x, ceilingY + 0.06f, strip.center.y), size);
                panel.shadowCastingMode = ShadowCastingMode.Off;
                DemoFinishes.Paint(panel, new Color(0.92f, 0.86f, 0.74f));
                ceilingPanels.Add((panel.transform, panel.transform.localPosition));
            }
            // Lets the teleport pointer of the rig land here. Only that pointer uses interaction layer 31.
            floorSurfaces.AddComponent<TeleportationArea>().interactionLayers = 1 << 31;
        }

        private static GameObject NewGroup(string name, Transform parent)
        {
            var group = new GameObject(name);
            group.transform.SetParent(parent, false);
            return group;
        }

        private static void Retire(GameObject group)
        {
            if (group == null)
                return;
            group.SetActive(false);
            Destroy(group);
        }

        private static bool TryFindSpawn(List<Rect> footprint, Bounds[] walls, float floorY, out Vector3 spawn)
        {
            const float clearance = 0.33f;
            foreach (Rect strip in footprint.OrderByDescending(rect => rect.width * rect.height))
            {
                if (strip.width < 2f * clearance || strip.height < 2f * clearance)
                    continue;
                foreach (float zFraction in new[] { 0.12f, 0.25f, 0.5f, 0.75f })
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

        internal static Renderer CreateBox(string name, Transform parent, Vector3 worldPosition, Vector3 size, bool solid = true)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent);
            box.transform.position = worldPosition;
            box.transform.localScale = size;
            box.GetComponent<BoxCollider>().enabled = solid;
            return box.GetComponent<Renderer>();
        }

        private static GameObject AddWallTrim(EditableWall wall)
        {
            GameObject group = NewGroup("Wall trim", wall.transform);
            float height = Mathf.Min(0.09f, wall.Height * 0.12f) / wall.Height;
            float depth = Mathf.Min(0.014f, wall.Thickness * 0.2f) / wall.Thickness;
            foreach (BoxCollider piece in wall.GetComponents<BoxCollider>())
            {
                if (!piece.enabled || piece.center.y - piece.size.y * 0.5f > -0.49f)
                    continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    GameObject trim = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    trim.name = "Oak skirting";
                    trim.transform.SetParent(group.transform, false);
                    trim.transform.localPosition = new Vector3(side * (0.5f + depth * 0.3f), -0.5f + height * 0.5f, piece.center.z);
                    trim.transform.localScale = new Vector3(depth, height, piece.size.z * 0.997f);
                    trim.GetComponent<BoxCollider>().enabled = false;
                    DemoFinishes.Paint(trim.GetComponent<Renderer>(), new Color(0.52f, 0.38f, 0.24f));
                }
            }
            foreach (WallOpening opening in wall.Openings)
            {
                GameObject frame = NewGroup("Doorway frame", group.transform);
                const float trim = 0.045f;
                float clearHeight = Mathf.Min(wall.Height, EditableWall.DoorwayHeight);
                float availableLeft = Mathf.Min(trim, opening.Start);
                float availableRight = Mathf.Min(trim, wall.Length - opening.End);
                float head = Mathf.Min(trim, wall.Height - clearHeight);
                AddFramePiece("Left jamb", opening.Start - availableLeft * 0.5f, clearHeight * 0.5f, availableLeft, clearHeight);
                AddFramePiece("Right jamb", opening.End + availableRight * 0.5f, clearHeight * 0.5f, availableRight, clearHeight);
                AddFramePiece("Head trim", opening.Center, clearHeight + head * 0.5f, opening.Width, head);
                if (opening.Swing != DoorSwing.Unspecified)
                {
                    bool left = opening.Swing is DoorSwing.StartLeft or DoorSwing.EndLeft;
                    bool starts = opening.Swing is DoorSwing.StartLeft or DoorSwing.StartRight;
                    float direction = left ? -1f : 1f;
                    float hinge = starts ? opening.Start : opening.End;
                    float leafWidth = opening.Width - 0.05f;
                    float leafHeight = clearHeight - 0.04f;
                    if (leafWidth > 0f && leafHeight > 0f)
                    {
                        GameObject leaf = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        leaf.name = "Open door leaf";
                        leaf.transform.SetParent(frame.transform, false);
                        leaf.transform.localPosition = new Vector3(direction * leafWidth / (2f * wall.Thickness),
                            (leafHeight * 0.5f + 0.02f) / wall.Height - 0.5f, hinge / wall.Length - 0.5f);
                        leaf.transform.localScale = new Vector3(leafWidth / wall.Thickness, leafHeight / wall.Height, 0.035f / wall.Length);
                        DemoFinishes.Paint(leaf.GetComponent<Renderer>(), DemoFinishes.Oak);
                    }
                }

                void AddFramePiece(string name, float along, float y, float length, float pieceHeight)
                {
                    if (length < 0.001f || pieceHeight < 0.001f)
                        return;
                    GameObject piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    piece.name = name;
                    piece.transform.SetParent(frame.transform, false);
                    piece.transform.localPosition = new Vector3(0f, y / wall.Height - 0.5f, along / wall.Length - 0.5f);
                    piece.transform.localScale = new Vector3(1f + 0.018f / wall.Thickness, pieceHeight / wall.Height, length / wall.Length);
                    piece.GetComponent<BoxCollider>().enabled = false;
                    DemoFinishes.Paint(piece.GetComponent<Renderer>(), DemoFinishes.Oak);
                }
            }
            return group;
        }

        private void AddInteriorLights(List<Rect> footprint, Transform ceiling, float ceilingY)
        {
            foreach (Rect strip in footprint.Where(rect => rect.width >= 0.7f && rect.height >= 0.7f))
            {
                int count = Mathf.Clamp(Mathf.CeilToInt(strip.height / 3.5f), 1, 6);
                for (int i = 0; i < count; i++)
                {
                    var center = new Vector3(strip.center.x, ceilingY - 0.035f, strip.yMin + (i + 0.5f) * strip.height / count);
                    var housing = CreateBox("Recessed light trim", ceiling, center, new Vector3(0.63f, 0.075f, 0.105f), false);
                    housing.shadowCastingMode = ShadowCastingMode.Off;
                    DemoFinishes.Paint(housing, DemoFinishes.Charcoal);
                    var diffuser = CreateBox("Light diffuser", ceiling, center - Vector3.up * 0.036f, new Vector3(0.59f, 0.017f, 0.08f), false);
                    diffuser.shadowCastingMode = ShadowCastingMode.Off;
                    DemoFinishes.Paint(diffuser, new Color(1f, 0.91f, 0.73f), emission: new Color(0.42f, 0.30f, 0.16f));
                    var light = new GameObject("Ceiling Light").AddComponent<Light>();
                    light.transform.SetParent(interiorLights.transform);
                    light.transform.position = center - Vector3.up * 0.08f;
                    light.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                    light.type = LightType.Spot;
                    light.spotAngle = 117f;
                    light.innerSpotAngle = 81f;
                    light.color = new Color(1f, 0.84f, 0.62f);
                    light.intensity = ceilingLightIntensity;
                    light.range = Mathf.Max(4.0f, ceilingLightRangeMultiplier * strip.width);
                }
            }
        }

        internal static void FrameOverview(Camera camera, Bounds bounds)
        {
            Vector3 view = new Vector3(0.65f, 1f, -0.9f).normalized;
            float radius = bounds.extents.magnitude;
            camera.transform.position = bounds.center + view * (2f * radius + 1f);
            camera.transform.LookAt(bounds.center);
            camera.nearClipPlane = Mathf.Max(0.1f, 0.75f * radius);
            camera.farClipPlane = 3.3f * radius + 2f;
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
                var generator = GetComponent<FloorPlanGenerator>();
                if (TryGenerateFromSavedEdits(generator))
                {
                    // Edits saved from an earlier session replace the detected walls.
                }
                else if (correctedWallImage != plan)
                {
                    float scale = FloorPlanGenerator.MetersPerPixel(plan, referenceStart, referenceEnd, referenceMeters);
                    var detected = FloorPlanGenerator.DetectWallsForLayout(plan, scale);
                    if (detected.Count == 0)
                        throw new InvalidOperationException("No supported walls were found in this image.");
                    walls = generator.Generate(detected, wallHeight);
                }
                else
                {
                    if (correctedWallImageSize != new Vector2Int(plan.width, plan.height))
                        throw new InvalidOperationException("The floor plan size has changed. Reopen Wall Correction and detect the walls again.");
                    float scale = FloorPlanGenerator.MetersPerPixel(plan, referenceStart, referenceEnd, referenceMeters);
                    walls = generator.Generate(correctedWalls.Select(wall => wall.Scaled(scale)).ToArray(), wallHeight);
                }
                finishes ??= new DemoFinishes();
                BuildFurniture();
                if (ownsPreview && walls.Count > 0)
                    BuildPreview();
                else if (preview != null)
                {
                    preview.SetActive(false);
                    Destroy(preview);
                    preview = null;
                }
                if (makeFurnitureGrabbable && furnitureRoot != null)
                    EnableFurnitureGrabbing();
                AlignXrOriginToRoom();
                ApplySavedFurniture();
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
                    furnitureRoot = NewGroup("Generated Furniture", transform);
                item.Create(furnitureRoot.transform, metersPerPixel, finishes);
            }
            if (furnitureRoot != null && ownsPreview)
                Physics.SyncTransforms();
        }

        private void BuildAutomaticFurniture()
        {
            var clearances = footprintSolver.DoorwayClearances(walls);
            var placements = AutomaticFurnitureLayout.Arrange(footprint, walls, clearances);
            if (placements.Count == 0)
                return;

            furnitureRoot = NewGroup("Generated Furniture", transform);
            var worldLayout = new GameObject("Automatic Layout").transform;
            worldLayout.SetPositionAndRotation(Vector3.up * floorY, Quaternion.identity);
            worldLayout.SetParent(furnitureRoot.transform, true);
            foreach (var (kind, area, turns) in placements)
            {
                var item = new DemoFurniture { kind = kind, area = area, height = DemoFurniture.DefaultHeight(kind), quarterTurns = turns };
                item.Create(worldLayout, 1f, finishes);
                sampleFurniture.Add(worldLayout.GetChild(worldLayout.childCount - 1).gameObject);
            }
            Physics.SyncTransforms();
        }

        // Every generated piece of furniture is a direct child of the furniture root, or of "Automatic Layout".
        private IEnumerable<GameObject> FurnitureItems()
        {
            if (furnitureRoot == null)
                yield break;
            foreach (Transform child in furnitureRoot.transform)
            {
                if (child.name == "Automatic Layout")
                {
                    foreach (Transform item in child)
                        yield return item.gameObject;
                }
                else
                    yield return child.gameObject;
            }
        }

        private void EnableFurnitureGrabbing()
        {
            float floorTopY = GetFloorTopY();
            foreach (GameObject itemObj in FurnitureItems().ToList())
            {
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
                // A demo that was built from a picked image has no actions from the Inspector.
                snapper.ConfigureScaleActions(
                    HasBinding(growScaleAction) ? growScaleAction : new InputActionProperty(ControllerInput.Grow),
                    HasBinding(shrinkScaleAction) ? shrinkScaleAction : new InputActionProperty(ControllerInput.Shrink), scaleStep);
                snapper.SetFloorHeight(floorTopY);
                snapper.SetReferenceWalls(walls);
                // Standing furniture stays fixed until it is grabbed. A piece carried past would knock it over otherwise.
                if (!itemObj.GetComponent<XRGrabInteractable>().isSelected)
                {
                    var body = itemObj.GetComponent<Rigidbody>();
                    body.useGravity = false;
                    body.isKinematic = true;
                }
            }
        }

        private static bool HasBinding(InputActionProperty property) => property.action != null && property.action.bindings.Count > 0;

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

            Vector3 targetFootPos = new Vector3(
                bounds.center.x + spawnOffsetFromCenter.x,
                GetFloorTopY() + spawnOffsetFromCenter.y,
                bounds.center.z + spawnOffsetFromCenter.z);
            if (footprint != null)
            {
                Bounds[] obstacles = renderers.Select(r => r.bounds).Concat(FurnitureItems().Select(ItemBounds)).ToArray();
                const float clearance = 0.35f;
                bool clear = footprint.Any(strip => strip.Contains(new Vector2(targetFootPos.x, targetFootPos.z))) &&
                    !obstacles.Any(item => targetFootPos.x > item.min.x - clearance && targetFootPos.x < item.max.x + clearance &&
                                           targetFootPos.z > item.min.z - clearance && targetFootPos.z < item.max.z + clearance);
                if (!clear && TryFindSpawn(footprint, obstacles, floorY, out Vector3 free))
                    targetFootPos = new Vector3(free.x, targetFootPos.y, free.z);
            }
            // This call places the eyes, not the feet, so add the eye height above the floor.
            if (footprint != null && TryFindView(out Vector3 spot, out Vector3 view))
            {
                targetFootPos = new Vector3(spot.x, targetFootPos.y, spot.z);
                xrOrigin.MatchOriginUpCameraForward(Vector3.up, view);
            }
            xrOrigin.MoveCameraToWorldLocation(targetFootPos + Vector3.up * xrOrigin.CameraInOriginSpaceHeight);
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

        [ContextMenu("Move first wall by 0.5 m in Play Mode")]
        private void MoveFirstWall()
        {
            if (Application.isPlaying && walls != null && walls.Count > 0)
                walls[0].Translate(new Vector2(0f, 0.5f));
        }
    }
}
