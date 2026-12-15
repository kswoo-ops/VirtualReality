using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    // Keeps the edits made while the scene is running (moved walls, doorways, ceiling height, moved furniture)
    // so they survive leaving Play mode or closing a build. Anything that edits the space, such as the
    // VR interaction code, only has to call SaveEdits().
    public sealed partial class FloorPlanDemo
    {
        [Header("Saved Edits")]
        [Tooltip("Rebuild the space from the saved edits of this plan when they exist.")]
        [SerializeField] private bool loadSavedEdits = true;
        [Tooltip("Write the saved edits automatically when the application or Play mode stops.")]
        [SerializeField] private bool saveEditsOnExit = false;

        private string editToast;
        private float editToastUntil;

        [Serializable]
        private struct FurnitureState
        {
            public string kind;
            public Vector3 position;     // relative to this object
            public Quaternion rotation;  // relative to this object
            public Vector3 scale;
        }

        [Serializable]
        private sealed class SavedEdits
        {
            public int version = 1;
            public string plan;
            public int width;
            public int height;
            public Vector2 referenceStart;
            public Vector2 referenceEnd;
            public float referenceMeters;
            public float wallHeight;
            public WallSegment[] walls;
            public FurnitureState[] furniture;
        }

        // Where the edits of the current plan are stored. Null while no plan is selected.
        public string SavedEditsPath
        {
            get
            {
                if (plan == null)
                    return null;
                string name = string.Concat(plan.name.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_'));
                return Path.Combine(Application.persistentDataPath, "FloorPlanSaves", $"{name}_{plan.width}x{plan.height}.json");
            }
        }

        public bool HasSavedEdits => SavedEditsPath is string path && File.Exists(path);

        // Writes walls (with their doorways), the wall height and the furniture placement.
        public bool SaveEdits()
        {
            string path = SavedEditsPath;
            if (path == null || walls == null || walls.Count == 0)
                return false;
            try
            {
                var data = new SavedEdits
                {
                    plan = plan.name,
                    width = plan.width,
                    height = plan.height,
                    referenceStart = referenceStart,
                    referenceEnd = referenceEnd,
                    referenceMeters = referenceMeters,
                    wallHeight = walls.Max(wall => wall.Height),
                    walls = walls.Select(wall => wall.Segment).ToArray(),
                    furniture = SaveableFurniture().Select(item => new FurnitureState
                    {
                        kind = item.name,
                        position = transform.InverseTransformPoint(item.position),
                        rotation = Quaternion.Inverse(transform.rotation) * item.rotation,
                        scale = item.localScale
                    }).ToArray()
                };
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, JsonUtility.ToJson(data, true));
                ShowEditToast($"벽 {data.walls.Length}개, 가구 {data.furniture.Length}개를 저장했어요");
                Debug.Log($"Saved edits to {path}", this);
                return true;
            }
            catch (Exception error)
            {
                Debug.LogError($"Could not save edits: {error.Message}", this);
                return false;
            }
        }

        public bool DeleteSavedEdits()
        {
            string path = SavedEditsPath;
            if (path == null || !File.Exists(path))
                return false;
            File.Delete(path);
            ShowEditToast("저장한 내용을 지웠어요");
            return true;
        }

        // Rebuilds everything from the plan and the saved edits, as a new Play session would.
        public void Regenerate() => GenerateDemo();

        [ContextMenu("Save edits (Play Mode)")]
        private void SaveEditsFromMenu() => SaveEdits();

        [ContextMenu("Delete saved edits")]
        private void DeleteSavedEditsFromMenu() => DeleteSavedEdits();

        // F5 saves, F9 deletes the saved edits.
        private void HandleSavedEditsKeys()
        {
            if (WalkInput.KeyDown(KeyCode.F5))
                SaveEdits();
            else if (WalkInput.KeyDown(KeyCode.F9))
                DeleteSavedEdits();
        }

        private void OnApplicationQuit()
        {
            if (saveEditsOnExit && walls != null && preview != null)
                SaveEdits();
        }

        private void OnGUI()
        {
            if (string.IsNullOrEmpty(editToast) || Time.unscaledTime > editToastUntil)
                return;
            GUI.Label(new Rect(12f, 10f, 420f, 28f), editToast);
        }

        // Short messages for the visitor. The in-game menu shows them; without it they are drawn in the corner.
        public static event Action<string> Notified;

        private void ShowEditToast(string message)
        {
            if (Notified != null)
            {
                Notified(message);
                return;
            }
            editToast = message;
            editToastUntil = Time.unscaledTime + 3f;
        }

        // Returns false when no usable save exists, so the normal generation continues.
        private bool TryGenerateFromSavedEdits(FloorPlanGenerator generator)
        {
            lastLoadedEdits = null;
            string path = SavedEditsPath;
            if (!loadSavedEdits || path == null || !File.Exists(path))
                return false;
            try
            {
                var data = JsonUtility.FromJson<SavedEdits>(File.ReadAllText(path));
                bool sameScale = data != null && data.walls != null && data.walls.Length > 0 &&
                    data.plan == plan.name && data.width == plan.width && data.height == plan.height &&
                    data.referenceStart == referenceStart && data.referenceEnd == referenceEnd &&
                    Mathf.Approximately(data.referenceMeters, referenceMeters);
                if (!sameScale)
                {
                    Debug.LogWarning("Ignoring saved edits: they were made for a different plan or scale.", this);
                    return false;
                }
                walls = generator.Generate(data.walls, data.wallHeight);
                lastLoadedEdits = data;
                Debug.Log($"Restored {walls.Count} walls from saved edits.", this);
                return true;
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Ignoring unreadable saved edits: {error.Message}", this);
                return false;
            }
        }

        private SavedEdits lastLoadedEdits;

        // Called after the furniture exists. Applies the saved placement when it still matches.
        private void ApplySavedFurniture()
        {
            SavedEdits data = lastLoadedEdits;
            lastLoadedEdits = null;
            if (data == null || data.furniture == null || data.furniture.Length == 0)
                return;
            List<Transform> items = SaveableFurniture().ToList();
            if (items.Count != data.furniture.Length ||
                items.Where((item, i) => item.name != data.furniture[i].kind).Any())
            {
                Debug.LogWarning("Saved furniture does not match the generated furniture, so it was left where the plan puts it.", this);
                return;
            }
            for (int i = 0; i < items.Count; i++)
            {
                FurnitureState state = data.furniture[i];
                items[i].SetPositionAndRotation(transform.TransformPoint(state.position), transform.rotation * state.rotation);
                items[i].localScale = state.scale;
            }
            Physics.SyncTransforms();
        }

        // Furniture objects are children of the furniture root, or of its "Automatic Layout" group.
        private IEnumerable<Transform> SaveableFurniture()
        {
            if (furnitureRoot == null)
                yield break;
            foreach (Transform child in furnitureRoot.transform)
            {
                if (child.name == "Automatic Layout")
                {
                    foreach (Transform item in child)
                        yield return item;
                }
                else
                    yield return child;
            }
        }
    }
}
