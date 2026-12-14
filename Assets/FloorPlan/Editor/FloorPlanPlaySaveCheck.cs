using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FloorPlanVR
{
    // Menu: Tools > Floor Plan VR > Check Saved Edits (Cafe Plan)
    // Opens the cafe plan, changes the space while Play mode runs (moves a wall, raises the ceiling, moves a
    // piece of furniture), saves, rebuilds from the save and compares. The Console shows "SAVE CHECK" lines.
    // The temporary save file is deleted afterwards.
    [InitializeOnLoad]
    public static class FloorPlanPlaySaveCheck
    {
        private const string PendingKey = "FloorPlanVR.PlaySaveCheck.Pending";
        private const string PlanPath = "Assets/FloorPlan/Imported/2026_07_16, 카페 도면-모형.png";
        private const float Tolerance = 0.002f;

        private enum Stage { Wait, Edited, Rebuilt }
        private static Stage stage;
        private static int frames;
        private static string[] before;
        private static float heightBefore;
        private static int wallCount;

        static FloorPlanPlaySaveCheck()
        {
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
                    Begin();
                else if (change == PlayModeStateChange.EnteredEditMode)
                    SessionState.SetBool(PendingKey, false);
            };
            if (EditorApplication.isPlaying && SessionState.GetBool(PendingKey, false))
                Begin();
        }

        [MenuItem("Tools/Floor Plan VR/Check Saved Edits (Cafe Plan)")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("SAVE CHECK: stop Play mode first.");
                return;
            }
            var image = AssetDatabase.LoadAssetAtPath<Texture2D>(PlanPath);
            if (image == null)
            {
                Debug.LogError($"SAVE CHECK: plan image not found at {PlanPath}");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            SessionState.SetBool(PendingKey, true);
            FloorPlanPrototypeSetup.OpenImportedPlan(image);
        }

        private static void Begin()
        {
            stage = Stage.Wait;
            frames = 0;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying)
                return;
            var demo = Object.FindFirstObjectByType<FloorPlanDemo>();
            if (demo == null)
                return;
            frames++;
            try
            {
                if (stage == Stage.Wait && frames >= 30)
                {
                    demo.DeleteSavedEdits();
                    Edit(demo);
                    stage = Stage.Edited;
                    frames = 0;
                }
                else if (stage == Stage.Edited && frames >= 10)
                {
                    before = Snapshot();
                    heightBefore = Walls().Max(wall => wall.Height);
                    wallCount = Walls().Length;
                    if (!demo.SaveEdits())
                        Finish(demo, "SaveEdits returned false.");
                    demo.Regenerate();
                    stage = Stage.Rebuilt;
                    frames = 0;
                }
                else if (stage == Stage.Rebuilt && frames >= 30)
                    Compare(demo);
            }
            catch (System.Exception error)
            {
                Finish(demo, error.ToString());
            }
        }

        private static EditableWall[] Walls() =>
            Object.FindObjectsByType<EditableWall>(FindObjectsSortMode.None).OrderBy(wall => wall.WallId).ToArray();

        private static void Edit(FloorPlanDemo demo)
        {
            EditableWall[] walls = Walls();
            // Move the longest wall 0.35 m sideways, as a VR user dragging it would.
            EditableWall target = walls.OrderByDescending(wall => wall.Length).First();
            Vector2 axis = (target.End - target.Start).normalized;
            target.Translate(Vector2.Perpendicular(axis) * 0.35f);

            // Raise the ceiling panels by 0.5 m the way the Scene view move tool does.
            GameObject ceiling = GameObject.Find("Ceiling");
            if (ceiling != null)
                ceiling.transform.position += Vector3.up * 0.5f;

            // Nudge one piece of furniture.
            GameObject furnitureRoot = GameObject.Find("Generated Furniture");
            if (furnitureRoot != null && furnitureRoot.transform.childCount > 0)
                furnitureRoot.transform.GetChild(0).position += new Vector3(0.2f, 0f, 0.1f);
        }

        private static string[] Snapshot()
        {
            var lines = Walls().Select(wall =>
            {
                var text = new StringBuilder($"{wall.WallId} {wall.Start.x:0.000},{wall.Start.y:0.000} {wall.End.x:0.000},{wall.End.y:0.000} t{wall.Thickness:0.000} h{wall.Height:0.000}");
                foreach (WallOpening opening in wall.Openings)
                    text.Append($" [{opening.Center:0.000}/{opening.Width:0.000}]");
                return text.ToString();
            }).ToList();
            GameObject furnitureRoot = GameObject.Find("Generated Furniture");
            if (furnitureRoot != null && furnitureRoot.transform.childCount > 0)
            {
                Vector3 p = furnitureRoot.transform.GetChild(0).position;
                lines.Add($"furniture0 {p.x:0.000},{p.y:0.000},{p.z:0.000}");
            }
            return lines.ToArray();
        }

        private static void Compare(FloorPlanDemo demo)
        {
            string[] after = Snapshot();
            var problems = new StringBuilder();
            if (Walls().Length != wallCount)
                problems.AppendLine($"Wall count {wallCount} before, {Walls().Length} after.");
            if (Mathf.Abs(Walls().Max(wall => wall.Height) - heightBefore) > Tolerance)
                problems.AppendLine($"Wall height {heightBefore:0.000} before, {Walls().Max(wall => wall.Height):0.000} after.");
            if (before.Length != after.Length)
                problems.AppendLine($"Snapshot size {before.Length} vs {after.Length}.");
            else
                for (int i = 0; i < before.Length; i++)
                    if (before[i] != after[i])
                        problems.AppendLine($"Changed:\n    before {before[i]}\n    after  {after[i]}");
            Finish(demo, problems.Length == 0 ? null : problems.ToString(),
                $"{wallCount} walls, height {heightBefore:0.00} m");
        }

        private static void Finish(FloorPlanDemo demo, string problem, string summary = "")
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(PendingKey, false);
            demo.DeleteSavedEdits();
            if (problem == null)
                Debug.Log($"SAVE CHECK PASSED: walls, doorways, ceiling height and furniture came back the same after saving and rebuilding ({summary}).");
            else
                Debug.LogError("SAVE CHECK FAILED:\n" + problem);
            EditorApplication.isPlaying = false;
        }
    }
}
