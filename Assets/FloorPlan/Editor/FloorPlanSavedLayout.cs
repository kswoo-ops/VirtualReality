using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FloorPlanVR
{
    internal static class FloorPlanSavedLayout
    {
        internal static bool TryRestore(SerializedObject destination, Texture2D selected)
        {
            string selectedPath = AssetDatabase.GetAssetPath(selected);
            if (!File.Exists(selectedPath))
                return false;

            using var sha = SHA256.Create();
            byte[] expected = Hash(selectedPath);
            var matches = new Dictionary<string, bool> { [selectedPath] = true };
            if (CanRestore(destination))
                return true;

            string current = ((FloorPlanDemo)destination.targetObject).gameObject.scene.path;
            var candidates = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path != current && !path.StartsWith("Assets/_Recovery/", StringComparison.Ordinal))
                .Where(path => AssetDatabase.GetDependencies(path, false).Any(path => IsImage(path) && Matches(path)))
                .OrderByDescending(path => File.GetLastWriteTimeUtc(path)).ThenBy(path => path, StringComparer.Ordinal);

            foreach (string path in candidates)
            {
                var scene = EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    foreach (GameObject root in scene.GetRootGameObjects())
                    foreach (FloorPlanDemo demo in root.GetComponentsInChildren<FloorPlanDemo>(true))
                    {
                        using var source = new SerializedObject(demo);
                        if (!CanRestore(source))
                            continue;
                        Copy(source, destination, selected);
                        return true;
                    }
                }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
            return false;

            bool CanRestore(SerializedObject data)
            {
                var plan = data.FindProperty("plan").objectReferenceValue as Texture2D;
                if (plan == null || plan.width != selected.width || plan.height != selected.height ||
                    !Matches(AssetDatabase.GetAssetPath(plan)))
                    return false;
                Vector2 start = data.FindProperty("referenceStart").vector2Value;
                Vector2 end = data.FindProperty("referenceEnd").vector2Value;
                bool reviewed = !data.FindProperty("estimatedScale").boolValue ||
                    data.FindProperty("correctedWallImage").objectReferenceValue == plan || HasFurniture(data.FindProperty("furniture"), plan);
                return reviewed && Vector2.Distance(start, end) >= 2f && data.FindProperty("referenceMeters").floatValue > 0f;
            }

            bool Matches(string path)
            {
                if (!matches.TryGetValue(path, out bool equal))
                {
                    equal = File.Exists(path) && Hash(path).SequenceEqual(expected);
                    matches.Add(path, equal);
                }
                return equal;
            }

            byte[] Hash(string path)
            {
                using var stream = File.OpenRead(path);
                return sha.ComputeHash(stream);
            }
        }

        private static bool IsImage(string path) => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";

        private static void Copy(SerializedObject source, SerializedObject destination, Texture2D selected)
        {
            var original = (Texture2D)source.FindProperty("plan").objectReferenceValue;
            foreach (string name in new[] { "referenceStart", "referenceEnd", "referenceMeters", "wallHeight", "estimatedScale" })
                destination.CopyFromSerializedProperty(source.FindProperty(name));
            destination.FindProperty("plan").objectReferenceValue = selected;

            if (source.FindProperty("correctedWallImage").objectReferenceValue == original)
            {
                destination.CopyFromSerializedProperty(source.FindProperty("correctedWallImageSize"));
                destination.CopyFromSerializedProperty(source.FindProperty("correctedWalls"));
                destination.FindProperty("correctedWallImage").objectReferenceValue = selected;
            }

            var existing = destination.FindProperty("furniture");
            if (!HasFurniture(existing, selected))
            {
                var furniture = source.FindProperty("furniture");
                for (int i = 0; i < furniture.arraySize; i++)
                {
                    var item = furniture.GetArrayElementAtIndex(i);
                    if (item.FindPropertyRelative("image").objectReferenceValue != original)
                        continue;
                    existing.arraySize++;
                    var copy = existing.GetArrayElementAtIndex(existing.arraySize - 1);
                    copy.FindPropertyRelative("image").objectReferenceValue = selected;
                    copy.FindPropertyRelative("kind").enumValueIndex = item.FindPropertyRelative("kind").enumValueIndex;
                    copy.FindPropertyRelative("area").rectValue = item.FindPropertyRelative("area").rectValue;
                    copy.FindPropertyRelative("height").floatValue = item.FindPropertyRelative("height").floatValue;
                    copy.FindPropertyRelative("quarterTurns").intValue = item.FindPropertyRelative("quarterTurns").intValue;
                }
            }
            destination.ApplyModifiedProperties();
        }

        private static bool HasFurniture(SerializedProperty furniture, Texture2D image)
        {
            for (int i = 0; i < furniture.arraySize; i++)
                if (furniture.GetArrayElementAtIndex(i).FindPropertyRelative("image").objectReferenceValue == image)
                    return true;
            return false;
        }
    }
}
