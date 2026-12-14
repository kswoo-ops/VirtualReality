using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace FloorPlanVR
{
    [CustomEditor(typeof(FloorPlanDemo))]
    internal sealed class FloorPlanDemoEditor : Editor
    {
        private string importError;
        private bool showCoordinates;
        private bool showFurniture = true;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var plan = serializedObject.FindProperty("plan");
            var start = serializedObject.FindProperty("referenceStart");
            var end = serializedObject.FindProperty("referenceEnd");
            var meters = serializedObject.FindProperty("referenceMeters");

            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.PropertyField(plan, new GUIContent("평면도 이미지"));
                if (EditorGUI.EndChangeCheck())
                {
                    start.vector2Value = Vector2.zero;
                    end.vector2Value = Vector2.zero;
                    meters.floatValue = 0f;
                    importError = null;
                }

                var image = plan.objectReferenceValue as Texture2D;
                bool pick;
                using (new EditorGUI.DisabledScope(image == null))
                    pick = GUILayout.Button("이미지에서 기준 구간 두 점 선택");

                EditorGUILayout.PropertyField(meters, new GUIContent("기준 길이 (m)"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("wallHeight"), new GUIContent("벽 높이 (m)"));
                showCoordinates = EditorGUILayout.Foldout(showCoordinates, "픽셀 좌표");
                if (showCoordinates)
                {
                    EditorGUILayout.PropertyField(start);
                    EditorGUILayout.PropertyField(end);
                }
                float referencePixels = Vector2.Distance(start.vector2Value, end.vector2Value);
                bool hasScale = image != null && referencePixels >= 2f && meters.floatValue > 0f;
                if (image != null && !hasScale)
                    EditorGUILayout.HelpBox("도면에서 치수 구간의 양 끝을 선택하고 길이를 미터로 입력하세요. 예: 4000 mm → 4", MessageType.Info);

                EditorGUILayout.Space();
                bool pickFurniture;
                using (new EditorGUI.DisabledScope(!hasScale))
                    pickFurniture = GUILayout.Button("도면에서 가구 배치");
                if (hasScale)
                    DrawFurniture(image, meters.floatValue / referencePixels);

                EditorGUILayout.Space();
                EditorGUILayout.PropertyField(serializedObject.FindProperty("xrOrigin"), new GUIContent("XR Origin"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("spawnOffsetFromCenter"), new GUIContent("스폰 오프셋"));

                serializedObject.ApplyModifiedProperties();

                if (pick || pickFurniture)
                {
                    importError = PrepareImage(image);
                    if (importError == null)
                        FloorPlanReferencePicker.Open((FloorPlanDemo)target, image, pickFurniture);
                }
                if (!string.IsNullOrEmpty(importError))
                    EditorGUILayout.HelpBox(importError, MessageType.Error);
            }
        }

        private void DrawFurniture(Texture2D image, float metersPerPixel)
        {
            var items = serializedObject.FindProperty("furniture");
            showFurniture = EditorGUILayout.Foldout(showFurniture, "이 도면의 가구");
            if (!showFurniture)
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
                    if (GUILayout.Button("삭제", GUILayout.Width(40f)))
                    {
                        items.DeleteArrayElementAtIndex(i);
                        break;
                    }
                }
            }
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
        private static readonly string[] FurnitureKinds = { "테이블", "의자", "카운터" };
        [SerializeField] private FloorPlanDemo demo;
        [SerializeField] private Texture2D image;
        private Vector2 scroll;
        private float zoom = 1f;
        private Vector2 first;
        private Vector2 second;
        private int pointCount;
        private bool pointsTooClose;
        private bool pickFurniture;
        private DemoFurniture.Kind kind;
        private bool addedFurniture;

        internal static void Open(FloorPlanDemo demo, Texture2D image, bool pickFurniture)
        {
            var window = GetWindow<FloorPlanReferencePicker>();
            window.titleContent = new GUIContent(pickFurniture ? "가구 배치" : "기준 구간 선택");
            window.minSize = new Vector2(500f, 360f);
            window.demo = demo;
            window.image = image;
            window.pickFurniture = pickFurniture;
            window.addedFurniture = false;
            window.pointCount = 0;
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

            string instruction = pickFurniture ? FurnitureInstruction() : pointCount == 0 ? "치수선의 첫 번째 끝을 클릭하세요." :
                pointCount == 2 ? "두 점이 저장됐습니다. 창을 닫고 Inspector에서 기준 길이 (m)를 입력하세요." :
                pointsTooClose ? "두 점이 너무 가깝습니다. 치수선의 반대쪽 끝을 클릭하세요." :
                "같은 치수선의 반대쪽 끝을 클릭하세요.";
            EditorGUILayout.HelpBox(instruction, MessageType.Info);

            if (pickFurniture)
            {
                var selectedKind = (DemoFurniture.Kind)GUILayout.Toolbar((int)kind, FurnitureKinds);
                if (selectedKind != kind)
                {
                    kind = selectedKind;
                    pointCount = 0;
                    pointsTooClose = false;
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                zoom = EditorGUILayout.Slider("확대", zoom, 1f, 5f);
                if (GUILayout.Button("다시 선택", GUILayout.ExpandWidth(false)))
                {
                    pointCount = 0;
                    pointsTooClose = false;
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
            if (pointCount > 0)
                DrawPoint(preview, first);
            if (pointCount == 2)
                DrawPoint(preview, second);

            Event input = Event.current;
            if (pointCount < 2 && input.type == EventType.MouseDown && input.button == 0 && preview.Contains(input.mousePosition))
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
                    data.FindProperty("referenceStart").vector2Value = first;
                    data.FindProperty("referenceEnd").vector2Value = second;
                    data.ApplyModifiedProperties();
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

        private void DrawPlacedFurniture(Rect preview, SerializedProperty furniture)
        {
            for (int i = 0; i < furniture.arraySize; i++)
            {
                var item = furniture.GetArrayElementAtIndex(i);
                if (item.FindPropertyRelative("image").objectReferenceValue != image)
                    continue;
                Rect area = item.FindPropertyRelative("area").rectValue;
                Vector2 topLeft = ToPreview(preview, new Vector2(area.xMin, area.yMax));
                Vector2 bottomRight = ToPreview(preview, new Vector2(area.xMax, area.yMin));
                Rect overlay = Rect.MinMaxRect(topLeft.x, topLeft.y, bottomRight.x, bottomRight.y);
                EditorGUI.DrawRect(overlay, new Color(0f, 0.56f, 0.85f, 0.38f));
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