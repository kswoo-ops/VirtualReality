using UnityEngine;

public class IntroManager : MonoBehaviour
{
    public GameObject introPanel;
    public GameObject selectPanel;

    public void StartGame()
    {
        introPanel.SetActive(false);
        selectPanel.SetActive(true);
    }
}