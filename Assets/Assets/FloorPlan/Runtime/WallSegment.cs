using UnityEngine;

namespace FloorPlanVR
{
    public readonly struct WallSegment
    {
        public Vector2 Start { get; }
        public Vector2 End { get; }
        public float Thickness { get; }

        public WallSegment(Vector2 start, Vector2 end, float thickness)
        {
            Start = start;
            End = end;
            Thickness = thickness;
        }
    }
}
