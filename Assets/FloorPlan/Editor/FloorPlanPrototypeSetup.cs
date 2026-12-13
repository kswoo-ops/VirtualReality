using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FloorPlanVR
{
    public static class FloorPlanPrototypeSetup
    {
        private const string DemoFolder = "Assets/FloorPlan/Demo";
        private static readonly Vector2 ReferenceStart = new Vector2(85f, 70f);
        private static readonly Vector2 ReferenceEnd = new Vector2(485f, 70f);

        [MenuItem("Tools/Floor Plan VR/Rebuild Sample Scene")]
        public static void CreateDemoAndTest()
        {
            Texture2D plan = WriteSample();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject("Floor Plan Prototype");
            root.AddComponent<FloorPlanGenerator>();
            var demo = root.AddComponent<FloorPlanDemo>();
            var serializedDemo = new SerializedObject(demo);
            serializedDemo.FindProperty("plan").objectReferenceValue = plan;
            serializedDemo.ApplyModifiedPropertiesWithoutUndo();

            Material wallMaterial = GetMaterial("PreviewWall", new Color(0.78f, 0.84f, 0.9f));
            var serializedGenerator = new SerializedObject(root.GetComponent<FloorPlanGenerator>());
            serializedGenerator.FindProperty("wallMaterial").objectReferenceValue = wallMaterial;
            serializedGenerator.ApplyModifiedPropertiesWithoutUndo();

            string scenePath = $"{DemoFolder}/FloorPlanDemo.unity";
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), scenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
            AssetDatabase.SaveAssets();

            RunChecks();
        }

        [MenuItem("Tools/Floor Plan VR/Run Sample Checks")]
        public static void RunChecks()
        {
            Texture2D sample = AssetDatabase.LoadAssetAtPath<Texture2D>($"{DemoFolder}/SamplePlan.png");
            byte[] png = sample.EncodeToPNG();
            var testRoot = new GameObject("Floor Plan Checks");
            try
            {
                var generator = testRoot.AddComponent<FloorPlanGenerator>();
                IReadOnlyList<EditableWall> walls =
                    generator.Generate(png, ReferenceStart, ReferenceEnd, 8f, 2.8f);
                Require(walls.Count == 7, $"Expected 7 sample walls, found {walls.Count}.");
                Require(walls.Select(w => w.WallId).Distinct().Count() == 7, "Wall IDs must be unique.");
                Require(walls.All(w => Mathf.Abs(w.Thickness - 0.2f) < 0.001f), "Wall thickness must be 0.20 m.");
                var outerWall = walls.Single(w => Mathf.Abs(w.Length - 9.4f) < 0.001f);
                Require(Mathf.Abs(outerWall.Height - 2.8f) < 0.001f, "Wall height must be 2.8 m.");
                Require(walls.Count(w => Mathf.Abs(w.Start.y - 1.49f) < 0.001f &&
                                         Mathf.Abs(w.End.y - 1.49f) < 0.001f) == 2,
                    "The opening in the front wall must stay open.");

                Vector3 originalPosition = outerWall.transform.localPosition;
                Vector2 originalStart = outerWall.Start;
                outerWall.Translate(new Vector2(0f, 0.5f));
                outerWall.SetEndpoints(outerWall.Start, outerWall.End + Vector2.right);
                Physics.SyncTransforms();
                Require(Vector2.Distance(outerWall.Start, originalStart + new Vector2(0f, 0.5f)) < 0.001f,
                    "The stored wall endpoint must move with the wall.");
                Require(Mathf.Abs(outerWall.transform.localPosition.z - originalPosition.z - 0.5f) < 0.001f &&
                        Mathf.Abs(outerWall.Length - 10.4f) < 0.001f &&
                        Mathf.Abs(outerWall.GetComponent<BoxCollider>().bounds.size.x - 10.4f) < 0.001f,
                    "Movement and extension must update the geometry and collider.");

                CheckOutlinedWall();
                CheckFilledWallsWithAnnotations();
                CheckReplacement(generator, png, walls);
                Debug.Log("FLOOR PLAN CHECKS PASSED (7 walls, real scale, door gaps, annotations, outlined wall, editing, collider, replacement)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(testRoot);
            }
        }

        private static void CheckOutlinedWall()
        {
            const int width = 160;
            const int height = 120;
            var pixels = WhitePixels(width, height);
            Paint(pixels, width, 20, 30, 120, 1);
            Paint(pixels, width, 20, 39, 120, 1);
            Paint(pixels, width, 20, 30, 1, 10);
            Paint(pixels, width, 139, 30, 1, 10);
            Paint(pixels, width, 20, 70, 120, 1);
            Paint(pixels, width, 20, 79, 120, 1);
            List<WallSegment> walls = RasterWallDetector.Detect(pixels, width, height, 0.02f);
            Require(walls.Count == 1 && Mathf.Abs(walls[0].Thickness - 0.2f) < 0.001f,
                "A capped double-line wall should pass, while uncapped parallel lines should be ignored.");
        }

        private static void CheckFilledWallsWithAnnotations()
        {
            const int width = 240;
            const int height = 120;
            var pixels = WhitePixels(width, height);
            Paint(pixels, width, 20, 20, 10, 80);
            Paint(pixels, width, 220, 20, 10, 80);
            Paint(pixels, width, 20, 20, 40, 10);
            Paint(pixels, width, 150, 20, 80, 10);
            Paint(pixels, width, 60, 24, 90, 1);
            Paint(pixels, width, 100, 45, 100, 1);
            Paint(pixels, width, 100, 70, 100, 1);
            Paint(pixels, width, 100, 45, 1, 26);
            Paint(pixels, width, 199, 45, 1, 26);

            var walls = RasterWallDetector.Detect(pixels, width, height, 0.01f);
            var front = walls.Where(w => w.Start.y == w.End.y).OrderBy(w => w.Start.x).ToArray();
            Require(walls.Count == 4 && front.Length == 2 && front[0].End.x - front[0].Start.x < 0.65f &&
                    Mathf.Abs(front[1].Start.x - front[0].End.x - 0.9f) < 0.001f,
                "Keep the short wall next to the door, leave the 0.9 m opening, and ignore thin annotation and furniture outlines.");
        }

        private static void CheckReplacement(
            FloorPlanGenerator generator, byte[] png, IReadOnlyList<EditableWall> prior)
        {
            try
            {
                generator.Generate(png, ReferenceStart, ReferenceStart, 8f, 2.8f);
                throw new InvalidOperationException("A zero-length scale reference must be rejected.");
            }
            catch (ArgumentException)
            {
                Require(prior[0] != null && generator.transform.childCount == 1,
                    "An invalid request must keep the current wall group.");
            }
            generator.Generate(png, ReferenceStart, ReferenceEnd, 8f, 2.8f);
            Require(generator.transform.childCount == 1 && prior[0] == null,
                "Generating again must replace the previous wall group.");
        }

        private static Texture2D WriteSample()
        {
            const int width = 640;
            const int height = 480;
            var pixels = WhitePixels(width, height);
            Paint(pixels, width, 85, 70, 227, 10);
            Paint(pixels, width, 361, 70, 194, 10);
            Paint(pixels, width, 85, 394, 470, 10);
            Paint(pixels, width, 85, 70, 10, 334);
            Paint(pixels, width, 545, 70, 10, 334);
            Paint(pixels, width, 85, 240, 225, 10);
            Paint(pixels, width, 300, 240, 10, 164);
            Paint(pixels, width, 85, 444, 470, 1);

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.SetPixels32(pixels);
            texture.Apply();
            string imagePath = $"{DemoFolder}/SamplePlan.png";
            File.WriteAllBytes(imagePath, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(imagePath, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(imagePath);
            importer.isReadable = true;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(imagePath);
        }

        private static Material GetMaterial(string name, Color color)
        {
            string path = $"{DemoFolder}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
                return existing;
            var material = new Material(Shader.Find("Standard"));
            material.color = color;
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static Color32[] WhitePixels(int width, int height)
        {
            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(255, 255, 255, 255);
            return pixels;
        }

        private static void Paint(Color32[] pixels, int stride, int x, int y, int width, int height)
        {
            for (int row = y; row < y + height; row++)
                for (int column = x; column < x + width; column++)
                    pixels[row * stride + column] = new Color32(24, 24, 24, 255);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }
}
