using System;
using System.Collections.Generic;
using UnityEngine;

namespace FloorPlanVR
{
    public static class RasterWallDetector
    {
        // The first version assumes a light background and horizontal or vertical walls.
        public static List<WallSegment> Detect(
            Color32[] pixels, int width, int height, float metersPerPixel)
        {
            int minimumLength = Math.Max(8, Mathf.CeilToInt(0.65f / metersPerPixel));
            int minimumThickness = Math.Max(2, Mathf.CeilToInt(0.08f / metersPerPixel));
            int maximumThickness = Mathf.FloorToInt(0.75f / metersPerPixel);
            int endpointTolerance = Mathf.Clamp(Mathf.RoundToInt(0.06f / metersPerPixel), 1, 3);
            int minimumReturn = Math.Max(minimumThickness * 2, Mathf.CeilToInt(0.25f / metersPerPixel));

            var result = new List<WallSegment>();
            if (maximumThickness < minimumThickness)
                return result;

            var dark = new bool[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 pixel = pixels[i];
                int brightness = (pixel.r * 3 + pixel.g * 6 + pixel.b) / 10;
                dark[i] = pixel.a > 127 && brightness < 145;
            }

            // Thin annotation strokes must not extend or split the runs of filled walls.
            var solid = (bool[])dark.Clone();
            RemoveThinRuns(solid, true);
            RemoveThinRuns(solid, false);
            var shortReturns = new List<WallSegment>();
            AppendWalls(false, solid, outlined: false);
            AppendWalls(true, solid, outlined: false);
            int longWallCount = result.Count;
            foreach (WallSegment wall in shortReturns)
            {
                for (int i = 0; i < longWallCount; i++)
                {
                    if (!TouchesPerpendicular(wall, result[i]))
                        continue;
                    result.Add(wall);
                    break;
                }
            }

            // In outline-only drawings, capped lines are the available wall evidence.
            if (result.Count == 0)
            {
                AppendWalls(false, dark, outlined: true);
                AppendWalls(true, dark, outlined: true);
            }
            return result;

            void RemoveThinRuns(bool[] mask, bool vertical)
            {
                int span = vertical ? height : width;
                int depth = vertical ? width : height;
                int step = vertical ? width : 1;
                for (int row = 0; row < depth; row++)
                {
                    int rowStart = vertical ? row : row * width;
                    int x = 0;
                    while (x < span)
                    {
                        while (x < span && !mask[rowStart + x * step])
                            x++;
                        int first = x;
                        while (x < span && mask[rowStart + x * step])
                            x++;
                        if (x - first < minimumThickness)
                        {
                            for (int at = first; at < x; at++)
                                mask[rowStart + at * step] = false;
                        }
                    }
                }
            }

            bool TouchesPerpendicular(WallSegment candidate, WallSegment wall)
            {
                bool horizontal = candidate.Start.y == candidate.End.y;
                if (horizontal == (wall.Start.y == wall.End.y))
                    return false;
                float axis = horizontal ? wall.Start.x : wall.Start.y;
                float first = horizontal ? candidate.Start.x : candidate.Start.y;
                float last = horizontal ? candidate.End.x : candidate.End.y;
                float center = horizontal ? candidate.Start.y : candidate.Start.x;
                float wallFirst = horizontal ? wall.Start.y : wall.Start.x;
                float wallLast = horizontal ? wall.End.y : wall.End.x;
                float tolerance = endpointTolerance * metersPerPixel;
                return Math.Min(Math.Abs(first - axis), Math.Abs(last - axis)) <= wall.Thickness / 2f + tolerance &&
                       center >= wallFirst - candidate.Thickness / 2f - tolerance &&
                       center <= wallLast + candidate.Thickness / 2f + tolerance;
            }

            void AppendWalls(bool vertical, bool[] mask, bool outlined)
            {
                int span = vertical ? height : width;
                int depth = vertical ? width : height;
                var bands = new List<Band>();
                var previous = new List<Band>();
                var current = new List<Band>();

                for (int row = 0; row < depth; row++)
                {
                    int x = 0;
                    while (x < span)
                    {
                        while (x < span && !IsDark(mask, x, row, vertical))
                            x++;
                        int start = x;
                        while (x < span && IsDark(mask, x, row, vertical))
                            x++;
                        if (x - start < (outlined ? minimumLength : minimumReturn))
                            continue;

                        Band match = null;
                        foreach (Band band in previous)
                        {
                            if (band.LastRow != row - 1 ||
                                Math.Abs(band.Start - start) > endpointTolerance ||
                                Math.Abs(band.End - x) > endpointTolerance)
                                continue;
                            match = band;
                            break;
                        }

                        if (match == null)
                        {
                            match = new Band(start, x, row);
                            bands.Add(match);
                        }
                        match.LastRow = row;
                        current.Add(match);
                    }

                    (previous, current) = (current, previous);
                    current.Clear();
                }

                if (!outlined)
                {
                    foreach (Band band in bands)
                    {
                        if (band.Thickness >= minimumThickness && band.Thickness <= maximumThickness &&
                            band.End - band.Start >= 2 * band.Thickness)
                            Emit(band, band.LastRow, vertical, band.End - band.Start < minimumLength ? shortReturns : result);
                    }
                    return;
                }

                // An outlined wall needs two thin parallel lines and dark caps at both ends.
                // Without the caps, parallel dimension lines would look like walls.
                int thinLimit = Math.Max(1, Mathf.FloorToInt(0.035f / metersPerPixel));
                for (int i = 0; i < bands.Count; i++)
                {
                    Band first = bands[i];
                    if (first.Paired || first.Thickness > thinLimit ||
                        first.Thickness >= minimumThickness)
                        continue;

                    for (int j = i + 1; j < bands.Count; j++)
                    {
                        Band second = bands[j];
                        if (second.FirstRow - first.FirstRow >= maximumThickness)
                            break;
                        int thickness = second.LastRow - first.FirstRow + 1;
                        if (second.Paired || second.Thickness > thinLimit ||
                            second.Thickness >= minimumThickness ||
                            second.FirstRow <= first.LastRow + 1 ||
                            thickness < minimumThickness || thickness > maximumThickness ||
                            Math.Abs(second.Start - first.Start) > endpointTolerance ||
                            Math.Abs(second.End - first.End) > endpointTolerance)
                            continue;

                        if (!HasCap(first.Start, first.LastRow, second.FirstRow, span, vertical) ||
                            !HasCap(first.End - 1, first.LastRow, second.FirstRow, span, vertical))
                            continue;

                        Emit(first, second.LastRow, vertical, result);
                        first.Paired = true;
                        second.Paired = true;
                        break;
                    }
                }
            }

            bool IsDark(bool[] mask, int along, int across, bool vertical)
            {
                return vertical ? mask[along * width + across] : mask[across * width + along];
            }

            bool HasCap(int edge, int firstRow, int lastRow, int span, bool vertical)
            {
                for (int x = Math.Max(0, edge - endpointTolerance);
                     x <= Math.Min(span - 1, edge + endpointTolerance); x++)
                {
                    int hits = 0;
                    for (int row = firstRow; row <= lastRow; row++)
                    {
                        if (IsDark(dark, x, row, vertical))
                            hits++;
                    }
                    if (hits * 5 >= (lastRow - firstRow + 1) * 4)
                        return true;
                }
                return false;
            }

            void Emit(Band band, int lastRow, bool vertical, List<WallSegment> destination)
            {
                float center = (band.FirstRow + lastRow) / 2f;
                float thickness = (lastRow - band.FirstRow + 1) * metersPerPixel;
                float start = band.Start - 0.5f;
                float end = band.End - 0.5f;
                Vector2 first = vertical ? new Vector2(center, start) : new Vector2(start, center);
                Vector2 second = vertical ? new Vector2(center, end) : new Vector2(end, center);
                destination.Add(new WallSegment(first * metersPerPixel, second * metersPerPixel, thickness));
            }
        }

        private sealed class Band
        {
            public readonly int Start;
            public readonly int End;
            public readonly int FirstRow;
            public int LastRow;
            public bool Paired;
            public int Thickness => LastRow - FirstRow + 1;

            public Band(int start, int end, int row)
            {
                Start = start;
                End = end;
                FirstRow = row;
                LastRow = row;
            }
        }
    }
}
