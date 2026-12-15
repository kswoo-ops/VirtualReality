using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FloorPlanVR
{
    // Where the visitor starts: just inside the entrance, looking into the room. Without a usable entrance, the place
    // with the widest view.
    public sealed partial class FloorPlanDemo
    {
        private const float NearestView = 2f;  // closer than this, a wall fills the view
        private const float FarthestView = 8f; // more does not make a place better

        private bool TryFindView(out Vector3 spot, out Vector3 view)
        {
            Physics.SyncTransforms();
            var places = new List<(Vector3 spot, Vector3 view, float score)>();
            foreach ((Vector3 door, Vector3 inward) in Entrances())
            {
                Vector3 sideways = Vector3.Cross(Vector3.up, inward);
                // Beyond the reach of an open door leaf.
                for (float depth = 1.2f; depth < 2.5f; depth += 0.3f)
                for (float side = -0.6f; side < 0.7f; side += 0.3f)
                    Rate(door + inward * depth + sideways * side, inward, 60, 15);
            }
            if (places.Count == 0)
            {
                const float step = 0.5f;
                foreach (Rect strip in footprint)
                    for (float x = strip.xMin + step * 0.5f; x < strip.xMax; x += step)
                    for (float z = strip.yMin + step * 0.5f; z < strip.yMax; z += step)
                        Rate(new Vector3(x, floorY, z), Vector3.forward, 180, 30);
            }
            (spot, view, _) = places.OrderByDescending(place => place.score).FirstOrDefault();
            return places.Count > 0;

            void Rate(Vector3 place, Vector3 ahead, int widest, int step)
            {
                if (!IsFloor(place) || !IsFree(place))
                    return;
                for (int angle = -widest; angle <= widest; angle += step)
                {
                    Vector3 direction = Quaternion.Euler(0f, angle, 0f) * ahead;
                    float nearest = FarthestView, sum = 0f;
                    for (int ray = -30; ray <= 30; ray += 15)
                    {
                        float distance = ViewDistance(place, Quaternion.Euler(0f, ray, 0f) * direction);
                        sum += distance;
                        if (Mathf.Abs(ray) <= 15)
                            nearest = Mathf.Min(nearest, distance);
                    }
                    if (nearest >= NearestView)
                        places.Add((place, direction, sum / 5f - Mathf.Abs(angle) * 0.01f)); // rather straight ahead
                }
            }
        }

        // Doorways with the room on one side and no floor on the other, and the direction into the room.
        private IEnumerable<(Vector3 door, Vector3 inward)> Entrances()
        {
            foreach (EditableWall wall in walls)
            foreach (WallOpening opening in wall.Openings)
            {
                if (opening.IsWindow)
                    continue;
                Vector2 along = (wall.End - wall.Start).normalized, center = wall.Start + along * opening.Center;
                Transform space = wall.transform.parent;
                Vector3 door = space.TransformPoint(new Vector3(center.x, 0f, center.y));
                door.y = floorY;
                Vector3 across = space.TransformDirection(new Vector3(-along.y, 0f, along.x));
                bool front = IsFloor(door + across), back = IsFloor(door - across);
                if (front != back)
                    yield return (door, front ? across : -across);
            }
        }

        private bool IsFloor(Vector3 point) => footprint.Any(strip => strip.Contains(new Vector2(point.x, point.z)));

        private bool IsFree(Vector3 place) =>
            !Physics.OverlapCapsule(place + Vector3.up * 0.4f, place + Vector3.up * 1.5f, 0.35f).Any(hit => IsObstacle(hit.transform));

        private float ViewDistance(Vector3 place, Vector3 direction)
        {
            float nearest = FarthestView;
            foreach (RaycastHit hit in Physics.RaycastAll(place + Vector3.up * 1.5f, direction, FarthestView))
                if (hit.distance < nearest && IsObstacle(hit.transform))
                    nearest = hit.distance;
            return nearest;
        }

        private bool IsObstacle(Transform hit) => hit.GetComponentInParent<EditableWall>() != null ||
            (furnitureRoot != null && hit.IsChildOf(furnitureRoot.transform));
    }
}
