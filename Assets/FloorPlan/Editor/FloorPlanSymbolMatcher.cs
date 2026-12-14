using System;
using System.Collections.Generic;
using UnityEngine;

namespace FloorPlanVR
{
    // Finds every copy of one marked symbol (for example a chair) on a plan, in all four quarter-turn orientations.
    // CAD plans reuse the same block for every chair or table, so one marked example is enough to find the rest.
    internal static class FloorPlanSymbolMatcher
    {
        internal struct Match
        {
            public int X, Y, Width, Height; // area in plan pixels, y counted from the bottom like the texture
            public int Turns;               // clockwise quarter turns compared with the marked example
            public float Score;
        }

        // example: x, y (bottom-left) and size in plan pixels. occupied: areas that already hold furniture.
        internal static List<Match> FindSimilar(Color32[] pixels, int width, int height, int exampleX, int exampleY,
            int exampleWidth, int exampleHeight, float metersPerPixel, IReadOnlyList<(int x, int y, int w, int h)> occupied)
        {
            var result = new List<Match>();
            if (exampleWidth < 4 || exampleHeight < 4 || pixels.Length != width * height)
                return result;

            // Work at about one centimetre per pixel: fast enough, and fine lines still survive.
            int shrink = Mathf.Max(1, Mathf.RoundToInt(0.01f / metersPerPixel));
            int sw = (width + shrink - 1) / shrink, sh = (height + shrink - 1) / shrink;
            var ink = new bool[sw * sh];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                Color32 p = pixels[y * width + x];
                if (p.a > 127 && (p.r * 3 + p.g * 6 + p.b) / 10 < 165)
                    ink[(y / shrink) * sw + x / shrink] = true;
            }

            var near = new bool[ink.Length]; // ink grown by one pixel so small drawing differences still match
            for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
            {
                if (!ink[y * sw + x])
                    continue;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < sw && ny < sh)
                        near[ny * sw + nx] = true;
                }
            }

            // Integral image of the ink, to count ink inside any window quickly.
            var sum = new int[(sw + 1) * (sh + 1)];
            for (int y = 0; y < sh; y++)
            {
                int row = 0;
                for (int x = 0; x < sw; x++)
                {
                    row += ink[y * sw + x] ? 1 : 0;
                    sum[(y + 1) * (sw + 1) + x + 1] = sum[y * (sw + 1) + x + 1] + row;
                }
            }
            int Count(int x0, int y0, int w, int h) =>
                sum[(y0 + h) * (sw + 1) + x0 + w] - sum[y0 * (sw + 1) + x0 + w] - sum[(y0 + h) * (sw + 1) + x0] + sum[y0 * (sw + 1) + x0];

            int ex = exampleX / shrink, ey = exampleY / shrink;
            int ew = Mathf.Max(3, Mathf.RoundToInt((float)exampleWidth / shrink)), eh = Mathf.Max(3, Mathf.RoundToInt((float)exampleHeight / shrink));
            ex = Mathf.Clamp(ex, 0, sw - ew);
            ey = Mathf.Clamp(ey, 0, sh - eh);
            var basePoints = new List<(int x, int y)>();
            for (int y = 0; y < eh; y++)
            for (int x = 0; x < ew; x++)
                if (ink[(ey + y) * sw + ex + x])
                    basePoints.Add((x, y));
            if (basePoints.Count < 12)
                return result;
            int inkCount = basePoints.Count;

            var candidates = new List<Match>();
            var points = basePoints;
            int pw = ew, ph = eh;
            for (int turn = 0; turn < 4; turn++)
            {
                if (turn > 0)
                {
                    // One more clockwise quarter turn: (x, y) becomes (y, width - 1 - x) and the size swaps.
                    var turned = new List<(int x, int y)>(points.Count);
                    foreach (var (px, py) in points)
                        turned.Add((py, pw - 1 - px));
                    points = turned;
                    (pw, ph) = (ph, pw);
                }
                if (pw >= sw || ph >= sh)
                    continue;

                // A few spread-out ink points reject most positions at once; all of them confirm the rest.
                var probe = new List<(int x, int y)>();
                int stride = Mathf.Max(1, points.Count / 14);
                for (int i = 0; i < points.Count; i += stride)
                    probe.Add(points[i]);
                var full = new List<(int x, int y)>();
                int fullStride = Mathf.Max(1, points.Count / 240);
                for (int i = 0; i < points.Count; i += fullStride)
                    full.Add(points[i]);

                for (int y = 0; y + ph <= sh; y++)
                for (int x = 0; x + pw <= sw; x++)
                {
                    int needed = probe.Count - probe.Count / 6;
                    int hit = 0;
                    int miss = 0;
                    foreach (var (px, py) in probe)
                    {
                        if (near[(y + py) * sw + x + px])
                            hit++;
                        else if (++miss > probe.Count - needed)
                            break;
                    }
                    if (hit < needed)
                        continue;

                    int windowInk = Count(x, y, pw, ph);
                    float ratio = windowInk / (float)inkCount;
                    if (ratio < 0.6f || ratio > 1.7f)
                        continue;
                    int all = 0;
                    foreach (var (px, py) in full)
                        if (near[(y + py) * sw + x + px])
                            all++;
                    float coverage = all / (float)full.Count;
                    if (coverage < 0.88f)
                        continue;
                    candidates.Add(new Match
                    {
                        X = x * shrink, Y = y * shrink, Width = pw * shrink, Height = ph * shrink, Turns = turn,
                        Score = coverage - 0.25f * Mathf.Abs(ratio - 1f)
                    });
                }
            }

            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
            foreach (Match candidate in candidates)
            {
                bool overlaps = false;
                foreach (Match accepted in result)
                    overlaps |= Overlap(candidate.X, candidate.Y, candidate.Width, candidate.Height, accepted.X, accepted.Y, accepted.Width, accepted.Height) > 0.3f;
                foreach (var (ox, oy, ow, oh) in occupied)
                    overlaps |= Overlap(candidate.X, candidate.Y, candidate.Width, candidate.Height, ox, oy, ow, oh) > 0.4f;
                if (!overlaps)
                    result.Add(candidate);
            }
            return result;
        }

        // Share of the smaller rectangle that lies inside the other one.
        private static float Overlap(int ax, int ay, int aw, int ah, int bx, int by, int bw, int bh)
        {
            int width = Math.Min(ax + aw, bx + bw) - Math.Max(ax, bx);
            int height = Math.Min(ay + ah, by + bh) - Math.Max(ay, by);
            if (width <= 0 || height <= 0)
                return 0f;
            return width * (float)height / Math.Min(aw * ah, bw * bh);
        }
    }
}
