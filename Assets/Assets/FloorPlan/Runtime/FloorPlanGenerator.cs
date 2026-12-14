using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FloorPlanVR
{
    public sealed class FloorPlanGenerator : MonoBehaviour
    {
        [SerializeField] private Material wallMaterial;
        private Transform generatedRoot;

        public Material WallMaterial => wallMaterial;

        // Pixel coordinates start at the bottom-left of the decoded image.
        public IReadOnlyList<EditableWall> Generate(
            byte[] image, Vector2 referenceStart, Vector2 referenceEnd,
            float referenceMeters, float wallHeight)
        {
            if (image == null || image.Length == 0)
                throw new ArgumentException("Select a PNG or JPG image.");
            if (!(referenceMeters > 0f) || float.IsInfinity(referenceMeters) ||
                !(wallHeight > 0f) || float.IsInfinity(wallHeight))
                throw new ArgumentException("Reference length and wall height must be positive and finite.");

            float referencePixels = Vector2.Distance(referenceStart, referenceEnd);
            if (!(referencePixels >= 2f) || float.IsInfinity(referencePixels))
                throw new ArgumentException("Choose two distinct points on the reference segment.");

            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(texture, image))
                    throw new ArgumentException("The image could not be decoded. Use PNG or JPG.");
                if (!Inside(referenceStart, texture) || !Inside(referenceEnd, texture))
                    throw new ArgumentException("Both reference points must be inside the image.");
                if (texture.width > 4096 || texture.height > 4096)
                    throw new ArgumentException("Resize the input to at most 4096 pixels per side.");

                float metersPerPixel = referenceMeters / referencePixels;
                if (!(metersPerPixel >= 0.0001f && metersPerPixel <= 0.25f))
                    throw new ArgumentException("Check the reference length and endpoints.");

                var segments = RasterWallDetector.Detect(
                    texture.GetPixels32(), texture.width, texture.height, metersPerPixel);
                if (segments.Count == 0)
                    throw new InvalidOperationException("No supported walls were found in this image.");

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

                        var renderer = wallObject.GetComponent<Renderer>();
                        if (renderer != null)
                        {
                            if (wallMaterial != null)
                                renderer.sharedMaterial = wallMaterial;
                            renderer.shadowCastingMode = ShadowCastingMode.Off;
                        }

                        var wall = wallObject.AddComponent<EditableWall>();
                        wall.Initialize(id, segment, wallHeight);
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
                return walls;
            }
            finally
            {
                if (Application.isPlaying)
                    Destroy(texture);
                else
                    DestroyImmediate(texture);
            }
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