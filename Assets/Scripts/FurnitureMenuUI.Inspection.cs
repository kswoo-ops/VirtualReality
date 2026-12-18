using System;
using FloorPlanVR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class FurnitureMenuUI
{
    private RoomMeasurement measurement;
    private UiBar measurementBar;
    private Transform infoPanel;
    private TMP_Text floorAreaText, ceilingText, furnitureCountText, occupancyText;
    private Image occupancyFill;
    private float nextInfoRefresh;
    private GameObject furnitureDetails;
    private TMP_Text furnitureName, furnitureSize;
    private bool InspectionActive => measurement != null || infoPanel != null;
    private bool FurnitureDetailsVisible => furnitureDetails != null && furnitureDetails.activeSelf;

    private void BuildInspectionHud()
    {
        measurementBar = new UiBar(hud, "거리 측정", 294f, Tooltip);
        measurementBar.Add(Icon.Reset, "측정 초기화", () => measurement?.Reset());
        measurementBar.AddPill("완료", 104f, CloseInspection);
        measurementBar.Visible = false;

        Image card = UiKit.GlassPanel(hud, "Furniture details", new Vector2(0f, -105f), new Vector2(590f, 104f), 28f, false);
        furnitureDetails = card.gameObject;
        furnitureName = UiKit.Text(card.transform, "", new Vector2(0f, 23f), new Vector2(548f, 38f), 27f,
            UiKit.TextColor, strong: true);
        furnitureSize = UiKit.Text(card.transform, "", new Vector2(0f, -22f), new Vector2(548f, 42f), 23f, UiKit.Muted);
        furnitureDetails.SetActive(false);
    }

    private void OpenMeasurement()
    {
        if (Demo == null || Camera.main == null || InspectionActive) return;
        if (FurnitureFloorSnapper.AnyHeld)
        {
            Say("잡은 가구를 먼저 놓아 주세요.");
            return;
        }
        CloseShop();
        EditRoom(false);
        tooltip = null;
        measurement = new RoomMeasurement(Demo, Camera.main);
    }

    private void OpenSpaceInfo()
    {
        if (Demo == null || Camera.main == null || InspectionActive) return;
        CloseShop();
        EditRoom(false);
        tooltip = null;
        var size = new Vector2(660f, 430f);
        infoPanel = UiKit.WorldCanvas("Space information", size, Camera.main);
        UiKit.GlassPanel(infoPanel, "Panel", Vector2.zero, size, 38f);
        UiKit.Text(infoPanel, "공간 정보", new Vector2(-118f, 164f), new Vector2(320f, 54f), 35f, UiKit.TextColor,
            TextAlignmentOptions.Left, true);
        UiKit.Round(infoPanel, Icon.Close, "닫기", new Vector2(268f, 164f), 56f, CloseInspection);

        floorAreaText = MakeMetric("바닥 면적", -156f, 56f);
        ceilingText = MakeMetric("천장 높이", 156f, 56f);
        furnitureCountText = MakeMetric("가구 개수", -156f, -61f);
        occupancyText = MakeMetric("가구 점유율", 156f, -61f);

        Image track = UiKit.Box(infoPanel, "Occupancy track", new Vector2(0f, -139f), new Vector2(596f, 18f), UiKit.Control, 9f, false);
        occupancyFill = UiKit.Box(track.transform, "Occupancy fill", Vector2.zero, new Vector2(596f, 18f),
            new Color(0.25f, 0.86f, 0.70f), 9f, false);
        var rect = occupancyFill.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        UiKit.Text(infoPanel, "생성된 공간 및 가구 외곽 투영 기준의 추정값입니다.", new Vector2(0f, -178f),
            new Vector2(600f, 34f), 19f, UiKit.Muted);

        UiKit.Float(infoPanel, size, Camera.main, 0.10f);
        RefreshSpaceInfo();

        TMP_Text MakeMetric(string title, float x, float y)
        {
            Image box = UiKit.Box(infoPanel, title, new Vector2(x, y), new Vector2(284f, 103f), UiKit.Card, 24f, false);
            UiKit.Text(box.transform, title, new Vector2(0f, 25f), new Vector2(246f, 29f), 22f, UiKit.Muted, TextAlignmentOptions.Left);
            return UiKit.Text(box.transform, "", new Vector2(0f, -15f), new Vector2(246f, 45f), 33f, UiKit.TextColor,
                TextAlignmentOptions.Left, true);
        }
    }

    private void RefreshSpaceInfo()
    {
        if (Demo == null || infoPanel == null) return;
        SpaceMetrics data = Demo.ReadSpaceMetrics();
        floorAreaText.text = $"{data.FloorArea:0.00} m²";
        ceilingText.text = $"{data.CeilingHeight:0.00} m";
        furnitureCountText.text = $"{data.FurnitureCount}개";
        occupancyText.text = $"{data.OccupancyPercent:0.0}%";
        occupancyFill.rectTransform.sizeDelta = new Vector2(596f * data.OccupancyPercent / 100f, 18f);
        occupancyFill.gameObject.SetActive(data.OccupancyPercent > 0.01f);
        nextInfoRefresh = Time.unscaledTime + 0.25f;
    }

    private void UpdateInspection()
    {
        measurementBar.Visible = measurement != null;
        if (measurement != null)
        {
            measurement.Tick();
            measurementBar.Title = measurement.Status;
        }
        if (infoPanel != null && Time.unscaledTime >= nextInfoRefresh) RefreshSpaceInfo();

        // The box is expressed in the furniture's own axes, so turning it by 90° does not swap its dimensions.
        GameObject held = FurnitureFloorSnapper.HeldFurniture;
        bool display = held != null && shop == null && !InspectionActive && !PlanOpen && !Above && (Room == null || !Room.Active);
        BoxCollider box = display ? held.GetComponent<BoxCollider>() : null;
        display &= box != null;
        furnitureDetails.SetActive(display);
        if (!display) return;

        Vector3 scale = held.transform.lossyScale;
        Vector3 dimensions = Vector3.Scale(box.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
        string name = Enum.TryParse(held.name, out DemoFurniture.Kind kind) ? kind switch
        {
            DemoFurniture.Kind.Chair => "의자",
            DemoFurniture.Kind.Table => "테이블",
            DemoFurniture.Kind.Counter => "카운터",
            DemoFurniture.Kind.Sofa => "소파",
            _ => held.name
        } : held.name;
        float yaw = Mathf.Repeat(held.transform.eulerAngles.y, 360f);
        string heading = $"{name}  ·  회전 {Mathf.RoundToInt(yaw) % 360}°";
        string description = $"가로 {dimensions.x * 100f:0}   깊이 {dimensions.z * 100f:0}   높이 {dimensions.y * 100f:0} cm";
        if (furnitureName.text != heading) furnitureName.text = heading;
        if (furnitureSize.text != description) furnitureSize.text = description;
    }

    private void CloseInspection()
    {
        if (measurement == null && infoPanel == null) return;
        measurement?.Dispose();
        measurement = null;
        if (infoPanel != null)
        {
            infoPanel.gameObject.SetActive(false);
            Destroy(infoPanel.gameObject);
            infoPanel = null;
        }
        if (measurementBar != null && hud != null) measurementBar.Visible = false;
        tooltip = null;
        messageUntil = 0f;
    }
}
