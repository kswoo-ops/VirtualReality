using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    // One piece of furniture as a box on the plan image. The in-game plan editor works on these.
    internal sealed class PlanItem
    {
        public DemoFurniture.Kind Kind;
        public Rect Area;            // plan pixels, y counted from the bottom like the texture
        public float Height;         // meters
        public int Turns;            // clockwise quarter turns
        public bool Sample;          // placed by the automatic layout, not read from the plan
        public GameObject Source;    // the piece that already stands in the room, or null for a new one
        public Vector2 SourceCenter; // where Source stood when the boxes were read
        public int SourceTurns;

        public PlanItem Copy() => (PlanItem)MemberwiseClone();
    }

    // Converts between the furniture standing in the room and boxes on the plan image, in both directions.
    public sealed partial class FloorPlanDemo
    {
        private readonly HashSet<GameObject> sampleFurniture = new HashSet<GameObject>();
        // A stool is smaller than the chair drawn on the plan, so the drawn box is remembered.
        private readonly Dictionary<GameObject, Vector2> chairBoxes = new Dictionary<GameObject, Vector2>();

        internal Texture2D PlanImage => plan;
        internal float PlanMetersPerPixel => referenceMeters / Vector2.Distance(referenceStart, referenceEnd);

        // The part of the image that holds the building, in plan pixels.
        internal Rect PlanBuildingArea()
        {
            float scale = PlanMetersPerPixel;
            float half = walls.Max(wall => wall.Thickness) * 0.5f;
            return Rect.MinMaxRect(
                (walls.Min(wall => Mathf.Min(wall.Start.x, wall.End.x)) - half) / scale,
                (walls.Min(wall => Mathf.Min(wall.Start.y, wall.End.y)) - half) / scale,
                (walls.Max(wall => Mathf.Max(wall.Start.x, wall.End.x)) + half) / scale,
                (walls.Max(wall => Mathf.Max(wall.Start.y, wall.End.y)) + half) / scale);
        }

        internal bool IsFloorAt(Vector2 planPoint)
        {
            Vector3 world = transform.TransformPoint(new Vector3(planPoint.x, 0f, planPoint.y) * PlanMetersPerPixel);
            return footprint.Any(strip => strip.Contains(new Vector2(world.x, world.z)));
        }

        internal List<PlanItem> ReadPlanItems()
        {
            var result = new List<PlanItem>();
            foreach (GameObject piece in FurnitureItems())
            {
                var box = piece.GetComponent<BoxCollider>();
                if (box == null || !System.Enum.TryParse(piece.name, out DemoFurniture.Kind kind))
                    continue;
                Vector3 size = Vector3.Scale(box.size, piece.transform.localScale);
                int turns = Mathf.RoundToInt(piece.transform.localEulerAngles.y / 90f) & 3;
                Vector2 footprintSize = (turns & 1) == 0 ? new Vector2(size.x, size.z) : new Vector2(size.z, size.x);
                footprintSize /= PlanMetersPerPixel;
                if (chairBoxes.TryGetValue(piece, out Vector2 drawn))
                    footprintSize = drawn;
                Vector2 center = PlanPoint(piece.transform.position);
                result.Add(new PlanItem
                {
                    Kind = kind, Area = new Rect(center - footprintSize * 0.5f, footprintSize), Height = size.y, Turns = turns,
                    Sample = sampleFurniture.Contains(piece), Source = piece, SourceCenter = center, SourceTurns = turns
                });
            }
            return result;
        }

        // A fresh automatic layout for the current walls, as boxes.
        internal List<PlanItem> ArrangePlanItems()
        {
            float scale = PlanMetersPerPixel;
            return AutomaticFurnitureLayout.Arrange(footprint, walls, footprintSolver.DoorwayClearances(walls)).Select(placed =>
            {
                Vector2 size = placed.area.size / scale;
                Vector2 center = PlanPoint(new Vector3(placed.area.center.x, 0f, placed.area.center.y));
                return new PlanItem
                {
                    Kind = placed.kind, Area = new Rect(center - size * 0.5f, size), Turns = placed.turns & 3,
                    Height = DemoFurniture.DefaultHeight(placed.kind), Sample = true
                };
            }).ToList();
        }

        // Makes the room match the boxes. Pieces that did not change are left exactly where the visitor put them.
        internal void ApplyPlanItems(IReadOnlyList<PlanItem> items)
        {
            float scale = PlanMetersPerPixel;
            var keep = new HashSet<GameObject>(items.Where(item => item.Source != null).Select(item => item.Source));
            foreach (GameObject piece in FurnitureItems().Where(piece => !keep.Contains(piece)).ToList())
            {
                sampleFurniture.Remove(piece);
                chairBoxes.Remove(piece);
                piece.SetActive(false);
                piece.transform.SetParent(null, true);
                Destroy(piece);
            }
            if (furnitureRoot == null)
                furnitureRoot = NewGroup("Generated Furniture", transform);

            foreach (PlanItem item in items)
            {
                if (item.Source != null)
                {
                    Vector2 moved = (item.Area.center - item.SourceCenter) * scale;
                    if (moved.sqrMagnitude > 0.000001f || item.Turns != item.SourceTurns)
                    {
                        item.Source.transform.Rotate(0f, (item.Turns - item.SourceTurns) * 90f, 0f);
                        item.Source.transform.position += transform.TransformVector(new Vector3(moved.x, 0f, moved.y));
                        KeepOffWalls(item.Source.transform);
                    }
                    continue;
                }
                var furnitureItem = new DemoFurniture
                {
                    image = plan, kind = item.Kind, area = item.Area, height = item.Height, quarterTurns = item.Turns
                };
                int before = furnitureRoot.transform.childCount;
                furnitureItem.Create(furnitureRoot.transform, scale, finishes);
                if (furnitureRoot.transform.childCount == before)
                    continue;
                GameObject created = furnitureRoot.transform.GetChild(before).gameObject;
                if (item.Sample)
                    sampleFurniture.Add(created);
                if (item.Kind == DemoFurniture.Kind.Chair)
                    chairBoxes[created] = item.Area.size;
                KeepOffWalls(created.transform);
            }
            Physics.SyncTransforms();

            if (makeFurnitureGrabbable)
                EnableFurnitureGrabbing();
        }

        private readonly FurnitureWallGuard wallGuard = new FurnitureWallGuard();

        // A piece that overlaps a wall goes to the nearest place on the floor where it fits.
        private void KeepOffWalls(Transform piece)
        {
            wallGuard.Prepare(walls, piece);
            if (!wallGuard.Usable || !piece.TryGetComponent(out BoxCollider box))
                return;
            Vector2 wanted = FurnitureWallGuard.Flat(piece.position), best = wanted;
            float yaw = piece.eulerAngles.y, top = piece.position.y + box.size.y * piece.lossyScale.y;
            if (!wallGuard.Touches(wanted, yaw, top))
                return;
            const int reach = 30;
            const float step = 0.05f;
            float nearest = float.MaxValue;
            for (int x = -reach; x <= reach; x++)
            for (int z = -reach; z <= reach; z++)
            {
                Vector2 offset = new Vector2(x, z) * step, spot = wanted + offset;
                if (offset.sqrMagnitude >= nearest || !footprint.Any(strip => strip.Contains(spot)) || wallGuard.Touches(spot, yaw, top))
                    continue;
                nearest = offset.sqrMagnitude;
                best = spot;
            }
            // From there back toward the wanted place until it touches the wall.
            best = wallGuard.Sweep(best, wanted, yaw, top);
            piece.position = new Vector3(best.x, piece.position.y, best.y);
        }

        // A wall that is being moved pushes the furniture in front of it.
        internal void PushFurnitureOutOfWalls()
        {
            foreach (GameObject piece in FurnitureItems())
            {
                wallGuard.Prepare(walls, piece.transform);
                if (!wallGuard.Usable || !piece.TryGetComponent(out BoxCollider box))
                    continue;
                Vector2 from = FurnitureWallGuard.Flat(piece.transform.position);
                Vector2 to = wallGuard.PushOut(from, piece.transform.eulerAngles.y, piece.transform.position.y + box.size.y * piece.transform.lossyScale.y);
                if (to != from)
                    piece.transform.position = new Vector3(to.x, piece.transform.position.y, to.y);
            }
        }

        private Vector2 PlanPoint(Vector3 world)
        {
            Vector3 local = transform.InverseTransformPoint(world);
            return new Vector2(local.x, local.z) / PlanMetersPerPixel;
        }
    }
}
