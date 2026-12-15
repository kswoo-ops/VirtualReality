using System.Collections.Generic;
using UnityEngine;

namespace FloorPlanVR
{
    // Keeps one piece of furniture out of the walls and pulls it flush to a wall that is close, like a magnet.
    // Everything happens on the floor plane: x is the world x, y is the world z.
    public sealed class FurnitureWallGuard
    {
        private const float Gap = 0.004f;       // left between a wall and a piece standing against it
        private const float SweepStep = 0.03f;  // thinner than any wall, so nothing can be jumped over

        private struct Block
        {
            public Vector2 Center, Along, Normal;
            public float HalfLength, HalfThickness;
            public float FromY; // the wall above a door only stops what is taller than the door
        }

        private readonly List<Block> blocks = new List<Block>();
        private Vector2 half;
        private bool round;
        private DemoFurniture.Kind kind;
        private bool usable;

        private int first = -1, second = -1; // walls the piece is attached to
        private float attachedYaw;

        public bool Usable => usable && blocks.Count > 0;

        // Reads the walls and the size of the piece. Called when a piece is grabbed or placed, not every frame.
        public void Prepare(IReadOnlyList<EditableWall> walls, Transform piece)
        {
            first = second = -1;
            ReadWalls(walls);
            usable = piece.TryGetComponent(out BoxCollider _) && System.Enum.TryParse(piece.name, out kind);
            ReadSize(piece);
        }

        // The scale buttons change the size while the piece is held.
        public void ReadSize(Transform piece)
        {
            if (!usable)
                return;
            var box = piece.GetComponent<BoxCollider>();
            Vector3 size = Vector3.Scale(box.size, piece.lossyScale);
            half = new Vector2(size.x, size.z) * 0.5f;
            round = kind == DemoFurniture.Kind.Chair; // a stool looks the same from every side
        }

        private void ReadWalls(IReadOnlyList<EditableWall> walls)
        {
            blocks.Clear();
            if (walls == null)
                return;
            foreach (EditableWall wall in walls)
            {
                if (wall == null)
                    continue;
                Transform space = wall.transform.parent;
                Vector2 start = Flat(space.TransformPoint(new Vector3(wall.Start.x, 0f, wall.Start.y)));
                Vector2 end = Flat(space.TransformPoint(new Vector3(wall.End.x, 0f, wall.End.y)));
                float bottom = space.position.y, length = Vector2.Distance(start, end), from = 0f;
                if (length < 0.001f)
                    continue;
                Vector2 along = (end - start) / length;
                foreach (WallOpening opening in wall.Openings)
                {
                    if (opening.IsWindow)
                        continue; // a window is not a way out
                    Add(from, opening.Start, float.NegativeInfinity);
                    Add(opening.Start, opening.End, bottom + (opening.Top > 0f ? opening.Top : EditableWall.DoorwayHeight));
                    from = opening.End;
                }
                Add(from, length, float.NegativeInfinity);

                void Add(float a, float b, float fromY)
                {
                    if (b - a < 0.001f)
                        return;
                    blocks.Add(new Block
                    {
                        Center = start + along * ((a + b) * 0.5f), Along = along, Normal = new Vector2(-along.y, along.x),
                        HalfLength = (b - a) * 0.5f, HalfThickness = wall.Thickness * 0.5f, FromY = fromY
                    });
                }
            }
        }

        public static Vector2 Flat(Vector3 point) => new Vector2(point.x, point.z);

        // Moves in small steps and slides along whatever is in the way. "top" is the height of the upper edge of the piece.
        public Vector2 Sweep(Vector2 from, Vector2 to, float yaw, float top)
        {
            if (!Usable)
                return to;
            Vector2 position = PushOut(from, yaw, top);
            for (int i = Mathf.CeilToInt(Vector2.Distance(from, to) / SweepStep) + 8; i > 0; i--)
            {
                Vector2 next = PushOut(Vector2.MoveTowards(position, to, SweepStep), yaw, top);
                // No closer than before: the way is blocked. No tolerance here: at a high frame rate the last steps of a
                // glide are far below a millimeter, and ignoring them would leave the piece short of the wall.
                if ((next - to).sqrMagnitude >= (position - to).sqrMagnitude)
                    break;
                position = next;
            }
            return position;
        }

        // False when the piece does not fit there, for example while turning in a narrow passage.
        public bool TrySweep(Vector2 from, Vector2 to, float yaw, float top, out Vector2 place)
        {
            place = Sweep(from, to, yaw, top);
            return Fits(from, place, yaw, top);
        }

        // Pushing out of one wall can end inside or even behind another one.
        public bool Fits(Vector2 from, Vector2 position, float yaw, float top)
        {
            if (!Usable)
                return true;
            foreach (Block block in blocks)
            {
                if (top <= block.FromY)
                    continue;
                float before = Vector2.Dot(from - block.Center, block.Normal), after = Vector2.Dot(position - block.Center, block.Normal);
                if (before * after < 0f && Mathf.Abs(Vector2.Dot(
                        Vector2.Lerp(from, position, before / (before - after)) - block.Center, block.Along)) <= block.HalfLength)
                    return false;
            }
            return !Touches(position, yaw, top);
        }

        // Less than a millimeter can remain between several walls and does not count.
        public bool Touches(Vector2 position, float yaw, float top)
        {
            foreach (Block block in blocks)
                if (top > block.FromY && Overlap(position, yaw, block, out Vector2 push) && push.sqrMagnitude > 0.000001f)
                    return true;
            return false;
        }

        public void Detach() => first = second = -1;

        public Vector2 PushOut(Vector2 position, float yaw, float top)
        {
            // In a corner, leaving one wall can press the piece into the other, so a few rounds are needed.
            for (int round = 0; round < 4; round++)
            {
                bool moved = false;
                foreach (Block block in blocks)
                {
                    if (top <= block.FromY || !Overlap(position, yaw, block, out Vector2 push))
                        continue;
                    position += push;
                    moved = true;
                }
                if (!moved)
                    break;
            }
            return position;
        }

        // The shortest way out of the block, when the piece is inside it.
        private bool Overlap(Vector2 position, float yaw, Block block, out Vector2 push)
        {
            push = default;
            Vector2 offset = position - block.Center;
            float shortest = float.MaxValue;
            if (round)
            {
                float along = Vector2.Dot(offset, block.Along), across = Vector2.Dot(offset, block.Normal);
                var nearest = new Vector2(Mathf.Clamp(along, -block.HalfLength, block.HalfLength), Mathf.Clamp(across, -block.HalfThickness, block.HalfThickness));
                Vector2 away = new Vector2(along, across) - nearest;
                float distance = away.magnitude;
                if (distance >= half.x)
                    return false;
                if (distance > 0.0001f)
                {
                    away *= (half.x - distance) / distance;
                    push = block.Along * away.x + block.Normal * away.y;
                    return true;
                }
            }
            (Vector2 right, Vector2 forward) = Axes(yaw);
            if (!Test(block.Normal, ref push) || !Test(block.Along, ref push))
                return false;
            return round || (Test(right, ref push) && Test(forward, ref push));

            bool Test(Vector2 axis, ref Vector2 way)
            {
                float apart = Vector2.Dot(offset, axis);
                float reach = Reach(axis, yaw) + block.HalfLength * Mathf.Abs(Vector2.Dot(axis, block.Along)) +
                    block.HalfThickness * Mathf.Abs(Vector2.Dot(axis, block.Normal));
                float depth = reach - Mathf.Abs(apart);
                if (depth <= 0.00001f)
                    return false;
                if (depth < shortest)
                {
                    shortest = depth;
                    way = axis * (apart < 0f ? -depth : depth);
                }
                return true;
            }
        }

        private static (Vector2 right, Vector2 forward) Axes(float yaw)
        {
            float sin = Mathf.Sin(yaw * Mathf.Deg2Rad), cos = Mathf.Cos(yaw * Mathf.Deg2Rad);
            return (new Vector2(cos, -sin), new Vector2(sin, cos));
        }

        // How far the piece reaches from its center in a direction.
        private float Reach(Vector2 direction, float yaw)
        {
            if (round)
                return half.x;
            (Vector2 right, Vector2 forward) = Axes(yaw);
            return half.x * Mathf.Abs(Vector2.Dot(direction, right)) + half.y * Mathf.Abs(Vector2.Dot(direction, forward));
        }

        // "position" is where the piece can stand, "hand" is where the hand wants it (perhaps behind the wall).
        // Within "attach" of a wall it jumps flush and turns its back to it. It lets go beyond "release".
        public Vector2 Attach(Vector2 position, Vector2 hand, float handYaw, ref float yaw, float attach, float release)
        {
            int best = FindWall(position, hand, handYaw, attach, release, first, -1, out float bestYaw);
            if (best < 0)
            {
                first = second = -1;
                return position;
            }
            if (best != first)
                attachedYaw = bestYaw;
            first = best;
            yaw = round ? handYaw : attachedYaw;
            position = Flush(position, blocks[first], yaw);

            // In a corner the piece also goes flush to the other wall, but keeps the direction of the first.
            second = FindWall(position, hand, yaw, attach, release, second, first, out _);
            return second < 0 ? position : Flush(position, blocks[second], yaw);
        }

        private int FindWall(Vector2 position, Vector2 hand, float handYaw, float attach, float release, int current, int except, out float bestYaw)
        {
            int best = -1;
            float bestScore = float.MaxValue;
            bestYaw = handYaw;
            for (int i = 0; i < blocks.Count; i++)
            {
                Block block = blocks[i];
                if (block.FromY > float.NegativeInfinity || i == except ||
                    (except >= 0 && Mathf.Abs(Vector2.Dot(block.Normal, blocks[except].Normal)) > 0.3f) ||
                    Mathf.Abs(Vector2.Dot(position - block.Center, block.Along)) > block.HalfLength + 0.02f)
                    continue; // beside an opening or past the end of the wall there is nothing to stand against
                float across = Vector2.Dot(position - block.Center, block.Normal);
                float side = across < 0f ? -1f : 1f;
                float turned = except >= 0 ? handYaw : i == current && KeepsYaw(handYaw) ? attachedYaw : YawAgainst(block.Normal * side, handYaw);
                // Distances count from the edge as the hand holds it. Measured after turning, a long sofa that turns its
                // back to the wall would suddenly be far away, let go, turn back and start over.
                float edge = block.HalfThickness + Mathf.Max(Reach(block.Normal, turned), Reach(block.Normal, handYaw)) + Gap;
                float here = across * side - edge;
                float wanted = Vector2.Dot(hand - block.Center, block.Normal) * side - edge;
                float limit = i == current ? release : attach;
                // While a long piece turns around, the wall pushes it back for a moment. That is no reason to let go.
                if (wanted > limit || here > limit + (i == current ? half.magnitude : 0.1f))
                    continue;
                float score = Mathf.Max(0f, here) + Mathf.Abs(wanted) * 0.001f - (i == current ? 0.1f : 0f);
                if (score >= bestScore)
                    continue;
                bestScore = score;
                best = i;
                bestYaw = turned;
            }
            if (best >= 0 && best == current && except < 0)
                attachedYaw = bestYaw;
            return best;
        }

        // A hand turned near the middle between two directions must not make the piece flip back and forth.
        private bool KeepsYaw(float handYaw) =>
            kind != DemoFurniture.Kind.Table || Mathf.Abs(Mathf.DeltaAngle(handYaw, attachedYaw)) < 60f;

        // "away" points from the wall into the room.
        private float YawAgainst(Vector2 away, float handYaw)
        {
            float facing = Mathf.Atan2(away.x, away.y) * Mathf.Rad2Deg;
            return kind switch
            {
                DemoFurniture.Kind.Chair => handYaw,
                DemoFurniture.Kind.Sofa => facing,           // its back is on the -z side
                DemoFurniture.Kind.Counter => facing + 180f, // its front is on the -z side
                _ => facing + Mathf.Round(Mathf.DeltaAngle(facing, handYaw) / 90f) * 90f
            };
        }

        private Vector2 Flush(Vector2 position, Block block, float yaw)
        {
            float across = Vector2.Dot(position - block.Center, block.Normal);
            float flush = block.HalfThickness + Reach(block.Normal, yaw) + Gap;
            return position + block.Normal * ((across < 0f ? -flush : flush) - across);
        }
    }
}
