using System.Collections.Generic;
using UnityEngine;

namespace FloorPlanVR
{
    public enum Icon
    {
        Plus, Minus, Close, Help, Above, Plan, Walls, Undo, Reset, Up, Down, Trash, Select, Multi, Move, Arrange, Fit, Top, Menu, Ruler, Info
    }

    // Simple line icons, drawn once when first needed, so the project needs no image files for them.
    internal static class UiIcons
    {
        private const int Size = 96;
        private const float Stroke = 0.095f; // half of the line width; the icon reaches from -1 to 1
        private static readonly Dictionary<Icon, Sprite> cache = new Dictionary<Icon, Sprite>();

        internal static Sprite Get(Icon icon)
        {
            if (cache.TryGetValue(icon, out Sprite sprite) && sprite != null)
                return sprite;
            List<Vector4> lines = Lines(icon);
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                var point = new Vector2((x + 0.5f) / Size * 2f - 1f, (y + 0.5f) / Size * 2f - 1f);
                float nearest = float.MaxValue;
                foreach (Vector4 line in lines)
                {
                    var from = new Vector2(line.x, line.y);
                    Vector2 along = new Vector2(line.z, line.w) - from;
                    float share = along.sqrMagnitude < 0.00001f ? 0f : Mathf.Clamp01(Vector2.Dot(point - from, along) / along.sqrMagnitude);
                    nearest = Mathf.Min(nearest, Vector2.Distance(point, from + along * share));
                }
                float alpha = Mathf.Clamp01((Stroke - nearest) * Size * 0.5f + 0.5f);
                pixels[y * Size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = icon.ToString(), wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            sprite = Sprite.Create(texture, new Rect(0f, 0f, Size, Size), Vector2.one * 0.5f);
            cache[icon] = sprite;
            return sprite;
        }

        private static List<Vector4> Lines(Icon icon)
        {
            var lines = new List<Vector4>();
            switch (icon)
            {
                case Icon.Plus: Line(-0.6f, 0f, 0.6f, 0f); Line(0f, -0.6f, 0f, 0.6f); break;
                case Icon.Minus: Line(-0.6f, 0f, 0.6f, 0f); break;
                case Icon.Ruler:
                    Box(-0.72f, -0.36f, 0.72f, 0.36f);
                    for (int i = 0; i < 5; i++) Line(-0.48f + i * 0.24f, 0.36f, -0.48f + i * 0.24f, i % 2 == 0 ? -0.08f : 0.10f);
                    break;
                case Icon.Info:
                    Arc(0f, 0f, 0.65f, 0f, 360f);
                    Line(0f, 0.08f, 0f, -0.32f);
                    Line(0f, 0.30f, 0f, 0.36f);
                    break;
                case Icon.Close: Line(-0.48f, -0.48f, 0.48f, 0.48f); Line(-0.48f, 0.48f, 0.48f, -0.48f); break;
                case Icon.Help:
                    Arc(0f, 0.30f, 0.34f, -50f, 180f);
                    Line(0.22f, 0.04f, 0f, -0.16f);
                    Line(0f, -0.16f, 0f, -0.30f);
                    Line(0f, -0.64f, 0f, -0.64f);
                    break;
                case Icon.Above:
                    Arc(0f, -0.52f, 0.92f, 34f, 146f);
                    Arc(0f, 0.52f, 0.92f, 214f, 326f);
                    Arc(0f, 0f, 0.20f, 0f, 360f);
                    break;
                case Icon.Plan:
                    Box(-0.64f, -0.64f, 0.64f, 0.64f);
                    Line(-0.64f, 0.06f, -0.10f, 0.06f);
                    Line(0.16f, 0.64f, 0.16f, 0.06f);
                    Line(0.16f, -0.30f, 0.64f, -0.30f);
                    break;
                case Icon.Walls:
                    Box(-0.66f, -0.54f, 0.66f, 0.54f);
                    Line(-0.66f, 0.18f, 0.66f, 0.18f);
                    Line(-0.66f, -0.18f, 0.66f, -0.18f);
                    Line(0f, 0.18f, 0f, 0.54f);
                    Line(-0.33f, -0.18f, -0.33f, 0.18f);
                    Line(0.33f, -0.18f, 0.33f, 0.18f);
                    Line(0f, -0.54f, 0f, -0.18f);
                    break;
                case Icon.Undo:
                    Line(-0.58f, 0.22f, 0.20f, 0.22f);
                    Arc(0.20f, -0.14f, 0.36f, -90f, 90f);
                    Line(0.20f, -0.50f, -0.20f, -0.50f);
                    Line(-0.58f, 0.22f, -0.28f, 0.52f);
                    Line(-0.58f, 0.22f, -0.28f, -0.08f);
                    break;
                case Icon.Reset:
                    Arc(0f, -0.04f, 0.56f, 50f, 350f);
                    Line(0.36f, 0.39f, 0.40f, 0.76f);
                    Line(0.36f, 0.39f, 0f, 0.36f);
                    break;
                case Icon.Up: Line(0f, -0.56f, 0f, 0.56f); Line(0f, 0.56f, -0.38f, 0.18f); Line(0f, 0.56f, 0.38f, 0.18f); break;
                case Icon.Down: Line(0f, -0.56f, 0f, 0.56f); Line(0f, -0.56f, -0.38f, -0.18f); Line(0f, -0.56f, 0.38f, -0.18f); break;
                case Icon.Trash:
                    Line(-0.56f, 0.40f, 0.56f, 0.40f);
                    Line(-0.18f, 0.62f, 0.18f, 0.62f);
                    Line(-0.42f, 0.40f, -0.34f, -0.62f);
                    Line(0.42f, 0.40f, 0.34f, -0.62f);
                    Line(-0.34f, -0.62f, 0.34f, -0.62f);
                    break;
                case Icon.Select:
                    Line(-0.42f, 0.60f, -0.42f, -0.46f);
                    Line(-0.42f, 0.60f, 0.46f, -0.08f);
                    Line(-0.42f, -0.46f, -0.10f, -0.14f);
                    Line(-0.10f, -0.14f, 0.46f, -0.08f);
                    break;
                case Icon.Multi:
                    Box(-0.62f, -0.18f, 0.18f, 0.62f);
                    Line(-0.18f, -0.46f, -0.18f, -0.62f);
                    Line(-0.18f, -0.62f, 0.62f, -0.62f);
                    Line(0.62f, -0.62f, 0.62f, 0.18f);
                    Line(0.62f, 0.18f, 0.46f, 0.18f);
                    break;
                case Icon.Move:
                    Line(-0.66f, 0f, 0.66f, 0f);
                    Line(0f, -0.66f, 0f, 0.66f);
                    foreach (Vector2 tip in new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right })
                    {
                        Vector2 side = new Vector2(-tip.y, tip.x) * 0.18f, back = tip * 0.48f;
                        Line(tip.x * 0.66f, tip.y * 0.66f, back.x + side.x, back.y + side.y);
                        Line(tip.x * 0.66f, tip.y * 0.66f, back.x - side.x, back.y - side.y);
                    }
                    break;
                case Icon.Arrange:
                    Box(-0.60f, 0.12f, -0.12f, 0.60f);
                    Box(0.12f, 0.12f, 0.60f, 0.60f);
                    Box(-0.60f, -0.60f, -0.12f, -0.12f);
                    Box(0.12f, -0.60f, 0.60f, -0.12f);
                    break;
                case Icon.Fit:
                    foreach (float x in new[] { -1f, 1f })
                    foreach (float y in new[] { -1f, 1f })
                    {
                        Line(x * 0.58f, y * 0.58f, x * 0.22f, y * 0.58f);
                        Line(x * 0.58f, y * 0.58f, x * 0.58f, y * 0.22f);
                    }
                    break;
                case Icon.Top:
                    Box(-0.62f, -0.62f, 0.62f, 0.10f);
                    Line(0f, 0.72f, 0f, -0.28f);
                    Line(0f, -0.28f, -0.24f, -0.04f);
                    Line(0f, -0.28f, 0.24f, -0.04f);
                    break;
                case Icon.Menu: Line(-0.56f, 0.36f, 0.56f, 0.36f); Line(-0.56f, 0f, 0.56f, 0f); Line(-0.56f, -0.36f, 0.56f, -0.36f); break;
            }
            return lines;

            void Line(float x0, float y0, float x1, float y1) => lines.Add(new Vector4(x0, y0, x1, y1));
            void Box(float x0, float y0, float x1, float y1)
            {
                Line(x0, y0, x1, y0);
                Line(x1, y0, x1, y1);
                Line(x1, y1, x0, y1);
                Line(x0, y1, x0, y0);
            }
            void Arc(float x, float y, float radius, float from, float to)
            {
                int steps = Mathf.CeilToInt((to - from) / 12f);
                for (int i = 0; i < steps; i++)
                {
                    float a = Mathf.Lerp(from, to, i / (float)steps) * Mathf.Deg2Rad, b = Mathf.Lerp(from, to, (i + 1f) / steps) * Mathf.Deg2Rad;
                    Line(x + Mathf.Cos(a) * radius, y + Mathf.Sin(a) * radius, x + Mathf.Cos(b) * radius, y + Mathf.Sin(b) * radius);
                }
            }
        }
    }
}
