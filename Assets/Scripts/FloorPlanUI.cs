
using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using TMPro;
using FloorPlanVR;

#if UNITY_EDITOR
using UnityEditor;
#endif

public class FloorPlanUI : MonoBehaviour
{
    public TMP_Text statusText;
    public RawImage previewImage;
    public Button generateButton;
    public FloorPlanGenerator generator;
    public GameObject selectPanel;
    public GameObject furniturePanel;

    // Every picture in a folder Resources/FloorPlans appears here by itself. Its file name is the label, unless a text
    // file with the same name holds another one. Its second line can be the width of the whole building as the drawing
    // states it, in meters or millimeters. The room then gets exactly that size.
    private const string Folder = "FloorPlans";
    private const int PerPage = 4;

    private sealed class Plan
    {
        public string Name;
        public Texture2D Thumbnail;
        public float Width; // of the building in meters, 0 when unknown
        public string Resource; // null for a picture from the file dialog, which has Bytes instead
        public byte[] Bytes;
    }

    private readonly List<Plan> plans = new List<Plan>();
    private readonly List<UiButton> cards = new List<UiButton>();
    private Transform grid;
    private Transform ground; // the plain floor of the start screen
    private Plan chosen;
    private int page;

    private void Start()
    {
        generateButton.interactable = false;
        previewImage.gameObject.SetActive(false);
        furniturePanel.SetActive(false);
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            if (root.name == "Floor")
                ground = root.transform;
        LoadPlans();
        ApplyStyle();
    }

    // shortcut: all pictures are in memory for a moment while their thumbnails are made, load them one by one beyond about ten
    private void LoadPlans()
    {
        foreach (Texture2D picture in Resources.LoadAll<Texture2D>(Folder).OrderBy(picture => picture.name, System.StringComparer.Ordinal))
        {
            var label = Resources.Load<TextAsset>($"{Folder}/{picture.name}");
            string[] lines = label == null ? new[] { "" } : label.text.Split('\n');
            string name = lines[0].Trim();
            float width = 0f;
            if (lines.Length > 1)
                float.TryParse(lines[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out width);
            if (width > 300f)
                width /= 1000f; // millimeters, as printed on most drawings
            plans.Add(new Plan { Name = name == "" ? picture.name : name, Width = width, Thumbnail = Shrink(picture), Resource = $"{Folder}/{picture.name}" });
            Resources.UnloadAsset(picture);
        }
    }

    private static Texture2D Shrink(Texture2D picture)
    {
        float scale = Mathf.Min(1f, 512f / Mathf.Max(picture.width, picture.height));
        int width = Mathf.Max(1, Mathf.RoundToInt(picture.width * scale)), height = Mathf.Max(1, Mathf.RoundToInt(picture.height * scale));
        RenderTexture before = RenderTexture.active, target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(picture, target);
        RenderTexture.active = target;
        var small = new Texture2D(width, height, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        small.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
        small.Apply(true, true);
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(target);
        return small;
    }

    private void ApplyStyle()
    {
        UiKit.RestylePanel(selectPanel, 44f);
        var title = selectPanel.transform.Find("TitleText").GetComponent<TMP_Text>();
        UiKit.Style(title, "도면 고르기", 36f, UiKit.TextColor, true);
        title.rectTransform.anchoredPosition = new Vector2(0f, 176f);
        UiKit.Style(statusText, plans.Count > 0 ? "공간으로 만들 도면을 골라 주세요" : "넣어 둔 도면이 없어요", 22f, UiKit.Muted);
        statusText.alignment = TextAlignmentOptions.Center;
        statusText.textWrappingMode = TextWrappingModes.NoWrap;
        statusText.overflowMode = TextOverflowModes.Ellipsis;
        statusText.rectTransform.anchoredPosition = new Vector2(0f, 132f);
        statusText.rectTransform.sizeDelta = new Vector2(700f, 36f);

        grid = new GameObject("Plans", typeof(RectTransform)).transform;
        grid.SetParent(selectPanel.transform, false);

        Button ownImage = selectPanel.transform.Find("SelectImageButton").GetComponent<Button>();
        UiKit.Restyle(generateButton, "3D로 만들기", new Vector2(Application.isEditor ? 138f : 0f, -172f), new Vector2(256f, 68f), true, 25f);
        UiKit.Restyle(ownImage, "내 이미지 열기", new Vector2(-138f, -172f), new Vector2(256f, 68f), false, 25f);
        ownImage.gameObject.SetActive(Application.isEditor); // only the editor has a file dialog
        ShowPage(0);
    }

    private void ShowPage(int index)
    {
        page = index;
        foreach (Transform old in grid)
            Destroy(old.gameObject);
        cards.Clear();

        var size = new Vector2(168f, 226f);
        var picture = new Vector2(148f, 168f);
        Plan[] shown = plans.Skip(page * PerPage).Take(PerPage).ToArray();
        for (int i = 0; i < shown.Length; i++)
        {
            Plan plan = shown[i];
            Image card = UiKit.Box(grid, plan.Name, new Vector2((i - (shown.Length - 1) * 0.5f) * (size.x + 8f), -8f), size, Color.white, 24f);
            var button = card.gameObject.AddComponent<Button>();
            button.onClick.AddListener(() => Choose(plan));
            // A transparent picture needs paper behind its lines.
            Image paper = UiKit.Box(card.transform, "Paper", new Vector2(0f, 19f), picture, Color.white, 16f, false);
            var view = new GameObject("Picture", typeof(RectTransform)) { layer = 5 }.AddComponent<RawImage>();
            view.transform.SetParent(paper.transform, false);
            view.texture = plan.Thumbnail;
            view.raycastTarget = false;
            float fit = Mathf.Min((picture.x - 12f) / plan.Thumbnail.width, (picture.y - 12f) / plan.Thumbnail.height);
            view.rectTransform.sizeDelta = new Vector2(plan.Thumbnail.width, plan.Thumbnail.height) * fit;
            TMP_Text label = UiKit.Text(card.transform, plan.Name, new Vector2(0f, -89f), new Vector2(150f, 34f), 21f, UiKit.TextColor, TextAlignmentOptions.Center, true);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            cards.Add(new UiButton(button, label, false) { On = plan == chosen });
        }

        int last = (plans.Count - 1) / PerPage;
        if (page > 0)
            UiKit.Pill(grid, "<", new Vector2(-374f, -8f), new Vector2(40f, 64f), () => ShowPage(page - 1));
        if (page < last)
            UiKit.Pill(grid, ">", new Vector2(374f, -8f), new Vector2(40f, 64f), () => ShowPage(page + 1));
    }

    private void Choose(Plan plan)
    {
        chosen = plan;
        for (int i = 0; i < cards.Count; i++)
            cards[i].On = plans[page * PerPage + i] == plan;
        statusText.text = plan.Name;
        generateButton.interactable = true;
    }

    public void SelectImage()
    {
#if UNITY_EDITOR
        string path = EditorUtility.OpenFilePanel(
            "Select Floor Plan",
            "",
            "png,jpg,jpeg"
        );

        if (string.IsNullOrEmpty(path))
            return;

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, true); // mipmaps keep thin lines visible

            if (!texture.LoadImage(bytes))
            {
                Destroy(texture);
                statusText.text = "이 파일은 열 수 없어요. PNG나 JPG를 골라 주세요.";
                return;
            }

            var own = new Plan { Name = Path.GetFileNameWithoutExtension(path), Thumbnail = Shrink(texture), Bytes = bytes };
            Destroy(texture);
            plans.Insert(0, own);
            ShowPage(0);
            Choose(own);

            Debug.Log("Image selected: " + path);
        }
        catch (System.Exception e)
        {
            statusText.text = e.Message;
            Debug.LogError(e.Message);
        }
#else
        Debug.LogWarning("File picker is not supported.");
#endif
    }

    public void Generate3D() => StartCoroutine(GenerateAfterMessage());

    private IEnumerator GenerateAfterMessage()
    {
        // Building takes a moment and blocks the picture, so the message has to be drawn first.
        generateButton.interactable = false;
        statusText.text = "공간을 만드는 중이에요...";
        yield return null;
        yield return null;
        Build();
        generateButton.interactable = true;
    }

    private void Build()
    {
        if (chosen == null)
        {
            statusText.text = "먼저 도면을 골라 주세요.";
            return;
        }

        if (generator == null)
        {
            statusText.text = "Generator is not connected.";
            return;
        }

        if (furniturePanel == null)
        {
            statusText.text = "Furniture panel is not connected.";
            return;
        }

        try
        {
            var demo = FloorPlanVR.FloorPlanDemo.BuildFromImage(generator, ReadImage(chosen), 2.8f, chosen.Width);
            if (demo == null)
            {
                statusText.text = "Could not build the floor plan.";
                return;
            }

            Debug.Log("Generated walls: " + demo.WallCount);

            LayGround(demo.RoomBounds());
            selectPanel.SetActive(false);
        }
        catch (System.Exception e)
        {
            statusText.text = "이 도면에서는 벽을 찾지 못했어요. 더 선명한 도면을 골라 주세요.";
            Debug.LogError(e.Message);
        }
    }

    // At the height of the room's floor the two would flicker through each other. A little lower it disappears inside that
    // floor, and around the building it is the ground one steps onto through the entrance.
    private void LayGround(Bounds room)
    {
        if (ground == null)
            return;
        const float around = 15f, planeSize = 10f;
        ground.position = new Vector3(room.center.x, room.min.y - 0.1f, room.center.z);
        ground.localScale = new Vector3(room.size.x + 2f * around, planeSize, room.size.z + 2f * around) / planeSize;
    }

    private static byte[] ReadImage(Plan plan)
    {
        if (plan.Bytes != null)
            return plan.Bytes;
        var picture = Resources.Load<Texture2D>(plan.Resource);
        byte[] bytes = picture.EncodeToPNG();
        Resources.UnloadAsset(picture);
        return bytes;
    }

    public void OpenFurniturePanel()
    {
        furniturePanel.SetActive(true);
    }

    public void CloseFurniturePanel()
    {
        furniturePanel.SetActive(false);
    }

    private void OnDestroy()
    {
        foreach (Plan plan in plans)
            Destroy(plan.Thumbnail);
    }
}
