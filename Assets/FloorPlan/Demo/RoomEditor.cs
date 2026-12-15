using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace FloorPlanVR
{
    // "Edit walls" mode: walls can be grabbed and pushed sideways, the ceiling can be grabbed and moved up or down.
    // Outside this mode the walls cannot be grabbed, so walking and moving furniture work as before.
    public sealed class RoomEditor : MonoBehaviour
    {
        private const float Grid = 0.05f;
        private const float HighestCeiling = 6f;
        private static readonly Color WallColor = new Color(0.86f, 0.79f, 0.67f);
        private static readonly Color CeilingColor = new Color(0.92f, 0.86f, 0.74f);
        private static readonly Color PointedColor = new Color(0.78f, 0.84f, 0.84f);
        private static readonly Color HeldColor = new Color(1f, 0.80f, 0.35f);

        private sealed class State
        {
            public WallSegment[] Walls;
            public float Ceiling;
        }

        private FloorPlanDemo demo;
        private State original;
        private readonly Stack<State> history = new Stack<State>();
        private readonly List<XRSimpleInteractable> handles = new List<XRSimpleInteractable>();
        private XRSimpleInteractable ceilingHandle;
        private Transform ceilingPanel; // tells whether the ceiling was rebuilt since its handle was made

        private XRSimpleInteractable held;
        private EditableWall heldWall; // null while the ceiling is held
        private Transform hand;
        private State before;
        private Vector3 axis, grabPoint, handStart;
        private float moved, wheel, gain;
        private InputAction stick;
        private bool byMouse, byHeight;
        private float mouseStart;

        public bool Active { get; private set; }
        public string Status { get; private set; } = "";

        // Called after every generation. The current room becomes the one RESET returns to.
        internal void Begin(FloorPlanDemo room)
        {
            SetActive(false);
            demo = room;
            original = Capture();
            history.Clear();
        }

        public void SetActive(bool active)
        {
            if (active == Active)
                return;
            Active = active;
            if (!active)
                Release();
            foreach (XRSimpleInteractable handle in handles)
                Remove(handle);
            handles.Clear();
            Remove(ceilingHandle);
            ceilingHandle = null;
            demo.AllowFurnitureGrabbing(!active);
            if (active)
            {
                foreach (EditableWall wall in demo.Walls)
                    handles.Add(AddHandle(wall.gameObject, wall));
                RefreshCeilingHandle();
                ShowCeilingHeight();
            }
        }

        private static void Remove(XRSimpleInteractable handle)
        {
            if (handle == null)
                return;
            Paint(handle, null);
            Destroy(handle);
        }

        public void MoveCeiling(float change)
        {
            if (held != null)
                return;
            Remember(Capture());
            demo.SetCeilingHeight(Mathf.Min(HighestCeiling, demo.CeilingHeight + change));
            Invoke(nameof(ShowCeilingHeight), 0.05f); // the demo applies its own lower limit first
        }

        public void Undo()
        {
            if (held != null)
                return;
            // Steps that changed nothing, such as lowering a ceiling that is already as low as possible, are skipped.
            State now = Capture();
            while (history.Count > 0)
            {
                State last = history.Pop();
                if (Mathf.Approximately(last.Ceiling, now.Ceiling) &&
                    last.Walls.Zip(now.Walls, (a, b) => a.Start == b.Start && a.End == b.End).All(same => same))
                    continue;
                Restore(last);
                return;
            }
        }

        public void ResetRoom()
        {
            if (held != null)
                return;
            Remember(Capture());
            Restore(original);
        }

        private void Remember(State state) => history.Push(state);

        private State Capture() => new State { Walls = demo.Generator.CaptureSegments(), Ceiling = demo.CeilingHeight };

        private void Restore(State state)
        {
            demo.Generator.ApplySegments(state.Walls);
            demo.SetCeilingHeight(state.Ceiling);
            demo.PushFurnitureOutOfWalls();
            Invoke(nameof(ShowCeilingHeight), 0.05f);
        }

        private void ShowCeilingHeight() => Status = $"천장 {demo.CeilingHeight - demo.FloorHeight:0.00} m";

        // ---------------------------------------------------------------- grabbing

        private XRSimpleInteractable AddHandle(GameObject target, EditableWall wall)
        {
            var handle = target.AddComponent<XRSimpleInteractable>();
            handle.hoverEntered.AddListener(_ => { if (held == null) Paint(handle, PointedColor); });
            handle.hoverExited.AddListener(_ => { if (held != handle) Paint(handle, null); });
            handle.selectEntered.AddListener(args => Grab(handle, wall, args));
            handle.selectExited.AddListener(_ => { if (held == handle) Release(); });
            return handle;
        }

        // Moving a wall rebuilds the ceiling panels, and a handle only knows the colliders that existed when it was made.
        private void RefreshCeilingHandle()
        {
            Transform panel = demo.CeilingPanel;
            if (panel == null || (ceilingHandle != null && panel == ceilingPanel))
                return;
            if (ceilingHandle != null)
            {
                Remove(ceilingHandle); // it is gone at the end of this frame, and the new one follows in the next
                return;
            }
            ceilingPanel = panel;
            ceilingHandle = AddHandle(demo.CeilingObject, null);
        }

        private static void Paint(XRSimpleInteractable handle, Color? color)
        {
            if (handle == null)
                return;
            if (handle.TryGetComponent(out EditableWall _))
                DemoFinishes.Paint(handle.GetComponent<Renderer>(), color ?? WallColor, 0.04f);
            else
                foreach (Renderer panel in handle.GetComponentsInChildren<Renderer>(true).Where(part => part.name == "Ceiling panel"))
                    DemoFinishes.Paint(panel, color ?? CeilingColor);
        }

        private void Grab(XRSimpleInteractable handle, EditableWall wall, SelectEnterEventArgs args)
        {
            if (held != null)
                return;
            held = handle;
            heldWall = wall;
            before = Capture();
            moved = wheel = 0f;
            // The toolkit would multiply the movement of a distant grab by about ten, far too coarse for a wall.
            grabPoint = args.interactorObject.GetAttachTransform(handle).position;
            hand = args.interactorObject.transform;
            handStart = hand.position;
            gain = Vector3.Distance(handStart, grabPoint) < 0.5f ? 1f : 2f;
            stick = args.interactorObject.handedness == InteractorHandedness.Left ? ControllerInput.LeftStick : ControllerInput.RightStick;
            axis = Vector3.up;
            if (wall != null)
            {
                axis = Vector3.Cross(Vector3.up, wall.transform.forward).normalized;
                if (Camera.main != null && Vector3.Dot(axis, Camera.main.transform.forward) < 0f)
                    axis = -axis; // positive means away from the visitor
            }

            // With a mouse the cursor decides. The simulated controller only turns, so it could never push a wall away.
            byMouse = Mouse.current != null && Mouse.current.leftButton.isPressed && Camera.main != null;
            if (byMouse)
            {
                foreach (RaycastHit hit in Physics.RaycastAll(MouseRay(), 50f).OrderBy(hit => hit.distance))
                {
                    if (!hit.transform.IsChildOf(handle.transform))
                        continue;
                    grabPoint = hit.point;
                    break;
                }
                // Seen almost head-on, a meter is only a few pixels long. Then up means away and down means closer.
                Vector2 near = Camera.main.WorldToScreenPoint(grabPoint - axis * 0.25f);
                Vector2 far = Camera.main.WorldToScreenPoint(grabPoint + axis * 0.25f);
                byHeight = Vector2.Distance(near, far) * 2f < Screen.height * 0.12f;
                mouseStart = Mouse.current.position.ReadValue().y;
            }
            Paint(handle, HeldColor);
        }

        private void Release()
        {
            if (held == null)
                return;
            if (moved != 0f)
                Remember(before);
            Paint(held, null);
            held = null;
            heldWall = null;
            ShowCeilingHeight();
        }

        private static Ray MouseRay() => Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());

        private void Update()
        {
            if (!Active)
                return;
            if (held == null)
            {
                RefreshCeilingHandle();
                return;
            }
            if (hand == null || (byMouse && Camera.main == null))
            {
                Release();
                return;
            }

            float wanted = !byMouse ? Vector3.Dot(hand.position - handStart, axis) * gain
                : byHeight ? (Mouse.current.position.ReadValue().y - mouseStart) / Screen.height * 4f
                : AlongAxis(MouseRay());
            if (Mouse.current != null)
            {
                float turn = Mouse.current.scroll.ReadValue().y;
                if (turn != 0f)
                    wheel += Mathf.Sign(turn) * Grid;
            }
            if (!byMouse)
                wheel += stick.ReadValue<Vector2>().y * Time.deltaTime; // forward pushes a wall away and lifts the ceiling
            wanted = Mathf.Round((wanted + wheel) / Grid) * Grid;
            if (Mathf.Approximately(wanted, moved))
                return;
            if (heldWall == null)
            {
                demo.SetCeilingHeight(Mathf.Min(HighestCeiling, before.Ceiling + wanted));
                moved = wanted;
                ShowCeilingHeight();
            }
            else
            {
                // One grid step at a time, so a fast movement cannot jump over furniture instead of pushing it.
                while (!Mathf.Approximately(wanted, moved))
                {
                    float next = Mathf.MoveTowards(moved, wanted, Grid);
                    if (!demo.Generator.TryMoveWall(before.Walls, heldWall, new Vector2(axis.x, axis.z) * next))
                        break;
                    moved = next;
                    demo.PushFurnitureOutOfWalls();
                }
                Status = $"벽 {moved:+0.00;-0.00;0.00} m";
            }
        }

        // How far along the moving direction the cursor points: the place on that line closest to the mouse ray.
        private float AlongAxis(Ray ray)
        {
            float parallel = Vector3.Dot(axis, ray.direction);
            float spread = 1f - parallel * parallel;
            if (spread < 0.01f)
                return moved - wheel; // looking straight along the line: only the wheel can move it
            Vector3 offset = grabPoint - ray.origin;
            float along = (parallel * Vector3.Dot(ray.direction, offset) - Vector3.Dot(axis, offset)) / spread;
            return Mathf.Clamp(along, -10f, 10f);
        }
    }
}
