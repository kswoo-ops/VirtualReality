using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FloorPlanVR
{
    // The plan with numbered furniture boxes, usable while playing with a mouse or a VR pointer.
    // Mark one piece, find every copy of the same drawing, fix mistakes, then apply the result to the room.
    public sealed class RuntimeFurnitureEditor : MonoBehaviour, IInitializePotentialDragHandler,
        IPointerDownHandler, IDragHandler, IPointerUpHandler, IScrollHandler
    {
        private enum Tool { Select, Add, Pan }

        private const float Width = 1180f, Height = 800f, Side = 336f, Gap = 24f;

        public static RuntimeFurnitureEditor Current { get; private set; }

        private FloorPlanDemo demo;
        private Action closed;
        private Transform panel;
        private Texture2D shown;
        private RectTransform viewport;
        private RawImage picture;
        private RectTransform boxRoot;
        private Image band;
        private TMP_Text status, summary, chosenText;
        private readonly List<(Image fill, TMP_Text number, RectTransform front)> boxes = new List<(Image, TMP_Text, RectTransform)>();
        private readonly Dictionary<Tool, UiButton> toolButtons = new Dictionary<Tool, UiButton>();
        private readonly Dictionary<DemoFurniture.Kind, UiButton> kindButtons = new Dictionary<DemoFurniture.Kind, UiButton>();
        private UiButton multiButton;

        private List<PlanItem> items;
        private readonly HashSet<PlanItem> selected = new HashSet<PlanItem>();
        private readonly Stack<List<PlanItem>> history = new Stack<List<PlanItem>>();
        private Tool tool = Tool.Add;
        private DemoFurniture.Kind kind = DemoFurniture.Kind.Chair;
        private bool multi, searching;
        private Rect view; // visible part of the plan, in plan pixels
        private bool pressing, banding, movedItems, byMouse;
        private Vector2 pressed, last;

        // Opens the editor in front of the visitor. Returns null when no room has been generated yet.
        public static RuntimeFurnitureEditor Open(Action whenClosed = null)
        {
            if (Current != null)
                return Current;
            FloorPlanDemo room = FloorPlanDemo.Current;
            Camera eye = Camera.main;
            if (room == null || room.PlanImage == null || room.WallCount == 0 || eye == null)
                return null;

            Transform root = UiKit.WorldCanvas("Furniture Plan Editor", new Vector2(Width, Height), eye);
            UiKit.GlassPanel(root, "Panel", Vector2.zero, new Vector2(Width, Height), 44f);
            // The drag handlers sit on the plan only. On the whole panel they would cancel button clicks of a trembling hand.
            Image frame = UiKit.Box(root, "Plan view", new Vector2(-(Side + Gap) * 0.5f, 0f),
                new Vector2(Width - Side - 3f * Gap, Height - 2f * Gap), Color.white, 28f);
            UiKit.Float(root, new Vector2(Width, Height), eye);
            Current = frame.gameObject.AddComponent<RuntimeFurnitureEditor>();
            Current.panel = root;
            Current.viewport = frame.rectTransform;
            Current.demo = room;
            Current.closed = whenClosed;
            Current.items = room.ReadPlanItems();
            Current.Build();
            return Current;
        }

        private void OnDestroy()
        {
            if (shown != null)
                Destroy(shown);
            if (Current == this)
                Current = null;
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
                return;
            if (keyboard.deleteKey.wasPressedThisFrame || keyboard.backspaceKey.wasPressedThisFrame)
                DeleteSelected();
            else if (keyboard.escapeKey.wasPressedThisFrame)
                Close();
        }

        // ---------------------------------------------------------------- actions

        public void Close()
        {
            panel.gameObject.SetActive(false);
            Destroy(panel.gameObject);
            Current = null;
            closed?.Invoke();
        }

        private void Apply()
        {
            if (searching)
                return;
            demo.ApplyPlanItems(items);
            Debug.Log($"Furniture from the plan editor applied: {items.Count} pieces.");
            Close();
        }

        private void Remember() => history.Push(items.Select(item => item.Copy()).ToList());

        internal void Remind() => Say("끝내려면 방에 적용이나 취소를 누르세요.");

        internal void TurnSelected()
        {
            if (searching)
                return;
            if (selected.Count == 0)
            {
                Say("먼저 돌릴 상자를 고르세요.");
                return;
            }
            Remember();
            // Undo brings back copies, so the pieces that are selected now are the ones in the list.
            foreach (PlanItem item in selected)
            {
                Vector2 center = item.Area.center, size = new Vector2(item.Area.height, item.Area.width);
                item.Area = new Rect(center - size * 0.5f, size);
                item.Turns = (item.Turns + 1) & 3;
            }
            Say("90도 돌렸어요.");
        }

        internal void Undo()
        {
            if (history.Count == 0 || searching)
                return;
            items = history.Pop();
            selected.Clear();
            Say("되돌렸어요.");
        }

        private void DeleteSelected()
        {
            if (selected.Count == 0 || searching)
                return;
            Remember();
            int count = items.RemoveAll(selected.Contains);
            selected.Clear();
            Say($"{count}개를 지웠어요.");
        }

        private void AutoArrange()
        {
            if (searching)
                return;
            Remember();
            items = demo.ArrangePlanItems();
            selected.Clear();
            Say("빈 공간에 예시 가구를 놓았어요. 되돌리기로 이전 상태로 돌아가요.");
        }

        private void AddItem(Rect area)
        {
            Remember();
            // The sample layout only fills an empty room. It would stand in the way of the real furniture.
            int samples = items.RemoveAll(item => item.Sample);
            var item = new PlanItem { Kind = kind, Area = area, Height = DemoFurniture.DefaultHeight(kind) };
            items.Add(item);
            selected.Clear();
            selected.Add(item);
            Say((samples > 0 ? "예시 가구는 치웠어요. " : "") + "이제 같은 모양 찾기를 눌러 보세요.");
        }

        private void FindSame()
        {
            if (searching)
                return;
            if (selected.Count != 1)
            {
                Say("먼저 상자를 하나만 고르세요.");
                return;
            }
            StartCoroutine(Search(selected.First()));
        }

        private IEnumerator Search(PlanItem example)
        {
            searching = true;
            Say("찾는 중이에요...");
            Texture2D image = demo.PlanImage;
            Color32[] pixels = image.GetPixels32();
            int width = image.width, height = image.height;
            float scale = demo.PlanMetersPerPixel;
            Rect area = example.Area;
            var occupied = items.Select(item => (Mathf.FloorToInt(item.Area.xMin), Mathf.FloorToInt(item.Area.yMin),
                Mathf.CeilToInt(item.Area.width), Mathf.CeilToInt(item.Area.height))).ToList();
            // The search takes a moment on a large plan. A frozen picture is unpleasant in a headset.
            var search = Task.Run(() => FloorPlanSymbolMatcher.FindSimilar(pixels, width, height, Mathf.FloorToInt(area.xMin),
                Mathf.FloorToInt(area.yMin), Mathf.CeilToInt(area.width), Mathf.CeilToInt(area.height), scale, occupied));
            while (!search.IsCompleted)
                yield return null;
            searching = false;
            if (search.IsFaulted)
            {
                Debug.LogException(search.Exception);
                Say("찾지 못했어요. 다시 해 보세요.");
                yield break;
            }
            // Dimension texts and walls can resemble a small symbol, but furniture always stands on the floor.
            var found = search.Result.Where(match =>
                demo.IsFloorAt(new Vector2(match.X + match.Width * 0.5f, match.Y + match.Height * 0.5f))).ToList();
            if (found.Count == 0)
            {
                Say("더 찾지 못했어요. 의자라면 등받이까지 모두 들어가게 표시해 보세요.");
                yield break;
            }
            Remember();
            selected.Clear();
            foreach (var match in found)
            {
                var item = new PlanItem
                {
                    Kind = example.Kind, Area = new Rect(match.X, match.Y, match.Width, match.Height),
                    Height = example.Height, Turns = (example.Turns + match.Turns) & 3
                };
                items.Add(item);
                selected.Add(item);
            }
            tool = Tool.Select;
            Say($"{found.Count}개를 찾았어요(노란색). 잘못된 것은 눌러서 지우세요.");
        }

        // ---------------------------------------------------------------- pointer

        public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (searching || pressing || eventData.button != PointerEventData.InputButton.Left || !TryPlanPoint(eventData, out Vector2 point))
                return;
            pressing = true;
            pressed = last = point;
            movedItems = banding = false;
            if (tool == Tool.Pan)
                return;
            if (tool == Tool.Add)
            {
                banding = true;
                return;
            }

            bool add = multi || (Keyboard.current != null && Keyboard.current.shiftKey.isPressed);
            PlanItem hit = items.LastOrDefault(item => item.Area.Contains(point));
            if (hit == null)
            {
                if (!add)
                    selected.Clear();
                banding = true;
            }
            else if (add)
            {
                if (!selected.Remove(hit))
                    selected.Add(hit);
            }
            else if (!selected.Contains(hit))
            {
                selected.Clear();
                selected.Add(hit);
            }
            Refresh();
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!pressing)
                return;
            TryPlanPoint(eventData, out Vector2 point);
            if (tool == Tool.Pan)
            {
                // The point under the pointer stays the same one, so "last" does not change.
                view.position -= point - last;
                ClampView();
            }
            else if (banding)
                last = point;
            else if (selected.Count > 0)
            {
                // A small tremble of the hand while clicking must not move anything.
                if (!movedItems && Vector2.Distance(point, pressed) < view.width * 0.008f)
                    return;
                if (!movedItems)
                    Remember();
                movedItems = true;
                foreach (PlanItem item in selected)
                    item.Area.position += point - last;
                last = point;
            }
            Refresh();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (!pressing)
                return;
            OnDrag(eventData); // the last bit of the movement
            pressing = false;
            if (banding)
            {
                banding = false;
                Rect area = Between(pressed, last);
                if (tool == Tool.Add)
                {
                    float minimum = 0.1f / demo.PlanMetersPerPixel;
                    if (area.width < minimum || area.height < minimum)
                        Say("가구 그림 전체가 들어가게 끌어 주세요.");
                    else
                        AddItem(area);
                }
                else
                    selected.UnionWith(items.Where(item => area.Contains(item.Area.center)));
            }
            Refresh();
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (!pressing && eventData.scrollDelta.y != 0f && TryPlanPoint(eventData, out Vector2 point))
                Zoom(eventData.scrollDelta.y > 0f ? 1.25f : 0.8f, point);
        }

        // False when the pointer is outside the picture. The point is then the nearest one inside.
        private bool TryPlanPoint(PointerEventData eventData, out Vector2 point)
        {
            // In the XR simulator the mouse steers a controller whose ray is smoothed and lags behind small movements.
            // The mouse itself is exact, so it is used whenever it started the press.
            Mouse mouse = Mouse.current;
            if (!pressing)
                byMouse = mouse != null && mouse.leftButton.isPressed;
            Camera camera = eventData.pressEventCamera != null ? eventData.pressEventCamera : Camera.main;
            Vector2 screen = byMouse ? mouse.position.ReadValue() : eventData.position;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, screen, camera, out Vector2 local);
            Rect rect = viewport.rect;
            var share = new Vector2((local.x - rect.xMin) / rect.width, (local.y - rect.yMin) / rect.height);
            bool inside = share.x >= 0f && share.x <= 1f && share.y >= 0f && share.y <= 1f;
            point = view.position + Vector2.Scale(new Vector2(Mathf.Clamp01(share.x), Mathf.Clamp01(share.y)), view.size);
            return inside;
        }

        // ---------------------------------------------------------------- view

        private void FitView()
        {
            Rect building = demo.PlanBuildingArea();
            float margin = Mathf.Max(building.width, building.height) * 0.04f;
            float aspect = viewport.rect.width / viewport.rect.height;
            float height = Mathf.Max(building.height + 2f * margin, (building.width + 2f * margin) / aspect);
            var size = new Vector2(height * aspect, height);
            view = new Rect(building.center - size * 0.5f, size);
            Refresh();
        }

        private void Zoom(float factor, Vector2 around)
        {
            float smallest = 1.5f / demo.PlanMetersPerPixel;
            float largest = 1.2f * Mathf.Max(demo.PlanImage.width, demo.PlanImage.height);
            float width = Mathf.Clamp(view.width / factor, smallest, largest);
            Vector2 size = view.size * (width / view.width);
            var share = new Vector2((around.x - view.x) / view.width, (around.y - view.y) / view.height);
            view = new Rect(around - Vector2.Scale(share, size), size);
            ClampView();
            Refresh();
        }

        private void ClampView()
        {
            Vector2 center = view.center;
            center.x = Mathf.Clamp(center.x, 0f, demo.PlanImage.width);
            center.y = Mathf.Clamp(center.y, 0f, demo.PlanImage.height);
            view.center = center;
        }

        private void Say(string message)
        {
            status.text = message;
            Refresh();
        }

        private void Refresh()
        {
            float w = demo.PlanImage.width, h = demo.PlanImage.height;
            // Only the part inside the image is drawn, otherwise the border pixels would be stretched.
            Rect inside = Rect.MinMaxRect(Mathf.Max(0f, view.xMin), Mathf.Max(0f, view.yMin), Mathf.Min(w, view.xMax), Mathf.Min(h, view.yMax));
            picture.uvRect = new Rect(inside.x / w, inside.y / h, inside.width / w, inside.height / h);
            Show(picture.rectTransform, inside);

            while (boxes.Count < items.Count)
            {
                Image fill = UiKit.Box(boxRoot, "Box", Vector2.zero, Vector2.zero, Color.white, 6f, false);
                TMP_Text number = UiKit.Text(fill.transform, "", Vector2.zero, Vector2.zero, 15f, Color.white, strong: true);
                number.rectTransform.anchorMin = Vector2.zero;
                number.rectTransform.anchorMax = Vector2.one;
                RectTransform front = UiKit.Box(fill.transform, "Front", Vector2.zero, Vector2.zero, new Color(0.05f, 0.08f, 0.20f, 0.9f), 0f, false).rectTransform;
                boxes.Add((fill, number, front));
            }
            for (int i = 0; i < boxes.Count; i++)
            {
                (Image fill, TMP_Text number, RectTransform front) = boxes[i];
                fill.gameObject.SetActive(i < items.Count);
                if (i >= items.Count)
                    continue;
                bool chosen = selected.Contains(items[i]);
                Show(fill.rectTransform, items[i].Area);
                fill.color = chosen ? new Color(1f, 0.85f, 0f, 0.60f) : KindColor(items[i].Kind, items[i].Sample ? 0.25f : 0.50f);
                ShowFront(front, items[i]);
                number.text = (i + 1).ToString();
                number.color = chosen ? Color.black : new Color(0.05f, 0.08f, 0.20f);
            }

            band.gameObject.SetActive(pressing && banding);
            if (pressing && banding)
                Show(band.rectTransform, Between(pressed, last));

            foreach (var pair in toolButtons)
                pair.Value.On = pair.Key == tool;
            foreach (var pair in kindButtons)
                pair.Value.On = pair.Key == kind && tool == Tool.Add;
            multiButton.On = multi;
            summary.text = items.Count == 0 ? "표시한 가구 없음" : string.Join("   ", items.GroupBy(item => item.Kind).OrderBy(group => group.Key)
                .Select(group => $"{KindName(group.Key)} {group.Count()}"));
            chosenText.text = selected.Count == 0 ? "선택 없음" : $"{selected.Count}개 선택";
        }

        private void Show(RectTransform target, Rect area)
        {
            Vector2 size = viewport.rect.size;
            target.anchorMin = target.anchorMax = target.pivot = Vector2.zero;
            target.anchoredPosition = new Vector2((area.x - view.x) / view.width * size.x, (area.y - view.y) / view.height * size.y);
            target.sizeDelta = new Vector2(area.width / view.width * size.x, area.height / view.height * size.y);
        }

        // A dark edge marks the front of a sofa or counter. Tables and stools have none.
        private static void ShowFront(RectTransform edge, PlanItem item)
        {
            edge.gameObject.SetActive(item.Kind is DemoFurniture.Kind.Sofa or DemoFurniture.Kind.Counter);
            int side = (item.Turns + (item.Kind == DemoFurniture.Kind.Counter ? 2 : 0)) & 3; // 0 up, 1 right, 2 down, 3 left
            edge.anchorMin = new Vector2(side == 1 ? 0.9f : 0f, side == 0 ? 0.9f : 0f);
            edge.anchorMax = new Vector2(side == 3 ? 0.1f : 1f, side == 2 ? 0.1f : 1f);
            edge.offsetMin = edge.offsetMax = Vector2.zero;
        }

        private static Rect Between(Vector2 a, Vector2 b) =>
            Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

        private static string KindName(DemoFurniture.Kind kind) => kind switch
        {
            DemoFurniture.Kind.Chair => "의자",
            DemoFurniture.Kind.Table => "테이블",
            DemoFurniture.Kind.Counter => "카운터",
            _ => "소파"
        };

        private static Color KindColor(DemoFurniture.Kind kind, float alpha) => kind switch
        {
            DemoFurniture.Kind.Chair => new Color(0f, 0.56f, 0.85f, alpha),
            DemoFurniture.Kind.Table => new Color(0.2f, 0.75f, 0.35f, alpha),
            DemoFurniture.Kind.Counter => new Color(0.85f, 0.4f, 0.1f, alpha),
            _ => new Color(0.60f, 0.35f, 0.80f, alpha)
        };

        // ---------------------------------------------------------------- building the panel

        private void Build()
        {
            // Without smaller copies (mipmaps) the thin lines of a large plan would break up when shown this small.
            Texture2D source = demo.PlanImage;
            shown = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true)
                { filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, mipMapBias = -0.6f };
            shown.SetPixels32(source.GetPixels32());
            shown.Apply(true, true);

            gameObject.AddComponent<Mask>(); // keeps the round corners of the picture
            picture = new GameObject("Plan", typeof(RectTransform)).AddComponent<RawImage>();
            picture.transform.SetParent(viewport, false);
            picture.texture = shown;
            picture.raycastTarget = false;
            boxRoot = (RectTransform)new GameObject("Boxes", typeof(RectTransform)).transform;
            boxRoot.SetParent(viewport, false);
            boxRoot.anchorMin = Vector2.zero;
            boxRoot.anchorMax = Vector2.one;
            boxRoot.sizeDelta = Vector2.zero;
            band = UiKit.Box(viewport, "Selection", Vector2.zero, Vector2.zero, new Color(1f, 0.72f, 0f, 0.35f), 6f, false);

            float left = Width * 0.5f - Gap - Side, center = left + Side * 0.5f, top = Height * 0.5f - Gap;
            UiKit.Text(panel, "도면에서 편집", new Vector2(center, top - 24f), new Vector2(Side, 44f), 32f, UiKit.TextColor, TextAlignmentOptions.Left, true);
            status = UiKit.Text(panel, AddHelp, new Vector2(center, top - 94f), new Vector2(Side, 80f), 20f, UiKit.Muted, TextAlignmentOptions.TopLeft);

            var kinds = new[] { DemoFurniture.Kind.Chair, DemoFurniture.Kind.Table, DemoFurniture.Kind.Counter, DemoFurniture.Kind.Sofa };
            for (int i = 0; i < kinds.Length; i++)
            {
                DemoFurniture.Kind value = kinds[i];
                kindButtons[value] = UiKit.Pill(panel, KindName(value), new Vector2(left + 81f + i % 2 * 174f, top - 172f - i / 2 * 64f), new Vector2(162f, 54f), () =>
                {
                    kind = value;
                    SetTool(Tool.Add);
                });
            }
            UiKit.Pill(panel, "같은 모양 찾기", new Vector2(left + 104f, top - 312f), new Vector2(208f, 62f), FindSame, true, 25f);
            UiKit.Pill(panel, "90° 회전", new Vector2(left + 278f, top - 312f), new Vector2(116f, 62f), TurnSelected, false, 22f);

            (Icon icon, string name, UnityEngine.Events.UnityAction action)[] actions =
            {
                (Icon.Select, "선택", () => SetTool(Tool.Select)),
                (Icon.Multi, "여러 개", () => { multi = !multi; SetTool(Tool.Select); }),
                (Icon.Trash, "삭제", DeleteSelected),
                (Icon.Undo, "되돌리기", Undo),
                (Icon.Arrange, "자동 배치", AutoArrange)
            };
            for (int i = 0; i < actions.Length; i++)
            {
                var position = new Vector2(left + 29f + i * 69.5f, top - 400f);
                UiButton button = UiKit.Round(panel, actions[i].icon, actions[i].name, position, 58f, actions[i].action);
                UiKit.Text(panel, actions[i].name, position + Vector2.down * 46f, new Vector2(80f, 24f), 16f, UiKit.Muted);
                if (i == 0) toolButtons[Tool.Select] = button;
                if (i == 1) multiButton = button;
            }

            Image card = UiKit.Box(panel, "Summary", new Vector2(center, top - 526f), new Vector2(Side, 96f), UiKit.Card, 26f, false);
            summary = UiKit.Text(card.transform, "", new Vector2(0f, 16f), new Vector2(Side - 40f, 34f), 20f, UiKit.TextColor, TextAlignmentOptions.Left, true);
            chosenText = UiKit.Text(card.transform, "", new Vector2(0f, -18f), new Vector2(Side - 40f, 30f), 18f, UiKit.Muted, TextAlignmentOptions.Left);

            float bottom = -Height * 0.5f + Gap + 32f;
            UiKit.Pill(panel, "취소", new Vector2(left + 56f, bottom), new Vector2(112f, 64f), Close);
            UiKit.Pill(panel, "방에 적용", new Vector2(left + 230f, bottom), new Vector2(212f, 64f), Apply, true, 25f);

            // Moving around on the plan belongs to the plan, so these buttons lie on its corner.
            var corner = new Vector2(left - Gap - 46f, Height * 0.5f - Gap - 150f);
            Transform zoom = UiKit.Box(panel, "Zoom", corner, new Vector2(68f, 252f), new Color(0.15f, 0.155f, 0.17f, 0.96f), 34f).transform;
            UiKit.Round(zoom, Icon.Plus, "확대", new Vector2(0f, 90f), 52f, () => Zoom(1.25f, view.center));
            UiKit.Round(zoom, Icon.Minus, "축소", new Vector2(0f, 30f), 52f, () => Zoom(0.8f, view.center));
            UiKit.Round(zoom, Icon.Fit, "전체", new Vector2(0f, -30f), 52f, FitView);
            toolButtons[Tool.Pan] = UiKit.Round(zoom, Icon.Move, "이동", new Vector2(0f, -90f), 52f, () => SetTool(Tool.Pan));
            FitView();
        }

        private const string AddHelp = "종류를 고르고, 도면의 가구 하나를 그림보다 조금 크게 끌어서 표시하세요.";

        private void SetTool(Tool next)
        {
            tool = next;
            Say(next switch
            {
                Tool.Add => AddHelp,
                Tool.Pan => "끌어서 도면을 옮기세요.",
                _ => "상자를 눌러 고르세요. 빈 곳을 끌면 여러 개를 고르고, 고른 상자를 끌면 옮겨져요."
            });
        }

    }
}
