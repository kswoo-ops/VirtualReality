using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace FloorPlanVR
{
    [CustomEditor(typeof(FloorPlanDemo))]
    internal sealed class FloorPlanDemoEditor : Editor
    {
        private static readonly string[] FacingNames = { "위 ↑", "오른쪽 →", "아래 ↓", "왼쪽 ←" };
        private string importError;
        private bool showCoordinates;
        private bool showFurniture = true;
        private bool showFurnitureList;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var plan = serializedObject.FindProperty("plan");
            var start = serializedObject.FindProperty("referenceStart");
            var end = serializedObject.FindProperty("referenceEnd");
            var meters = serializedObject.FindProperty("referenceMeters");

            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (GUILayout.Button("평면도 열고 바로 미리보기"))
                {
                    var imageToOpen = SelectPlan(out importError);
                    if (imageToOpen != null && TrySetPlan(serializedObject, imageToOpen, out importError))
                    {
                        EditorApplication.EnterPlaymode();
                        return;
                    }
                    if (imageToOpen != null)
                    {
                        plan.objectReferenceValue = imageToOpen;
                        start.vector2Value = Vector2.zero;
                        end.vector2Value = Vector2.zero;
                        meters.floatValue = 0f;
                        serializedObject.FindProperty("estimatedScale").boolValue = false;
                        serializedObject.ApplyModifiedProperties();
                        importError = null;
                        FloorPlanReferencePicker.Open((FloorPlanDemo)target, imageToOpen, false, playAfterCalibration: true);
                        return;
                    }
                }

                var previousImage = plan.objectReferenceValue;
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.PropertyField(plan, new GUIContent("평면도 이미지"));
                if (EditorGUI.EndChangeCheck())
                {
                    var assigned = (Texture2D)plan.objectReferenceValue;
                    plan.objectReferenceValue = previousImage;
                    if (assigned == null || !TrySetPlan(serializedObject, assigned, out importError))
                    {
                        plan.objectReferenceValue = assigned;
                        start.vector2Value = Vector2.zero;
                        end.vector2Value = Vector2.zero;
                        meters.floatValue = 0f;
                        serializedObject.FindProperty("estimatedScale").boolValue = false;
                    }
                }

                var image = plan.objectReferenceValue as Texture2D;
                bool pick;
                using (new EditorGUI.DisabledScope(image == null))
                    pick = GUILayout.Button("실제 치수로 축척 보정");

                EditorGUILayout.PropertyField(serializedObject.FindProperty("wallHeight"), new GUIContent("벽 높이 (m)"));
                showCoordinates = EditorGUILayout.Foldout(showCoordinates, "축척 세부 설정");
                if (showCoordinates)
                {
                    EditorGUI.BeginChangeCheck();
                    EditorGUILayout.PropertyField(start);
                    EditorGUILayout.PropertyField(end);
                    EditorGUILayout.PropertyField(meters, new GUIContent("기준 길이 (m)"));
                    if (EditorGUI.EndChangeCheck())
                        serializedObject.FindProperty("estimatedScale").boolValue = false;
                }
                float referencePixels = Vector2.Distance(start.vector2Value, end.vector2Value);
                bool hasScale = image != null && referencePixels >= 2f && meters.floatValue > 0f;
                if (image != null && (!hasScale || serializedObject.FindProperty("estimatedScale").boolValue))
                    EditorGUILayout.HelpBox(hasScale ? "현재 축척은 추정값입니다. 실측 크기가 필요하면 실제 치수로 보정하세요." :
                        "자동 축척을 잡지 못했습니다. 도면의 치수 구간과 실제 길이를 지정하세요.", MessageType.Info);

                EditorGUILayout.Space();
                bool editWalls;
                bool pickFurniture;
                using (new EditorGUI.DisabledScope(!hasScale))
                {
                    editWalls = GUILayout.Button("벽 검출 결과 확인·보정");
                    pickFurniture = GUILayout.Button("도면에서 가구 배치");
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("suggestFurniture"), new GUIContent("예시 가구 배치"));
                }
                if (hasScale)
                    DrawFurniture(image, meters.floatValue / referencePixels);

                EditorGUILayout.Space();
                EditorGUILayout.PropertyField(serializedObject.FindProperty("xrOrigin"), new GUIContent("XR Origin"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("spawnOffsetFromCenter"), new GUIContent("스폰 오프셋"));

                serializedObject.ApplyModifiedProperties();

                if (pick || pickFurniture || editWalls)
                {
                    importError = PrepareImage(image);
                    if (importError == null)
                    {
                        if (editWalls)
                            FloorPlanWallEditor.Open((FloorPlanDemo)target, image);
                        else
                            FloorPlanReferencePicker.Open((FloorPlanDemo)target, image, pickFurniture);
                    }
                }
                if (!string.IsNullOrEmpty(importError))
                    EditorGUILayout.HelpBox(importError, MessageType.Error);
            }

        }

        internal static Texture2D SelectPlan(out string error)
        {
            string source = EditorUtility.OpenFilePanelWithFilters("평면도 선택", "", new[] { "평면도 이미지", "png,jpg,jpeg" });
            error = null;
            return string.IsNullOrEmpty(source) ? null : ImportPlan(source, out error);
        }

        private static bool TryEstimate(Texture2D image, out float scale, out string error)
        {
            scale = 0f;
            error = null;
            try
            {
                FloorPlanGenerator.DetectWallsAutomatically(image, out scale);
                return true;
            }
            catch (InvalidOperationException)
            {
                error = "가로·세로 벽이 분명한 도면을 선택하거나, 이미지를 지정한 뒤 실제 치수로 축척을 보정하세요.";
                return false;
            }
        }

        internal static bool TrySetPlan(SerializedObject data, Texture2D image, out string error)
        {
            error = PrepareImage(image);
            if (error != null)
                return false;
            if (FloorPlanSavedLayout.TryRestore(data, image))
                return true;
            if (!TryEstimate(image, out float scale, out error))
                return false;
            SetEstimatedPlan(data, image, scale);
            return true;
        }

        internal static void SetEstimatedPlan(SerializedObject data, Texture2D image, float scale)
        {
            Vector2 reference = image.width >= image.height ? new Vector2(image.width - 1f, 0f) : new Vector2(0f, image.height - 1f);
            data.FindProperty("plan").objectReferenceValue = image;
            data.FindProperty("referenceStart").vector2Value = Vector2.zero;
            data.FindProperty("referenceEnd").vector2Value = reference;
            data.FindProperty("referenceMeters").floatValue = reference.magnitude * scale;
            data.FindProperty("estimatedScale").boolValue = true;
            data.ApplyModifiedProperties();
        }

        internal static Texture2D ImportPlan(string source, out string error)
        {
            const string folder = "Assets/FloorPlan/Imported";
            string extension = Path.GetExtension(source).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
            {
                error = "PNG 또는 JPG 파일을 선택하세요.";
                return null;
            }

            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets/FloorPlan", "Imported");
            string assetPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{Path.GetFileName(source)}");
            if (string.IsNullOrEmpty(assetPath))
            {
                error = "프로젝트에 평면도 파일을 저장할 위치를 만들 수 없습니다.";
                return null;
            }

            bool copied = false;
            try
            {
                File.Copy(source, assetPath);
                copied = true;
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                var image = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                error = image == null ? "평면도 파일을 읽을 수 없습니다. PNG 또는 JPG 형식을 확인하세요." : PrepareImage(image);
                if (error == null)
                    return image;
            }
            catch (IOException exception)
            {
                error = exception.Message;
            }
            catch (UnauthorizedAccessException exception)
            {
                error = exception.Message;
            }

            if (copied)
                AssetDatabase.DeleteAsset(assetPath);
            return null;
        }

        private void DrawFurniture(Texture2D image, float metersPerPixel)
        {
            var items = serializedObject.FindProperty("furniture");
            showFurniture = EditorGUILayout.Foldout(showFurniture, "이 도면의 가구");
            if (!showFurniture)
                return;

            // Dozens of identical rows are impossible to review here: show counts and review on the plan itself.
            var counts = new int[Enum.GetValues(typeof(DemoFurniture.Kind)).Length];
            for (int i = 0; i < items.arraySize; i++)
            {
                var entry = items.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("image").objectReferenceValue == image)
                    counts[Mathf.Clamp(entry.FindPropertyRelative("kind").enumValueIndex, 0, counts.Length - 1)]++;
            }
            string[] names = { "테이블", "의자", "카운터", "소파" };
            string summary = "";
            for (int k = 0; k < counts.Length; k++)
                if (counts[k] > 0)
                    summary += $"{names[Mathf.Min(k, names.Length - 1)]} {counts[k]}개   ";
            EditorGUILayout.LabelField(summary.Length == 0 ? "아직 배치한 가구가 없습니다." : summary.TrimEnd());
            if (GUILayout.Button("도면 위에서 확인·수정 (선택, 삭제, 이동)"))
            {
                string error = PrepareImage(image);
                if (error == null)
                    FloorPlanReferencePicker.Open((FloorPlanDemo)target, image, true, false, true);
                else
                    importError = error;
            }
            showFurnitureList = EditorGUILayout.Foldout(showFurnitureList, "전체 목록 (높이 수정)");
            if (!showFurnitureList)
                return;

            for (int i = 0; i < items.arraySize; i++)
            {
                var item = items.GetArrayElementAtIndex(i);
                if (item.FindPropertyRelative("image").objectReferenceValue != image)
                    continue;
                var kind = item.FindPropertyRelative("kind");
                var height = item.FindPropertyRelative("height");
                Rect area = item.FindPropertyRelative("area").rectValue;
                using (new EditorGUILayout.HorizontalScope())
                {
                    string size = $"{area.width * metersPerPixel:0.00} × {area.height * metersPerPixel:0.00} m";
                    GUILayout.Label($"{kind.enumDisplayNames[kind.enumValueIndex]}  {size}");
                    GUILayout.Label("높이(m)", GUILayout.ExpandWidth(false));
                    float value = EditorGUILayout.DelayedFloatField(height.floatValue, GUILayout.Width(48f));
                    if (value > 0f && !float.IsInfinity(value))
                        height.floatValue = value;
                    if (GUILayout.Button("같은 모양 모두 찾기", GUILayout.Width(120f)))
                    {
                        FindSimilarFurniture(items, i, image, metersPerPixel, true, out _);
                        break;
                    }
                    if (GUILayout.Button("삭제", GUILayout.Width(40f)))
                    {
                        items.DeleteArrayElementAtIndex(i);
                        break;
                    }
                }
            }
        }

        // The marked piece is the example: every copy of the same drawing on the plan becomes furniture of the same kind.
        internal static bool FindSimilarFurniture(SerializedProperty items, int index, Texture2D image, float metersPerPixel,
            bool announce, out System.Collections.Generic.List<int> added)
        {
            added = new System.Collections.Generic.List<int>();
            var example = items.GetArrayElementAtIndex(index);
            Rect area = example.FindPropertyRelative("area").rectValue;
            int kind = example.FindPropertyRelative("kind").enumValueIndex;
            float height = example.FindPropertyRelative("height").floatValue;
            int baseTurns = example.FindPropertyRelative("quarterTurns").intValue;

            var occupied = new System.Collections.Generic.List<(int x, int y, int w, int h)>();
            for (int i = 0; i < items.arraySize; i++)
            {
                var other = items.GetArrayElementAtIndex(i);
                if (other.FindPropertyRelative("image").objectReferenceValue != image)
                    continue;
                Rect box = other.FindPropertyRelative("area").rectValue;
                occupied.Add((Mathf.FloorToInt(box.xMin), Mathf.FloorToInt(box.yMin), Mathf.CeilToInt(box.width), Mathf.CeilToInt(box.height)));
            }

            Color32[] pixels;
            try
            {
                pixels = image.GetPixels32();
            }
            catch (System.Exception)
            {
                EditorUtility.DisplayDialog("같은 모양 찾기", "이미지를 읽을 수 없습니다. 이미지의 Read/Write 설정을 확인하세요.", "확인");
                return false;
            }

            var found = FloorPlanSymbolMatcher.FindSimilar(pixels, image.width, image.height, Mathf.FloorToInt(area.xMin),
                Mathf.FloorToInt(area.yMin), Mathf.CeilToInt(area.width), Mathf.CeilToInt(area.height), metersPerPixel, occupied);
            foreach (var match in found)
            {
                int at = items.arraySize;
                items.InsertArrayElementAtIndex(at);
                var item = items.GetArrayElementAtIndex(at);
                item.FindPropertyRelative("image").objectReferenceValue = image;
                item.FindPropertyRelative("kind").enumValueIndex = kind;
                item.FindPropertyRelative("area").rectValue = new Rect(match.X, match.Y, match.Width, match.Height);
                item.FindPropertyRelative("height").floatValue = height;
                item.FindPropertyRelative("quarterTurns").intValue = (baseTurns + match.Turns) & 3;
                added.Add(at);
            }
            if (announce)
            EditorUtility.DisplayDialog("같은 모양 찾기", found.Count == 0
                ? "같은 모양을 더 찾지 못했습니다. 의자라면 의자 전체(등받이 포함)가 들어가도록 영역을 다시 잡아 보세요."
                : $"같은 모양 {found.Count}개를 찾아 가구로 추가했습니다. 잘못 찾은 것은 도면 위에서 확인·수정 창에서 지우세요.", "확인");
            return found.Count > 0;
        }

        private static string PrepareImage(Texture2D image)
        {
            if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(image)) is not TextureImporter importer)
                return "Project 창에 가져온 PNG 또는 JPG 이미지를 선택하세요.";

            importer.GetSourceTextureWidthAndHeight(out int width, out int height);
            int longestSide = Mathf.Max(width, height);
            const int maximumSide = 4096;
            int requiredSize = Mathf.NextPowerOfTwo(Mathf.Min(longestSide, maximumSide));

            var settings = importer.GetDefaultPlatformTextureSettings();
            if (!importer.isReadable || importer.npotScale != TextureImporterNPOTScale.None ||
                settings.maxTextureSize < requiredSize || (longestSide > maximumSide && settings.maxTextureSize > maximumSide) ||
                settings.textureCompression != TextureImporterCompression.Uncompressed ||
                settings.format != TextureImporterFormat.Automatic || settings.crunchedCompression)
            {
                importer.isReadable = true;
                importer.npotScale = TextureImporterNPOTScale.None;
                settings.maxTextureSize = Mathf.Clamp(settings.maxTextureSize, requiredSize, maximumSide);
                settings.textureCompression = TextureImporterCompression.Uncompressed;
                settings.format = TextureImporterFormat.Automatic;
                settings.crunchedCompression = false;
                importer.SetPlatformTextureSettings(settings);
                importer.SaveAndReimport();
            }

            float scale = Mathf.Min(1f, (float)maximumSide / longestSide);
            if (!image.isReadable || Mathf.Abs(image.width - width * scale) > 1f ||
                Mathf.Abs(image.height - height * scale) > 1f ||
                GraphicsFormatUtility.IsCompressedFormat(image.graphicsFormat))
                return "이미지를 읽기 가능한 텍스처로 가져오지 못했습니다. 이미지의 플랫폼별 Import Settings를 확인하세요.";

            return null;
        }
    }

    internal sealed class FloorPlanReferencePicker : EditorWindow
    {
        private static readonly string[] FurnitureKinds = { "테이블", "의자", "카운터", "소파" };
        [SerializeField] private FloorPlanDemo demo;
        [SerializeField] private Texture2D image;
        private Vector2 scroll;
        private float zoom = 1f;
        private Vector2 first;
        private Vector2 second;
        private int pointCount;
        private float actualMeters;
        private string calibrationError;
        private bool pointsTooClose;
        private bool pickFurniture;
        private bool playAfterCalibration;
        private DemoFurniture.Kind kind;
        private bool addedFurniture;
        private bool editMode;
        private readonly System.Collections.Generic.List<int> selected = new System.Collections.Generic.List<int>();
        private bool dragging;
        private bool banding;
        private Vector2 bandStart;
        private Vector2 bandEnd;
        private Vector2 lastPixel;
        private string status;
        private GUIStyle numberStyle;

        internal static void Open(FloorPlanDemo demo, Texture2D image, bool pickFurniture, bool playAfterCalibration = false, bool review = false)
        {
            var window = GetWindow<FloorPlanReferencePicker>();
            window.titleContent = new GUIContent(pickFurniture ? "가구 배치" : "기준 구간 선택");
            window.minSize = new Vector2(500f, 360f);
            window.demo = demo;
            window.image = image;
            window.pickFurniture = pickFurniture;
            window.playAfterCalibration = playAfterCalibration;
            window.addedFurniture = false;
            window.editMode = pickFurniture && review;
            window.selected.Clear();
            window.status = null;
            window.pointCount = 0;
            window.actualMeters = 0f;
            window.calibrationError = null;
            window.pointsTooClose = false;
            window.zoom = 1f;
            window.scroll = Vector2.zero;
            window.Show();
        }

        private void OnGUI()
        {
            if (demo == null || image == null || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("편집 모드에서 Floor Plan Demo의 선택 버튼을 누르세요.", MessageType.Info);
                return;
            }

            var data = new SerializedObject(demo);
            if (data.FindProperty("plan").objectReferenceValue != image)
            {
                EditorGUILayout.HelpBox("평면도 이미지가 바뀌었습니다. Inspector에서 선택 창을 다시 여세요.", MessageType.Info);
                return;
            }

            string instruction = pickFurniture && editMode
                ? "상자를 클릭해 선택하고, 빈 곳을 드래그하면 여러 개를 한꺼번에 선택합니다. Delete 키나 버튼으로 지우고, 선택한 상자를 끌어 옮깁니다. Shift를 누르면 선택이 추가됩니다."
                : pickFurniture ? FurnitureInstruction() : pointCount == 0 ? "치수선의 첫 번째 끝을 클릭하세요." :
                pointCount == 2 ? "두 점 사이의 실제 길이를 입력하세요. 예: 4000 mm → 4 m" :
                pointsTooClose ? "두 점이 너무 가깝습니다. 치수선의 반대쪽 끝을 클릭하세요." :
                "같은 치수선의 반대쪽 끝을 클릭하세요.";
            EditorGUILayout.HelpBox(instruction, MessageType.Info);

            if (pickFurniture)
                DrawEditBar(data);
            if (pickFurniture && !editMode)
            {
                var selectedKind = (DemoFurniture.Kind)GUILayout.Toolbar((int)kind, FurnitureKinds);
                if (selectedKind != kind)
                {
                    kind = selectedKind;
                    pointCount = 0;
                    pointsTooClose = false;
                }
            }
            else if (pointCount == 2)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    actualMeters = EditorGUILayout.FloatField("실제 길이 (m)", actualMeters);
                    if (GUILayout.Button(playAfterCalibration ? "적용하고 미리보기" : "축척 적용"))
                    {
                        try
                        {
                            FloorPlanGenerator.MetersPerPixel(image, first, second, actualMeters);
                            data.FindProperty("referenceStart").vector2Value = first;
                            data.FindProperty("referenceEnd").vector2Value = second;
                            data.FindProperty("referenceMeters").floatValue = actualMeters;
                            data.FindProperty("estimatedScale").boolValue = false;
                            data.ApplyModifiedProperties();
                            if (playAfterCalibration)
                                EditorApplication.EnterPlaymode();
                            Close();
                            return;
                        }
                        catch (ArgumentException)
                        {
                            calibrationError = "두 점과 실제 길이를 다시 확인하세요.";
                        }
                    }
                }
                if (calibrationError != null)
                    EditorGUILayout.HelpBox(calibrationError, MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                zoom = EditorGUILayout.Slider("확대", zoom, 1f, 5f);
                if (GUILayout.Button("다시 선택", GUILayout.ExpandWidth(false)))
                {
                    pointCount = 0;
                    pointsTooClose = false;
                    calibrationError = null;
                }
            }

            Rect view = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float fit = Mathf.Min((view.width - 18f) / image.width, (view.height - 18f) / image.height);
            if (fit <= 0f)
                return;

            var preview = new Rect(0f, 0f, image.width * fit * zoom, image.height * fit * zoom);
            scroll = GUI.BeginScrollView(view, scroll, preview);
            GUI.DrawTexture(preview, image);
            var furniture = data.FindProperty("furniture");
            if (pickFurniture)
                DrawPlacedFurniture(preview, furniture);
            if (pickFurniture && editMode)
                HandleEditInput(data, preview, furniture);
            if (pointCount > 0)
                DrawPoint(preview, first);
            if (pointCount == 2)
                DrawPoint(preview, second);

            Event input = Event.current;
            if (!editMode && pointCount < 2 && input.type == EventType.MouseDown && input.button == 0 && preview.Contains(input.mousePosition))
            {
                Vector2 pixel = new Vector2(
                    Mathf.FloorToInt(input.mousePosition.x / preview.width * image.width),
                    image.height - 1 - Mathf.FloorToInt(input.mousePosition.y / preview.height * image.height));
                if (pointCount == 0)
                {
                    first = pixel;
                    pointCount = 1;
                }
                else if (pickFurniture)
                {
                    Vector2 min = Vector2.Min(first, pixel);
                    Vector2 max = Vector2.Max(first, pixel);
                    if (max.x - min.x < 2f || max.y - min.y < 2f)
                        pointsTooClose = true;
                    else
                    {
                        int index = furniture.arraySize;
                        furniture.InsertArrayElementAtIndex(index);
                        var item = furniture.GetArrayElementAtIndex(index);
                        item.FindPropertyRelative("image").objectReferenceValue = image;
                        item.FindPropertyRelative("kind").enumValueIndex = (int)kind;
                        item.FindPropertyRelative("area").rectValue = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
                        item.FindPropertyRelative("height").floatValue = DemoFurniture.DefaultHeight(kind);
                        item.FindPropertyRelative("quarterTurns").intValue = 0;
                        data.ApplyModifiedProperties();
                        pointCount = 0;
                        pointsTooClose = false;
                        addedFurniture = true;
                    }
                }
                else if (Vector2.Distance(first, pixel) >= 2f)
                {
                    second = pixel;
                    pointCount = 2;
                }
                else
                {
                    pointsTooClose = true;
                }
                input.Use();
                Repaint();
            }
            GUI.EndScrollView();
        }

        private string FurnitureInstruction()
        {
            if (pointsTooClose)
                return "가구 영역이 너무 좁습니다. 대각선 반대쪽 모서리를 클릭하세요.";
            if (pointCount == 1)
                return "가구 영역의 대각선 반대쪽 모서리를 클릭하세요.";
            return addedFurniture ? "가구를 추가했습니다. 다음 가구를 선택하거나 창을 닫고 Play를 누르세요." :
                "가구 종류를 고르고 도면에서 가구 영역의 첫 모서리를 클릭하세요.";
        }

        private void DrawEditBar(SerializedObject data)
        {
            int mode = GUILayout.Toolbar(editMode ? 1 : 0, new[] { "가구 영역 추가", "확인·수정 (선택, 삭제, 이동)" });
            if ((mode == 1) != editMode)
            {
                editMode = mode == 1;
                pointCount = 0;
                pointsTooClose = false;
                selected.Clear();
                dragging = banding = false;
            }
            if (!editMode)
                return;

            var furniture = data.FindProperty("furniture");
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label($"선택 {selected.Count}개", GUILayout.Width(70f));
                using (new EditorGUI.DisabledScope(selected.Count == 0))
                {
                    if (GUILayout.Button("선택 삭제"))
                        DeleteSelected(data, furniture);
                    if (GUILayout.Button("선택 해제"))
                        selected.Clear();
                }
                using (new EditorGUI.DisabledScope(selected.Count != 1))
                {
                    if (GUILayout.Button("선택한 것과 같은 모양 모두 찾기"))
                    {
                        float pixels = Vector2.Distance(data.FindProperty("referenceStart").vector2Value, data.FindProperty("referenceEnd").vector2Value);
                        float meters = data.FindProperty("referenceMeters").floatValue;
                        if (pixels > 1f && meters > 0f &&
                            FloorPlanDemoEditor.FindSimilarFurniture(furniture, selected[0], image, meters / pixels, false, out var added))
                        {
                            data.ApplyModifiedProperties();
                            selected.Clear();
                            selected.AddRange(added);
                            status = $"같은 모양 {added.Count}개를 찾았습니다. 노란색으로 표시된 것이 방금 찾은 것입니다. 잘못된 것은 골라서 지우세요.";
                        }
                        else
                            status = "같은 모양을 더 찾지 못했습니다.";
                    }
                }
            }
            if (!string.IsNullOrEmpty(status))
                EditorGUILayout.HelpBox(status, MessageType.None);
        }

        private void DeleteSelected(SerializedObject data, SerializedProperty furniture)
        {
            selected.Sort();
            for (int i = selected.Count - 1; i >= 0; i--)
                if (selected[i] >= 0 && selected[i] < furniture.arraySize)
                    furniture.DeleteArrayElementAtIndex(selected[i]);
            status = $"{selected.Count}개를 지웠습니다.";
            selected.Clear();
            data.ApplyModifiedProperties();
            Repaint();
        }

        private Vector2 PixelAt(Rect preview, Vector2 mouse) => new Vector2(
            mouse.x / preview.width * image.width, image.height - mouse.y / preview.height * image.height);

        private void HandleEditInput(SerializedObject data, Rect preview, SerializedProperty furniture)
        {
            Event input = Event.current;
            if (input.type == EventType.KeyDown && (input.keyCode == KeyCode.Delete || input.keyCode == KeyCode.Backspace) && selected.Count > 0)
            {
                DeleteSelected(data, furniture);
                input.Use();
                return;
            }

            if (input.type == EventType.MouseDown && input.button == 0 && preview.Contains(input.mousePosition))
            {
                Vector2 pixel = PixelAt(preview, input.mousePosition);
                int hit = -1;
                for (int i = furniture.arraySize - 1; i >= 0 && hit < 0; i--)
                {
                    var item = furniture.GetArrayElementAtIndex(i);
                    if (item.FindPropertyRelative("image").objectReferenceValue == image &&
                        item.FindPropertyRelative("area").rectValue.Contains(pixel))
                        hit = i;
                }
                if (hit >= 0)
                {
                    if (input.shift)
                    {
                        if (!selected.Remove(hit))
                            selected.Add(hit);
                    }
                    else if (!selected.Contains(hit))
                    {
                        selected.Clear();
                        selected.Add(hit);
                    }
                    dragging = selected.Contains(hit);
                    lastPixel = pixel;
                }
                else
                {
                    if (!input.shift)
                        selected.Clear();
                    banding = true;
                    bandStart = bandEnd = pixel;
                }
                input.Use();
                Repaint();
            }
            else if (input.type == EventType.MouseDrag && input.button == 0 && (dragging || banding))
            {
                Vector2 pixel = PixelAt(preview, input.mousePosition);
                if (dragging)
                {
                    Vector2 delta = pixel - lastPixel;
                    lastPixel = pixel;
                    foreach (int index in selected)
                    {
                        var area = furniture.GetArrayElementAtIndex(index).FindPropertyRelative("area");
                        Rect rect = area.rectValue;
                        area.rectValue = new Rect(rect.x + delta.x, rect.y + delta.y, rect.width, rect.height);
                    }
                    data.ApplyModifiedProperties();
                }
                else
                    bandEnd = pixel;
                input.Use();
                Repaint();
            }
            else if (input.type == EventType.MouseUp && input.button == 0 && (dragging || banding))
            {
                if (banding)
                {
                    Rect band = Rect.MinMaxRect(Mathf.Min(bandStart.x, bandEnd.x), Mathf.Min(bandStart.y, bandEnd.y),
                        Mathf.Max(bandStart.x, bandEnd.x), Mathf.Max(bandStart.y, bandEnd.y));
                    for (int i = 0; i < furniture.arraySize; i++)
                    {
                        var item = furniture.GetArrayElementAtIndex(i);
                        if (item.FindPropertyRelative("image").objectReferenceValue == image &&
                            band.Contains(item.FindPropertyRelative("area").rectValue.center) && !selected.Contains(i))
                            selected.Add(i);
                    }
                }
                dragging = banding = false;
                input.Use();
                Repaint();
            }
        }

        private void DrawPlacedFurniture(Rect preview, SerializedProperty furniture)
        {
            numberStyle ??= new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 10 };
            numberStyle.normal.textColor = Color.white;
            int number = 0;
            for (int i = 0; i < furniture.arraySize; i++)
            {
                var item = furniture.GetArrayElementAtIndex(i);
                if (item.FindPropertyRelative("image").objectReferenceValue != image)
                    continue;
                number++;
                Rect area = item.FindPropertyRelative("area").rectValue;
                Vector2 topLeft = ToPreview(preview, new Vector2(area.xMin, area.yMax));
                Vector2 bottomRight = ToPreview(preview, new Vector2(area.xMax, area.yMin));
                Rect overlay = Rect.MinMaxRect(topLeft.x, topLeft.y, bottomRight.x, bottomRight.y);
                bool chosen = editMode && selected.Contains(i);
                var kindIndex = item.FindPropertyRelative("kind").enumValueIndex;
                Color fill = chosen ? new Color(1f, 0.9f, 0f, 0.55f) :
                    kindIndex == (int)DemoFurniture.Kind.Chair ? new Color(0f, 0.56f, 0.85f, 0.38f) :
                    kindIndex == (int)DemoFurniture.Kind.Table ? new Color(0.2f, 0.75f, 0.35f, 0.38f) : new Color(0.85f, 0.4f, 0.1f, 0.38f);
                EditorGUI.DrawRect(overlay, fill);
                Color edge = chosen ? new Color(1f, 0.55f, 0f) : new Color(0f, 0f, 0f, 0.55f);
                EditorGUI.DrawRect(new Rect(overlay.x, overlay.y, overlay.width, 1.5f), edge);
                EditorGUI.DrawRect(new Rect(overlay.x, overlay.yMax - 1.5f, overlay.width, 1.5f), edge);
                EditorGUI.DrawRect(new Rect(overlay.x, overlay.y, 1.5f, overlay.height), edge);
                EditorGUI.DrawRect(new Rect(overlay.xMax - 1.5f, overlay.y, 1.5f, overlay.height), edge);
                if (overlay.width >= 14f)
                    GUI.Label(overlay, number.ToString(), numberStyle);
            }
            if (editMode && banding)
            {
                Vector2 a = ToPreview(preview, new Vector2(bandStart.x, bandStart.y));
                Vector2 b = ToPreview(preview, new Vector2(bandEnd.x, bandEnd.y));
                EditorGUI.DrawRect(Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y)),
                    new Color(1f, 1f, 1f, 0.25f));
            }
        }

        private void DrawPoint(Rect preview, Vector2 pixel)
        {
            Vector2 point = ToPreview(preview, pixel);
            EditorGUI.DrawRect(new Rect(point.x - 6f, point.y - 1f, 12f, 3f), Color.red);
            EditorGUI.DrawRect(new Rect(point.x - 1f, point.y - 6f, 3f, 12f), Color.red);
        }

        private Vector2 ToPreview(Rect preview, Vector2 pixel) => new Vector2(
            (pixel.x + 0.5f) / image.width * preview.width,
            (image.height - pixel.y - 0.5f) / image.height * preview.height);
    }
}