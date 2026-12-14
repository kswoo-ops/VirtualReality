
using UnityEngine;
using UnityEngine.UI;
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

    private byte[] imageBytes;
    private Texture2D previewTexture;

    private void Start()
    {
        generateButton.interactable = false;
        previewImage.gameObject.SetActive(false);
        furniturePanel.SetActive(false);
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
            Texture2D texture = new Texture2D(2, 2);

            if (!texture.LoadImage(bytes))
            {
                Destroy(texture);
                statusText.text = "Invalid image.";
                return;
            }

            if (previewTexture != null)
                Destroy(previewTexture);

            imageBytes = bytes;
            previewTexture = texture;

            previewImage.texture = previewTexture;
            previewImage.gameObject.SetActive(true);

            statusText.text = Path.GetFileName(path);
            generateButton.interactable = true;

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

    public void Generate3D()
    {
        if (imageBytes == null || imageBytes.Length == 0)
        {
            statusText.text = "Select an image first.";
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
            var walls = generator.GenerateAutomatically(
                imageBytes,
                out float metersPerPixel,
                wallHeight: 2.8f
            );

            Debug.Log("Generated walls: " + walls.Count);

            selectPanel.SetActive(false);
            furniturePanel.SetActive(true);
        }
        catch (System.Exception e)
        {
            statusText.text = e.Message;
            Debug.LogError(e.Message);
        }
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
        if (previewTexture != null)
            Destroy(previewTexture);
    }
}
