using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;
using FloorPlanVR;

// The in-game menu. While walking only a small "menu" button is visible. It opens a panel with furniture cards,
// and round buttons there lead to the other tools. Only one tool is open at a time.
public partial class FurnitureMenuUI : MonoBehaviour
{
    // The old menu of the scene. It stays hidden; its place under the camera is reused.
    public GameObject furniturePanel;
    public GameObject openFurnitureButton;

    private struct Item
    {
        public string Name;
        public DemoFurniture.Kind Kind;
        public Vector3 Size; // width, height, depth in meters

        public Item(string name, DemoFurniture.Kind kind, float width, float height, float depth)
        {
            Name = name;
            Kind = kind;
            Size = new Vector3(width, height, depth);
        }
    }

    private static readonly (string title, Item[] items)[] Catalog =
    {
        ("의자", new[]
        {
            new Item("기본 스툴", DemoFurniture.Kind.Chair, 0.50f, 0.46f, 0.50f),
            new Item("작은 스툴", DemoFurniture.Kind.Chair, 0.38f, 0.42f, 0.38f),
            new Item("넓은 스툴", DemoFurniture.Kind.Chair, 0.64f, 0.44f, 0.64f)
        }),
        ("테이블", new[]
        {
            new Item("4인 테이블", DemoFurniture.Kind.Table, 1.20f, 0.75f, 0.70f),
            new Item("2인 테이블", DemoFurniture.Kind.Table, 0.70f, 0.75f, 0.70f),
            new Item("6인 테이블", DemoFurniture.Kind.Table, 1.80f, 0.75f, 0.80f)
        }),
        ("카운터", new[]
        {
            new Item("기본 카운터", DemoFurniture.Kind.Counter, 1.60f, 0.90f, 0.60f),
            new Item("작은 카운터", DemoFurniture.Kind.Counter, 1.00f, 0.90f, 0.50f),
            new Item("긴 카운터", DemoFurniture.Kind.Counter, 2.40f, 0.90f, 0.60f)
        }),
        ("소파", new[]
        {
            new Item("3인 소파", DemoFurniture.Kind.Sofa, 1.80f, 0.80f, 0.85f),
            new Item("2인 소파", DemoFurniture.Kind.Sofa, 1.40f, 0.80f, 0.85f),
            new Item("1인 소파", DemoFurniture.Kind.Sofa, 0.90f, 0.80f, 0.80f)
        })
    };

    private const string Keys = "왼쪽 메뉴 버튼  메뉴     그립  잡기     X  90도 돌리기     B / A  크게 / 작게";
    private static readonly Vector2 ShopSize = new Vector2(860f, 610f);

    private Camera eye;
    private Transform hud;
    private GameObject menuButton;
    private UiBar wallBar;
    private UiHint hint;
    private Transform shop;
    private TMP_Text shopTitle;
    private Transform cards;
    private GameObject helpCard;
    private readonly List<UiButton> categories = new List<UiButton>();
    private readonly Dictionary<string, Texture2D> photos = new Dictionary<string, Texture2D>();

    private FloorPlanDemo greeted;
    private string message, tooltip;
    private float messageUntil;
    private bool help;
    private JumpProvider jump;
    private FloorPlanOverview overview;

    private static FloorPlanDemo Demo => FloorPlanDemo.Current != null && FloorPlanDemo.Current.WallCount > 0 ? FloorPlanDemo.Current : null;
    private static RoomEditor Room => Demo == null ? null : Demo.RoomEditor;
    private bool Above => overview != null && overview.Active;
    private static bool PlanOpen => RuntimeFurnitureEditor.Current != null;

    void Start()
    {
        furniturePanel.SetActive(false);
        openFurnitureButton.SetActive(false);
        FloorPlanDemo.Notified += Say;
    }

    void OnDestroy()
    {
        CloseInspection();
        FloorPlanDemo.Notified -= Say;
        foreach (Texture2D photo in photos.Values)
            Destroy(photo);
        if (shop != null)
            Destroy(shop.gameObject);
    }

    void Update()
    {
        ShowSimulatorHelp(help);
        if (Demo == null || (Camera.main == null && hud == null)) { CloseInspection(); return; }
        if (hud == null) BuildHud();
        if (greeted != Demo)
        {
            CloseInspection();
            greeted = Demo;
            overview = Demo.GetComponent<FloorPlanOverview>();
            Say("왼쪽 메뉴 버튼을 눌러 가구를 놓아 보세요", 6f);
        }
        ReadKeys();
        ReadController();
        if (Above && InspectionActive) CloseInspection();
        UpdateInspection();

        // Narrow windows get a smaller bar instead of one that is cut off.
        float widest = Mathf.Max(wallBar.Width, measurementBar.Width, 590f);
        float fit = Mathf.Min(1f, UiKit.ViewWidth(eye, hud.localPosition.z) * 940f / widest);
        hud.localScale = Vector3.one * (0.001f * fit);

        bool walls = Room != null && Room.Active;
        menuButton.SetActive(!walls && shop == null && !PlanOpen && !Above && !InspectionActive);
        wallBar.Visible = walls;
        if (walls) wallBar.Title = Room.Status;

        bool recent = Time.unscaledTime < messageUntil;
        if (shop != null)
            shopTitle.text = tooltip ?? (recent ? message : "가구 놓기");
        hint.Show(shop != null || PlanOpen || Above || infoPanel != null || FurnitureDetailsVisible ? null :
            measurement != null ? tooltip ?? "오른쪽 트리거 / 마우스 클릭  지점 선택" :
            tooltip ?? (help ? walls ? WallKeys : Keys : recent ? message : null));
    }

    private const string WallKeys = "그립  벽이나 천장 잡고 끌기     Y  되돌리기     왼쪽 메뉴 버튼  완료";

    private void ReadKeys()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (InspectionActive)
        {
            if (keyboard.mKey.wasPressedThisFrame || keyboard.escapeKey.wasPressedThisFrame) CloseInspection();
            else if (keyboard.backspaceKey.wasPressedThisFrame) measurement?.Reset();
            return;
        }
        if (keyboard.slashKey.wasPressedThisFrame) ToggleHelp();
        if (keyboard.fKey.wasPressedThisFrame)
        {
            if (PlanOpen) RuntimeFurnitureEditor.Current.Close();
            else OpenPlanEditor();
        }
        if (PlanOpen) return;
        if (keyboard.mKey.wasPressedThisFrame)
        {
            if (shop != null) CloseShop();
            else OpenShop();
        }
        if (keyboard.gKey.wasPressedThisFrame) EditRoom(Room != null && !Room.Active);
        if (Room == null || !Room.Active) return;
        if (keyboard.pageUpKey.wasPressedThisFrame) Room.MoveCeiling(0.1f);
        if (keyboard.pageDownKey.wasPressedThisFrame) Room.MoveCeiling(-0.1f);
    }

    private void ReadController()
    {
        // A resizes the held piece and zooms the view from above. The visitor must not jump meanwhile.
        bool mayJump = !FurnitureFloorSnapper.AnyHeld && !Above;
        if (jump != null && jump.enabled != mayJump) jump.enabled = mayJump;

        bool walls = Room != null && Room.Active;
        // The simulator turns the M key into a press of the menu button, and ReadKeys has already handled that key.
        bool simulated = Keyboard.current != null && Keyboard.current.mKey.isPressed;
        if (ControllerInput.Menu.WasPressedThisFrame() && !simulated)
        {
            if (InspectionActive) CloseInspection();
            else if (PlanOpen) RuntimeFurnitureEditor.Current.Remind(); // one wrong press must not throw the edits away
            else if (Above) overview.Toggle();
            else if (walls) EditRoom(false);
            else if (shop != null) CloseShop();
            else OpenShop();
        }
        if (PlanOpen && ControllerInput.Turn.WasPressedThisFrame()) RuntimeFurnitureEditor.Current.TurnSelected();
        if (!ControllerInput.Undo.WasPressedThisFrame()) return;
        if (measurement != null) measurement.Reset();
        else if (PlanOpen) RuntimeFurnitureEditor.Current.Undo();
        else if (walls) Room.Undo();
    }

    private void Say(string text) => Say(text, 3f);

    private void Say(string text, float seconds)
    {
        message = text;
        messageUntil = Time.unscaledTime + seconds;
    }

    private void Tooltip(string text) => tooltip = text;

    private void ToggleHelp()
    {
        help = !help;
        if (helpCard != null) helpCard.SetActive(help);
    }

    // The simulator draws its own key list over the game. It is only wanted together with the other help.
    private static void ShowSimulatorHelp(bool visible)
    {
        if (XRInteractionSimulator.instance == null) return;
        foreach (Canvas canvas in XRInteractionSimulator.instance.GetComponentsInChildren<Canvas>(true))
            if (canvas.isRootCanvas && canvas.enabled != visible) canvas.enabled = visible;
    }

    // ---------------------------------------------------------------- always in view

    private void BuildHud()
    {
        eye = Camera.main;
        jump = FindFirstObjectByType<JumpProvider>();
        hud = UiKit.WorldCanvas("Game HUD", new Vector2(900f, 200f), eye);
        hud.SetParent(eye.transform, false);
        // High enough to leave the view and the pointer's way to walls and furniture free.
        hud.localPosition = new Vector3(0f, 0.31f, 0.8f);

        Image glass = UiKit.GlassPanel(hud, "Menu", Vector2.zero, new Vector2(150f, 64f), 32f);
        UiKit.Pill(glass.transform, "메뉴", Vector2.zero, new Vector2(138f, 52f), OpenShop, false, 24f);
        menuButton = glass.gameObject;

        wallBar = new UiBar(hud, "벽·천장", 176f, Tooltip);
        wallBar.Add(Icon.Up, "천장 올리기", () => Room?.MoveCeiling(0.1f));
        wallBar.Add(Icon.Down, "천장 내리기", () => Room?.MoveCeiling(-0.1f));
        wallBar.Add(Icon.Undo, "되돌리기", () => Room?.Undo());
        wallBar.Add(Icon.Reset, "처음 상태로", () => Room?.ResetRoom());
        wallBar.Add(Icon.Help, "도움말", ToggleHelp);
        wallBar.AddPill("완료", 104f, () => EditRoom(false));
        wallBar.Visible = false;
        hint = new UiHint(hud, -50f);
        BuildInspectionHud();
    }

    // ---------------------------------------------------------------- furniture cards

    private void OpenShop()
    {
        if (Demo == null || shop != null || Camera.main == null || PlanOpen || InspectionActive) return;
        EditRoom(false);
        tooltip = null;
        messageUntil = 0f;
        shop = UiKit.WorldCanvas("Furniture Menu", ShopSize, Camera.main);
        UiKit.GlassPanel(shop, "Panel", Vector2.zero, ShopSize, 44f);

        float left = -ShopSize.x * 0.5f + 26f, top = ShopSize.y * 0.5f - 26f;
        Image field = UiKit.Box(shop, "Title", new Vector2(left + 160f, top - 30f), new Vector2(320f, 60f), UiKit.Card, 30f, false);
        shopTitle = UiKit.Text(field.transform, "가구 놓기", Vector2.zero, new Vector2(272f, 60f), 26f, UiKit.TextColor, TextAlignmentOptions.Left, true);
        shopTitle.textWrappingMode = TextWrappingModes.NoWrap;

        (Icon icon, string name, UnityEngine.Events.UnityAction action)[] tools =
        {
            (Icon.Plan, "도면에서 편집", OpenPlanEditor),
            (Icon.Walls, "벽·천장 편집", () => EditRoom(true)),
            (Icon.Above, "위에서 보기", () => { CloseShop(); Demo?.ToggleOverview(); }),
            (Icon.Ruler, "거리 측정", OpenMeasurement),
            (Icon.Info, "공간 정보", OpenSpaceInfo),
            (Icon.Help, "도움말", ToggleHelp),
            (Icon.Close, "닫기", CloseShop)
        };
        for (int i = 0; i < tools.Length; i++)
            UiKit.Round(shop, tools[i].icon, tools[i].name, new Vector2(-left - 30f - (tools.Length - 1 - i) * 70f, top - 30f), 60f, tools[i].action, Tooltip);

        categories.Clear();
        for (int i = 0; i < Catalog.Length; i++)
        {
            int index = i;
            categories.Add(UiKit.Pill(shop, Catalog[i].title, new Vector2(left + 62f + i * 134f, top - 112f), new Vector2(124f, 54f), () => ShowCategory(index)));
        }
        cards = new GameObject("Cards", typeof(RectTransform)).transform;
        cards.SetParent(shop, false);
        ShowCategory(0);

        var area = new Vector2(ShopSize.x - 52f, 380f);
        helpCard = UiKit.Box(shop, "Help", new Vector2(0f, -ShopSize.y * 0.5f + 26f + area.y * 0.5f), area, new Color(0.12f, 0.125f, 0.14f, 0.98f), 30f).gameObject;
        (string key, string what)[] lines =
        {
            ("왼쪽 스틱", "걷기"), ("오른쪽 스틱", "앞으로 밀면 순간이동, 좌우로 방향 바꾸기"),
            ("그립", "가구·벽·천장 잡기"), ("트리거", "화면의 버튼 누르기"), ("왼쪽 메뉴 버튼", "메뉴 열기, 뒤로 가기"),
            ("왼쪽 X", "잡은 가구 90도 돌리기"), ("오른쪽 B / A", "잡은 가구 키우기 / 줄이기"),
            ("잡은 손의 스틱", "멀리서 잡은 것 밀고 당기기, 가구 돌리기"), ("왼쪽 Y", "되돌리기 (벽·도면 편집)"), ("오른쪽 A", "점프 (가구를 잡지 않았을 때)")
        };
        for (int i = 0; i < lines.Length; i++)
        {
            float y = area.y * 0.5f - 28f - i * 36f;
            UiKit.Text(helpCard.transform, lines[i].key, new Vector2(-250f, y), new Vector2(220f, 36f), 21f, UiKit.TextColor, TextAlignmentOptions.Right, true);
            UiKit.Text(helpCard.transform, lines[i].what, new Vector2(130f, y), new Vector2(480f, 36f), 21f, UiKit.Muted, TextAlignmentOptions.Left);
        }
        helpCard.SetActive(help);
        UiKit.Float(shop, ShopSize, Camera.main, 0.13f);
    }

    private void CloseShop()
    {
        if (shop == null) return;
        Destroy(shop.gameObject);
        shop = null;
        helpCard = null;
        tooltip = null;
    }

    private void ShowCategory(int index)
    {
        for (int i = 0; i < categories.Count; i++)
            categories[i].On = i == index;
        foreach (Transform old in cards)
            Destroy(old.gameObject);

        Item[] items = Catalog[index].items;
        const float width = 258f, height = 380f, gap = 17f;
        for (int i = 0; i < items.Length; i++)
        {
            Item item = items[i];
            var center = new Vector2((i - 1) * (width + gap), -ShopSize.y * 0.5f + 26f + height * 0.5f);
            Image card = UiKit.Box(cards, item.Name, center, new Vector2(width, height), UiKit.Card, 30f);
            UiKit.AddOutline(card, 30f);

            var picture = new GameObject("Photo", typeof(RectTransform)) { layer = 5 }.AddComponent<RawImage>();
            picture.transform.SetParent(card.transform, false);
            picture.rectTransform.anchoredPosition = new Vector2(0f, 58f);
            picture.rectTransform.sizeDelta = new Vector2(238f, 238f);
            picture.texture = Photo(item);
            picture.raycastTarget = false;

            UiKit.Text(card.transform, item.Name, new Vector2(-24f, -106f), new Vector2(170f, 34f), 24f, UiKit.TextColor, TextAlignmentOptions.Left, true);
            UiKit.Text(card.transform, $"{item.Size.x * 100f:0} × {item.Size.z * 100f:0} cm", new Vector2(-24f, -140f), new Vector2(170f, 30f), 19f, UiKit.Muted, TextAlignmentOptions.Left);
            UiKit.Round(card.transform, Icon.Plus, $"{item.Name} 놓기", new Vector2(88f, -124f), 60f, () => Place(item), Tooltip).On = true;
        }
    }

    private void Place(Item item)
    {
        if (Demo == null || Demo.SpawnFurniture(item.Kind, item.Size) == null) return;
        tooltip = null;
        bool endsInConsonant = (item.Name[item.Name.Length - 1] - 0xAC00) % 28 != 0;
        Say($"{item.Name}{(endsInConsonant ? "을" : "를")} 놓았어요");
    }

    private Texture2D Photo(Item item)
    {
        if (!photos.TryGetValue(item.Name, out Texture2D photo) || photo == null)
            photos[item.Name] = photo = Demo.PhotographFurniture(item.Kind, item.Size);
        return photo;
    }

    // ---------------------------------------------------------------- other tools

    private void OpenPlanEditor()
    {
        if (Demo == null) return;
        CloseShop();
        EditRoom(false);
        RuntimeFurnitureEditor.Open();
    }

    private void EditRoom(bool on)
    {
        if (Room == null || Room.Active == on) return;
        CloseShop();
        tooltip = null;
        Room.SetActive(on);
        if (on) Say("벽이나 천장을 잡고 끌어 보세요", 5f);
    }
}
