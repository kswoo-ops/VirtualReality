using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

namespace FloorPlanVR
{
    internal sealed class FloorPlanWalkthrough : MonoBehaviour
    {
        private const float WalkSpeed = 2.5f;
        private CharacterController body;
        private Camera eye;
        private Camera overview;
        private GameObject ceiling;
        private Vector3 spawn;
        private Bounds roomBounds;
        private string walkthroughTitle;
        private float lastAspect;
        private float pitch;
        private float yaw;
        private float fallSpeed;
        private bool capturedPointer;
        private bool showControls = true;
        private float orbitYaw;
        private float orbitPitch;
        private float orbitSize;
        private float startSize;
        private Vector3 orbitTarget;
        private GUIStyle titleStyle;
        private GUIStyle hintStyle;

        internal void Initialize(Camera overview, GameObject ceiling, Vector3 spawn, Bounds roomBounds, string walkthroughTitle)
        {
            this.overview = overview;
            this.ceiling = ceiling;
            this.spawn = spawn;
            this.roomBounds = roomBounds;
            this.walkthroughTitle = walkthroughTitle;
            transform.position = spawn;

            float bodyHeight = Mathf.Min(1.8f, roomBounds.size.y - 0.1f);
            body = gameObject.AddComponent<CharacterController>();
            body.height = bodyHeight;
            body.radius = 0.24f;
            body.center = Vector3.up * (bodyHeight * 0.5f);
            body.stepOffset = 0.15f;
            body.minMoveDistance = 0f;

            eye = new GameObject("Eye Level Camera").AddComponent<Camera>();
            eye.transform.SetParent(transform, false);
            eye.transform.localPosition = Vector3.up * Mathf.Min(1.63f, bodyHeight - 0.12f);
            eye.fieldOfView = 65f;
            eye.nearClipPlane = 0.09f;
            eye.farClipPlane = Mathf.Max(30f, 2f * roomBounds.size.magnitude);
            eye.clearFlags = overview.clearFlags;
            eye.backgroundColor = overview.backgroundColor;
            ResetView();
            SetOverview(false);
        }

        private void Update()
        {
            if (eye == null)
                return;
            if (WalkInput.KeyDown(KeyCode.H))
                showControls = !showControls;
            if (WalkInput.KeyDown(KeyCode.Tab))
                SetOverview(!overview.enabled);
            if (overview.enabled)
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
                        ResetOverview();
                }
                UpdateOverview();
                return;
            }
            if (WalkInput.KeyDown(KeyCode.R))
                ResetView();

            if (WalkInput.KeyDown(KeyCode.Escape))
                ReleasePointer();
            else if (WalkInput.MouseDown())
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                capturedPointer = true;
            }

            Vector3 movement = Vector3.zero;
            if (Cursor.lockState == CursorLockMode.Locked)
            {
                yaw += 2.5f * WalkInput.Look(true);
                pitch = Mathf.Clamp(pitch - 2.5f * WalkInput.Look(false), -80f, 80f);
                transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                eye.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);

                var input = new Vector3(WalkInput.Move(true), 0f, WalkInput.Move(false));
                movement = transform.TransformDirection(Vector3.ClampMagnitude(input, 1f)) * WalkSpeed;
            }
            fallSpeed = body.isGrounded ? -1f : fallSpeed - 12f * Time.deltaTime;
            movement.y = fallSpeed;
            body.Move(movement * Time.deltaTime);

            if (transform.position.y < spawn.y - 2f)
                ResetView();
        }

        // Overview camera: left drag orbits, right or middle drag pans, the wheel zooms, R resets and T looks straight down.
        private void ResetOverview()
        {
            FloorPlanDemo.FrameOverview(overview, roomBounds);
            lastAspect = overview.aspect;
            Vector3 angles = overview.transform.eulerAngles;
            orbitYaw = angles.y;
            orbitPitch = angles.x;
            orbitTarget = roomBounds.center;
            orbitSize = startSize = overview.orthographicSize;
        }

        private void UpdateOverview()
        {
            if (orbitSize <= 0f)
                ResetOverview();
            if (WalkInput.KeyDown(KeyCode.R))
                ResetOverview();
            else if (WalkInput.KeyDown(KeyCode.T))
                orbitPitch = 90f;

            Vector2 drag = WalkInput.PointerDelta();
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
                Vector3 extent = roomBounds.extents;
                orbitTarget = new Vector3(
                    Mathf.Clamp(orbitTarget.x, roomBounds.min.x - extent.x, roomBounds.max.x + extent.x),
                    roomBounds.center.y,
                    Mathf.Clamp(orbitTarget.z, roomBounds.min.z - extent.z, roomBounds.max.z + extent.z));
            }

            float wheel = WalkInput.Scroll();
            if (wheel != 0f)
                orbitSize = Mathf.Clamp(orbitSize * Mathf.Pow(0.88f, wheel), startSize * 0.12f, startSize * 3f);

            Quaternion rotation = Quaternion.Euler(orbitPitch, orbitYaw, 0f);
            float radius = roomBounds.extents.magnitude;
            overview.transform.rotation = rotation;
            overview.transform.position = orbitTarget - rotation * Vector3.forward * (2f * radius + 1f);
            overview.orthographicSize = orbitSize;
        }

        internal void UpdateRoom(Bounds bounds, Vector3 newSpawn, bool onFloor)
        {
            roomBounds = bounds;
            spawn = newSpawn;
            eye.farClipPlane = Mathf.Max(30f, 2f * bounds.size.magnitude);
            if (!onFloor)
                ResetView();
        }

        private void ResetView()
        {
            body.enabled = false;
            transform.SetPositionAndRotation(spawn, Quaternion.Euler(0f, 5f, 0f));
            body.enabled = true;
            yaw = 5f;
            pitch = 6f;
            eye.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            fallSpeed = 0f;
        }

        private void OnGUI()
        {
            if (eye == null || !showControls)
                return;
            titleStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold };
            hintStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
            titleStyle.normal.textColor = new Color(0.97f, 0.95f, 0.90f);
            hintStyle.normal.textColor = new Color(0.86f, 0.90f, 0.87f);

            float width = Mathf.Min(318f, Screen.width - 24f);
            if (width <= 36f)
                return;
            var panel = new Rect(12f, Screen.height - 82f, width, 70f);
            Color previous = GUI.color;
            GUI.color = new Color(0.10f, 0.16f, 0.15f, 0.92f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = previous;
            GUI.Label(new Rect(panel.x + 12f, panel.y + 5f, width - 24f, 24f), walkthroughTitle, titleStyle);
            string hint = overview.enabled ? "Drag: rotate  ·  Right-drag: pan  ·  Wheel: zoom\nR: reset  ·  T: top view  ·  Tab: walk inside" :
                Cursor.lockState == CursorLockMode.Locked ? "WASD: walk  ·  Mouse: look  ·  R: reset\nTab: overview  ·  Esc: release  ·  H: hide" :
                "Click to look around  ·  WASD: walk\nTab: overview  ·  H: hide help";
            GUI.Label(new Rect(panel.x + 12f, panel.y + 31f, width - 24f, 36f), hint, hintStyle);
        }

        private void SetOverview(bool active)
        {
            overview.enabled = active;
            if (active)
                ResetOverview();
            eye.enabled = !active;
            ceiling.SetActive(!active);
            if (active)
                ReleasePointer();
        }

        private void OnDisable() => ReleasePointer();

        private void ReleasePointer()
        {
            if (!capturedPointer)
                return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            capturedPointer = false;
        }
    }

    // Reads the keyboard and mouse through whichever input backend the project has enabled.
    internal static class WalkInput
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        private const float DegreesPerPixel = 0.15f / 2.5f; // the caller multiplies by 2.5

        internal static bool KeyDown(KeyCode key)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
                return false;
            return key switch
            {
                KeyCode.H => keyboard.hKey.wasPressedThisFrame,
                KeyCode.Tab => keyboard.tabKey.wasPressedThisFrame,
                KeyCode.R => keyboard.rKey.wasPressedThisFrame,
                KeyCode.T => keyboard.tKey.wasPressedThisFrame,
                KeyCode.Escape => keyboard.escapeKey.wasPressedThisFrame,
                KeyCode.F5 => keyboard.f5Key.wasPressedThisFrame,
                KeyCode.F9 => keyboard.f9Key.wasPressedThisFrame,
                _ => false
            };
        }

        internal static bool MouseDown() => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;

        internal static bool MouseHeld(int button)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null)
                return false;
            return button switch
            {
                0 => mouse.leftButton.isPressed,
                1 => mouse.rightButton.isPressed,
                _ => mouse.middleButton.isPressed
            };
        }

        internal static Vector2 PointerDelta() => Mouse.current == null ? Vector2.zero : Mouse.current.delta.ReadValue();

        // Mouse wheel notches: positive when scrolling up.
        internal static float Scroll()
        {
            if (Mouse.current == null)
                return 0f;
            float wheel = Mouse.current.scroll.ReadValue().y;
            return wheel == 0f ? 0f : Mathf.Sign(wheel);
        }

        internal static float Look(bool horizontal)
        {
            if (Mouse.current == null)
                return 0f;
            Vector2 delta = Mouse.current.delta.ReadValue();
            return (horizontal ? delta.x : delta.y) * DegreesPerPixel;
        }

        internal static float Move(bool horizontal)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
                return 0f;
            return horizontal
                ? (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f)
                : (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
        }
#else
        internal static bool KeyDown(KeyCode key) => Input.GetKeyDown(key);
        internal static bool MouseDown() => Input.GetMouseButtonDown(0);
        internal static bool MouseHeld(int button) => Input.GetMouseButton(button);
        internal static Vector2 PointerDelta() => new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
        internal static float Scroll() => Input.mouseScrollDelta.y;
        internal static float Look(bool horizontal) => Input.GetAxisRaw(horizontal ? "Mouse X" : "Mouse Y");
        internal static float Move(bool horizontal) => Input.GetAxisRaw(horizontal ? "Horizontal" : "Vertical");
#endif
    }
}
