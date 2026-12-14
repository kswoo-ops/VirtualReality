using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    // A room whose door was not recognised would trap a visitor outside it (or inside it). This walks the plan
    // on a fine grid, finds every closed space that cannot be reached from the main space, and cuts a doorway into
    // the wall it shares with the reachable part, so every room can always be entered.
    internal static class RoomReachability
    {
        private const float Cell = 0.05f;
        private const float DoorWidth = 0.9f;
        private const float MinimumRoomArea = 0.8f;

        internal struct AutoDoor
        {
            public int Wall;
            public float Center;
            public float RoomArea;
        }

        // Adds the missing doorways to the walls and describes what it did (one entry per new doorway).
        internal static List<AutoDoor> EnsureConnected(List<WallSegment> walls, out int isolatedRooms)
        {
            var added = new List<AutoDoor>();
            isolatedRooms = 0;
            if (walls.Count < 3)
                return added;

            for (int round = 0; round < 24; round++)
            {
                var map = new Map(walls);
                int main = map.LargestSpace();
                if (main < 0)
                    break;

                // Every other closed space, biggest first, may need a doorway to the reachable part.
                bool opened = false;
                isolatedRooms = 0;
                foreach (int room in map.Spaces().Where(id => id != main).OrderByDescending(map.Area))
                {
                    if (map.Area(room) < MinimumRoomArea || map.TouchesBorder(room))
                        continue;
                    if (!map.TryFindDoorway(room, main, walls, out AutoDoor door))
                    {
                        isolatedRooms++;
                        continue;
                    }
                    door.RoomArea = map.Area(room);
                    WallSegment wall = walls[door.Wall];
                    var openings = wall.Openings.ToList();
                    openings.Add(new WallOpening(door.Center, DoorWidth));
                    walls[door.Wall] = new WallSegment(wall.Start, wall.End, wall.Thickness, openings.OrderBy(o => o.Center).ToArray());
                    added.Add(door);
                    opened = true;
                    break;
                }
                if (!opened)
                    break;
            }
            return added;
        }

        private sealed class Map
        {
            private readonly int columns;
            private readonly int rows;
            private readonly Vector2 origin;
            private readonly bool[] blocked;
            private readonly int[] space;
            private readonly List<int> areas = new List<int>();
            private readonly List<bool> border = new List<bool>();

            internal Map(List<WallSegment> walls)
            {
                Vector2 low = new Vector2(float.MaxValue, float.MaxValue), high = new Vector2(float.MinValue, float.MinValue);
                foreach (WallSegment wall in walls)
                {
                    float pad = wall.Thickness * 0.5f;
                    low = Vector2.Min(low, Vector2.Min(wall.Start, wall.End) - new Vector2(pad, pad));
                    high = Vector2.Max(high, Vector2.Max(wall.Start, wall.End) + new Vector2(pad, pad));
                }
                origin = low - new Vector2(0.3f, 0.3f);
                columns = Mathf.CeilToInt((high.x - low.x + 0.6f) / Cell) + 1;
                rows = Mathf.CeilToInt((high.y - low.y + 0.6f) / Cell) + 1;
                blocked = new bool[columns * rows];
                foreach (WallSegment wall in walls)
                    Rasterize(wall);

                space = new int[columns * rows];
                for (int i = 0; i < space.Length; i++)
                    space[i] = -1;
                var stack = new Stack<int>();
                for (int seed = 0; seed < space.Length; seed++)
                {
                    if (blocked[seed] || space[seed] >= 0)
                        continue;
                    int id = areas.Count;
                    int count = 0;
                    bool touches = false;
                    space[seed] = id;
                    stack.Push(seed);
                    while (stack.Count > 0)
                    {
                        int at = stack.Pop();
                        count++;
                        int x = at % columns;
                        int y = at / columns;
                        if (x == 0 || y == 0 || x == columns - 1 || y == rows - 1)
                            touches = true;
                        Visit(x + 1, y);
                        Visit(x - 1, y);
                        Visit(x, y + 1);
                        Visit(x, y - 1);
                    }
                    areas.Add(count);
                    border.Add(touches);

                    void Visit(int x, int y)
                    {
                        if (x < 0 || y < 0 || x >= columns || y >= rows)
                            return;
                        int next = y * columns + x;
                        if (blocked[next] || space[next] >= 0)
                            return;
                        space[next] = id;
                        stack.Push(next);
                    }
                }
            }

            internal IEnumerable<int> Spaces() => Enumerable.Range(0, areas.Count);
            internal float Area(int id) => areas[id] * Cell * Cell;
            internal bool TouchesBorder(int id) => border[id];

            // The main space is the biggest one inside the building, so the open ground around it never counts.
            internal int LargestSpace()
            {
                int best = -1;
                for (int id = 0; id < areas.Count; id++)
                    if (!border[id] && (best < 0 || areas[id] > areas[best]))
                        best = id;
                // A plan with a hole in its outline lets the main space run out into the open ground.
                for (int id = 0; id < areas.Count; id++)
                    if (border[id] && (best < 0 || areas[id] > areas[best] * 4))
                        best = id;
                return best;
            }

            private void Rasterize(WallSegment wall)
            {
                Vector2 delta = wall.End - wall.Start;
                float length = delta.magnitude;
                if (length < 1e-4f)
                    return;
                Vector2 axis = delta / length;
                Vector2 normal = new Vector2(-axis.y, axis.x);
                float half = wall.Thickness * 0.5f;
                Vector2 low = Vector2.Min(wall.Start, wall.End), high = Vector2.Max(wall.Start, wall.End);
                int x0 = Mathf.Max(0, Mathf.FloorToInt((low.x - half - origin.x) / Cell) - 1);
                int x1 = Mathf.Min(columns - 1, Mathf.CeilToInt((high.x + half - origin.x) / Cell) + 1);
                int y0 = Mathf.Max(0, Mathf.FloorToInt((low.y - half - origin.y) / Cell) - 1);
                int y1 = Mathf.Min(rows - 1, Mathf.CeilToInt((high.y + half - origin.y) / Cell) + 1);
                var doorways = wall.Openings.Where(opening => !opening.IsWindow).ToList();
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    Vector2 point = Center(x, y) - wall.Start;
                    float along = point.x * axis.x + point.y * axis.y;
                    float across = point.x * normal.x + point.y * normal.y;
                    if (along < -half * 0.0f || along > length || Mathf.Abs(across) > half)
                        continue;
                    bool open = false;
                    foreach (WallOpening opening in doorways)
                        if (along >= opening.Start && along <= opening.End)
                            open = true;
                    if (!open)
                        blocked[y * columns + x] = true;
                }
            }

            private Vector2 Center(int x, int y) => origin + new Vector2((x + 0.5f) * Cell, (y + 0.5f) * Cell);

            private int SpaceAt(Vector2 point)
            {
                int x = Mathf.FloorToInt((point.x - origin.x) / Cell);
                int y = Mathf.FloorToInt((point.y - origin.y) / Cell);
                if (x < 0 || y < 0 || x >= columns || y >= rows)
                    return -1;
                return space[y * columns + x];
            }

            // Looks along every wall for a stretch with the room on one side and the main space on the other.
            internal bool TryFindDoorway(int room, int main, List<WallSegment> walls, out AutoDoor best)
            {
                best = default;
                float bestScore = 0f;
                float minX = walls.Min(w => Mathf.Min(w.Start.x, w.End.x)), maxX = walls.Max(w => Mathf.Max(w.Start.x, w.End.x));
                float minY = walls.Min(w => Mathf.Min(w.Start.y, w.End.y)), maxY = walls.Max(w => Mathf.Max(w.Start.y, w.End.y));
                for (int index = 0; index < walls.Count; index++)
                {
                    WallSegment wall = walls[index];
                    // Never cut a door through the outer wall: the other side is the open ground, not the main space.
                    if (wall.Start.x == wall.End.x && (Mathf.Abs(wall.Start.x - minX) < 0.35f || Mathf.Abs(wall.Start.x - maxX) < 0.35f))
                        continue;
                    if (wall.Start.y == wall.End.y && (Mathf.Abs(wall.Start.y - minY) < 0.35f || Mathf.Abs(wall.Start.y - maxY) < 0.35f))
                        continue;
                    Vector2 delta = wall.End - wall.Start;
                    float length = delta.magnitude;
                    if (length < DoorWidth + 0.2f)
                        continue;
                    Vector2 axis = delta / length;
                    Vector2 normal = new Vector2(-axis.y, axis.x);
                    float reach = wall.Thickness * 0.5f + 0.12f;
                    float runStart = -1f;
                    for (float along = 0.1f; along <= length - 0.1f + 1e-4f; along += Cell)
                    {
                        Vector2 point = wall.Start + axis * along;
                        int left = SpaceAt(point + normal * reach);
                        int right = SpaceAt(point - normal * reach);
                        bool fits = (left == room && right == main || left == main && right == room) &&
                                    !wall.Openings.Any(o => along >= o.Start - 0.1f && along <= o.End + 0.1f);
                        if (fits && runStart < 0f)
                            runStart = along;
                        bool last = along + Cell > length - 0.1f + 1e-4f;
                        if ((!fits || last) && runStart >= 0f)
                        {
                            float runEnd = fits ? along : along - Cell;
                            float run = runEnd - runStart;
                            if (run >= DoorWidth + 0.1f)
                            {
                                // A longer shared wall is a safer place for a door; very thick walls are poor choices.
                                float score = Mathf.Min(run, 2f) - wall.Thickness;
                                if (score > bestScore)
                                {
                                    bestScore = score;
                                    best = new AutoDoor { Wall = index, Center = (runStart + runEnd) * 0.5f };
                                }
                            }
                            runStart = -1f;
                        }
                    }
                }
                return bestScore > 0f;
            }
        }
    }
}
