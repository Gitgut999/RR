using UnityEngine;

public class MainMenu : MonoBehaviour
{
    public void PlayGame()
    {
        ScreenFader.Load("LevelSelectScene");
    }
}
