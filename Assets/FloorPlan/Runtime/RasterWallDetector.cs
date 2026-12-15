using System;
using System.Collections.Generic;
using UnityEngine;

namespace FloorPlanVR
{
    public static class RasterWallDetector
    {
        // Detect wall bands on a light background with horizontal and vertical walls.
        public static List<WallSegment> Detect(
            Color32[] pixels, int width, int height, float metersPerPixel)
        {
            int minimumLength = Math.Max(8, Mathf.CeilToInt(0.65f / metersPerPixel));
            int minimumThickness = Math.Max(2, Mathf.CeilToInt(0.08f / metersPerPixel));
            int maximumThickness = Mathf.FloorToInt(0.75f / metersPerPixel);
            int endpointTolerance = Mathf.Clamp(Mathf.RoundToInt(0.06f / metersPerPixel), 1, 3);
            int roundedSlack = Math.Max(endpointTolerance, Mathf.CeilToInt(0.045f / metersPerPixel));
            int minimumReturn = Math.Max(minimumThickness * 2, Mathf.CeilToInt(0.25f / metersPerPixel));

            var result = new List<WallSegment>();
            if (maximumThickness < minimumThickness)
                return result;

            int darknessThreshold = FindInkThreshold(pixels);
            var dark = new bool[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 pixel = pixels[i];
                dark[i] = pixel.a > 127 && Brightness(pixel) < darknessThreshold;
            }

            // Thin annotation strokes must not extend or split the runs of filled walls.
            var solid = (bool[])dark.Clone();
            RemoveThinRuns(solid, true);
            RemoveThinRuns(solid, false);
            var shortReturns = new List<WallSegment>();
            var outlinedWalls = new List<WallSegment>();
            var glazedWalls = new List<WallSegment>();
            var columns = new List<WallSegment>();
            AppendWalls(false, solid, outlined: false);
            AppendWalls(true, solid, outlined: false);
            JoinInterruptedWalls();
            int longWallCount = result.Count;
            foreach (WallSegment wall in shortReturns)
            {
                bool connected = false;
                for (int i = 0; i < longWallCount; i++)
                {
                    // Either its end meets a wall, or a wall ends at its side.
                    if (!TouchesPerpendicular(wall, result[i]) && !TouchesPerpendicular(result[i], wall))
                        continue;
                    connected = true;
                    break;
                }
                if (connected || SitsBetweenOpenings(wall))
                    result.Add(wall);
            }

            AppendWalls(false, dark, outlined: true);
            AppendWalls(true, dark, outlined: true);
            if (result.Count == 0)
                return outlinedWalls;

            // A capped rectangle in a mixed drawing is also a common furniture symbol.
            // Recover outlined walls when their ends meet the already detected structure.
            int filledCount = result.Count;
            foreach (WallSegment outline in outlinedWalls)
            {
                for (int i = 0; i < filledCount; i++)
                {
                    if (!TouchesPerpendicular(outline, result[i]))
                        continue;
                    result.Add(outline);
                    break;
                }
            }
            foreach (WallSegment glazed in glazedWalls)
            {
                // The solid pieces between the windows were found as separate walls before.
                result.RemoveAll(wall => IsPartOf(wall, glazed));
                result.Add(glazed);
            }
            AppendDiagonalWalls();
            AppendColumns();
            return result;

            bool IsPartOf(WallSegment wall, WallSegment whole)
            {
                bool vertical = whole.Start.x == whole.End.x;
                if (vertical != (wall.Start.x == wall.End.x))
                    return false;
                float first = vertical ? wall.Start.y : wall.Start.x, last = vertical ? wall.End.y : wall.End.x;
                float wholeFirst = vertical ? whole.Start.y : whole.Start.x, wholeLast = vertical ? whole.End.y : whole.End.x;
                float apart = vertical ? wall.Start.x - whole.Start.x : wall.Start.y - whole.Start.y;
                return Math.Abs(apart) <= whole.Thickness * 0.4f && first >= wholeFirst - 0.05f && last <= wholeLast + 0.05f;
            }

            // Filled squares that stand free inside the building. Outside of it they are part of the title or a symbol.
            void AppendColumns()
            {
                float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
                foreach (WallSegment wall in result)
                {
                    left = Math.Min(left, wall.Start.x);
                    right = Math.Max(right, wall.End.x);
                    bottom = Math.Min(bottom, wall.Start.y);
                    top = Math.Max(top, wall.End.y);
                }
                foreach (WallSegment column in columns)
                    if (column.Start.x > left && column.End.x < right && column.Start.y > bottom && column.Start.y < top)
                        result.Add(column);
            }

            // Thick straight strokes that are not horizontal or vertical: whatever is left of the filled ink after the
            // axis-aligned walls are cut away, grouped into connected pieces that are long, thin and straight.
            void AppendDiagonalWalls()
            {
                var rest = (bool[])solid.Clone();
                int margin = 2;
                foreach (WallSegment wall in result)
                {
                    int x0 = Mathf.FloorToInt((Math.Min(wall.Start.x, wall.End.x) - wall.Thickness / 2f) / metersPerPixel) - margin;
                    int x1 = Mathf.CeilToInt((Math.Max(wall.Start.x, wall.End.x) + wall.Thickness / 2f) / metersPerPixel) + margin;
                    int y0 = Mathf.FloorToInt((Math.Min(wall.Start.y, wall.End.y) - wall.Thickness / 2f) / metersPerPixel) - margin;
                    int y1 = Mathf.CeilToInt((Math.Max(wall.Start.y, wall.End.y) + wall.Thickness / 2f) / metersPerPixel) + margin;
                    for (int y = Math.Max(0, y0); y <= Math.Min(height - 1, y1); y++)
                    for (int x = Math.Max(0, x0); x <= Math.Min(width - 1, x1); x++)
                        rest[y * width + x] = false;
                }

                var stack = new Stack<int>();
                var members = new List<int>();
                int minimumDiagonal = Math.Max(minimumLength, Mathf.CeilToInt(0.8f / metersPerPixel));
                for (int seed = 0; seed < rest.Length; seed++)
                {
                    if (!rest[seed])
                        continue;
                    members.Clear();
                    rest[seed] = false;
                    stack.Push(seed);
                    while (stack.Count > 0)
                    {
                        int at = stack.Pop();
                        members.Add(at);
                        int ax = at % width;
                        int ay = at / width;
                        for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = ax + dx;
                            int ny = ay + dy;
                            if (nx < 0 || ny < 0 || nx >= width || ny >= height)
                                continue;
                            int next = ny * width + nx;
                            if (!rest[next])
                                continue;
                            rest[next] = false;
                            stack.Push(next);
                        }
                    }
                    if (members.Count >= minimumDiagonal * minimumThickness)
                        TryEmitDiagonal(members);
                }
            }

            void TryEmitDiagonal(List<int> members)
            {
                double meanX = 0, meanY = 0;
                foreach (int at in members)
                {
                    meanX += at % width;
                    meanY += at / width;
                }
                meanX /= members.Count;
                meanY /= members.Count;
                double sxx = 0, syy = 0, sxy = 0;
                foreach (int at in members)
                {
                    double dx = at % width - meanX;
                    double dy = at / width - meanY;
                    sxx += dx * dx;
                    syy += dy * dy;
                    sxy += dx * dy;
                }
                double angle = 0.5 * Math.Atan2(2 * sxy, sxx - syy);
                double ux = Math.Cos(angle), uy = Math.Sin(angle);
                double low = double.MaxValue, high = double.MinValue, sideLow = double.MaxValue, sideHigh = double.MinValue;
                foreach (int at in members)
                {
                    double dx = at % width - meanX;
                    double dy = at / width - meanY;
                    double along = dx * ux + dy * uy;
                    double side = -dx * uy + dy * ux;
                    low = Math.Min(low, along);
                    high = Math.Max(high, along);
                    sideLow = Math.Min(sideLow, side);
                    sideHigh = Math.Max(sideHigh, side);
                }
                double length = high - low + 1;
                double thickness = members.Count / length;
                double degrees = Math.Abs(angle * 180 / Math.PI) % 90;
                if (length < minimumLength || thickness < minimumThickness || thickness > maximumThickness ||
                    length < thickness * 4 || sideHigh - sideLow + 1 > thickness * 1.4 + 3 ||
                    degrees < 3 || degrees > 87)
                    return;

                var start = new Vector2((float)(meanX + ux * (low - 0.5)), (float)(meanY + uy * (low - 0.5)));
                var end = new Vector2((float)(meanX + ux * (high + 0.5)), (float)(meanY + uy * (high + 0.5)));
                result.Add(new WallSegment(start * metersPerPixel, end * metersPerPixel, (float)thickness * metersPerPixel));
            }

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

            bool SitsBetweenOpenings(WallSegment candidate)
            {
                bool vertical = candidate.Start.x == candidate.End.x;
                float tolerance = Mathf.Max(0.025f, endpointTolerance * metersPerPixel);
                bool before = false;
                bool after = false;
                for (int i = 0; i < longWallCount; i++)
                {
                    WallSegment wall = result[i];
                    if (vertical != (wall.Start.x == wall.End.x) ||
                        Math.Abs(Cross(candidate.Start) - Cross(wall.Start)) > tolerance ||
                        Math.Abs(wall.Thickness - candidate.Thickness) > tolerance)
                        continue;
                    before |= IsOpening(Along(candidate.Start) - Along(wall.End));
                    after |= IsOpening(Along(wall.Start) - Along(candidate.End));
                    if (before && after)
                        return true;
                }
                return false;

                float Cross(Vector2 point) => vertical ? point.x : point.y;
                float Along(Vector2 point) => vertical ? point.y : point.x;
                bool IsOpening(float gap) => gap >= 0.55f && gap <= 1.85f;
            }

            void JoinInterruptedWalls()
            {
                // An annotation that reaches a wall edge can split its solid band while the underlying wall ink remains.
                const float maximumGap = 0.15f;
                float tolerance = endpointTolerance * metersPerPixel;
                for (int i = 0; i < result.Count; i++)
                {
                    for (int j = i + 1; j < result.Count; j++)
                    {
                        WallSegment a = result[i];
                        WallSegment b = result[j];
                        bool vertical = a.Start.x == a.End.x;
                        if (vertical != (b.Start.x == b.End.x) || Math.Abs(a.Thickness - b.Thickness) > tolerance)
                            continue;
                        if (Along(a.Start) > Along(b.Start))
                            (a, b) = (b, a);

                        float gap = Along(b.Start) - Along(a.End);
                        float center = Cross(a.Start);
                        if (gap <= 0f || gap > maximumGap || Math.Abs(center - Cross(b.Start)) > tolerance)
                            continue;

                        float thickness = Math.Min(a.Thickness, b.Thickness);
                        int first = Mathf.CeilToInt(Along(a.End) / metersPerPixel);
                        int end = Mathf.CeilToInt(Along(b.Start) / metersPerPixel);
                        int left = Mathf.CeilToInt((center - thickness * 0.32f) / metersPerPixel);
                        int right = Mathf.FloorToInt((center + thickness * 0.32f) / metersPerPixel);
                        if (first >= end || left > right)
                            continue;
                        int supported = 0;
                        for (int p = first; p < end; p++)
                        {
                            int ink = 0;
                            for (int r = left; r <= right; r++)
                                if (IsDark(dark, p, r, vertical))
                                    ink++;
                            if (ink * 4 >= (right - left + 1) * 3)
                                supported++;
                        }

                        if (supported * 5 < (end - first) * 4)
                            continue;
                        Vector2 mergedEnd = vertical ? new Vector2(center, b.End.y) : new Vector2(b.End.x, center);
                        result[i] = new WallSegment(a.Start, mergedEnd, thickness);
                        result.RemoveAt(j);
                        j = i;

                        float Along(Vector2 point) => vertical ? point.y : point.x;
                        float Cross(Vector2 point) => vertical ? point.x : point.y;
                    }
                }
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
                        if (x - start < minimumReturn)
                            continue;

                        Band match = null;
                        foreach (Band band in previous)
                        {
                            // Filled walls may end in a rounded corner: the run then grows or shrinks a few pixels per row.
                            int slack = outlined ? endpointTolerance : roundedSlack;
                            if (band.LastRow != row - 1 ||
                                Math.Abs(band.LastStart - start) > slack ||
                                Math.Abs(band.LastEnd - x) > slack)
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
                        match.LastStart = start;
                        match.LastEnd = x;
                        match.MinStart = Math.Min(match.MinStart, start);
                        match.MaxEnd = Math.Max(match.MaxEnd, x);
                        current.Add(match);
                    }

                    (previous, current) = (current, previous);
                    current.Clear();
                }

                if (!outlined)
                {
                    foreach (Band band in bands)
                    {
                        if (!vertical && IsFreeSquare(band))
                            Emit(band.MinStart, band.MaxEnd, band.FirstRow, band.LastRow, vertical, columns);
                        int length = band.MaxEnd - band.MinStart;
                        // The pier beside a door can be almost as short as the wall is thick.
                        if (band.Thickness >= minimumThickness && band.Thickness <= maximumThickness &&
                            length * 2 >= band.Thickness * (length < minimumLength ? 3 : 4))
                            Emit(band.MinStart, band.MaxEnd, band.FirstRow, band.LastRow, vertical,
                                length < minimumLength ? shortReturns : result);
                    }
                    return;
                }

                // An outlined wall needs two thin parallel lines and dark caps at both ends.
                // Without the caps, parallel dimension lines would look like walls.
                // Thin-line rectangles thicker than a real wall are room-name boxes and furniture, not walls.
                int maximumOutlined = Math.Min(maximumThickness, Mathf.CeilToInt(0.3f / metersPerPixel));
                int thinLimit = Math.Max(1, Mathf.FloorToInt(0.035f / metersPerPixel));
                FindGlazedWalls(bands, thinLimit, vertical);
                for (int i = 0; i < bands.Count; i++)
                {
                    Band first = bands[i];
                    if (first.Paired || first.Thickness > thinLimit ||
                        first.Thickness >= minimumThickness || (result.Count == 0 && first.End - first.Start < minimumLength))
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
                            thickness < minimumThickness || thickness > maximumOutlined ||
                            Math.Min(first.End, second.End) - Math.Max(first.Start, second.Start) < (result.Count == 0 ? 4 : 3) * thickness ||
                            Math.Abs(second.Start - first.Start) > thickness + endpointTolerance ||
                            Math.Abs(second.End - first.End) > thickness + endpointTolerance)
                            continue;

                        int start = Math.Min(first.Start, second.Start);
                        int end = Math.Max(first.End, second.End);
                        if (!HasCap(start, first.LastRow, second.FirstRow, span, vertical) ||
                            !HasCap(end - 1, first.LastRow, second.FirstRow, span, vertical) ||
                            !HasLightInterior(first, second, vertical))
                            continue;

                        Emit(start, end, first.FirstRow, second.LastRow, vertical, outlinedWalls);
                        first.Paired = true;
                        second.Paired = true;
                        break;
                    }
                }
            }

            bool IsFreeSquare(Band band)
            {
                int length = band.MaxEnd - band.MinStart, thickness = band.Thickness;
                int smallest = Mathf.CeilToInt(0.2f / metersPerPixel), largest = Mathf.FloorToInt(0.9f / metersPerPixel);
                if (Math.Min(length, thickness) < smallest || Math.Max(length, thickness) > largest || Math.Max(length, thickness) > 1.6f * Math.Min(length, thickness))
                    return false;
                const int away = 4;
                int ink = 0, around = 0;
                for (int x = band.MinStart - away; x < band.MaxEnd + away; x++)
                {
                    Look(x, band.FirstRow - away);
                    Look(x, band.LastRow + away);
                }
                for (int y = band.FirstRow - away; y <= band.LastRow + away; y++)
                {
                    Look(band.MinStart - away, y);
                    Look(band.MaxEnd - 1 + away, y);
                }
                return ink * 20 <= around;

                void Look(int x, int y)
                {
                    around++;
                    if (x >= 0 && y >= 0 && x < width && y < height && dark[y * width + x])
                        ink++;
                }
            }

            // A glass front is drawn as three evenly spaced thin lines between solid piers, often too short to be found as walls.
            // The lines run on into the piers, so the three of them together cover the whole wall.
            void FindGlazedWalls(List<Band> bands, int thinLimit, bool vertical)
            {
                int widest = Mathf.CeilToInt(0.3f / metersPerPixel), shortest = Mathf.CeilToInt(1f / metersPerPixel);
                int slack = Mathf.CeilToInt(0.1f / metersPerPixel);
                for (int i = 0; i < bands.Count; i++)
                for (int j = i + 1; j < bands.Count && bands[j].FirstRow - bands[i].FirstRow < widest; j++)
                for (int k = j + 1; k < bands.Count && bands[k].FirstRow - bands[i].FirstRow < widest; k++)
                {
                    Band first = bands[i], middle = bands[j], last = bands[k];
                    if (first.Paired || middle.Paired || last.Paired || !Matches(first, middle) || !Matches(first, last) ||
                        first.End - first.Start < shortest || last.LastRow - first.FirstRow + 1 < minimumThickness)
                        continue;
                    int gap = middle.FirstRow - first.LastRow, other = last.FirstRow - middle.LastRow;
                    if (gap < 3 || other < 3 || Math.Abs(gap - other) > Math.Max(2, gap / 4))
                        continue;
                    if (TryEmitGlazedWall(first, last, vertical))
                        first.Paired = middle.Paired = last.Paired = true;
                }

                bool Matches(Band a, Band b) => a.Thickness <= thinLimit && b.Thickness <= thinLimit &&
                    Math.Abs(a.Start - b.Start) <= slack && Math.Abs(a.End - b.End) <= slack;
            }

            bool TryEmitGlazedWall(Band first, Band last, bool vertical)
            {
                int start = Math.Max(first.Start, last.Start), end = Math.Min(first.End, last.End);
                int depth = vertical ? width : height;
                var piers = new List<(int from, int to)>();
                for (int x = start; x < end; x++)
                {
                    int from = x;
                    while (x < end && IsFilled(x))
                        x++;
                    if (x - from >= minimumThickness)
                        piers.Add((from, x));
                }
                // Without a solid pier at both ends this is a piece of furniture or a set of dimension lines.
                if (piers.Count < 2 || piers[0].from > start + endpointTolerance || piers[piers.Count - 1].to < end - endpointTolerance)
                    return false;

                // A pier shows how thick the wall is. At a corner it runs on into the other wall, so the thinnest one counts.
                int center = (first.FirstRow + last.LastRow) / 2;
                int low = first.FirstRow, high = last.LastRow;
                int thinnest = Mathf.CeilToInt(0.36f / metersPerPixel);
                foreach ((int from, int to) in piers)
                {
                    int x = (from + to) / 2, a = center, b = center;
                    while (a > 0 && IsDark(dark, x, a - 1, vertical))
                        a--;
                    while (b < depth - 1 && IsDark(dark, x, b + 1, vertical))
                        b++;
                    if (b - a + 1 >= thinnest)
                        continue;
                    thinnest = b - a + 1;
                    low = a;
                    high = b;
                }

                var openings = new List<WallOpening>();
                for (int i = 1; i < piers.Count; i++)
                {
                    int from = piers[i - 1].to, to = piers[i].from;
                    float size = (to - from) * metersPerPixel;
                    if (size < 0.4f)
                        continue;
                    float middle = ((from + to) * 0.5f - start) * metersPerPixel;
                    // The overlapping panels of a sliding door add more lines.
                    int crowded = 0;
                    for (int x = from; x < to; x++)
                        if (LinesAt(x) > 3)
                            crowded++;
                    openings.Add(crowded * 5 > to - from ? new WallOpening(middle, size)
                        : new WallOpening(middle, size, DoorSwing.Unspecified, DetectedWallLayout.WindowSill, DetectedWallLayout.WindowTop));
                }
                if (openings.Count == 0)
                    return false;
                var plain = new List<WallSegment>(1);
                Emit(start, end, low, high, vertical, plain);
                glazedWalls.Add(new WallSegment(plain[0].Start, plain[0].End, plain[0].Thickness, openings.ToArray()));
                return true;

                bool IsFilled(int x)
                {
                    for (int row = first.FirstRow; row <= last.LastRow; row++)
                        if (!IsDark(dark, x, row, vertical))
                            return false;
                    return true;
                }

                int LinesAt(int x)
                {
                    int lines = 0;
                    bool before = false;
                    for (int row = Math.Max(0, first.FirstRow - 3); row <= Math.Min(depth - 1, last.LastRow + 3); row++)
                    {
                        bool now = IsDark(dark, x, row, vertical);
                        if (now && !before)
                            lines++;
                        before = now;
                    }
                    return lines;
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

            bool HasLightInterior(Band first, Band second, bool vertical)
            {
                int darkSamples = 0;
                int start = Math.Max(first.Start, second.Start);
                int length = Math.Min(first.End, second.End) - start;
                for (int along = 1; along <= 7; along++)
                for (int across = 1; across <= 3; across++)
                {
                    int x = start + length * along / 8;
                    int row = first.LastRow + (second.FirstRow - first.LastRow) * across / 4;
                    row = Mathf.Clamp(row, first.LastRow + 1, second.FirstRow - 1);
                    if (IsDark(dark, x, row, vertical))
                        darkSamples++;
                }
                return darkSamples <= 4;
            }

            void Emit(int first, int last, int firstRow, int lastRow, bool vertical, List<WallSegment> destination)
            {
                float center = (firstRow + lastRow) / 2f;
                float thickness = (lastRow - firstRow + 1) * metersPerPixel;
                float start = first - 0.5f;
                float end = last - 0.5f;
                Vector2 pointA = vertical ? new Vector2(center, start) : new Vector2(start, center);
                Vector2 pointB = vertical ? new Vector2(center, end) : new Vector2(end, center);
                destination.Add(new WallSegment(pointA * metersPerPixel, pointB * metersPerPixel, thickness));
            }
        }

        private static int FindInkThreshold(Color32[] pixels)
        {
            var histogram = new int[256];
            int step = Math.Max(1, pixels.Length / 131072);
            int samples = 0;
            for (int i = 0; i < pixels.Length; i += step)
            {
                if (pixels[i].a <= 127)
                    continue;
                histogram[Brightness(pixels[i])]++;
                samples++;
            }

            int ink = Percentile(Math.Max(1, samples / 150));
            int paper = Percentile(Math.Max(1, samples * 3 / 4));
            if (paper - ink < 18)
                return Math.Min(145, paper - 12);
            return Mathf.Clamp((ink + paper) / 2, Math.Min(145, paper - 12), 220);

            int Percentile(int rank)
            {
                int count = 0;
                for (int tone = 0; tone < histogram.Length; tone++)
                {
                    count += histogram[tone];
                    if (count >= rank)
                        return tone;
                }
                return 255;
            }
        }

        private static int Brightness(Color32 pixel) => (pixel.r * 3 + pixel.g * 6 + pixel.b) / 10;

        private sealed class Band
        {
            public readonly int Start;
            public readonly int End;
            public readonly int FirstRow;
            public int LastRow;
            public bool Paired;
            public int LastStart;
            public int LastEnd;
            public int MinStart;
            public int MaxEnd;
            public int Thickness => LastRow - FirstRow + 1;

            public Band(int start, int end, int row)
            {
                Start = start;
                End = end;
                LastStart = start;
                LastEnd = end;
                MinStart = start;
                MaxEnd = end;
                FirstRow = row;
                LastRow = row;
            }
        }
    }
}
