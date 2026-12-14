using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FloorPlanVR
{
    // Menu: Tools > Floor Plan VR > Check Doors Pass (Cafe Plan)
    // Opens the cafe plan exactly like "Open Floor Plan and Play" (saved scale and furniture are restored),
    // enters Play mode, sweeps a person-sized capsule through every doorway, then leaves Play mode.
    // Results are written to the Console as "DOOR CHECK ..." lines.
    [InitializeOnLoad]
    public static class FloorPlanDoorPassCheck
    {
        private const string PendingKey = "FloorPlanVR.DoorPassCheck.Pending";
        private const string PlanPath = "Assets/FloorPlan/Imported/2026_07_16, 카페 도면-모형.png";
        private const float Radius = 0.24f;      // same as the walkthrough CharacterController
        private const float BodyHeight = 1.8f;
        private const float StepOffset = 0.15f;
        private static int framesWaited;

        static FloorPlanDoorPassCheck()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            if (EditorApplication.isPlaying && SessionState.GetBool(PendingKey, false))
                StartWaiting();
        }

        [MenuItem("Tools/Floor Plan VR/Check Doors Pass (Cafe Plan)")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("DOOR CHECK: stop Play mode first.");
                return;
            }
            var image = AssetDatabase.LoadAssetAtPath<Texture2D>(PlanPath);
            if (image == null)
            {
                Debug.LogError($"DOOR CHECK: plan image not found at {PlanPath}");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            SessionState.SetBool(PendingKey, true);
            FloorPlanPrototypeSetup.OpenImportedPlan(image);
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
                StartWaiting();
            else if (change == PlayModeStateChange.EnteredEditMode)
                SessionState.SetBool(PendingKey, false);
        }

        private static void StartWaiting()
        {
            framesWaited = 0;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying)
                return;
            // Give FloorPlanDemo.Start and the first physics step time to build walls and colliders.
            if (++framesWaited < 30)
                return;
            EditorApplication.update -= Tick;
            SessionState.SetBool(PendingKey, false);
            try { Check(); }
            finally { EditorApplication.isPlaying = false; }
        }

        private static void Check()
        {
            var walls = Object.FindObjectsByType<EditableWall>(FindObjectsSortMode.None);
            Physics.SyncTransforms();
            var report = new StringBuilder();
            int doors = 0, passed = 0;
            foreach (EditableWall wall in walls.OrderBy(w => w.name))
            {
                if (wall.Openings == null)
                    continue;
                foreach (WallOpening opening in wall.Openings)
                {
                    doors++;
                    bool ok = Sweep(wall, opening, out string detail);
                    if (ok) passed++;
                    report.AppendLine($"  {(ok ? "PASS" : "FAIL")} {wall.name}: opening {opening.Width:0.00} m wide at {opening.Center:0.00} m along the wall. {detail}");
                }
            }
            string summary = $"DOOR CHECK: {passed} of {doors} doorways passable ({walls.Length} walls).";
            if (doors == 0)
                Debug.LogError(summary + " No doorway was generated.\n" + report);
            else if (passed == doors)
                Debug.Log(summary + "\n" + report);
            else
                Debug.LogError(summary + "\n" + report);
        }

        private static bool Sweep(EditableWall wall, WallOpening opening, out string detail)
        {
            Transform t = wall.transform;
            float length = Mathf.Max(wall.Length, 0.001f);
            Vector3 floorPoint = t.TransformPoint(new Vector3(0f, -0.5f, opening.Center / length - 0.5f));
            Vector3 across = t.right;            // perpendicular to the wall, horizontal
            across.y = 0f;
            across.Normalize();

            // Walk straight through the middle of the doorway, 1.5 m before to 1.5 m after.
            const float run = 1.5f;
            bool through = Cast(floorPoint, across, run, out RaycastHit blocker);
            // Control: the same walk beside the doorway must be blocked by the wall, otherwise the test proves nothing.
            Vector3 along = t.forward;
            along.y = 0f;
            along.Normalize();
            float controlOffset = opening.Width * 0.5f + 0.5f;
            bool controlBlocked = false;
            string controlNote = "";
            foreach (float sign in new[] { 1f, -1f })
            {
                float station = opening.Center + sign * controlOffset;
                if (station < Radius || station > length - Radius)
                    continue;
                Vector3 beside = floorPoint + along * (sign * controlOffset);
                controlBlocked = !Cast(beside, across, run, out _);
                controlNote = $" Control walk beside the opening {(controlBlocked ? "was blocked (good)" : "was NOT blocked")}.";
                break;
            }
            if (controlNote.Length == 0)
                controlBlocked = true;

            detail = through ? "Capsule passed through." : $"Blocked by '{blocker.collider.name}' (parent '{blocker.collider.transform.parent?.name}') at {blocker.distance:0.00} m.";
            detail += controlNote;
            return through && controlBlocked;
        }

        // True when a person-sized capsule can travel the whole distance without touching a collider.
        private static bool Cast(Vector3 floorCenter, Vector3 direction, float halfRun, out RaycastHit hit)
        {
            Vector3 start = floorCenter - direction * halfRun;
            Vector3 low = start + Vector3.up * (Mathf.Max(Radius, StepOffset + 0.02f));
            Vector3 high = start + Vector3.up * (BodyHeight - Radius);
            return !Physics.CapsuleCast(low, high, Radius, direction, out hit, 2f * halfRun, ~0, QueryTriggerInteraction.Ignore);
        }
    }
}
