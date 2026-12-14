using UnityEngine;

public class FurnitureMenuUI : MonoBehaviour
{
    public GameObject furniturePanel;
    public GameObject openFurnitureButton;

    void Start()
    {
        openFurnitureButton.SetActive(false);
    }

    public void OpenMenu()
    {
        furniturePanel.SetActive(true);
        openFurnitureButton.SetActive(false);
    }

    public void CloseMenu()
    {
        furniturePanel.SetActive(false);
        openFurnitureButton.SetActive(true);
    }
}