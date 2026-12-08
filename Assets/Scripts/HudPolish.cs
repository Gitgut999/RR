using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Phần trang trí HUD trong màn chơi: xếp lại điểm / combo vào hai góc trên, thanh tiến độ bài hát
// ở mép trên, tên bài ở góc dưới, bảng giới thiệu bài lúc mới vào, và chữ Combo nảy lên mỗi lần
// combo tăng. Được UIBootstrap gắn vào canvas lúc vào màn.
public class HudPolish : MonoBehaviour
{
    private const float IntroHold = 2.0f;
    private const float IntroFade = 0.6f;

    private Image progressFill;
    private RectTransform comboRect;
    private Vector3 comboBaseScale = Vector3.one;
    private int lastCombo;
    private float punch;

    private TextMeshProUGUI accuracyLabel;
    private int lastJudged = -1;

    private CanvasGroup intro;
    private float introTimer;

    public void Build(Canvas canvas)
    {
        ScoreManager score = ScoreManager.instance;
        if (score != null)
        {
            LayoutCounter(score.scoreText, new Vector2(0f, 1f), new Vector2(14f, -10f), TextAlignmentOptions.TopLeft);
            LayoutCounter(score.comboText, new Vector2(1f, 1f), new Vector2(-14f, -10f), TextAlignmentOptions.TopRight);

            if (score.comboText != null)
            {
                comboRect = score.comboText.rectTransform;
                comboBaseScale = comboRect.localScale;
            }

            // Độ chính xác hiện ngay dưới điểm, cập nhật theo từng note.
            accuracyLabel = UIKit.Label("Accuracy", canvas.transform, string.Empty, 12f, FontStyles.Bold);
            accuracyLabel.color = new Color(1f, 1f, 1f, 0.9f);
            UIKit.Outline(accuracyLabel, 0.18f);
            UIKit.Place(accuracyLabel.rectTransform, new Vector2(0f, 1f), new Vector2(15f, -66f), new Vector2(200f, 18f));
            accuracyLabel.transform.SetAsFirstSibling();
        }

        // Thanh Fever và thanh máu vốn neo vào giữa màn hình nên ở tỉ lệ 16:9 bị trôi vào trong;
        // neo lại vào mép trên / mép dưới để luôn nằm sát viền.
        Transform fever = canvas.transform.Find("FeverBar");
        if (fever != null) PinToEdge((RectTransform)fever, 1f, -12f);
        if (HealthBar.instance != null) PinToEdge((RectTransform)HealthBar.instance.transform, 0f, 14f);

        FMOD_Spawner spawner = FMOD_Spawner.instance;
        if (spawner == null || !spawner.IsChartMode) return;
        SongChart chart = spawner.ActiveChart;

        // Thanh tiến độ mảnh chạy suốt mép trên màn hình.
        Image track = UIKit.Rect("SongProgress", canvas.transform).gameObject.AddComponent<Image>();
        track.color = new Color(0f, 0f, 0f, 0.45f);
        track.raycastTarget = false;
        RectTransform trackRect = track.rectTransform;
        trackRect.anchorMin = new Vector2(0f, 1f);
        trackRect.anchorMax = new Vector2(1f, 1f);
        trackRect.pivot = new Vector2(0.5f, 1f);
        trackRect.offsetMin = new Vector2(0f, -4f);
        trackRect.offsetMax = Vector2.zero;
        trackRect.SetAsFirstSibling();

        progressFill = UIKit.Rect("Fill", track.transform).gameObject.AddComponent<Image>();
        progressFill.color = UIKit.Yellow;
        progressFill.raycastTarget = false;
        RectTransform fillRect = progressFill.rectTransform;
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = new Vector2(0f, 1f);
        fillRect.offsetMin = fillRect.offsetMax = Vector2.zero;

        TextMeshProUGUI title = UIKit.Label("SongTitle", canvas.transform, chart.DisplayName, 11f);
        title.color = new Color(1f, 1f, 1f, 0.85f);
        UIKit.Outline(title, 0.18f);
        UIKit.Place(title.rectTransform, new Vector2(0f, 0f), new Vector2(10f, 8f), new Vector2(200f, 18f));
        title.transform.SetSiblingIndex(1);

        BuildIntro(canvas, chart);
    }

    // Giữ nguyên kích thước và vị trí ngang, chỉ đổi điểm neo dọc (1 = mép trên, 0 = mép dưới).
    private static void PinToEdge(RectTransform rect, float edge, float offset)
    {
        rect.anchorMin = new Vector2(0.5f, edge);
        rect.anchorMax = new Vector2(0.5f, edge);
        rect.pivot = new Vector2(0.5f, edge);
        rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, offset);
    }

    // Điểm và combo: nhãn nhỏ phía trên, con số lớn phía dưới, bám vào góc màn hình.
    private static void LayoutCounter(TextMeshProUGUI text, Vector2 anchor, Vector2 position, TextAlignmentOptions alignment)
    {
        if (text == null) return;

        UIKit.Place(text.rectTransform, anchor, position, new Vector2(260f, 60f));
        text.alignment = alignment;
        text.fontSize = 30f;
        text.fontStyle = FontStyles.Bold;
        text.lineSpacing = -12f;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
    }

    // Bảng tên bài hiện vài giây đầu (note đầu tiên luôn tới sau 2,5 giây) rồi mờ đi.
    private void BuildIntro(Canvas canvas, SongChart chart)
    {
        Image card = UIKit.Panel("SongIntro", canvas.transform, UIKit.PanelColor);
        card.raycastTarget = false;
        UIKit.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 30f), new Vector2(440f, 76f));

        TextMeshProUGUI name = UIKit.Label("Name", card.transform, chart.DisplayName, 22f, FontStyles.Bold, TextAlignmentOptions.Center);
        name.color = UIKit.Yellow;
        UIKit.Place(name.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(410f, 30f));

        TextMeshProUGUI info = UIKit.Label("Info", card.transform,
            $"{chart.bpm:0.#} BPM   |   {UIKit.FormatTime(chart.lengthMs)}", 12f, FontStyles.Normal, TextAlignmentOptions.Center);
        info.color = UIKit.TextSoft;
        UIKit.Place(info.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(410f, 18f));

        intro = card.gameObject.AddComponent<CanvasGroup>();
        intro.blocksRaycasts = false;
        introTimer = 0f;
    }

    void Update()
    {
        FMOD_Spawner spawner = FMOD_Spawner.instance;

        if (progressFill != null && spawner != null && spawner.IsChartMode && spawner.ActiveChart.lengthMs > 0)
        {
            float progress = Mathf.Clamp01((float)spawner.SongTimeMs / spawner.ActiveChart.lengthMs);
            progressFill.rectTransform.anchorMax = new Vector2(progress, 1f);
        }

        if (intro != null)
        {
            // Đang tạm dừng thì bảng giới thiệu cũng đứng yên.
            if (Time.timeScale > 0f) introTimer += Time.unscaledDeltaTime;

            bool ended = spawner != null && spawner.IsGameEnded;
            intro.alpha = ended ? 0f : 1f - Mathf.Clamp01((introTimer - IntroHold) / IntroFade);
            if (intro.alpha <= 0f)
            {
                Destroy(intro.gameObject);
                intro = null;
            }
        }

        if (accuracyLabel != null && ScoreManager.instance != null)
        {
            int judged = ScoreManager.instance.JudgedCount;
            if (judged != lastJudged)
            {
                lastJudged = judged;
                accuracyLabel.text = judged > 0 ? $"{ScoreManager.instance.Accuracy:0.0}%" : string.Empty;
            }
        }

        if (comboRect != null && ScoreManager.instance != null)
        {
            int combo = ScoreManager.instance.Combo;
            if (combo > lastCombo) punch = 1f;
            lastCombo = combo;

            punch = Mathf.MoveTowards(punch, 0f, Time.unscaledDeltaTime * 7f);
            comboRect.localScale = comboBaseScale * (1f + 0.22f * punch);
        }
    }
}
