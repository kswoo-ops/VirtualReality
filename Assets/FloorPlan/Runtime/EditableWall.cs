using System;
using System.Collections.Generic;
using System.Linq;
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
        [SerializeField] private WallOpening[] openings = Array.Empty<WallOpening>();
        private Mesh originalMesh;
        private Mesh doorwayMesh;
        private FloorPlanGenerator layout;

        public const float DoorwayHeight = 2.10f;

        public string WallId => wallId;
        public Vector2 Start => start;
        public Vector2 End => end;
        public float Height => height;
        public float Thickness => thickness;
        public float Length => Vector2.Distance(start, end);
        public IReadOnlyList<WallOpening> Openings => openings;

        internal WallSegment Segment => new WallSegment(start, end, thickness, openings);

        internal void Initialize(FloorPlanGenerator layout, string id, WallSegment segment, float wallHeight)
        {
            this.layout = layout;
            wallId = id;
            SetSegment(segment, wallHeight);
        }

        // Values are local floor-plan coordinates in meters (Unity X/Z).
        public void SetEndpoints(Vector2 newStart, Vector2 newEnd)
        {
            WallSegment updated = Segment.WithGeometry(newStart, newEnd, thickness);
            if (layout == null)
                SetSegment(updated, height);
            else if (!layout.TryEditWall(this, updated))
                throw new ArgumentException("The edit would collapse a wall or leave a doorway outside it.");
        }

        public void Translate(Vector2 offset) => SetEndpoints(start + offset, end + offset);

        public void SetDimensions(float newHeight, float newThickness) =>
            SetSegment(new WallSegment(start, end, newThickness, openings), newHeight);

        public void SetSegment(WallSegment segment, float newHeight)
        {
            Vector2 direction = segment.End - segment.Start;
            float length = direction.magnitude;
            if (!(length >= 0.001f) || float.IsInfinity(length))
                throw new ArgumentException("A wall requires two distinct finite endpoints.");
            if (!(newHeight > 0f) || float.IsInfinity(newHeight) ||
                !(segment.Thickness > 0f) || float.IsInfinity(segment.Thickness))
                throw new ArgumentException("Wall height and thickness must be positive and finite.");
            if (!segment.OpeningsFit())
                throw new ArgumentException("Doorways must fit inside the wall without overlapping.");

            bool openingsChanged = !openings.SequenceEqual(segment.Openings);
            bool rebuild = openingsChanged || (openings.Length > 0 &&
                (height != newHeight || !Mathf.Approximately(Length, length)));
            if (openingsChanged)
                openings = segment.Openings.ToArray();

            start = segment.Start;
            end = segment.End;
            height = newHeight;
            thickness = segment.Thickness;
            Vector2 middle = (start + end) / 2f;
            transform.localPosition = new Vector3(middle.x, height / 2f, middle.y);
            transform.localRotation = Quaternion.LookRotation(
                new Vector3(direction.x, 0f, direction.y), Vector3.up);
            transform.localScale = new Vector3(thickness, height, length);
            if (rebuild)
                RebuildDoorwayGeometry(length);
        }

        private void RebuildDoorwayGeometry(float length)
        {
            var filter = GetComponent<MeshFilter>();
            var colliders = GetComponents<BoxCollider>().ToList();
            originalMesh ??= filter.sharedMesh;
            if (openings.Length == 0)
            {
                filter.sharedMesh = originalMesh;
                colliders[0].center = Vector3.zero;
                colliders[0].size = Vector3.one;
                colliders[0].enabled = true;
                for (int i = 1; i < colliders.Count; i++)
                    colliders[i].enabled = false;
                return;
            }

            var pieces = new List<CombineInstance>(openings.Length * 2 + 1);
            float cursor = -0.5f;
            float doorTop = Mathf.Min(1f, DoorwayHeight / height) - 0.5f;
            foreach (WallOpening opening in openings)
            {
                float left = opening.Start / length - 0.5f;
                float right = opening.End / length - 0.5f;
                AddSolid(cursor, left, -0.5f, 0.5f);
                float openingTop = opening.Top > 0f ? Mathf.Min(1f, opening.Top / height) - 0.5f : doorTop;
                if (opening.IsWindow)
                    AddSolid(left, right, -0.5f, Mathf.Min(opening.Sill / height, 1f) - 0.5f);
                AddSolid(left, right, openingTop, 0.5f);
                cursor = right;
            }
            AddSolid(cursor, 0.5f, -0.5f, 0.5f);
            for (int i = pieces.Count; i < colliders.Count; i++)
                colliders[i].enabled = false;

            doorwayMesh ??= new Mesh { name = "Wall with doorways", hideFlags = HideFlags.DontSave };
            doorwayMesh.Clear();
            if (pieces.Count > 0)
                doorwayMesh.CombineMeshes(pieces.ToArray());
            filter.sharedMesh = doorwayMesh;

            void AddSolid(float left, float right, float bottom, float top)
            {
                if (right - left < 0.00001f || top - bottom < 0.00001f)
                    return;

                var center = new Vector3(0f, (bottom + top) * 0.5f, (left + right) * 0.5f);
                var size = new Vector3(1f, top - bottom, right - left);
                if (pieces.Count == colliders.Count)
                    colliders.Add(gameObject.AddComponent<BoxCollider>());
                BoxCollider collider = colliders[pieces.Count];
                collider.center = center;
                collider.size = size;
                collider.enabled = true;
                pieces.Add(new CombineInstance { mesh = originalMesh, transform = Matrix4x4.TRS(center, Quaternion.identity, size) });
            }
        }

        private void OnDestroy()
        {
            if (doorwayMesh == null)
                return;
            if (Application.isPlaying)
                Destroy(doorwayMesh);
            else
                DestroyImmediate(doorwayMesh);
        }
    }
}
