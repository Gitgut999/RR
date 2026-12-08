using UnityEngine;
using UnityEngine.UI;
using TMPro;
using FMODUnity;

// Thanh Fever: đầy dần khi đánh trúng, đầy thì tự kích hoạt và nhân điểm trong vài giây.
public class FeverManager : MonoBehaviour
{
    public static FeverManager instance { get; private set; }

    [Header("Tích năng lượng")]
    public float maxGauge = 100f;
    public float perfectGain = 4f;
    public float greatGain = 2f;

    [Header("Khi Fever")]
    [Tooltip("Thời lượng Fever (giây). Chạy theo thời gian game nên Slow Motion cũng làm nó chậm theo nhạc.")]
    public float duration = 8f;
    public float scoreMultiplier = 1.5f;
    public EventReference feverStartSound;

    [Header("UI")]
    [Tooltip("Phần ruột của thanh: neo trái, được kéo dài theo tỉ lệ năng lượng.")]
    public RectTransform gaugeFill;
    public Graphic gaugeFillGraphic;
    public TextMeshProUGUI label;
    [Tooltip("Ảnh phủ toàn màn hình, nhấp nháy nhẹ khi Fever.")]
    public Graphic screenTint;

    public Color chargingColor = new Color(1f, 0.65f, 0.1f);
    public Color feverColor = new Color(1f, 0.3f, 0.6f);
    [Range(0f, 0.5f)] public float tintAlpha = 0.16f;

    public bool IsActive { get; private set; }
    public float ScoreMultiplier => IsActive ? scoreMultiplier : 1f;

    private float gauge;
    private float timeLeft;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(this);
            return;
        }
        instance = this;
    }

    void Start()
    {
        UpdateUI();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    // Gọi mỗi lần đánh trúng. Trong lúc Fever thì không tích thêm.
    public void AddCharge(bool perfect)
    {
        if (IsActive) return;

        gauge = Mathf.Min(maxGauge, gauge + (perfect ? perfectGain : greatGain));
        if (gauge >= maxGauge)
        {
            Activate();
        }
        UpdateUI();
    }

    private void Activate()
    {
        IsActive = true;
        timeLeft = duration;

        if (HitSound.Fever())
        {
            // Đã phát tiếng tổng hợp cùng phong cách với tiếng đánh.
        }
        else if (!feverStartSound.IsNull)
        {
            RuntimeManager.PlayOneShot(feverStartSound);
        }

        if (JudgementText.instance != null)
        {
            JudgementText.instance.Show("FEVER!", feverColor);
        }
    }

    private void Deactivate()
    {
        IsActive = false;
        gauge = 0f;
        timeLeft = 0f;
        UpdateUI();
    }

    void Update()
    {
        if (!IsActive) return;

        if (FMOD_Spawner.instance != null && FMOD_Spawner.instance.IsGameEnded)
        {
            Deactivate();
            return;
        }

        timeLeft -= Time.deltaTime;
        if (timeLeft <= 0f)
        {
            Deactivate();
            return;
        }

        UpdateUI();
    }

    private void UpdateUI()
    {
        float fill = IsActive ? Mathf.Clamp01(timeLeft / duration) : Mathf.Clamp01(gauge / maxGauge);

        // Nhịp đập nhẹ để thấy rõ đang trong Fever.
        float pulse = IsActive ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 10f) : 0f;

        if (gaugeFill != null)
        {
            gaugeFill.anchorMin = new Vector2(0f, 0f);
            gaugeFill.anchorMax = new Vector2(fill, 1f);
            gaugeFill.offsetMin = Vector2.zero;
            gaugeFill.offsetMax = Vector2.zero;
        }

        if (gaugeFillGraphic != null)
        {
            gaugeFillGraphic.color = IsActive ? Color.Lerp(feverColor, Color.white, pulse * 0.4f) : chargingColor;
        }

        if (label != null)
        {
            label.text = IsActive ? $"FEVER x{scoreMultiplier:0.#}" : "FEVER";
        }

        if (screenTint != null)
        {
            Color c = feverColor;
            c.a = IsActive ? tintAlpha * (0.6f + 0.4f * pulse) : 0f;
            screenTint.color = c;
        }
    }
}
