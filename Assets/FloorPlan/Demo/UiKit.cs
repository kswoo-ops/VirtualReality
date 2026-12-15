using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace FloorPlanVR
{
    // The one look shared by every in-game screen: smoky glass panels, pill buttons and round icon buttons.
    public static class UiKit
    {
        public static readonly Color Glass = new Color32(44, 46, 50, 226);
        public static readonly Color Card = new Color(1f, 1f, 1f, 0.09f);
        public static readonly Color Control = new Color(1f, 1f, 1f, 0.13f);
        public static readonly Color ControlHover = new Color(1f, 1f, 1f, 0.28f);
        public static readonly Color Bright = new Color(0.96f, 0.96f, 0.97f, 0.96f);
        public static readonly Color Outline = new Color(1f, 1f, 1f, 0.22f);
        public static readonly Color TextColor = new Color(1f, 1f, 1f, 0.96f);
        public static readonly Color Muted = new Color(1f, 1f, 1f, 0.66f);
        public static readonly Color Dark = new Color32(8, 9, 11, 255);

        private const float SpriteRadius = 40f;
        private static TMP_FontAsset regular, strong;
        private static Sprite rounded, outline;

        private static TMP_FontAsset Regular => regular != null ? regular : regular = LoadFont("Pretendard-Regular");
        private static TMP_FontAsset Strong => strong != null ? strong : strong = LoadFont("Pretendard-SemiBold");
        private static Sprite RoundedSprite => rounded != null ? rounded : rounded = MakeSprite(0f);
        private static Sprite OutlineSprite => outline != null ? outline : outline = MakeSprite(2.2f);

        private static TMP_FontAsset LoadFont(string name)
        {
            var source = Resources.Load<Font>(name);
            if (source == null)
                return TMP_Settings.defaultFontAsset;
            // Letters are added when they are first shown, because an atlas of all Korean syllables would be huge.
            TMP_FontAsset font = TMP_FontAsset.CreateFontAsset(source, 64, 7, GlyphRenderMode.SDFAA, 1024, 1024);
            font.name = name;
            return font;
        }

        // A rounded square that can be stretched to any size. With a line width only its edge is drawn.
        private static Sprite MakeSprite(float line)
        {
            const int size = 88;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0f, SpriteRadius - (x + 0.5f), x + 0.5f - (size - SpriteRadius));
                float dy = Mathf.Max(0f, SpriteRadius - (y + 0.5f), y + 0.5f - (size - SpriteRadius));
                float inside = SpriteRadius - Mathf.Sqrt(dx * dx + dy * dy); // distance to the edge in pixels
                float alpha = Mathf.Clamp01(inside + 0.5f);
                if (line > 0f)
                    alpha *= Mathf.Clamp01(line - inside + 0.5f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), Vector2.one * 0.5f, 100f, 0,
                SpriteMeshType.FullRect, Vector4.one * (SpriteRadius + 1f));
        }

        // A canvas in the world that reacts to a mouse as well as to VR pointers.
        public static Transform WorldCanvas(string name, Vector2 size, Camera eye)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(Canvas)) { layer = 5 };
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = eye;
            root.AddComponent<GraphicRaycaster>();              // mouse
            root.AddComponent<TrackedDeviceGraphicRaycaster>(); // VR pointers and the XR simulator
            ((RectTransform)root.transform).sizeDelta = size;
            return root.transform;
        }

        // Lets a panel float in front of the visitor, as far away as the walls allow.
        // Its size follows the distance, so it always looks equally large, and it never gets wider than the view.
        public static void Float(Transform panel, Vector2 size, Camera eye, float lift = 0.07f)
        {
            Vector3 forward = Vector3.ProjectOnPlane(eye.transform.forward, Vector3.up);
            forward = forward.sqrMagnitude < 0.01f ? Vector3.forward : forward.normalized;
            Quaternion facing = Quaternion.LookRotation(forward);
            float perMeter = Mathf.Min(0.0011f, ViewWidth(eye, 1f) * 0.94f / size.x);
            float distance = 0.5f;
            foreach (float candidate in new[] { 1.3f, 1.1f, 0.9f, 0.7f })
            {
                // The box reaches from the eyes to the panel, so no wall can stand in between either.
                Vector3 half = size * (perMeter * candidate * 0.5f);
                half.z = candidate * 0.5f;
                if (Physics.OverlapBox(eye.transform.position + forward * (candidate * 0.5f + 0.02f), half, facing)
                    .Any(hit => hit.GetComponentInParent<EditableWall>() != null))
                    continue;
                distance = candidate;
                break;
            }
            // Slightly above the eyes, so the hands do not cover the lower buttons.
            panel.SetPositionAndRotation(eye.transform.position + (forward + Vector3.up * lift) * distance, facing);
            panel.localScale = Vector3.one * (perMeter * distance);
        }

        // How wide the visible area is at a distance. A headset shows more than this, but far to the side is uncomfortable.
        public static float ViewWidth(Camera eye, float distance) =>
            2f * distance * Mathf.Min(0.95f, Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad) * eye.aspect);

        public static void Round(Image image, float radius)
        {
            image.sprite = RoundedSprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = SpriteRadius / radius;
        }

        // Positions are measured from the center of the parent.
        public static Image Box(Transform parent, string name, Vector2 position, Vector2 size, Color color, float radius, bool clickable = true)
        {
            var image = new GameObject(name, typeof(RectTransform)) { layer = 5 }.AddComponent<Image>();
            image.transform.SetParent(parent, false);
            image.rectTransform.anchoredPosition = position;
            image.rectTransform.sizeDelta = size;
            image.color = color;
            image.raycastTarget = clickable;
            if (radius > 0f)
                Round(image, radius);
            return image;
        }

        public static Image GlassPanel(Transform parent, string name, Vector2 position, Vector2 size, float radius = 36f, bool clickable = true)
        {
            Image panel = Box(parent, name, position, size, Glass, radius, clickable);
            AddOutline(panel, radius);
            return panel;
        }

        public static void AddOutline(Image target, float radius)
        {
            Image edge = Box(target.transform, "Outline", Vector2.zero, Vector2.zero, Outline, radius, false);
            edge.sprite = OutlineSprite;
            edge.rectTransform.anchorMin = Vector2.zero;
            edge.rectTransform.anchorMax = Vector2.one;
        }

        public static TMP_Text Text(Transform parent, string text, Vector2 position, Vector2 size, float fontSize, Color color,
            TextAlignmentOptions alignment = TextAlignmentOptions.Center, bool strong = false)
        {
            var label = new GameObject("Text", typeof(RectTransform)) { layer = 5 }.AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(parent, false);
            label.rectTransform.anchoredPosition = position;
            label.rectTransform.sizeDelta = size;
            Style(label, text, fontSize, color, strong);
            label.alignment = alignment;
            return label;
        }

        public static void Style(TMP_Text label, string text, float fontSize, Color color, bool strong = false)
        {
            label.font = strong ? Strong : Regular;
            label.fontStyle = FontStyles.Normal;
            label.enableAutoSizing = false;
            label.text = text;
            label.fontSize = fontSize;
            label.color = color;
            label.raycastTarget = false;
        }

        public static UiButton Pill(Transform parent, string label, Vector2 position, Vector2 size, UnityAction action,
            bool primary = false, float fontSize = 24f)
        {
            Image image = Box(parent, label, position, size, Color.white, size.y * 0.5f);
            var button = image.gameObject.AddComponent<Button>();
            button.onClick.AddListener(action);
            return new UiButton(button, Text(image.transform, label, Vector2.zero, size, fontSize, TextColor, strong: primary), primary);
        }

        // "name" is what the tooltip says. The symbol itself has no words.
        public static UiButton Round(Transform parent, Icon icon, string name, Vector2 position, float diameter, UnityAction action,
            Action<string> tooltip = null)
        {
            Image image = Box(parent, name, position, Vector2.one * diameter, Color.white, diameter * 0.5f);
            var button = image.gameObject.AddComponent<Button>();
            button.onClick.AddListener(action);
            Image symbol = Box(image.transform, "Icon", Vector2.zero, Vector2.one * (diameter * 0.54f), TextColor, 0f, false);
            symbol.sprite = UiIcons.Get(icon);
            if (tooltip != null)
            {
                var hover = image.gameObject.AddComponent<EventTrigger>();
                AddHover(hover, EventTriggerType.PointerEnter, () => tooltip(name));
                AddHover(hover, EventTriggerType.PointerExit, () => tooltip(null));
            }
            return new UiButton(button, symbol, false);
        }

        private static void AddHover(EventTrigger trigger, EventTriggerType type, Action action)
        {
            var entry = new EventTrigger.Entry { eventID = type };
            entry.callback.AddListener(_ => action());
            trigger.triggers.Add(entry);
        }

        // Gives a button that already exists in the scene the same look.
        public static UiButton Restyle(Button button, string label, Vector2 position, Vector2 size, bool primary, float fontSize)
        {
            var rect = (RectTransform)button.transform;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            Round((Image)button.targetGraphic, size.y * 0.5f);
            var text = button.GetComponentInChildren<TMP_Text>(true);
            Style(text, label, fontSize, TextColor, primary);
            return new UiButton(button, text, primary);
        }

        public static void RestylePanel(GameObject panel, float radius = 36f)
        {
            if (!panel.TryGetComponent(out Image image))
                return;
            Round(image, radius);
            image.color = Glass;
            AddOutline(image, radius);
        }
    }

    // A button that can show itself as switched on.
    public sealed class UiButton
    {
        public readonly Button Button;
        private readonly Graphic content;
        private readonly bool primary;
        private bool on;

        internal UiButton(Button button, Graphic content, bool primary)
        {
            Button = button;
            this.content = content;
            this.primary = primary;
            if (button.targetGraphic == null)
                button.targetGraphic = button.GetComponent<Graphic>(); // Unity fills it in only while the panel is visible
            button.targetGraphic.color = Color.white; // the state colors below are multiplied with this one
            button.transition = Selectable.Transition.ColorTint;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            Paint();
        }

        public bool On
        {
            set
            {
                if (on == value)
                    return;
                on = value;
                Paint();
            }
        }

        private void Paint()
        {
            bool bright = primary || on;
            Color normal = bright ? UiKit.Bright : UiKit.Control;
            Button.colors = new ColorBlock
            {
                normalColor = normal, selectedColor = normal, highlightedColor = bright ? Color.white : UiKit.ControlHover,
                pressedColor = bright ? new Color(0.78f, 0.78f, 0.80f, 1f) : new Color(1f, 1f, 1f, 0.42f),
                disabledColor = new Color(1f, 1f, 1f, 0.30f), colorMultiplier = 1f, fadeDuration = 0.08f
            };
            content.color = bright ? UiKit.Dark : UiKit.TextColor;
            // Thin dark strokes on white look washed out, so they are drawn a little heavier.
            if (content is TMP_Text text)
                text.fontStyle = bright ? FontStyles.Bold : FontStyles.Normal;
        }
    }

    // One pill-shaped row with a title, round icon buttons and one button that leaves the mode.
    public sealed class UiBar
    {
        private const float Padding = 12f, Gap = 8f, Height = 56f;
        private readonly RectTransform root;
        private readonly TMP_Text title;
        private readonly Action<string> tooltip;
        private float width = Padding;

        public UiBar(Transform parent, string name, float titleWidth, Action<string> tooltip)
        {
            this.tooltip = tooltip;
            root = UiKit.GlassPanel(parent, name, Vector2.zero, Vector2.zero, 40f).rectTransform;
            title = UiKit.Text(root, name, Vector2.zero, new Vector2(titleWidth, Height), 24f, UiKit.TextColor, strong: true);
            Place(title.rectTransform, titleWidth);
        }

        public float Width => root.sizeDelta.x;
        public bool Visible { get => root.gameObject.activeSelf; set { if (Visible != value) root.gameObject.SetActive(value); } }
        public bool Contains(Vector2 screenPoint) => RectTransformUtility.RectangleContainsScreenPoint(root, screenPoint, null);
        public string Title { set { if (title.text != value) title.text = value; } }

        public UiButton Add(Icon icon, string name, UnityAction action)
        {
            UiButton button = UiKit.Round(root, icon, name, Vector2.zero, Height, action, tooltip);
            Place((RectTransform)button.Button.transform, Height);
            return button;
        }

        public UiButton AddPill(string label, float pillWidth, UnityAction action)
        {
            UiButton button = UiKit.Pill(root, label, Vector2.zero, new Vector2(pillWidth, Height), action, true);
            Place((RectTransform)button.Button.transform, pillWidth);
            return button;
        }

        private void Place(RectTransform rect, float size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(width, 0f);
            width += size + Gap;
            root.sizeDelta = new Vector2(width - Gap + Padding, Height + 2f * Padding);
        }
    }

    // The single place for messages, tooltips and key hints. It is as large as its text.
    public sealed class UiHint
    {
        private readonly Image box;
        private readonly TMP_Text text;
        private readonly float top;

        public UiHint(Transform parent, float top)
        {
            this.top = top;
            box = UiKit.GlassPanel(parent, "Hint", Vector2.zero, Vector2.zero, 22f, false);
            text = UiKit.Text(box.transform, "", Vector2.zero, Vector2.zero, 20f, UiKit.TextColor);
            text.textWrappingMode = TextWrappingModes.NoWrap;
            box.gameObject.SetActive(false);
        }

        // An empty message hides it.
        public void Show(string message)
        {
            bool visible = !string.IsNullOrEmpty(message);
            if (box.gameObject.activeSelf != visible)
                box.gameObject.SetActive(visible);
            if (!visible || text.text == message)
                return;
            text.text = message;
            Vector2 size = text.GetPreferredValues(message) + new Vector2(40f, 20f);
            text.rectTransform.sizeDelta = size;
            box.rectTransform.sizeDelta = size;
            box.rectTransform.anchoredPosition = new Vector2(0f, top - size.y * 0.5f);
        }
    }
}
