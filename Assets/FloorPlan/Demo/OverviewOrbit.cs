using UnityEngine;

namespace FloorPlanVR
{
    // Overview camera. Controllers: left stick orbits, right stick pans, B and A zoom. Mouse: left drag orbits, right or middle drag pans, the wheel zooms, R resets and T looks straight down.
    internal sealed class OverviewOrbit
    {
        private readonly Camera overview;
        private float lastAspect;
        private float orbitYaw;
        private float orbitPitch;
        private float orbitSize;
        private float startSize;
        private Vector3 orbitTarget;

        internal OverviewOrbit(Camera overview) => this.overview = overview;

        internal void Reset(Bounds room)
        {
            FloorPlanDemo.FrameOverview(overview, room);
            lastAspect = overview.aspect;
            Vector3 angles = overview.transform.eulerAngles;
            orbitYaw = angles.y;
            orbitPitch = angles.x;
            orbitTarget = room.center;
            orbitSize = startSize = overview.orthographicSize;
        }

        internal void LookDown() => orbitPitch = 90f;

        // "mouse" is false while the mouse is used for something else.
        internal void Update(Bounds room, bool mouse = true)
        {
            if (!Mathf.Approximately(overview.aspect, lastAspect))
            {
                float previous = lastAspect;
                lastAspect = overview.aspect;
                if (previous > 0.01f && orbitSize > 0f)
                {
                    // Keep what is on screen when the window is resized.
                    orbitSize *= Mathf.Max(1f, previous / lastAspect);
                    startSize = Mathf.Max(startSize, orbitSize);
                }
                else
                    Reset(room);
            }
            if (orbitSize <= 0f || WalkInput.KeyDown(KeyCode.R))
                Reset(room);
            else if (WalkInput.KeyDown(KeyCode.T))
                LookDown();

            Vector2 drag = mouse ? WalkInput.PointerDelta() : Vector2.zero;
            if (WalkInput.MouseHeld(0))
            {
                orbitYaw += drag.x * 0.25f;
                orbitPitch = Mathf.Clamp(orbitPitch - drag.y * 0.25f, 8f, 90f);
            }
            else if (WalkInput.MouseHeld(1) || WalkInput.MouseHeld(2))
            {
                float perPixel = 2f * orbitSize / Mathf.Max(1, Screen.height);
                Quaternion turn = Quaternion.Euler(0f, orbitYaw, 0f);
                orbitTarget -= turn * Vector3.right * (drag.x * perPixel);
                orbitTarget -= turn * Vector3.forward * (drag.y * perPixel / Mathf.Max(0.25f, Mathf.Sin(orbitPitch * Mathf.Deg2Rad)));
                KeepNear(room);
            }

            Vector2 orbit = ControllerInput.LeftStick.ReadValue<Vector2>(), pan = ControllerInput.RightStick.ReadValue<Vector2>();
            float seconds = Time.unscaledDeltaTime;
            orbitYaw -= orbit.x * 90f * seconds;
            orbitPitch = Mathf.Clamp(orbitPitch + orbit.y * 60f * seconds, 8f, 90f);
            if (pan != Vector2.zero)
            {
                orbitTarget += Quaternion.Euler(0f, orbitYaw, 0f) * new Vector3(pan.x, 0f, pan.y) * (orbitSize * seconds);
                KeepNear(room);
            }
            float zoom = (ControllerInput.Grow.IsPressed() ? 1f : 0f) - (ControllerInput.Shrink.IsPressed() ? 1f : 0f);
            if (zoom != 0f)
                orbitSize = Mathf.Clamp(orbitSize * Mathf.Exp(-zoom * seconds), startSize * 0.12f, startSize * 3f);

            float wheel = WalkInput.Scroll();
            if (wheel != 0f)
                orbitSize = Mathf.Clamp(orbitSize * Mathf.Pow(0.88f, wheel), startSize * 0.12f, startSize * 3f);

            Quaternion rotation = Quaternion.Euler(orbitPitch, orbitYaw, 0f);
            float radius = room.extents.magnitude;
            overview.transform.rotation = rotation;
            overview.transform.position = orbitTarget - rotation * Vector3.forward * (2f * radius + 1f);
            overview.orthographicSize = orbitSize;
        }

        private void KeepNear(Bounds room)
        {
            Vector3 extent = room.extents;
            orbitTarget = new Vector3(
                Mathf.Clamp(orbitTarget.x, room.min.x - extent.x, room.max.x + extent.x),
                room.center.y,
                Mathf.Clamp(orbitTarget.z, room.min.z - extent.z, room.max.z + extent.z));
        }
    }
}
