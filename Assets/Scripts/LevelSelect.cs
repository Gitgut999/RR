using UnityEngine;

public class LevelSelect : MonoBehaviour
{
    public void LoadLevel(string levelName)
    {
        // Nút màn gốc: chơi theo marker FMOD, không dùng chart đã chọn trước đó.
        GameSession.SelectedChart = null;
        ScreenFader.Load(levelName);
    }
}
