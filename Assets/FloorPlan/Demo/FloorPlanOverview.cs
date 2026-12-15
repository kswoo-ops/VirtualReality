using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace FloorPlanVR
{
    // Switches between the visitor's eyes and a camera that looks at the whole room from above (Tab or the menu button).
    // The XR rig is not moved, so the visitor comes back to exactly the same place.
    public sealed class FloorPlanOverview : MonoBehaviour
    {
        private const int UiLayer = 5;
        private FloorPlanDemo demo;
        private Camera overview;
        private Camera eye;
        private OverviewOrbit orbit;
        private XRInteractionSimulator simulator;
        private Bounds room;
        private GameObject controls;
        private UiBar bar;
        private UiHint hint;
        private string tooltip;
        private float hintUntil;
        private bool help, mouseOnBar, mouseBefore;

        private static readonly Vector2 PanelSize = new Vector2(1180f, 800f);
        private RenderTexture screen;
        private bool onPanel;

        // A headset cannot show the monitor, so there the view appears on a floating panel. Can be set to try that without one.
        internal static bool ForcePanel;

        public bool Active => overview != null && overview.enabled;

        private void Awake()
        {
            demo = GetComponent<FloorPlanDemo>();
            overview = new GameObject("Overview Camera").AddComponent<Camera>();
            overview.transform.SetParent(transform, false);
            overview.orthographic = true;
            overview.clearFlags = CameraClearFlags.SolidColor;
            overview.backgroundColor = new Color(0.105f, 0.132f, 0.123f);
            overview.cullingMask = ~(1 << UiLayer); // the menus float in front of the visitor and mean nothing from above
            overview.GetUniversalAdditionalCameraData().allowXRRendering = false;
            overview.depth = 50f;
            overview.enabled = false;
            orbit = new OverviewOrbit(overview);
        }

        private void Update()
        {
            // The XR simulator also uses Tab, to cycle its devices. Its keys [ ] and H select the same devices directly.
            if (simulator == null && XRInteractionSimulator.instance != null)
            {
                simulator = XRInteractionSimulator.instance;
                simulator.cycleDevicesInput.inputSourceMode = XRInputButtonReader.InputSourceMode.Unused;
            }
            if (WalkInput.KeyDown(KeyCode.Tab))
                Toggle();
            else if (Active && WalkInput.KeyDown(KeyCode.Escape))
                Show(false);
            if (!Active)
                return;
            Mouse mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame))
                mouseOnBar = bar.Contains(mouse.position.ReadValue());
            else if (mouse == null || !(mouse.leftButton.isPressed || mouse.rightButton.isPressed))
                mouseOnBar = false;
            orbit.Update(room, !mouseOnBar && !onPanel);
            hint.Show(tooltip ?? (help || Time.unscaledTime < hintUntil ? onPanel
                ? "왼쪽 스틱  회전     오른쪽 스틱  이동     B / A  확대 / 축소     왼쪽 메뉴 버튼  돌아가기"
                : "끌기  회전     오른쪽 버튼 끌기  이동     휠  확대     Tab  돌아가기" : null));
        }

        public void Toggle()
        {
            if (Active)
                Show(false);
            else if (demo.WallCount > 0 && RuntimeFurnitureEditor.Current == null)
                StartCoroutine(ShowNextFrame());
        }

        // The click on the menu button has to end first, otherwise the simulated trigger would stay pressed.
        private IEnumerator ShowNextFrame()
        {
            yield return null;
            yield return null;
            Show(true);
        }

        internal void Show(bool active)
        {
            if (active == Active)
                return;
            if (active)
            {
                eye = Camera.main;
                room = demo.RoomBounds();
                onPanel = XRSettings.isDeviceActive || ForcePanel;
                if (controls == null)
                    BuildControls();
                if (onPanel)
                    UiKit.Float(controls.transform, PanelSize, eye);
                orbit.Reset(room);
            }
            overview.enabled = active;
            ControllerInput.AllowWalking(!active); // the sticks steer the view meanwhile
            demo.ShowCeiling(!active);
            if (controls != null)
                controls.SetActive(active);
            tooltip = null;
            hintUntil = Time.unscaledTime + 5f;
            if (onPanel)
                return;
            if (eye != null)
                eye.enabled = !active;
            // The same mouse and keys would move the simulated headset and hands meanwhile.
            if (simulator != null)
                simulator.enabled = !active;
            UseMouse(active);
        }

        private void OnDestroy()
        {
            Show(false);
            if (overview != null)
                Destroy(overview.gameObject);
            if (screen != null)
            {
                screen.Release();
                Destroy(screen);
                Destroy(controls);
            }
        }

        private void BuildControls()
        {
            if (onPanel)
            {
                Transform root = UiKit.WorldCanvas("Overview panel", PanelSize, eye);
                controls = root.gameObject;
                UiKit.GlassPanel(root, "Panel", Vector2.zero, PanelSize, 44f);
                var size = new Vector2(PanelSize.x - 48f, PanelSize.y - 128f);
                screen = new RenderTexture((int)size.x, (int)size.y, 24) { antiAliasing = 4 };
                overview.targetTexture = screen;
                var picture = new GameObject("View", typeof(RectTransform)) { layer = UiLayer }.AddComponent<RawImage>();
                picture.transform.SetParent(root, false);
                picture.rectTransform.anchoredPosition = new Vector2(0f, -40f);
                picture.rectTransform.sizeDelta = size;
                picture.texture = screen;
                picture.raycastTarget = false;
                var head = (RectTransform)new GameObject("Top", typeof(RectTransform)).transform;
                head.SetParent(root, false);
                head.anchoredPosition = new Vector2(0f, PanelSize.y * 0.5f - 52f);
                AddBar(head);
                return;
            }

            // Without a headset the view fills the monitor, so its controls lie flat on it.
            controls = new GameObject("Overview controls", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            controls.transform.SetParent(transform, false);
            var canvas = controls.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = controls.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1400f, 880f);
            scaler.matchWidthOrHeight = 0.5f;
            var top = (RectTransform)new GameObject("Top", typeof(RectTransform)).transform;
            top.SetParent(controls.transform, false);
            top.anchorMin = top.anchorMax = new Vector2(0.5f, 1f);
            top.sizeDelta = Vector2.zero;
            top.anchoredPosition = new Vector2(0f, -60f);
            AddBar(top);
        }

        private void AddBar(Transform top)
        {
            bar = new UiBar(top, "위에서 보기", 170f, text => tooltip = text);
            bar.Add(Icon.Top, "바로 위에서 (T)", () => orbit.LookDown());
            bar.Add(Icon.Reset, "처음 시점 (R)", () => orbit.Reset(room));
            bar.Add(Icon.Help, "도움말", () => help = !help);
            bar.AddPill("돌아가기", 136f, () => Show(false));
            hint = new UiHint(top, -50f);
        }

        // The simulator switches the normal mouse input of the interface off, and it is paused here.
        private void UseMouse(bool use)
        {
            var module = EventSystem.current == null ? null : EventSystem.current.currentInputModule as XRUIInputModule;
            if (module == null)
                return;
            if (use)
                mouseBefore = module.enableMouseInput;
            module.enableMouseInput = use || mouseBefore;
        }
    }
}
