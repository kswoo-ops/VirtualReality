using System;
using UnityEngine;

namespace FloorPlanVR
{
    [RequireComponent(typeof(BoxCollider))]
    public sealed class EditableWall : MonoBehaviour
    {
        [SerializeField] private string wallId;
        [SerializeField] private Vector2 start;
        [SerializeField] private Vector2 end;
        [SerializeField] private float height;
        [SerializeField] private float thickness;

        public string WallId => wallId;
        public Vector2 Start => start;
        public Vector2 End => end;
        public float Height => height;
        public float Thickness => thickness;
        public float Length => Vector2.Distance(start, end);

        internal void Initialize(string id, WallSegment segment, float wallHeight)
        {
            wallId = id;
            height = wallHeight;
            thickness = segment.Thickness;
            SetEndpoints(segment.Start, segment.End);
        }

        // Values are local floor-plan coordinates in meters (Unity X/Z).
        public void SetEndpoints(Vector2 newStart, Vector2 newEnd)
        {
            Vector2 direction = newEnd - newStart;
            float length = direction.magnitude;
            if (!(length >= 0.001f) || float.IsInfinity(length))
                throw new ArgumentException("A wall requires two distinct finite endpoints.");

            start = newStart;
            end = newEnd;
            Vector2 middle = (start + end) / 2f;
            transform.localPosition = new Vector3(middle.x, height / 2f, middle.y);
            transform.localRotation = Quaternion.LookRotation(
                new Vector3(direction.x, 0f, direction.y), Vector3.up);
            transform.localScale = new Vector3(thickness, height, length);
        }

        public void Translate(Vector2 offset)
        {
            SetEndpoints(start + offset, end + offset);
        }

        public void SetDimensions(float newHeight, float newThickness)
        {
            if (!(newHeight > 0f) || float.IsInfinity(newHeight) ||
                !(newThickness > 0f) || float.IsInfinity(newThickness))
                throw new ArgumentException("Wall height and thickness must be positive and finite.");

            height = newHeight;
            thickness = newThickness;
            SetEndpoints(start, end);
        }
    }
}
