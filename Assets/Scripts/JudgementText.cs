using UnityEngine;
using TMPro;

// Chữ PERFECT / GREAT / MISS bật lên rồi mờ dần mỗi lần phán định.
[RequireComponent(typeof(TextMeshProUGUI))]
public class JudgementText : MonoBehaviour
{
    public static JudgementText instance { get; private set; }

    [Header("Màu chữ")]
    public Color perfectColor = new Color(1f, 0.85f, 0.2f);
    public Color greatColor = new Color(0.4f, 1f, 0.5f);
    public Color missColor = new Color(1f, 0.35f, 0.35f);
    public Color healColor = new Color(1f, 0.5f, 0.75f);

    [Header("Hiệu ứng")]
    public float showDuration = 0.5f;
    public float punchScale = 1.35f;

    private TextMeshProUGUI label;
    private Color baseColor;
    private float timer = -1f;

    void Awake()
    {
        instance = this;
        label = GetComponent<TextMeshProUGUI>();
        label.text = string.Empty;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    public void ShowPerfect() => Show("PERFECT", perfectColor);
    // signedOffsetMs: âm = bấm sớm, dương = bấm trễ, 0 = không hiện gợi ý.
    public void ShowGreat(int signedOffsetMs = 0)
    {
        string hint = string.Empty;
        if (signedOffsetMs < 0) hint = "\n<size=45%>EARLY</size>";
        else if (signedOffsetMs > 0) hint = "\n<size=45%>LATE</size>";
        Show("GREAT" + hint, greatColor);
    }
    public void ShowMiss() => Show("MISS", missColor);
    public void ShowHurt() => Show("OUCH!", missColor);
    public void ShowHeal() => Show("+HP", healColor);

    public void Show(string text, Color color)
    {
        label.text = text;
        baseColor = color;
        label.color = color;
        transform.localScale = Vector3.one * punchScale;
        timer = 0f;
    }

    void Update()
    {
        if (timer < 0f) return;

        // Hết màn thì xoá ngay, không để chữ đứng hình phía sau bảng kết quả.
        if (FMOD_Spawner.instance != null && FMOD_Spawner.instance.IsGameEnded)
        {
            label.text = string.Empty;
            transform.localScale = Vector3.one;
            timer = -1f;
            return;
        }

        if (Time.timeScale == 0f) return;

        // Unscaled để chữ không bị chậm theo kỹ năng Slow Motion.
        timer += Time.unscaledDeltaTime;
        float t = timer / showDuration;

        if (t >= 1f)
        {
            label.text = string.Empty;
            transform.localScale = Vector3.one;
            timer = -1f;
            return;
        }

        transform.localScale = Vector3.one * Mathf.Lerp(punchScale, 1f, Mathf.Clamp01(t * 4f));

        Color c = baseColor;
        c.a = (t < 0.6f) ? 1f : 1f - (t - 0.6f) / 0.4f;
        label.color = c;
    }
}
