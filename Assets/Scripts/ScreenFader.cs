using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Chuyển cảnh có mờ dần: tối màn hình, nạp scene, rồi sáng lại.
// Tự tạo một canvas sống xuyên scene nên không cần đặt gì vào scene.
public class ScreenFader : MonoBehaviour
{
    private const float FadeOutTime = 0.18f;
    private const float FadeInTime = 0.28f;

    private static ScreenFader instance;

    private Image overlay;
    private bool busy;

    public static void Load(string sceneName)
    {
        // Đang tạm dừng mà chuyển cảnh thì scene mới phải chạy lại bình thường.
        Time.timeScale = 1f;

        ScreenFader fader = Ensure();
        if (fader.busy) return;
        fader.StartCoroutine(fader.Run(sceneName));
    }

    public static void Reload()
    {
        Load(SceneManager.GetActiveScene().name);
    }

    private static ScreenFader Ensure()
    {
        if (instance != null) return instance;

        var go = new GameObject("ScreenFader", typeof(RectTransform));
        DontDestroyOnLoad(go);

        Canvas canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30000;
        go.AddComponent<GraphicRaycaster>();

        var imageObject = new GameObject("Overlay", typeof(RectTransform));
        imageObject.transform.SetParent(go.transform, false);
        var rect = imageObject.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;

        instance = go.AddComponent<ScreenFader>();
        instance.overlay = imageObject.AddComponent<Image>();
        instance.overlay.color = new Color(0f, 0f, 0f, 0f);
        instance.overlay.raycastTarget = false;
        return instance;
    }

    private IEnumerator Run(string sceneName)
    {
        busy = true;
        overlay.raycastTarget = true;   // Chặn bấm thêm trong lúc chuyển cảnh.

        yield return Fade(0f, 1f, FadeOutTime);
        SceneManager.LoadScene(sceneName);
        yield return null;
        yield return null;              // Bỏ qua frame nạp scene bị giật.
        yield return Fade(1f, 0f, FadeInTime);

        overlay.raycastTarget = false;
        busy = false;
    }

    private IEnumerator Fade(float from, float to, float duration)
    {
        float t = 0f;
        while (t < 1f)
        {
            t += Mathf.Min(Time.unscaledDeltaTime, 0.05f) / duration;
            overlay.color = new Color(0f, 0f, 0f, Mathf.Lerp(from, to, Mathf.Clamp01(t)));
            yield return null;
        }
    }
}
