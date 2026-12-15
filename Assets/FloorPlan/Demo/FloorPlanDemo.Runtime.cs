using System;
using System.Collections.Generic;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace FloorPlanVR
{
    // Runtime entry points for the UI: build the whole demo (walls, floor, ceiling, lights) from a picked image,
    // and drop furniture in front of the visitor.
    public sealed partial class FloorPlanDemo
    {
        private const int LargestSide = 4096;
        private bool builtFromImage;
        private Texture2D runtimePlan;

        // The demo that was built last with BuildFromImage. The furniture menu spawns into it.
        public static FloorPlanDemo Current { get; private set; }

        public int WallCount => walls == null ? 0 : walls.Count;

        // Builds the complete space from PNG/JPG bytes. The scale is estimated from the wall thickness.
        // When the drawing states how wide the whole building is, that width in meters makes the scale exact.
        // Calling it again replaces the previous space. Throws with a readable message when the image is unusable.
        public static FloorPlanDemo BuildFromImage(FloorPlanGenerator generator, byte[] image, float wallHeight = 2.8f, float buildingWidth = 0f)
        {
            if (generator == null)
                throw new ArgumentException("A FloorPlanGenerator is required.");
            if (image == null || image.Length == 0)
                throw new ArgumentException("Select a PNG or JPG image.");

            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(decoded, image))
            {
                Destroy(decoded);
                throw new ArgumentException("The image could not be decoded. Use PNG or JPG.");
            }
            Texture2D texture = FitToLimit(decoded);
            try
            {
                List<WallSegment> detected = FloorPlanGenerator.DetectWallsAutomatically(texture, out float metersPerPixel);
                if (buildingWidth > 0f)
                    metersPerPixel *= buildingWidth / (detected.Max(wall => wall.End.x + Side(wall)) - detected.Min(wall => wall.Start.x - Side(wall)));
                var demo = generator.GetComponent<FloorPlanDemo>();
                if (demo == null)
                    demo = generator.gameObject.AddComponent<FloorPlanDemo>();
                demo.UsePlan(texture, metersPerPixel, wallHeight);
                Current = demo;
                return demo;
            }
            catch
            {
                if (texture != null)
                    Destroy(texture);
                throw;
            }
        }

        // How far a wall reaches beyond its center line to the left and right.
        private static float Side(WallSegment wall) => wall.Start.x == wall.End.x ? wall.Thickness * 0.5f : 0f;

        // Shows the room from above, or goes back to the visitor's eyes.
        public void ToggleOverview() => GetComponent<FloorPlanOverview>()?.Toggle();

        // Walls and ceiling can be grabbed while this mode is on.
        public RoomEditor RoomEditor { get; private set; }

        internal IReadOnlyList<EditableWall> Walls => walls;
        internal FloorPlanGenerator Generator => GetComponent<FloorPlanGenerator>();
        internal GameObject CeilingObject => ceiling;
        internal Transform CeilingPanel => ceilingPanels.Count == 0 ? null : ceilingPanels[0].panel;
        internal float CeilingHeight => ceilingY;
        internal float FloorHeight => floorY;

        // LateUpdate fits the walls and lamps to the new height.
        internal void SetCeilingHeight(float y) => ceiling.transform.position = new Vector3(0f, y, 0f);

        internal void AllowFurnitureGrabbing(bool allowed)
        {
            foreach (GameObject piece in FurnitureItems())
                if (piece.TryGetComponent(out XRGrabInteractable grab))
                    grab.enabled = allowed;
        }

        internal Bounds RoomBounds()
        {
            Bounds bounds = walls[0].GetComponent<Renderer>().bounds;
            foreach (EditableWall wall in walls)
                bounds.Encapsulate(wall.GetComponent<Renderer>().bounds);
            return bounds;
        }

        internal void ShowCeiling(bool visible)
        {
            if (ceiling != null)
                ceiling.SetActive(visible);
        }

        private void UsePlan(Texture2D texture, float metersPerPixel, float height)
        {
            if (runtimePlan != null)
                Destroy(runtimePlan);
            runtimePlan = texture;
            plan = texture;
            referenceStart = Vector2.zero;
            referenceEnd = new Vector2(texture.width - 1f, 0f);
            referenceMeters = (texture.width - 1f) * metersPerPixel;
            estimatedScale = true;
            suggestFurniture = true;
            wallHeight = height;
            loadSavedEdits = false;
            if (xrOrigin == null)
                xrOrigin = FindFirstObjectByType<XROrigin>();
            builtFromImage = true;
            if (!enableDesktopWalkthrough)
            {
                if (TryGetComponent(out FloorPlanOverview view))
                    view.Show(false);
                else
                    gameObject.AddComponent<FloorPlanOverview>();
            }
            ownsPreview = buildPreviewEnvironment;
            // The scene has no baked light, so every face the lamps do not reach would be pure black.
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.46f, 0.44f, 0.41f);
            if (RoomEditor != null)
                RoomEditor.SetActive(false);
            GenerateDemo();
            if (preview == null || walls == null)
                return;
            if (RoomEditor == null)
                RoomEditor = gameObject.AddComponent<RoomEditor>();
            RoomEditor.Begin(this);
        }

        private static Texture2D FitToLimit(Texture2D source)
        {
            int longest = Mathf.Max(source.width, source.height);
            if (longest <= LargestSide)
                return source;

            float factor = (float)LargestSide / longest;
            int width = Mathf.Max(1, Mathf.RoundToInt(source.width * factor));
            int height = Mathf.Max(1, Mathf.RoundToInt(source.height * factor));
            Color32[] from = source.GetPixels32();
            var to = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                to[y * width + x] = from[(int)((long)y * source.height / height) * source.width + (int)((long)x * source.width / width)];
            var fitted = new Texture2D(width, height, TextureFormat.RGBA32, false);
            fitted.SetPixels32(to);
            fitted.Apply(false);
            Destroy(source);
            return fitted;
        }

        // Puts one piece of furniture on the floor about 1.2 m in front of the visitor and makes it grabbable.
        // Returns null when no space has been built yet.
        public GameObject SpawnFurniture(DemoFurniture.Kind kind)
        {
            (float width, float depth) = kind switch
            {
                DemoFurniture.Kind.Chair => (0.5f, 0.5f),
                DemoFurniture.Kind.Counter => (1.6f, 0.6f),
                DemoFurniture.Kind.Sofa => (1.8f, 0.85f),
                _ => (1.2f, 0.7f)
            };
            return SpawnFurniture(kind, new Vector3(width, DemoFurniture.DefaultHeight(kind), depth));
        }

        // The size is width, height and depth in meters.
        public GameObject SpawnFurniture(DemoFurniture.Kind kind, Vector3 size)
        {
            if (walls == null || walls.Count == 0 || footprint == null || footprint.Count == 0 || finishes == null)
                return null;

            float width = size.x, depth = size.z;
            Vector3 spot = FreeSpot(SpawnSpot(), width, depth);
            if (furnitureRoot == null)
                furnitureRoot = NewGroup("Generated Furniture", transform);
            Transform layout = furnitureRoot.transform.Find("Automatic Layout");
            if (layout == null)
            {
                layout = new GameObject("Automatic Layout").transform;
                layout.SetPositionAndRotation(Vector3.up * floorY, Quaternion.identity);
                layout.SetParent(furnitureRoot.transform, true);
            }

            var item = new DemoFurniture
            {
                kind = kind,
                area = new Rect(spot.x - width / 2f, spot.z - depth / 2f, width, depth),
                height = size.y,
                quarterTurns = 0
            };
            int before = layout.childCount;
            item.Create(layout, 1f, finishes);
            if (layout.childCount == before)
                return null;
            KeepOffWalls(layout.GetChild(layout.childCount - 1));
            Physics.SyncTransforms();
            if (makeFurnitureGrabbable)
                EnableFurnitureGrabbing();
            return layout.GetChild(layout.childCount - 1).gameObject;
        }

        // A picture of one piece on a transparent background, for the menu.
        internal Texture2D PhotographFurniture(DemoFurniture.Kind kind, Vector3 size)
        {
            const int photoLayer = 31;
            var stage = new GameObject("Photo stage");
            stage.transform.position = Vector3.down * 200f;
            new DemoFurniture { kind = kind, area = new Rect(-size.x / 2f, -size.z / 2f, size.x, size.z), height = size.y }
                .Create(stage.transform, 1f, finishes);
            foreach (Transform part in stage.GetComponentsInChildren<Transform>())
                part.gameObject.layer = photoLayer;
            Bounds bounds = ItemBounds(stage);

            // A sofa has its back on the near side, everything else its front.
            Vector3 view = new Vector3(0.55f, 0.50f, kind == DemoFurniture.Kind.Sofa ? 1f : -1f).normalized;
            var camera = new GameObject("Photo camera").AddComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 1 << photoLayer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.fieldOfView = 22f;
            camera.transform.position = bounds.center + view * (bounds.extents.magnitude / Mathf.Sin(11f * Mathf.Deg2Rad) * 0.96f);
            camera.transform.LookAt(bounds.center);
            var lamp = new GameObject("Photo light").AddComponent<Light>();
            lamp.type = LightType.Directional;
            lamp.cullingMask = 1 << photoLayer;
            lamp.intensity = 0.9f;
            lamp.transform.rotation = Quaternion.LookRotation(new Vector3(-view.x * 0.2f, -0.7f, -view.z));

            var target = RenderTexture.GetTemporary(512, 512, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            camera.targetTexture = target;
            camera.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            var photo = new Texture2D(512, 512, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            photo.ReadPixels(new Rect(0f, 0f, 512f, 512f), 0, 0);
            photo.Apply(true, true);
            RenderTexture.active = previous;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            DestroyImmediate(lamp.gameObject);
            DestroyImmediate(camera.gameObject);
            DestroyImmediate(stage);
            return photo;
        }

        // The nearest place to the wanted spot where the piece fits without touching walls, furniture or the visitor.
        // Overlapping pieces would be thrown apart by the physics engine.
        private Vector3 FreeSpot(Vector3 wanted, float width, float depth)
        {
            const float gap = 0.05f, step = 0.2f;
            const int reach = 25;
            var taken = walls.Select(wall => wall.GetComponent<Renderer>().bounds).Concat(FurnitureItems().Select(ItemBounds))
                .Select(box => Rect.MinMaxRect(box.min.x - gap, box.min.z - gap, box.max.x + gap, box.max.z + gap)).ToList();
            Camera eye = xrOrigin != null && xrOrigin.Camera != null ? xrOrigin.Camera : Camera.main;
            if (eye != null)
                taken.Add(new Rect(eye.transform.position.x - 0.4f, eye.transform.position.z - 0.4f, 0.8f, 0.8f));

            var offsets = from x in Enumerable.Range(-reach, 2 * reach + 1)
                          from z in Enumerable.Range(-reach, 2 * reach + 1)
                          orderby x * x + z * z
                          select new Vector3(x * step, 0f, z * step);
            foreach (Vector3 offset in offsets)
            {
                Vector3 spot = wanted + offset;
                var area = new Rect(spot.x - width / 2f, spot.z - depth / 2f, width, depth);
                if (footprint.Any(strip => strip.Contains(area.center)) && !taken.Any(box => box.Overlaps(area)))
                    return spot;
            }
            return wanted;
        }

        private static Bounds ItemBounds(GameObject item)
        {
            Renderer[] parts = item.GetComponentsInChildren<Renderer>();
            if (parts.Length == 0)
                return new Bounds(item.transform.position, Vector3.zero);
            Bounds bounds = parts[0].bounds;
            foreach (Renderer part in parts)
                bounds.Encapsulate(part.bounds);
            return bounds;
        }

        // In front of the visitor when that is inside the room, otherwise the middle of the largest floor area.
        private Vector3 SpawnSpot()
        {
            Camera eye = xrOrigin != null && xrOrigin.Camera != null ? xrOrigin.Camera : Camera.main;
            if (eye != null)
            {
                Vector3 forward = Vector3.ProjectOnPlane(eye.transform.forward, Vector3.up);
                if (forward.sqrMagnitude < 0.01f)
                    forward = Vector3.forward;
                Vector3 ahead = eye.transform.position + forward.normalized * 1.2f;
                if (footprint.Any(strip => strip.Contains(new Vector2(ahead.x, ahead.z))))
                    return ahead;
            }
            Rect biggest = footprint.OrderByDescending(strip => strip.width * strip.height).First();
            return new Vector3(biggest.center.x, floorY, biggest.center.y);
        }
    }
}
