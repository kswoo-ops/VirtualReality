using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace FloorPlanVR
{
    // A two-point ruler. It has no colliders and never moves the geometry it measures.
    internal sealed class RoomMeasurement : IDisposable
    {
        private enum Phase { FirstPoint, SecondPoint, Complete }
        private static readonly Color Accent = new Color(0.15f, 0.90f, 0.78f);
        private readonly FloorPlanDemo demo;
        private readonly Camera eye;
        private readonly GameObject root, firstMarker, secondMarker;
        private readonly Material material;
        private readonly LineRenderer pointer, line;
        private readonly Transform label;
        private readonly TMP_Text value;
        private readonly InputAction trigger;
        private readonly RaycastHit[] hits = new RaycastHit[128];
        private readonly int readyFrame;
        private NearFarInteractor rightHand;
        private XRRayInteractor rightRay;
        private Phase phase;
        private Vector3 start, end;
        private bool useController, disposed;

        public string Status { get; private set; } = "시작점 선택";

        public RoomMeasurement(FloorPlanDemo demo, Camera eye)
        {
            this.demo = demo;
            this.eye = eye;
            root = new GameObject("Distance measurement");
            root.transform.SetParent(demo.transform, true);
            material = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default"));
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Accent);
            if (material.HasProperty("_Color")) material.SetColor("_Color", Accent);
            pointer = MakeLine("Aim ray", 0.006f);
            line = MakeLine("Measured segment", 0.018f);
            firstMarker = MakeMarker("Point A");
            secondMarker = MakeMarker("Point B");
            label = UiKit.WorldCanvas("Measurement result", new Vector2(250f, 64f), eye);
            label.SetParent(root.transform, true);
            label.GetComponent<GraphicRaycaster>().enabled = false;
            label.GetComponent<TrackedDeviceGraphicRaycaster>().enabled = false;
            UiKit.GlassPanel(label, "Value", Vector2.zero, new Vector2(250f, 64f), 24f, false);
            value = UiKit.Text(label, "", Vector2.zero, new Vector2(234f, 60f), 28f, UiKit.TextColor, strong: true);

            trigger = new InputAction("Measure point", InputActionType.Button, "<XRController>{RightHand}/triggerPressed");
            trigger.AddBinding("<XRController>{RightHand}/trigger");
            trigger.Enable();
            readyFrame = Time.frameCount + 2; // ignore the press that opened the tool
            useController = XRSettings.isDeviceActive;
            FindController();
            demo.AllowFurnitureGrabbing(false);
            Reset();
        }

        public void Reset()
        {
            phase = Phase.FirstPoint;
            pointer.enabled = line.enabled = false;
            firstMarker.SetActive(false);
            secondMarker.SetActive(false);
            label.gameObject.SetActive(false);
            Status = "시작점 선택";
        }

        public void Tick()
        {
            if (disposed || demo == null || eye == null) return;
            Mouse mouse = Mouse.current;
            bool mousePress = !XRSettings.isDeviceActive && mouse != null && mouse.leftButton.wasPressedThisFrame;
            bool controllerPress = trigger.WasPressedThisFrame();
            if (mousePress) useController = false;
            else if (controllerPress) useController = true;
            if (XRSettings.isDeviceActive) useController = true;

            bool validRay = TryAim(useController, out Ray ray);
            bool overUi = useController ? ControllerOverUi() : MouseOverUi(mouse);
            Vector3 point = default;
            bool hit = validRay && !overUi && TrySurface(ray, out point);
            pointer.enabled = validRay && !overUi && phase != Phase.Complete;
            if (pointer.enabled)
            {
                pointer.SetPosition(0, ray.origin);
                pointer.SetPosition(1, hit ? point : ray.GetPoint(8f));
            }

            if (phase == Phase.SecondPoint)
            {
                line.enabled = hit;
                secondMarker.SetActive(hit);
                label.gameObject.SetActive(hit);
                if (hit) DrawResult(point);
            }
            else if (phase == Phase.Complete) DrawResult(end);

            if (Time.frameCount < readyFrame || (!mousePress && !controllerPress) || !hit) return;
            if (phase == Phase.SecondPoint)
            {
                if (Vector3.Distance(start, point) < 0.01f) return;
                end = point;
                phase = Phase.Complete;
                pointer.enabled = false;
                DrawResult(end);
                Status = FormatDistance(Vector3.Distance(start, end));
            }
            else
            {
                Reset();
                start = point;
                firstMarker.transform.position = start;
                firstMarker.SetActive(true);
                phase = Phase.SecondPoint;
                Status = "끝점 선택";
            }
        }

        private void FindController()
        {
            foreach (NearFarInteractor interactor in UnityEngine.Object.FindObjectsByType<NearFarInteractor>(FindObjectsSortMode.None))
                if (interactor.isActiveAndEnabled && interactor.handedness == InteractorHandedness.Right)
                { rightHand = interactor; break; }
            foreach (XRRayInteractor interactor in UnityEngine.Object.FindObjectsByType<XRRayInteractor>(FindObjectsSortMode.None))
                if (interactor.isActiveAndEnabled && interactor.handedness == InteractorHandedness.Right)
                { rightRay = interactor; break; }
        }

        private bool TryAim(bool controller, out Ray ray)
        {
            ray = default;
            if (!controller && Mouse.current != null)
            {
                ray = eye.ScreenPointToRay(Mouse.current.position.ReadValue());
                return true;
            }
            Transform origin = null;
            if (rightHand != null && rightHand.isActiveAndEnabled && rightHand.farInteractionCaster != null)
                origin = rightHand.curveOrigin;
            if (origin == null && rightRay != null && rightRay.isActiveAndEnabled)
                origin = rightRay.rayOriginTransform;
            if (origin == null) return false;
            ray = new Ray(origin.position, origin.forward);
            return true;
        }

        private bool ControllerOverUi() =>
            (rightHand != null && rightHand.isActiveAndEnabled && rightHand.TryGetCurrentUIRaycastResult(out var near) && near.gameObject != null) ||
            (rightRay != null && rightRay.isActiveAndEnabled && rightRay.TryGetCurrentUIRaycastResult(out var far) && far.gameObject != null);

        private static bool MouseOverUi(Mouse mouse)
        {
            if (mouse == null || EventSystem.current == null) return false;
            if (EventSystem.current.IsPointerOverGameObject()) return true;
            // The world-space canvas may use the XR input module rather than a mouse pointer id.
            if (!mouse.leftButton.wasPressedThisFrame) return false;
            var results = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = mouse.position.ReadValue() }, results);
            return results.Exists(result => result.module is GraphicRaycaster);
        }

        private bool TrySurface(Ray ray, out Vector3 point)
        {
            point = default;
            int count = Physics.RaycastNonAlloc(ray, hits, 100f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            RaycastHit[] results = hits;
            // The non-allocating buffer is normally enough; a large scene still needs the closest surface.
            if (count == hits.Length)
            {
                results = Physics.RaycastAll(ray, 100f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                count = results.Length;
            }
            float closest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = results[i];
                if (hit.collider == null || hit.distance >= closest || !demo.IsMeasurementSurface(hit.collider)) continue;
                closest = hit.distance;
                point = hit.point;
            }
            return !float.IsPositiveInfinity(closest);
        }

        private void DrawResult(Vector3 point)
        {
            line.enabled = true;
            line.SetPosition(0, start);
            line.SetPosition(1, point);
            secondMarker.transform.position = point;
            secondMarker.SetActive(true);
            label.gameObject.SetActive(true);
            label.position = (start + point) * 0.5f + Vector3.up * 0.12f;
            Vector3 facing = label.position - eye.transform.position;
            if (facing.sqrMagnitude > 0.0001f) label.rotation = Quaternion.LookRotation(facing, Vector3.up);
            label.localScale = Vector3.one * (0.0011f * Mathf.Clamp(facing.magnitude, 0.5f, 12f));
            string text = FormatDistance(Vector3.Distance(start, point));
            if (value.text != text) value.text = text;
        }

        internal static string FormatDistance(float distance) => $"{distance:0.00} m | {distance * 100f:0} cm";

        private LineRenderer MakeLine(string name, float width)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(root.transform, false);
            var result = obj.AddComponent<LineRenderer>();
            result.sharedMaterial = material;
            result.startColor = result.endColor = Accent;
            result.startWidth = result.endWidth = width;
            result.positionCount = 2;
            result.useWorldSpace = true;
            result.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            result.receiveShadows = false;
            result.enabled = false;
            return result;
        }

        private GameObject MakeMarker(string name)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = name;
            marker.transform.SetParent(root.transform, false);
            marker.transform.localScale = Vector3.one * 0.045f;
            marker.GetComponent<Collider>().enabled = false;
            marker.GetComponent<Renderer>().sharedMaterial = material;
            marker.SetActive(false);
            return marker;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            trigger.Disable();
            trigger.Dispose();
            if (demo != null && (demo.RoomEditor == null || !demo.RoomEditor.Active)) demo.AllowFurnitureGrabbing(true);
            if (root != null) { root.SetActive(false); UnityEngine.Object.Destroy(root); }
            if (material != null) UnityEngine.Object.Destroy(material);
        }
    }
}
