using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace FloorPlanVR
{
    internal sealed class FloorPlanWallPreview
    {
        private static readonly Color WallColor = new Color(0.68f, 0.73f, 0.78f);
        private static readonly Color SelectedColor = new Color(1f, 0.58f, 0.10f);
        private readonly MaterialPropertyBlock color = new MaterialPropertyBlock();
        private PreviewRenderUtility preview;
        private FloorPlanGenerator generator;
        private IReadOnlyList<EditableWall> walls;
        private Vector2 orbit = new Vector2(42f, 32f);
        private float zoom = 1f;
        private int selected = -1;
        private bool focusSelection;
        private Bounds framing;
        private bool framed;

        internal IReadOnlyList<EditableWall> Sync(IReadOnlyList<WallSegment> pixels, float scale, float height, int selection)
        {
            if (preview == null)
                Initialize();

            bool rebuilt = walls == null || walls.Count != pixels.Count;
            bool changed = rebuilt;
            if (rebuilt)
            {
                var segments = new WallSegment[pixels.Count];
                for (int i = 0; i < pixels.Count; i++)
                    segments[i] = pixels[i].Scaled(scale);
                walls = generator.Generate(segments, height);
                for (int i = 0; i < walls.Count; i++)
                    Tint(i, WallColor);
            }
            else
            {
                for (int i = 0; i < walls.Count; i++)
                {
                    WallSegment segment = pixels[i].Scaled(scale);
                    EditableWall wall = walls[i];
                    if (wall.Start != segment.Start || wall.End != segment.End || wall.Height != height ||
                        wall.Thickness != segment.Thickness || !wall.Openings.SequenceEqual(segment.Openings))
                    {
                        wall.SetSegment(segment, height);
                        changed = true;
                    }
                }
            }

            if (!rebuilt && selection != selected && selected >= 0)
                Tint(selected, WallColor);
            if (selection >= 0 && (rebuilt || selection != selected))
                Tint(selection, SelectedColor);
            selected = selection;

            if (changed)
                Physics.SyncTransforms();
            return walls;
        }

        internal void Draw(Rect area, IReadOnlyList<WallSegment> pixels, float scale, float height, int selection, bool fitAll, bool fitSelected)
        {
            if (fitAll || fitSelected)
            {
                focusSelection = fitSelected;
                zoom = 1f;
                framed = false;
            }

            HandleInput(area);
            if (Event.current.type != EventType.Repaint || area.width < 2f || area.height < 2f)
                return;
            bool selectionChanged = selection != selected;
            Sync(pixels, scale, height, selection);
            if (walls.Count == 0)
            {
                framed = false;
                EditorGUI.DrawRect(area, new Color(0.14f, 0.17f, 0.20f));
                GUI.Label(area, "도면에서 벽을 추가하세요.", EditorStyles.centeredGreyMiniLabel);
                return;
            }

            Camera camera = preview.camera;
            if (!framed || (focusSelection && selectionChanged))
            {
                framing = GetBounds();
                framed = true;
            }
            float radius = Mathf.Max(0.25f, framing.extents.magnitude);
            Quaternion rotation = Quaternion.Euler(orbit.y, orbit.x, 0f);
            camera.transform.SetPositionAndRotation(framing.center - rotation * Vector3.forward * (3f * radius), rotation);
            float aspect = area.width / area.height;
            camera.aspect = aspect;
            camera.orthographicSize = 1.15f * radius / (Mathf.Min(1f, aspect) * zoom);
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 6f * radius;

            preview.BeginPreview(area, GUIStyle.none);
            preview.Render();
            GUI.DrawTexture(area, preview.EndPreview(), ScaleMode.StretchToFill, false);
            if (selected >= 0)
                foreach (BoxCollider collider in walls[selected].GetComponents<BoxCollider>())
                    if (collider.enabled)
                        DrawCollider(area, collider);
        }

        internal void Release()
        {
            if (preview == null)
                return;
            preview.Cleanup();
            preview = null;
            generator = null;
            walls = null;
            selected = -1;
            framed = false;
        }

        private void Initialize()
        {
            preview = new PreviewRenderUtility();
            preview.camera.orthographic = true;
            preview.camera.clearFlags = CameraClearFlags.SolidColor;
            preview.camera.backgroundColor = new Color(0.14f, 0.17f, 0.20f);
            preview.ambientColor = new Color(0.52f, 0.52f, 0.52f);
            preview.lights[0].intensity = 1.3f;
            preview.lights[0].transform.rotation = Quaternion.Euler(50f, -35f, 0f);
            preview.lights[1].intensity = 0.55f;
            generator = new GameObject("Wall Correction Preview").AddComponent<FloorPlanGenerator>();
            preview.AddSingleGO(generator.gameObject);
        }

        private void Tint(int index, Color tint)
        {
            color.SetColor("_Color", tint);
            walls[index].GetComponent<Renderer>().SetPropertyBlock(color);
        }

        private Bounds GetBounds()
        {
            if (focusSelection && selected >= 0)
                return walls[selected].GetComponent<Renderer>().bounds;

            Bounds bounds = walls[0].GetComponent<Renderer>().bounds;
            for (int i = 1; i < walls.Count; i++)
                bounds.Encapsulate(walls[i].GetComponent<Renderer>().bounds);
            return bounds;
        }

        private void HandleInput(Rect area)
        {
            Event input = Event.current;
            if (!area.Contains(input.mousePosition))
                return;
            if (input.type == EventType.ScrollWheel)
            {
                zoom = Mathf.Clamp(zoom * Mathf.Pow(1.09f, -input.delta.y), 0.6f, 5f);
                GUI.changed = true;
                input.Use();
            }
            else if (input.type == EventType.MouseDrag && input.button == 0)
            {
                orbit.x = Mathf.Repeat(orbit.x + input.delta.x * 0.6f, 360f);
                orbit.y = Mathf.Clamp(orbit.y + input.delta.y * 0.6f, 5f, 89f);
                GUI.changed = true;
                input.Use();
            }
        }

        private void DrawCollider(Rect area, BoxCollider collider)
        {
            Vector3 halfSize = collider.size * 0.5f;
            var points = new Vector3[8];
            for (int i = 0; i < points.Length; i++)
            {
                var offset = new Vector3((i & 1) == 0 ? -halfSize.x : halfSize.x,
                    (i & 2) == 0 ? -halfSize.y : halfSize.y, (i & 4) == 0 ? -halfSize.z : halfSize.z);
                Vector3 projected = preview.camera.WorldToViewportPoint(collider.transform.TransformPoint(collider.center + offset));
                points[i] = new Vector3(projected.x * area.width, (1f - projected.y) * area.height);
            }

            GUI.BeginGroup(area);
            Handles.BeginGUI();
            using (new Handles.DrawingScope(new Color(0.28f, 1f, 0.65f), Matrix4x4.identity))
            {
                for (int a = 0; a < points.Length; a++)
                {
                    for (int axis = 1; axis <= 4; axis *= 2)
                    {
                        if ((a & axis) == 0)
                            Handles.DrawAAPolyLine(2f, points[a], points[a | axis]);
                    }
                }
            }
            Handles.EndGUI();
            GUI.EndGroup();
        }
    }
}
