using System;
using System.Collections.Generic;
using UnityEngine;

namespace FloorPlanVR
{
    [Serializable]
    public struct WallSegment
    {
        [SerializeField] private Vector2 start;
        [SerializeField] private Vector2 end;
        [SerializeField] private float thickness;
        [SerializeField] private WallOpening[] openings;

        public Vector2 Start => start;
        public Vector2 End => end;
        public float Thickness => thickness;
        public IReadOnlyList<WallOpening> Openings => openings ?? Array.Empty<WallOpening>();

        public WallSegment(Vector2 start, Vector2 end, float thickness, WallOpening[] openings = null)
        {
            this.start = start;
            this.end = end;
            this.thickness = thickness;
            this.openings = openings;
        }

        public WallSegment Scaled(float factor)
        {
            WallOpening[] scaled = null;
            if (openings != null && openings.Length > 0)
                scaled = Array.ConvertAll(openings, opening => opening.With(opening.Center * factor, opening.Width * factor));
            return new WallSegment(start * factor, end * factor, thickness * factor, scaled);
        }

        public WallSegment WithGeometry(Vector2 newStart, Vector2 newEnd, float newThickness) =>
            new WallSegment(newStart, newEnd, newThickness, openings);

        public bool OpeningsFit()
        {
            float previousEnd = 0f;
            float length = Vector2.Distance(start, end);
            float totalWidth = 0f;
            foreach (WallOpening opening in Openings)
            {
                if (!(opening.Width > 0f && opening.Start >= previousEnd && opening.End <= length))
                    return false;
                previousEnd = opening.End;
                totalWidth += opening.Width;
            }
            return Openings.Count == 0 || totalWidth < length;
        }
    }

    public enum DoorSwing
    {
        Unspecified,
        StartLeft,
        StartRight,
        EndLeft,
        EndRight
    }

    [Serializable]
    public struct WallOpening : IEquatable<WallOpening>
    {
        [SerializeField] private float center;
        [SerializeField] private float width;
        [SerializeField] private DoorSwing swing;
        [SerializeField] private float sill;
        [SerializeField] private float top;

        // A window is an opening that does not reach the floor: the wall stays solid below Sill and above Top.
        public float Sill => sill;
        public float Top => top;
        public bool IsWindow => sill > 0.0001f;

        // Distance is measured along the parent wall from its start point.
        public float Center => center;
        public float Width => width;
        public DoorSwing Swing => swing;
        public float Start => center - width * 0.5f;
        public float End => center + width * 0.5f;

        public WallOpening(float center, float width, DoorSwing swing = DoorSwing.Unspecified, float sill = 0f, float top = 0f)
        {
            this.center = center;
            this.width = width;
            this.swing = swing;
            this.sill = sill;
            this.top = top;
        }

        // Same opening (door or window) at another place along the wall.
        public WallOpening With(float newCenter, float newWidth) => new WallOpening(newCenter, newWidth, swing, sill, top);
        public WallOpening Shifted(float delta) => With(center + delta, width);

        public bool Equals(WallOpening other) => center.Equals(other.center) && width.Equals(other.width) && swing == other.swing &&
            sill.Equals(other.sill) && top.Equals(other.top);
        public override bool Equals(object obj) => obj is WallOpening opening && Equals(opening);
        public override int GetHashCode() => HashCode.Combine(center, width, swing, sill, top);
    }
}
