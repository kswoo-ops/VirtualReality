using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FloorPlanVR
{
    internal sealed class FloorPlanWallEditor : EditorWindow
    {
        [SerializeField] private FloorPlanDemo demo;
        [SerializeField] private Texture2D image;
        [SerializeField] private Vector2Int imageSize;
        [SerializeField] private List<WallSegment> walls = new();
        [SerializeField] private bool dirty;
        private int selected = -1;
        private bool placing;
        private bool replaceSelected;
        private Vector2? firstPoint;
        private Vector2 scroll;
        private float zoom = 1f;
        private string error;
        private string notice;
        private FloorPlanWallPreview wallPreview;
        private int draggedEndpoint;
        private int dragControl;
        private Vector2 moveOrigin;
        private WallSegment[] wallsBeforeDrag;
        private int selectedOpening = -1;
        private bool joining;
        private bool placingOpening;
        private int openingFirstWall = -1;

        internal static void Open(FloorPlanDemo demo, Texture2D image)
        {
            foreach (var existing in Resources.FindObjectsOfTypeAll<FloorPlanWallEditor>())
            {
                if (existing.demo == demo && existing.image == image && existing.imageSize == new Vector2Int(image.width, image.height))
                {
                    existing.Focus();
                    return;
                }
            }

            var window = CreateWindow<FloorPlanWallEditor>();
            window.titleContent = new GUIContent("벽 보정");
            window.minSize = new Vector2(740f, 480f);
            window.demo = demo;
            window.image = image;
            window.imageSize = new Vector2Int(image.width, image.height);
            window.LoadInitialWalls();
            window.Show();
        }

        private void OnEnable()
        {
            saveChangesMessage = "보정한 벽을 현재 씬에 저장할까요?";
            hasUnsavedChanges = dirty;
        }

        private void OnDisable() => ReleasePreview();

        private void LoadInitialWalls()
        {
            var data = new SerializedObject(demo);
            if (data.FindProperty("correctedWallImage").objectReferenceValue != image ||
                data.FindProperty("correctedWallImageSize").vector2IntValue != imageSize)
            {
                Detect(data, false);
                return;
            }

            var saved = data.FindProperty("correctedWalls");
            for (int i = 0; i < saved.arraySize; i++)
            {
                var wall = saved.GetArrayElementAtIndex(i);
                var openings = wall.FindPropertyRelative("openings");
                var values = new WallOpening[openings.arraySize];
                for (int j = 0; j < values.Length; j++)
                {
                    var opening = openings.GetArrayElementAtIndex(j);
                    values[j] = new WallOpening(opening.FindPropertyRelative("center").floatValue,
                        opening.FindPropertyRelative("width").floatValue,
                        (DoorSwing)opening.FindPropertyRelative("swing").enumValueIndex,
                        opening.FindPropertyRelative("sill").floatValue,
                        opening.FindPropertyRelative("top").floatValue);
                }
                walls.Add(new WallSegment(wall.FindPropertyRelative("start").vector2Value,
                    wall.FindPropertyRelative("end").vector2Value, wall.FindPropertyRelative("thickness").floatValue, values));
            }
            notice = "씬에 저장된 벽을 불러왔습니다.";
        }

        private bool HasCurrentImage(SerializedObject data) => image != null &&
            data.FindProperty("plan").objectReferenceValue == image && imageSize == new Vector2Int(image.width, image.height);

        private float GetScale(SerializedObject data) => FloorPlanGenerator.MetersPerPixel(image,
            data.FindProperty("referenceStart").vector2Value, data.FindProperty("referenceEnd").vector2Value,
            data.FindProperty("referenceMeters").floatValue);

        private void Detect(SerializedObject data, bool markDirty)
        {
            try
            {
                float scale = GetScale(data);
                var detected = FloorPlanGenerator.DetectWallsForLayout(image, scale);
                walls = detected.ConvertAll(wall => wall.Scaled(1f / scale));
                selected = -1;
                selectedOpening = -1;
                CancelPlacement();
                SetDirty(markDirty);
                notice = walls.Count == 0 ? "자동으로 찾은 벽이 없습니다. 도면에서 끝점 두 개를 찍어 벽을 추가할 수 있습니다." :
                    $"벽 {walls.Count}개를 검출했습니다. 도면 위에서 벽을 선택해 보정하세요.";
                error = null;
            }
            catch (Exception exception)
            {
                error = exception.Message;
            }
        }

        private void OnGUI()
        {
            if (demo == null || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                ReleasePreview();
                EditorGUILayout.HelpBox("편집 모드에서 Floor Plan Demo의 벽 보정 창을 여세요.", MessageType.Info);
                return;
            }

            var data = new SerializedObject(demo);
            if (!HasCurrentImage(data))
            {
                ReleasePreview();
                EditorGUILayout.HelpBox("도면이 바뀌었습니다. Inspector에서 벽 보정 창을 다시 여세요.", MessageType.Warning);
                return;
            }

            float scale;
            float height = data.FindProperty("wallHeight").floatValue;
            try
            {
                scale = GetScale(data);
                if (!(height > 0f) || float.IsInfinity(height))
                    throw new ArgumentException("Inspector에서 벽 높이를 양수로 입력하세요.");
            }
            catch (ArgumentException exception)
            {
                ReleasePreview();
                EditorGUILayout.HelpBox(exception.Message, MessageType.Warning);
                return;
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label($"벽 {walls.Count}개", EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                if (GUILayout.Button("벽 추가", EditorStyles.toolbarButton))
                    BeginPlacement(false);
                if (GUILayout.Button("문 양쪽 끝 찍기", EditorStyles.toolbarButton))
                    BeginOpeningPlacement();
                if (GUILayout.Button("자동 검출 다시 실행", EditorStyles.toolbarButton) &&
                    (!(dirty || data.FindProperty("correctedWallImage").objectReferenceValue == image) ||
                     EditorUtility.DisplayDialog("자동 검출 다시 실행", "보정할 벽 목록을 새 검출 결과로 바꿉니다. 현재 씬에 저장한 결과는 다시 저장할 때까지 유지됩니다.", "다시 검출", "취소")))
                    Detect(data, true);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("벽 보정 씬 저장", EditorStyles.toolbarButton))
                    EditorApplication.delayCall += SaveFromToolbar;
            }

            if (joining)
            {
                EditorGUILayout.HelpBox("출입구 틈 건너편의 나란한 벽을 클릭하세요.", MessageType.Info);
                if (GUILayout.Button("문 양쪽 끝 찍기"))
                    BeginOpeningPlacement();
                if (GUILayout.Button("틈 연결 취소"))
                    joining = false;
            }
            else if (placing || placingOpening)
            {
                string instruction = placingOpening
                    ? (firstPoint.HasValue ? "통로 반대편 벽 끝점을 클릭하세요." : "통로 한쪽의 벽 끝점을 클릭하세요.")
                    : (firstPoint.HasValue ? "벽의 두 번째 끝점을 클릭하세요." : "벽의 첫 번째 끝점을 클릭하세요.");
                EditorGUILayout.HelpBox(instruction, MessageType.Info);
                if (GUILayout.Button("점 선택 취소"))
                    CancelPlacement();
            }
            else if (selected >= 0 && selected < walls.Count)
            {
                DrawSelection(scale);
                if (!dirty && !string.IsNullOrEmpty(notice))
                    EditorGUILayout.LabelField(notice, EditorStyles.miniLabel);
            }
            else if (!string.IsNullOrEmpty(notice))
                EditorGUILayout.HelpBox(notice, MessageType.Info);
            if (!string.IsNullOrEmpty(error))
                EditorGUILayout.HelpBox(error, MessageType.Warning);

            zoom = EditorGUILayout.Slider("도면 확대", zoom, 1f, 8f);
            Rect panels = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float leftWidth = (panels.width - 8f) * 0.53f;
            var viewport = new Rect(panels.x, panels.y, leftWidth, panels.height);
            var threeD = new Rect(viewport.xMax + 8f, panels.y, panels.width - leftWidth - 8f, panels.height);
            DrawPlan(viewport, scale);
            DrawPreview(threeD, scale, height);
            if (GUI.changed)
                Repaint();
        }

        private void DrawPlan(Rect viewport, float scale)
        {
            float fit = Mathf.Min((viewport.width - 18f) / image.width, (viewport.height - 18f) / image.height);
            if (fit <= 0f)
                return;

            float imageScale = fit * zoom;
            var preview = new Rect(0f, 0f, image.width * imageScale, image.height * imageScale);
            bool overViewport = viewport.Contains(Event.current.mousePosition);
            int control = GUIUtility.GetControlID(FocusType.Passive);
            scroll = GUI.BeginScrollView(viewport, scroll, preview);
            GUI.DrawTexture(preview, image);
            for (int i = 0; i < walls.Count; i++)
            {
                WallSegment wall = walls[i];
                Vector2 start = ToScreen(wall.Start, imageScale);
                Vector2 end = ToScreen(wall.End, imageScale);
                DrawWall(wall, imageScale, i == selected);
                if (i == selected || (placingOpening && i != openingFirstWall))
                {
                    DrawDot(start);
                    DrawDot(end);
                }
            }
            if (firstPoint.HasValue)
                DrawDot(ToScreen(firstPoint.Value, imageScale));

            Event input = Event.current;
            if (draggedEndpoint != 0 && GUIUtility.hotControl == dragControl)
            {
                if (input.type == EventType.MouseDrag)
                {
                    Vector2 pixel = ToPixel(input.mousePosition, imageScale);
                    if (draggedEndpoint == 3)
                        MoveWall(pixel, scale);
                    else
                        MoveEndpoint(pixel, scale);
                    input.Use();
                    Repaint();
                }
                else if (input.type == EventType.MouseUp)
                {
                    EndEndpointDrag();
                    input.Use();
                }
            }
            else if (overViewport && input.type == EventType.MouseDown && input.button == 0 && preview.Contains(input.mousePosition))
            {
                if (!TryStartEndpointDrag(input.mousePosition, imageScale, control, input.shift))
                    OnImageClick(input.mousePosition, imageScale, scale);
                input.Use();
                Repaint();
            }
            GUI.EndScrollView();
        }

        private void DrawWall(WallSegment wall, float imageScale, bool isSelected)
        {
            Color solid = isSelected ? new Color(1f, 0.63f, 0.08f, 0.82f) : new Color(0f, 0.58f, 0.88f, 0.52f);
            Vector2 axis = (wall.End - wall.Start).normalized;
            Vector2 cursor = wall.Start;
            float thickness = Mathf.Max(2f, wall.Thickness * imageScale);
            for (int i = 0; i < wall.Openings.Count; i++)
            {
                WallOpening opening = wall.Openings[i];
                Vector2 near = wall.Start + axis * opening.Start;
                Vector2 far = wall.Start + axis * opening.End;
                DrawLine(ToScreen(cursor, imageScale), ToScreen(near, imageScale), thickness, solid);
                var tint = isSelected && i == selectedOpening ? new Color(0.05f, 0.80f, 0.52f) : new Color(0.05f, 0.68f, 0.69f, 0.72f);
                DrawLine(ToScreen(near, imageScale), ToScreen(far, imageScale), 2f, tint);
                cursor = far;
            }
            DrawLine(ToScreen(cursor, imageScale), ToScreen(wall.End, imageScale), thickness, solid);
        }

        private void DrawPreview(Rect area, float scale, float height)
        {
            bool hasSelection = selected >= 0 && selected < walls.Count;
            GUI.Label(new Rect(area.x, area.y, area.width, 20f), "3D 벽 미리보기", EditorStyles.boldLabel);
            bool fitAll = GUI.Button(new Rect(area.xMax - 144f, area.y, 66f, 19f), "전체 보기");
            bool fitSelected;
            using (new EditorGUI.DisabledScope(!hasSelection))
                fitSelected = GUI.Button(new Rect(area.xMax - 76f, area.y, 76f, 19f), "선택 벽 확대");
            string controls = hasSelection ? "녹색 선: 선택 벽의 Box Collider" : "드래그로 회전 · 휠로 확대";
            GUI.Label(new Rect(area.x, area.yMax - 20f, area.width, 20f), controls, EditorStyles.miniLabel);
            wallPreview ??= new FloorPlanWallPreview();
            var view = new Rect(area.x, area.y + 22f, area.width, area.height - 44f);
            wallPreview.Draw(view, walls, scale, height, hasSelection ? selected : -1, fitAll, fitSelected);
        }

        private void SaveFromToolbar()
        {
            if (this == null)
                return;
            SaveChanges();
            Repaint();
        }

        private void DrawSelection(float scale)
        {
            WallSegment wall = walls[selected];
            WallSegment meters = wall.Scaled(scale);
            EditorGUILayout.LabelField($"벽 {selected + 1} · 길이 {Vector2.Distance(meters.Start, meters.End):0.00} m · 끝점 드래그 · Shift+드래그로 벽 이동");
            float width = EditorGUILayout.DelayedFloatField("두께 (m)", meters.Thickness);
            if (!Mathf.Approximately(width, meters.Thickness))
            {
                if (width > 0f && !float.IsInfinity(width))
                {
                    walls[selected] = wall.WithGeometry(wall.Start, wall.End, width / scale);
                    SetDirty(true);
                    error = null;
                }
                else
                    error = "벽 두께는 양수여야 합니다.";
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("끝점 두 개 다시 찍기"))
                    BeginPlacement(true);
                if (GUILayout.Button("선택 벽 삭제"))
                {
                    walls.RemoveAt(selected);
                    selected = -1;
                    selectedOpening = -1;
                    SetDirty(true);
                    return;
                }
            }
            DrawOpenings(scale);
        }

        private void DrawOpenings(float scale)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("출입구 추가"))
                    AddOpening(scale);
                using (new EditorGUI.DisabledScope(walls.Count < 2))
                    if (GUILayout.Button("기존 틈을 출입구로 연결"))
                    {
                        joining = true;
                        error = null;
                    }
            }

            WallSegment wall = walls[selected];
            if (wall.Openings.Count == 0)
                return;
            selectedOpening = Mathf.Clamp(selectedOpening, 0, wall.Openings.Count - 1);
            if (wall.Openings.Count > 1)
            {
                string[] labels = Enumerable.Range(1, wall.Openings.Count).Select(index => $"출입구 {index}").ToArray();
                selectedOpening = EditorGUILayout.Popup("출입구", selectedOpening, labels);
            }

            WallOpening opening = wall.Openings[selectedOpening];
            using (new EditorGUILayout.HorizontalScope())
            {
                float center = EditorGUILayout.DelayedFloatField("시작점에서 문 중심 (m)", opening.Center * scale);
                float width = EditorGUILayout.DelayedFloatField("문 폭 (m)", opening.Width * scale);
                if (!Mathf.Approximately(center, opening.Center * scale) || !Mathf.Approximately(width, opening.Width * scale))
                    EditOpening(opening.With(center / scale, width / scale));
            }
            if (GUILayout.Button("선택 출입구 삭제"))
            {
                var openings = wall.Openings.ToList();
                openings.RemoveAt(selectedOpening);
                walls[selected] = new WallSegment(wall.Start, wall.End, wall.Thickness, openings.ToArray());
                selectedOpening = Mathf.Min(selectedOpening, openings.Count - 1);
                SetDirty(true);
                error = null;
            }
        }

        private void AddOpening(float scale)
        {
            WallSegment wall = walls[selected];
            float length = Vector2.Distance(wall.Start, wall.End);
            float start = 0f;
            float bestStart = 0f;
            float bestWidth = 0f;
            for (int i = 0; i <= wall.Openings.Count; i++)
            {
                float end = i < wall.Openings.Count ? wall.Openings[i].Start : length;
                if (end - start > bestWidth)
                {
                    bestStart = start;
                    bestWidth = end - start;
                }
                if (i < wall.Openings.Count)
                    start = wall.Openings[i].End;
            }

            float width = Mathf.Min(0.90f / scale, bestWidth * 0.8f);
            if (!(width * scale >= 0.05f))
            {
                error = "출입구를 추가할 벽 공간이 부족합니다.";
                return;
            }
            var opening = new WallOpening(bestStart + bestWidth * 0.5f, width);
            var openings = wall.Openings.ToList();
            openings.Add(opening);
            CommitOpenings(wall, openings, opening);
        }

        private void EditOpening(WallOpening opening)
        {
            WallSegment wall = walls[selected];
            var openings = wall.Openings.ToList();
            openings[selectedOpening] = opening;
            CommitOpenings(wall, openings, opening);
        }

        private bool CommitOpenings(WallSegment wall, List<WallOpening> openings, WallOpening edited)
        {
            openings.Sort((a, b) => a.Center.CompareTo(b.Center));
            var updated = new WallSegment(wall.Start, wall.End, wall.Thickness, openings.ToArray());
            if (!updated.OpeningsFit())
            {
                error = "출입구는 벽 안에 들어가야 하며 다른 출입구와 겹칠 수 없습니다.";
                return false;
            }

            walls[selected] = updated;
            selectedOpening = openings.IndexOf(edited);
            SetDirty(true);
            error = null;
            return true;
        }

        private void BeginPlacement(bool replace)
        {
            CancelPlacement();
            placing = true;
            replaceSelected = replace;
            firstPoint = null;
            error = null;
        }

        private void BeginOpeningPlacement()
        {
            CancelPlacement();
            placingOpening = true;
            error = null;
        }

        private void CancelPlacement()
        {
            placing = false;
            placingOpening = false;
            firstPoint = null;
            openingFirstWall = -1;
            joining = false;
        }

        private void OnImageClick(Vector2 cursor, float imageScale, float scale)
        {
            if (placingOpening)
            {
                PlaceOpeningEndpoint(cursor, imageScale, scale);
                return;
            }
            Vector2 pixel = ToPixel(cursor, imageScale);
            if (!placing)
            {
                int clicked = FindWall(pixel, imageScale);
                if (joining)
                {
                    if (clicked >= 0 && clicked != selected)
                        JoinAtOpening(clicked, scale);
                    else
                        error = "틈 자체가 아니라 틈 반대편의 파란 벽을 클릭하세요.";
                    return;
                }

                if (selected != clicked)
                    selectedOpening = -1;
                selected = clicked;
                if (selected >= 0)
                {
                    WallSegment wall = walls[selected];
                    float distance = Vector2.Dot(pixel - wall.Start, (wall.End - wall.Start).normalized);
                    for (int i = 0; i < wall.Openings.Count; i++)
                        if (distance >= wall.Openings[i].Start && distance <= wall.Openings[i].End)
                            selectedOpening = i;
                }
                return;
            }

            if (!firstPoint.HasValue)
            {
                firstPoint = pixel;
                return;
            }
            if (Vector2.Distance(firstPoint.Value, pixel) < Mathf.Max(2f, 0.001f / scale))
            {
                error = "서로 다른 두 끝점을 선택하세요.";
                return;
            }

            float thickness = replaceSelected ? walls[selected].Thickness : 0.20f / scale;
            var segment = replaceSelected ? walls[selected].WithGeometry(firstPoint.Value, pixel, thickness) :
                new WallSegment(firstPoint.Value, pixel, thickness);
            if (!segment.OpeningsFit())
            {
                error = "새 벽 길이에 출입구가 들어가지 않습니다. 끝점을 다시 선택하세요.";
                return;
            }
            if (replaceSelected)
            {
                if (!ApplyWallEdit(walls, segment, scale))
                    return;
            }
            else
            {
                selected = walls.Count;
                selectedOpening = -1;
                walls.Add(segment);
            }
            CancelPlacement();
            SetDirty(true);
            error = null;
        }

        private void PlaceOpeningEndpoint(Vector2 cursor, float imageScale, float scale)
        {
            const float pickRadius = 12f;
            float nearest = pickRadius * pickRadius;
            int wallIndex = -1;
            Vector2 endpoint = default;
            for (int i = 0; i < walls.Count; i++)
            {
                if (i == openingFirstWall)
                    continue;
                WallSegment wall = walls[i];
                float startDistance = (cursor - ToScreen(wall.Start, imageScale)).sqrMagnitude;
                float endDistance = (cursor - ToScreen(wall.End, imageScale)).sqrMagnitude;
                float distance = Mathf.Min(startDistance, endDistance);
                if (distance >= nearest)
                    continue;
                nearest = distance;
                wallIndex = i;
                endpoint = startDistance <= endDistance ? wall.Start : wall.End;
            }

            if (wallIndex < 0)
            {
                error = "통로에 닿는 벽 끝의 노란 점을 클릭하세요.";
                return;
            }

            if (!firstPoint.HasValue)
            {
                firstPoint = endpoint;
                openingFirstWall = wallIndex;
                error = null;
                return;
            }

            Vector2 delta = endpoint - firstPoint.Value;
            float width = delta.magnitude;
            if (width * scale < 0.05f)
            {
                error = "두 끝점 사이에 출입구를 만들 공간이 없습니다. 통로 양쪽 끝을 선택하세요.";
                return;
            }

            float thickness = Mathf.Min(walls[openingFirstWall].Thickness, walls[wallIndex].Thickness);
            float jamb = Mathf.Min(thickness * 0.5f, 0.08f / scale);
            Vector2 extension = delta.normalized * jamb;
            walls.Add(new WallSegment(firstPoint.Value - extension, endpoint + extension, thickness,
                new[] { new WallOpening(jamb + width * 0.5f, width) }));
            selected = walls.Count - 1;
            selectedOpening = 0;
            CancelPlacement();
            SetDirty(true);
            error = null;
        }

        private int FindWall(Vector2 pixel, float imageScale)
        {
            int closest = -1;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < walls.Count; i++)
            {
                WallSegment wall = walls[i];
                Vector2 direction = wall.End - wall.Start;
                float t = Mathf.Clamp01(Vector2.Dot(pixel - wall.Start, direction) / direction.sqrMagnitude);
                float distance = Vector2.Distance(pixel, wall.Start + t * direction);
                if (distance <= Mathf.Max(7f / imageScale, wall.Thickness * 0.5f) && distance < nearest)
                {
                    nearest = distance;
                    closest = i;
                }
            }
            return closest;
        }

        private void JoinAtOpening(int other, float scale)
        {
            WallSegment wall = walls[selected];
            WallSegment neighbor = walls[other];
            Vector2 wallAxis = (wall.End - wall.Start).normalized;
            Vector2 neighborAxis = (neighbor.End - neighbor.Start).normalized;
            float alignment = Vector2.Dot(wallAxis, neighborAxis);
            const float maximumAngle = 12f;
            if (Mathf.Abs(alignment) < Mathf.Cos(maximumAngle * Mathf.Deg2Rad))
            {
                error = "두 벽의 방향이 다릅니다. ‘문 양쪽 끝 찍기’로 통로를 지정하세요.";
                return;
            }

            Vector2 neighborStart = alignment >= 0f ? neighbor.Start : neighbor.End;
            Vector2 neighborEnd = alignment >= 0f ? neighbor.End : neighbor.Start;
            Vector2 centerDifference = (neighborStart + neighborEnd - wall.Start - wall.End) * 0.5f;
            bool neighborBefore = Vector2.Dot(centerDifference, wallAxis) < 0f;
            Vector2 start = neighborBefore ? neighborStart : wall.Start;
            Vector2 end = neighborBefore ? wall.End : neighborEnd;
            Vector2 gapA = neighborBefore ? neighborEnd : wall.End;
            Vector2 gapB = neighborBefore ? wall.Start : neighborStart;
            Vector2 axis = (end - start).normalized;
            Vector2 across = Vector2.Perpendicular(axis);

            // Keep the two outer endpoints and align the inner endpoints to their common centerline.
            float limit = Mathf.Clamp((wall.Thickness + neighbor.Thickness) * 0.5f, 0.12f / scale, 0.24f / scale);
            if (Mathf.Abs(Vector2.Dot(gapA - start, across)) > limit || Mathf.Abs(Vector2.Dot(gapB - start, across)) > limit)
            {
                error = "두 벽이 다른 줄에 있습니다. ‘문 양쪽 끝 찍기’로 통로를 지정하세요.";
                return;
            }

            float gapStart = Vector2.Dot(gapA - start, axis);
            float gapEnd = Vector2.Dot(gapB - start, axis);
            if (gapEnd - gapStart < 0.01f / scale)
            {
                error = "선택한 두 벽 사이에 출입구로 연결할 틈이 없습니다.";
                return;
            }

            var openings = new List<WallOpening>(wall.Openings.Count + neighbor.Openings.Count + 1);
            CopyOpenings(wall, wallAxis);
            CopyOpenings(neighbor, neighborAxis);
            var doorway = new WallOpening((gapStart + gapEnd) * 0.5f, gapEnd - gapStart);
            openings.Add(doorway);
            var joined = new WallSegment(start, end, wall.Thickness);
            if (!CommitOpenings(joined, openings, doorway))
                return;

            walls.RemoveAt(other);
            if (other < selected)
                selected--;
            joining = false;

            void CopyOpenings(WallSegment source, Vector2 sourceAxis)
            {
                foreach (WallOpening opening in source.Openings)
                {
                    Vector2 point = source.Start + sourceAxis * opening.Center;
                    DoorSwing swing = opening.Swing;
                    if (Vector2.Dot(sourceAxis, axis) < 0f)
                        swing = swing switch
                        {
                            DoorSwing.StartLeft => DoorSwing.EndRight,
                            DoorSwing.StartRight => DoorSwing.EndLeft,
                            DoorSwing.EndLeft => DoorSwing.StartRight,
                            DoorSwing.EndRight => DoorSwing.StartLeft,
                            _ => DoorSwing.Unspecified
                        };
                    openings.Add(new WallOpening(Vector2.Dot(point - start, axis), opening.Width, swing, opening.Sill, opening.Top));
                }
            }
        }

        private bool TryStartEndpointDrag(Vector2 cursor, float scale, int control, bool shift)
        {
            if (placing || placingOpening || joining || selected < 0 || selected >= walls.Count)
                return false;
            WallSegment wall = walls[selected];
            Vector2 pixel = ToPixel(cursor, scale);
            if (shift && FindWall(pixel, scale) == selected)
            {
                moveOrigin = pixel;
                wallsBeforeDrag = walls.ToArray();
                draggedEndpoint = 3;
                dragControl = control;
                GUIUtility.hotControl = dragControl;
                return true;
            }

            float startDistance = Vector2.Distance(cursor, ToScreen(wall.Start, scale));
            float endDistance = Vector2.Distance(cursor, ToScreen(wall.End, scale));
            if (Mathf.Min(startDistance, endDistance) > 9f)
                return false;

            draggedEndpoint = startDistance <= endDistance ? 1 : 2;
            wallsBeforeDrag = walls.ToArray();
            dragControl = control;
            GUIUtility.hotControl = dragControl;
            return true;
        }

        private void MoveEndpoint(Vector2 pixel, float scale)
        {
            WallSegment wall = wallsBeforeDrag[selected];
            Vector2 start = draggedEndpoint == 1 ? pixel : wall.Start;
            Vector2 end = draggedEndpoint == 2 ? pixel : wall.End;
            ApplyWallEdit(wallsBeforeDrag, wall.WithGeometry(start, end, wall.Thickness), scale);
        }

        private void MoveWall(Vector2 pixel, float scale)
        {
            WallSegment wallBeforeMove = wallsBeforeDrag[selected];
            Vector2 minimum = Vector2.Min(wallBeforeMove.Start, wallBeforeMove.End);
            Vector2 maximum = Vector2.Max(wallBeforeMove.Start, wallBeforeMove.End);
            Vector2 delta = pixel - moveOrigin;
            delta = Vector2.Min(Vector2.Max(delta, -minimum), new Vector2(image.width - 1f, image.height - 1f) - maximum);
            ApplyWallEdit(wallsBeforeDrag,
                wallBeforeMove.WithGeometry(wallBeforeMove.Start + delta, wallBeforeMove.End + delta, wallBeforeMove.Thickness), scale);
        }

        private bool ApplyWallEdit(IReadOnlyList<WallSegment> before, WallSegment replacement, float scale)
        {
            if (!WallConnections.TryEdit(before, selected, replacement, 1f / scale, Mathf.Max(2f, 0.001f / scale), out WallSegment[] after))
            {
                error = "이 위치에서는 이어진 벽이 접히거나 출입구가 벽 밖으로 나갑니다.";
                return false;
            }

            for (int i = 0; i < after.Length; i++)
            {
                if (walls[i].Start == after[i].Start && walls[i].End == after[i].End)
                    continue;
                walls[i] = after[i];
                SetDirty(true);
            }
            error = null;
            return true;
        }

        private void EndEndpointDrag()
        {
            if (dragControl != 0 && GUIUtility.hotControl == dragControl)
                GUIUtility.hotControl = 0;
            dragControl = 0;
            draggedEndpoint = 0;
            wallsBeforeDrag = null;
        }

        private void ReleasePreview()
        {
            EndEndpointDrag();
            wallPreview?.Release();
            wallPreview = null;
        }

        public override void SaveChanges()
        {
            if (demo == null || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            var data = new SerializedObject(demo);
            if (!HasCurrentImage(data))
                return;

            try { GetScale(data); }
            catch (ArgumentException exception)
            {
                error = exception.Message;
                return;
            }

            if (placing || placingOpening)
            {
                error = "벽 끝점 선택을 마치거나 취소한 뒤 저장하세요.";
                return;
            }

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Save Floor Plan Wall Corrections");
            data.FindProperty("correctedWallImage").objectReferenceValue = image;
            data.FindProperty("correctedWallImageSize").vector2IntValue = imageSize;
            var saved = data.FindProperty("correctedWalls");
            saved.arraySize = walls.Count;
            for (int i = 0; i < walls.Count; i++)
            {
                var wall = saved.GetArrayElementAtIndex(i);
                wall.FindPropertyRelative("start").vector2Value = walls[i].Start;
                wall.FindPropertyRelative("end").vector2Value = walls[i].End;
                wall.FindPropertyRelative("thickness").floatValue = walls[i].Thickness;
                var openings = wall.FindPropertyRelative("openings");
                openings.arraySize = walls[i].Openings.Count;
                for (int j = 0; j < openings.arraySize; j++)
                {
                    var opening = openings.GetArrayElementAtIndex(j);
                    opening.FindPropertyRelative("center").floatValue = walls[i].Openings[j].Center;
                    opening.FindPropertyRelative("width").floatValue = walls[i].Openings[j].Width;
                    opening.FindPropertyRelative("swing").enumValueIndex = (int)walls[i].Openings[j].Swing;
                }
            }
            data.ApplyModifiedProperties();
            bool sceneSaved = false;
            try
            {
                sceneSaved = EditorSceneManager.SaveScene(demo.gameObject.scene);
                if (!sceneSaved)
                    error = "씬을 저장하지 못했습니다. 저장 위치를 확인하세요.";
            }
            catch (Exception exception)
            {
                error = exception.Message;
            }
            finally
            {
                if (!sceneSaved)
                    Undo.RevertAllDownToGroup(undoGroup);
            }

            if (!sceneSaved)
                return;

            SetDirty(false);
            error = null;
            notice = "씬에 보정한 벽을 저장했습니다. Play를 누르면 이 벽을 생성합니다.";
            base.SaveChanges();
        }

        private void SetDirty(bool value)
        {
            dirty = value;
            hasUnsavedChanges = value;
        }

        private Vector2 ToScreen(Vector2 pixel, float scale) =>
            new Vector2((pixel.x + 0.5f) * scale, (image.height - 0.5f - pixel.y) * scale);

        private Vector2 ToPixel(Vector2 cursor, float scale) => new Vector2(
            Mathf.Clamp(Mathf.Floor(cursor.x / scale), 0f, image.width - 1f),
            Mathf.Clamp(image.height - 1f - Mathf.Floor(cursor.y / scale), 0f, image.height - 1f));

        private static void DrawDot(Vector2 position) =>
            EditorGUI.DrawRect(new Rect(position.x - 3f, position.y - 3f, 6f, 6f), new Color(1f, 0.75f, 0.24f));

        private static void DrawLine(Vector2 start, Vector2 end, float width, Color color)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            Vector2 direction = end - start;
            if (Mathf.Approximately(direction.x, 0f) || Mathf.Approximately(direction.y, 0f))
            {
                bool vertical = Mathf.Approximately(direction.x, 0f);
                var minimum = Vector2.Min(start, end);
                var halfThickness = vertical ? new Vector2(width * 0.5f, 0f) : new Vector2(0f, width * 0.5f);
                EditorGUI.DrawRect(new Rect(minimum - halfThickness, Vector2.Max(start, end) - minimum + 2f * halfThickness), color);
                return;
            }

            Vector2 offset = Vector2.Perpendicular(direction).normalized * (width * 0.5f);
            Handles.BeginGUI();
            using (new Handles.DrawingScope(color, Matrix4x4.identity))
                Handles.DrawAAConvexPolygon(start + offset, end + offset, end - offset, start - offset);
            Handles.EndGUI();
        }
    }
}
