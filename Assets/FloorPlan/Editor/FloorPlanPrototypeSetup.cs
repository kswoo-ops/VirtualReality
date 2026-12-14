using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FloorPlanVR
{
    public static class FloorPlanPrototypeSetup
    {
        private const string DemoFolder = "Assets/FloorPlan/Demo";
        private const string CafeScene = DemoFolder + "/CafeFurnitureDemo.unity";
        private static readonly Vector2 ReferenceStart = new Vector2(85f, 70f);
        private static readonly Vector2 ReferenceEnd = new Vector2(485f, 70f);

        [MenuItem("Tools/Floor Plan VR/New Floor Plan Scene")]
        public static void CreateNewPlanScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            CreateBlankPlan();
        }

        [MenuItem("Tools/Floor Plan VR/Open Floor Plan and Play")]
        public static void OpenPlanAndPlay()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            Texture2D image = FloorPlanDemoEditor.SelectPlan(out string error);
            if (image == null)
            {
                if (error != null)
                    EditorUtility.DisplayDialog("평면도 가져오기", error, "확인");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            OpenImportedPlan(image);
        }

        internal static void OpenImportedPlan(Texture2D image)
        {
            FloorPlanDemo demo = CreateBlankPlan();
            var data = new SerializedObject(demo);
            if (FloorPlanDemoEditor.TrySetPlan(data, image, out string error))
            {
                EditorApplication.EnterPlaymode();
                return;
            }

            data.FindProperty("plan").objectReferenceValue = image;
            data.ApplyModifiedProperties();
            Debug.LogWarning(error, demo);
            FloorPlanReferencePicker.Open(demo, image, false, playAfterCalibration: true);
        }

        private static FloorPlanDemo CreateBlankPlan()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Floor Plan Prototype");
            var demo = root.AddComponent<FloorPlanDemo>();
            var data = new SerializedObject(demo);
            data.FindProperty("referenceStart").vector2Value = Vector2.zero;
            data.FindProperty("referenceEnd").vector2Value = Vector2.zero;
            data.FindProperty("referenceMeters").floatValue = 0f;
            // Standalone demo scenes have no XR rig, so they use the desktop walkthrough.
            data.FindProperty("enableDesktopWalkthrough").boolValue = true;
            data.ApplyModifiedPropertiesWithoutUndo();
            Selection.activeGameObject = root;
            return demo;
        }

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
            serializedDemo.FindProperty("enableDesktopWalkthrough").boolValue = true;
            serializedDemo.ApplyModifiedPropertiesWithoutUndo();

            Material wallMaterial = GetMaterial("PreviewWall", new Color(0.78f, 0.84f, 0.9f));
            var serializedGenerator = new SerializedObject(root.GetComponent<FloorPlanGenerator>());
            serializedGenerator.FindProperty("wallMaterial").objectReferenceValue = wallMaterial;
            serializedGenerator.ApplyModifiedPropertiesWithoutUndo();

            string scenePath = $"{DemoFolder}/FloorPlanDemo.unity";
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), scenePath);
            if (!EditorBuildSettings.scenes.Any(scene => scene.path == scenePath))
                EditorBuildSettings.scenes = EditorBuildSettings.scenes.Append(new EditorBuildSettingsScene(scenePath, true)).ToArray();
            AssetDatabase.SaveAssets();

            RunChecks();
        }

        [MenuItem("Tools/Floor Plan VR/Run Submission Checks")]
        public static void RunSubmissionChecks()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Stop Play Mode before running the checks.");
            RunChecks();
            CheckSalonWalls();
            FloorPlanUnseenDrawingChecks.Run();
            Require(EditorBuildSettings.scenes.FirstOrDefault(scene => scene.enabled)?.path == CafeScene,
                "The cafe walkthrough must be the first enabled build scene.");

            var cafe = EditorSceneManager.OpenPreviewScene(CafeScene);
            var testRoot = new GameObject("Cafe Submission Checks");
            testRoot.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var demo = cafe.GetRootGameObjects().Select(root => root.GetComponent<FloorPlanDemo>()).Single(item => item != null);
                var data = new SerializedObject(demo);
                var plan = (Texture2D)data.FindProperty("plan").objectReferenceValue;
                Vector2 start = data.FindProperty("referenceStart").vector2Value;
                Vector2 end = data.FindProperty("referenceEnd").vector2Value;
                float meters = data.FindProperty("referenceMeters").floatValue;
                float height = data.FindProperty("wallHeight").floatValue;
                var generator = testRoot.AddComponent<FloorPlanGenerator>();
                var walls = generator.Generate(plan.EncodeToPNG(), start, end, meters, height);
                Require(walls.Count == 9, $"Expected 9 cafe walls, found {walls.Count}.");
                Physics.SyncTransforms();
                var colliders = walls.Select(wall => wall.GetComponent<BoxCollider>().bounds).ToArray();
                float metersPerPixel = meters / Vector2.Distance(start, end);
                bool SolidAt(float x, float y) => colliders.Any(bounds =>
                    bounds.Contains(new Vector3(x * metersPerPixel, 1f, y * metersPerPixel)));
                Require(!SolidAt(1055, 995) && !SolidAt(1575, 995) && !SolidAt(1073, 3000) &&
                        SolidAt(915, 995) && SolidAt(1300, 995) && SolidAt(1800, 995) && SolidAt(1073, 2870),
                    "Preserve the cafe entry, front opening, and pantry doorway while keeping the adjacent walls.");

                var placements = data.FindProperty("furniture");
                var counts = new int[3];
                for (int i = 0; i < placements.arraySize; i++)
                {
                    var placement = placements.GetArrayElementAtIndex(i);
                    Rect area = placement.FindPropertyRelative("area").rectValue;
                    Require(placement.FindPropertyRelative("image").objectReferenceValue == plan &&
                            area.width > 0f && area.height > 0f && area.xMin >= 0f && area.yMin >= 0f &&
                            area.xMax < plan.width && area.yMax < plan.height && placement.FindPropertyRelative("height").floatValue > 0f,
                        $"Cafe furniture item {i + 1} must fit inside the source image and use a positive height.");
                    counts[placement.FindPropertyRelative("kind").enumValueIndex]++;
                }
                Require(counts.SequenceEqual(new[] { 12, 34, 5 }), "The cafe must have 12 tables, 34 chairs, and 5 counters.");
                Debug.Log("SUBMISSION CHECKS PASSED (cafe: 9 walls, 3 openings, 51 furniture placements)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(testRoot);
                EditorSceneManager.ClosePreviewScene(cafe);
            }
        }

        [MenuItem("Tools/Floor Plan VR/Build Windows Demo")]
        public static void BuildWindowsDemo()
        {
            RunSubmissionChecks();
            const string output = "Builds/FloorPlanWalkthrough/FloorPlanWalkthrough.exe";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.StrictMode
            });
            Require(report.summary.result == BuildResult.Succeeded, $"Windows demo build {report.summary.result}.");
            Debug.Log($"WINDOWS DEMO BUILT: {output}");
        }

        [MenuItem("Tools/Floor Plan VR/Run Sample Checks")]
        public static void RunChecks()
        {
            Texture2D sample = AssetDatabase.LoadAssetAtPath<Texture2D>($"{DemoFolder}/SamplePlan.png");
            byte[] png = sample.EncodeToPNG();
            var testRoot = new GameObject("Floor Plan Checks");
            testRoot.hideFlags = HideFlags.HideAndDontSave;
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
                var collider = outerWall.GetComponent<BoxCollider>();
                Physics.SyncTransforms();
                Vector3 originalColliderCenter = collider.bounds.center;
                outerWall.Translate(new Vector2(0f, 0.5f));
                Physics.SyncTransforms();
                Require(Vector3.Distance(collider.bounds.center, originalColliderCenter + 0.5f * Vector3.forward) < 0.001f,
                    "Moving the sample wall by 0.5 m must move its collider center by 0.5 m.");
                outerWall.SetEndpoints(outerWall.Start, outerWall.End + Vector2.right);
                Physics.SyncTransforms();
                Require(Vector2.Distance(outerWall.Start, originalStart + new Vector2(0f, 0.5f)) < 0.001f,
                    "The stored wall endpoint must move with the wall.");
                Require(Mathf.Abs(outerWall.transform.localPosition.z - originalPosition.z - 0.5f) < 0.001f &&
                        Mathf.Abs(outerWall.Length - 10.4f) < 0.001f &&
                        Mathf.Abs(collider.bounds.size.x - 10.4f) < 0.001f,
                    "Movement and extension must update the geometry and collider.");

                CheckOutlinedWall();
                CheckFilledWallsWithAnnotations();
                CheckMixedWallStyles();
                CheckNarrowGap();
                CheckReplacement(generator, png, walls);
                CheckDoorwayWall(generator);
                CheckConnectedWalls(generator);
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

        private static void CheckMixedWallStyles()
        {
            const int width = 260;
            const int height = 185;
            var pixels = WhitePixels(width, height);
            Paint(pixels, width, 40, 20, 10, 150);
            Outline(50, 40, 100, 10);
            Outline(110, 90, 100, 12);
            var walls = RasterWallDetector.Detect(pixels, width, height, 0.02f);
            Require(walls.Count == 2 && walls.Count(wall => wall.Start.x == wall.End.x) == 1 &&
                    walls.Any(wall => Mathf.Abs(wall.Start.y - 0.89f) < 0.001f && Mathf.Abs(wall.Thickness - 0.20f) < 0.001f),
                "Recover an outlined wall attached to a filled wall without adding a detached furniture outline.");

            void Outline(int x, int y, int length, int thickness)
            {
                Paint(pixels, width, x, y, length, 1);
                Paint(pixels, width, x, y + thickness - 1, length, 1);
                Paint(pixels, width, x, y, 1, thickness);
                Paint(pixels, width, x + length - 1, y, 1, thickness);
            }
        }

        private static void CheckNarrowGap()
        {
            const int width = 260;
            var pixels = WhitePixels(width, 100);
            Paint(pixels, width, 20, 40, 90, 10);
            Paint(pixels, width, 120, 40, 100, 10);
            Paint(pixels, width, 110, 44, 10, 1);
            var walls = RasterWallDetector.Detect(pixels, width, 100, 0.01f).OrderBy(wall => wall.Start.x).ToArray();
            Require(walls.Length == 2 && Mathf.Abs(walls[1].Start.x - walls[0].End.x - 0.10f) < 0.001f,
                "A thin annotation crossing a narrow opening cannot turn it into a solid wall.");
        }

        private static void CheckDoorwayWall(FloorPlanGenerator generator)
        {
            var segment = new WallSegment(Vector2.zero, new Vector2(6f, 0f), 0.20f,
                new[] { new WallOpening(2.5f, 1.2f) });
            EditableWall wall = generator.Generate(new[] { segment }, 2.8f).Single();
            Physics.SyncTransforms();
            Require(!SolidAt(2.5f, 1f, 0f) && SolidAt(2.5f, 2.4f, 0f) && SolidAt(1.4f, 1f, 0f),
                "A doorway must leave an opening under the header and keep the adjoining wall solid.");

            wall.Translate(new Vector2(1.25f, 0.60f));
            Physics.SyncTransforms();
            Require(!SolidAt(3.75f, 1f, 0.60f) && SolidAt(2.5f, 1f, 0.60f),
                "Moving the wall must move its opening and collision boundaries together.");

            bool SolidAt(float x, float y, float z) => wall.GetComponents<BoxCollider>()
                .Any(box => box.enabled && box.bounds.Contains(new Vector3(x, y, z)));
        }

        private static void CheckConnectedWalls(FloorPlanGenerator generator)
        {
            var walls = generator.Generate(new[]
            {
                new WallSegment(new Vector2(2f, 0f), new Vector2(2f, 4f), 0.2f),
                new WallSegment(new Vector2(2f, 0f), new Vector2(6f, 0f), 0.2f, new[] { new WallOpening(2f, 1f) }),
                new WallSegment(new Vector2(0f, 4f), new Vector2(2f, 4f), 0.2f),
                new WallSegment(new Vector2(2f, 2f), new Vector2(5f, 2f), 0.2f),
                new WallSegment(new Vector2(3.4f, 4f), new Vector2(6f, 4f), 0.2f)
            }, 2.8f);
            EditableWall source = walls[0];
            source.Translate(Vector2.right * 0.8f);
            Require(walls[1].Start == source.Start && walls[1].End == new Vector2(6f, 0f) &&
                    walls[2].Start == new Vector2(0f, 4f) && walls[2].End == source.End &&
                    walls[3].Start == new Vector2(2.8f, 2f) && walls[4].Start == new Vector2(3.4f, 4f),
                "A wall move must bring its adjoining endpoints and leave the distant endpoints and gaps in place.");
            Require(Mathf.Approximately(walls[1].Start.x + walls[1].Openings[0].Center, 4f) && walls[1].Openings[0].Width == 1f,
                "An adjoining wall must preserve the doorway's clearance and distance from its fixed endpoint.");
            bool rejected = false;
            try { source.Translate(Vector2.right * 1.2f); }
            catch (ArgumentException) { rejected = true; }
            Require(rejected && source.Start == new Vector2(2.8f, 0f) && walls[2].End == source.End,
                "An edit that reaches a doorway must leave the entire connected layout in place.");

            source.SetEndpoints(source.Start, source.End + Vector2.up * 0.5f);
            Require(walls[2].End == source.End && walls[1].Start == source.Start && walls[3].Start == new Vector2(2.8f, 2f),
                "Extending the end of a wall must bring the connecting corner and preserve the stationary connections.");
            Debug.Log("CONNECTED WALL CHECKS PASSED (corners, T-junction, preserved doorway, rejected invalid edit, extended endpoint)");
        }

        private static void CheckSalonWalls()
        {
            var plan = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath("71ae02f9bda1e784c9cf35f67c71876e"));
            const float widthAtReference = 930f;
            float scale = 11.157f / (577f * plan.width / widthAtReference);
            var walls = FloorPlanGenerator.DetectWalls(plan, scale);
            Require(walls.Count == 9, $"Expected 9 salon walls, found {walls.Count}.");
            WallSegment right = walls.Single(wall => wall.Start.x == wall.End.x && wall.Start.x / scale > plan.width * 0.8f);
            Require(Mathf.Abs(right.Thickness - 0.10f) < 0.02f && Vector2.Distance(right.Start, right.End) > 8.2f,
                "The annotated right salon wall must remain a single full-length segment at about 0.10 m thick.");
            var left = walls.Where(wall => wall.Start.x == wall.End.x && wall.Start.x / scale < plan.width * 0.25f)
                .OrderBy(wall => wall.Start.y).ToArray();
            Require(left.Length == 2 && Mathf.Abs(left[1].Start.y - left[0].End.y - 1.90f) < 0.04f,
                "The salon's double-door opening must stay clear.");
            Debug.Log("SALON WALL CHECKS PASSED (9 walls, continuous right wall, 1.90 m entrance opening)");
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
            var material = new Material(Shader.Find(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null
                ? "Universal Render Pipeline/Lit" : "Standard"));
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
