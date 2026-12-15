using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    [DefaultExecutionOrder(-100)]
    public sealed class FloorPlanGenerator : MonoBehaviour
    {
        [SerializeField] private Material wallMaterial;
        public Material WallMaterial => wallMaterial;
        private Transform generatedRoot;
        private List<EditableWall> generatedWalls;

        // Pixel coordinates start at the bottom-left of the decoded image.
        public IReadOnlyList<EditableWall> Generate(
            byte[] image, Vector2 referenceStart, Vector2 referenceEnd,
            float referenceMeters, float wallHeight) => ReadImage(image,
                texture => GenerateFromTexture(texture, referenceStart, referenceEnd, referenceMeters, wallHeight));

        public IReadOnlyList<EditableWall> GenerateAutomatically(byte[] image, out float metersPerPixel, float wallHeight = 2.8f)
        {
            ValidateHeight(wallHeight);
            float scale = 0f;
            var walls = ReadImage(image, texture =>
            {
                var detected = DetectWallsAutomatically(texture, out scale);
                return Generate(DetectedWallLayout.Complete(detected, texture, scale), wallHeight);
            });
            metersPerPixel = scale;
            return walls;
        }

        private static IReadOnlyList<EditableWall> ReadImage(byte[] image, Func<Texture2D, IReadOnlyList<EditableWall>> generate)
        {
            if (image == null || image.Length == 0)
                throw new ArgumentException("Select a PNG or JPG image.");

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(texture, image))
                    throw new ArgumentException("The image could not be decoded. Use PNG or JPG.");
                return generate(texture);
            }
            finally
            {
                if (Application.isPlaying)
                    Destroy(texture);
                else
                    DestroyImmediate(texture);
            }
        }

        public IReadOnlyList<EditableWall> GenerateFromTexture(Texture2D image, Vector2 start, Vector2 end,
            float referenceMeters, float wallHeight)
        {
            ValidateHeight(wallHeight);
            float scale = MetersPerPixel(image, start, end, referenceMeters);
            // Doors, windows, columns and missing room doors are completed the same way as in the demo.
            var segments = DetectWallsForLayout(image, scale);
            if (segments.Count == 0)
                throw new InvalidOperationException("No supported walls were found in this image.");
            return Generate(segments, wallHeight);
        }

        public static List<WallSegment> DetectWalls(Texture2D image, float metersPerPixel)
        {
            if (!image.isReadable)
                throw new ArgumentException("Enable Read/Write for the floor plan texture.");
            return RasterWallDetector.Detect(image.GetPixels32(), image.width, image.height, metersPerPixel);
        }

        public static List<WallSegment> DetectWallsForLayout(Texture2D image, float metersPerPixel) =>
            DetectedWallLayout.Complete(DetectWalls(image, metersPerPixel), image, metersPerPixel);

        // The returned estimate is in meters per pixel of the supplied image.
        public static List<WallSegment> DetectWallsAutomatically(Texture2D image, out float metersPerPixel)
        {
            const float assumedWallThickness = 0.20f;
            const float assumedDoorLeaf = 0.90f;
            if (image == null || !image.isReadable)
                throw new ArgumentException("Select a readable PNG or JPG floor plan.");

            Color32[] pixels = image.GetPixels32();
            float resize = Mathf.Min(1f, 4096f / Mathf.Max(image.width, image.height));
            int width = Mathf.Max(1, Mathf.RoundToInt(image.width * resize));
            int height = Mathf.Max(1, Mathf.RoundToInt(image.height * resize));
            if (resize < 1f)
            {
                var smaller = new Color32[width * height];
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    smaller[y * width + x] = pixels[(y * image.height / height) * image.width + x * image.width / width];
                pixels = smaller;
            }

            int longest = Mathf.Max(width, height);
            float[] assumedSpans = { 16f, 26f, 10f, 40f };
            // Doors vary far less in size than walls do (0.1 to 0.3 m), and a page border never has one,
            // so a drawn door decides the scale whenever there is one.
            foreach (float assumedSpan in assumedSpans)
            {
                float probe = Mathf.Clamp(assumedSpan / longest, 0.0001f, 0.25f);
                var detected = Detect(probe);
                if (!HasBothDirections(Structural(detected, probe)))
                    continue;
                float leaf = DetectedWallLayout.DoorLeafWidth(detected, image, probe * resize);
                if (leaf <= 0f)
                    continue;
                float refined = Mathf.Clamp(probe * assumedDoorLeaf / leaf, 0.0001f, 0.25f);
                var adjusted = Detect(refined);
                if (!HasBothDirections(Structural(adjusted, refined)) ||
                    PixelLength(Structural(adjusted, refined), refined) < 0.8f * PixelLength(Structural(detected, probe), probe))
                    continue;
                metersPerPixel = refined * resize;
                return adjusted;
            }

            foreach (float assumedSpan in assumedSpans)
            {
                float probe = Mathf.Clamp(assumedSpan / longest, 0.0001f, 0.25f);
                var detected = Detect(probe);
                var structural = Structural(detected, probe);
                if (!HasBothDirections(structural))
                    continue;

                float[] thicknesses = structural.Select(wall => wall.Thickness).OrderBy(value => value).ToArray();
                float median = (thicknesses[(thicknesses.Length - 1) / 2] + thicknesses[thicknesses.Length / 2]) * 0.5f;
                float refined = Mathf.Clamp(probe * assumedWallThickness / median, 0.0001f, 0.25f);
                if (!Mathf.Approximately(probe, refined))
                {
                    var adjusted = Detect(refined);
                    var structuralAdjusted = Structural(adjusted, refined);
                    if (HasBothDirections(structuralAdjusted) && PixelLength(structuralAdjusted, refined) >= 0.8f * PixelLength(structural, probe))
                    {
                        metersPerPixel = refined * resize;
                        return adjusted;
                    }
                }
                metersPerPixel = probe * resize;
                return detected;
            }

            throw new InvalidOperationException("No supported wall layout was found. Use a clear floor plan or set a reference length.");

            List<WallSegment> Detect(float scale) => RasterWallDetector.Detect(pixels, width, height, scale);
            WallSegment[] Structural(List<WallSegment> walls, float scale) => walls.Where(wall =>
                Vector2.Distance(wall.Start, wall.End) >= Mathf.Max(longest * 0.05f * scale, wall.Thickness * 5f)).ToArray();
            static bool HasBothDirections(WallSegment[] walls) => walls.Length >= 3 &&
                walls.Any(wall => wall.Start.x == wall.End.x) && walls.Any(wall => wall.Start.y == wall.End.y);
            static float PixelLength(WallSegment[] walls, float scale) => walls.Sum(wall => Vector2.Distance(wall.Start, wall.End)) / scale;
        }

        public static float MetersPerPixel(Texture2D image, Vector2 start, Vector2 end, float referenceMeters)
        {
            if (image == null)
                throw new ArgumentException("Select a PNG or JPG image.");
            if (image.width > 4096 || image.height > 4096)
                throw new ArgumentException("Resize the input to at most 4096 pixels per side.");
            if (!Inside(start, image) || !Inside(end, image))
                throw new ArgumentException("Both reference points must be inside the image.");

            float referencePixels = Vector2.Distance(start, end);
            if (referencePixels < 2f)
                throw new ArgumentException("Choose two distinct points on the reference segment.");

            float scale = referenceMeters / referencePixels;
            if (!(scale >= 0.0001f && scale <= 0.25f))
                throw new ArgumentException("Check the reference length and endpoints.");
            return scale;
        }

        public IReadOnlyList<EditableWall> Generate(IReadOnlyList<WallSegment> segments, float wallHeight)
        {
            ValidateHeight(wallHeight);
            foreach (WallSegment segment in segments)
            {
                float length = Vector2.Distance(segment.Start, segment.End);
                if (!(length >= 0.001f) || float.IsInfinity(length) ||
                    !(segment.Thickness > 0f) || float.IsInfinity(segment.Thickness))
                    throw new ArgumentException("Wall segments need a finite length and positive thickness.");
                if (!segment.OpeningsFit())
                    throw new ArgumentException("Doorways must fit inside the wall without overlapping.");
            }

            var root = new GameObject("Generated Walls").transform;
            root.SetParent(transform, false);
            var walls = new List<EditableWall>(segments.Count);
            try
            {
                foreach (WallSegment segment in segments)
                {
                    string id = $"Wall {walls.Count + 1:000}";
                    GameObject wallObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wallObject.name = id;
                    wallObject.transform.SetParent(root, false);
                    if (wallMaterial != null)
                        wallObject.GetComponent<Renderer>().sharedMaterial = wallMaterial;
                    var wall = wallObject.AddComponent<EditableWall>();
                    wall.Initialize(this, id, segment, wallHeight);
                    walls.Add(wall);
                }
            }
            catch
            {
                Retire(root.gameObject);
                throw;
            }

            if (generatedRoot != null)
                Retire(generatedRoot.gameObject);
            generatedRoot = root;
            generatedWalls = walls;
            return walls;
        }

        internal bool TryEditWall(EditableWall wall, WallSegment replacement)
        {
            int selected = generatedWalls?.IndexOf(wall) ?? -1;
            if (selected < 0)
                return false;

            WallSegment[] before = generatedWalls.Select(item => item.Segment).ToArray();
            if (!WallConnections.TryEdit(before, selected, replacement, 1f, 0.001f, out WallSegment[] after))
                return false;
            ApplySegments(after);
            return true;
        }

        internal WallSegment[] CaptureSegments() => generatedWalls.Select(item => item.Segment).ToArray();

        internal void ApplySegments(IReadOnlyList<WallSegment> after)
        {
            for (int i = 0; i < after.Count; i++)
            {
                EditableWall item = generatedWalls[i];
                if (item.Start == after[i].Start && item.End == after[i].End && item.Openings.SequenceEqual(after[i].Openings))
                    continue;
                float elevation = item.transform.localPosition.y;
                item.SetSegment(after[i], item.Height);
                Vector3 position = item.transform.localPosition;
                position.y = elevation;
                item.transform.localPosition = position;
            }
        }

        // Moves a wall sideways, measured from an earlier state so that dragging back restores that state exactly.
        // Walls that continue it in the same line (beyond a column, for example) move along, so the room stays closed.
        internal bool TryMoveWall(WallSegment[] from, EditableWall wall, Vector2 offset)
        {
            int selected = generatedWalls?.IndexOf(wall) ?? -1;
            if (selected < 0)
                return false;
            WallSegment[] after = from;
            foreach (int index in WallConnections.InLine(from, selected))
            {
                WallSegment shifted = after[index].WithGeometry(after[index].Start + offset, after[index].End + offset, after[index].Thickness);
                if (!WallConnections.TryEdit(after, index, shifted, 1f, 0.1f, out after))
                    return false;
            }
            ApplySegments(after);
            return true;
        }

        private void LateUpdate()
        {
            if (generatedWalls == null)
                return;
            // Scene view's Move tool changes the Transform without calling EditableWall.Translate.
            foreach (EditableWall wall in generatedWalls)
            {
                Vector3 position = wall.transform.localPosition;
                Vector2 center = (wall.Start + wall.End) / 2f;
                Vector2 offset = new Vector2(position.x, position.z) - center;
                if (offset.sqrMagnitude <= 0.0000000001f)
                    continue;
                WallSegment moved = wall.Segment.WithGeometry(wall.Start + offset, wall.End + offset, wall.Thickness);
                if (!TryEditWall(wall, moved))
                    wall.transform.localPosition = new Vector3(center.x, position.y, center.y);
            }
        }

        private static void ValidateHeight(float height)
        {
            if (!(height > 0f) || float.IsInfinity(height))
                throw new ArgumentException("Wall height must be positive and finite.");
        }

        private static bool Inside(Vector2 pixel, Texture2D texture)
        {
            return pixel.x >= 0f && pixel.y >= 0f &&
                   pixel.x < texture.width && pixel.y < texture.height;
        }

        private static void Retire(GameObject root)
        {
            root.SetActive(false);
            if (Application.isPlaying)
                Destroy(root);
            else
                DestroyImmediate(root);
        }
    }
}
