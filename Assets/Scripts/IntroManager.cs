using TMPro;
using UnityEngine;
using UnityEngine.UI;
using FloorPlanVR;

public class IntroManager : MonoBehaviour
{
    public GameObject introPanel;
    public GameObject selectPanel;

    void Start()
    {
        UiKit.RestylePanel(introPanel, 44f);
        Place("TitleText", "VR 인테리어", 60f, UiKit.TextColor, true, 78f, 90f);
        Place("SubtitleText", "도면 한 장으로 공간을 걸어 보고 꾸며 보세요", 25f, UiKit.Muted, false, 14f, 44f);
        UiKit.Restyle(introPanel.transform.Find("StartButton").GetComponent<Button>(), "시작하기", new Vector2(0f, -92f), new Vector2(260f, 76f), true, 28f);
    }

    void Place(string child, string text, float size, Color color, bool strong, float y, float height)
    {
        var label = introPanel.transform.Find(child).GetComponent<TMP_Text>();
        UiKit.Style(label, text, size, color, strong);
        label.alignment = TextAlignmentOptions.Center;
        label.rectTransform.anchoredPosition = new Vector2(0f, y);
        label.rectTransform.sizeDelta = new Vector2(720f, height);
    }

    public void StartGame()
    {
        introPanel.SetActive(false);
        selectPanel.SetActive(true);
    }
}