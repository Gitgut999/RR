using UnityEngine;
using TMPro;

public class ScoreManager : MonoBehaviour
{
    public static ScoreManager instance { get; private set; }

    [Header("UI Elements")]
    public TextMeshProUGUI scoreText;
    public TextMeshProUGUI comboText;

    [Header("Hệ thống Thua Cuộc")]
    public int maxMissAllowed = 5;
    public int currentMissCount = 0;
    public GameObject gameOverPanel;
    private bool isGameOver = false;

    public int score = 0;

    // Thống kê cho bảng kết quả.
    public int Combo { get; private set; }
    public int MaxCombo { get; private set; }
    public int PerfectCount { get; private set; }
    public int GreatCount { get; private set; }
    public int MissCount { get; private set; }
    public int HighScore { get; private set; }
    public bool IsNewHighScore { get; private set; }

    private const int PERFECT_SCORE = 100;
    private const int GREAT_SCORE = 50;
    private const int COMBO_STEP = 10;
    private const int MIN_COMBO_DISPLAY = 3;

    // Mỗi chart có điểm cao riêng; màn gốc dùng marker FMOD thì tính theo scene.
    private string HighScoreKey
    {
        get
        {
            FMOD_Spawner spawner = FMOD_Spawner.instance;
            if (spawner != null && spawner.IsChartMode) return GameSession.HighScoreKeyFor(spawner.ActiveChart);
            return "HighScore_" + gameObject.scene.name;
        }
    }

    // Perfect tính trọn, Great tính một nửa.
    public float Accuracy
    {
        get
        {
            int judged = PerfectCount + GreatCount + MissCount;
            if (judged == 0) return 0f;
            return (PerfectCount + GreatCount * 0.5f) / judged * 100f;
        }
    }

    public int JudgedCount => PerfectCount + GreatCount + MissCount;

    // Combo chưa đứt lần nào (không trượt, không đụng chướng ngại) từ đầu tới cuối bài.
    public bool IsFullCombo => JudgedCount > 0 && MissCount == 0 && MaxCombo == PerfectCount + GreatCount;
    public bool IsAllPerfect => IsFullCombo && GreatCount == 0;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
    }

    void Start()
    {
        HighScore = PlayerPrefs.GetInt(HighScoreKey, 0);
        UpdateUI();
    }

    public void HitPerfect()
    {
        PerfectCount++;
        AddScore(PERFECT_SCORE);
        JudgementText.instance?.ShowPerfect();
        FeverManager.instance?.AddCharge(perfect: true);
    }

    // signedOffsetMs: lệch so với nhịp (âm = sớm, dương = trễ), dùng để hiện EARLY / LATE.
    public void HitGreat(int signedOffsetMs = 0)
    {
        GreatCount++;
        AddScore(GREAT_SCORE);
        JudgementText.instance?.ShowGreat(signedOffsetMs);
        FeverManager.instance?.AddCharge(perfect: false);
    }

    public void Miss()
    {
        if (isGameOver) return;

        MissCount++;
        JudgementText.instance?.ShowMiss();
        TakeDamage();
    }

    public int PickupCount { get; private set; }
    private const int PICKUP_SCORE = 50;

    // Điểm thưởng (đập quái to, nhặt nốt nhạc, hạ boss): cộng thẳng vào điểm, không ảnh hưởng combo hay độ chính xác.
    public void AddBonus(int points)
    {
        if (isGameOver) return;

        float feverMultiplier = (FeverManager.instance != null) ? FeverManager.instance.ScoreMultiplier : 1f;
        score += Mathf.RoundToInt(points * feverMultiplier);
        UpdateUI();
    }

    public void CollectPickup()
    {
        PickupCount++;
        AddBonus(PICKUP_SCORE);
    }

    // Đụng chướng ngại: mất máu và đứt combo nhưng không tính vào độ chính xác.
    public void HitByObstacle()
    {
        if (isGameOver) return;

        JudgementText.instance?.ShowHurt();
        TakeDamage();
    }

    public void Heal(int amount = 1)
    {
        if (isGameOver) return;

        currentMissCount = Mathf.Max(0, currentMissCount - amount);
        JudgementText.instance?.ShowHeal();
        PlayerJuice.instance?.Heal();

        if (HealthBar.instance != null)
        {
            HealthBar.instance.UpdateHealth(currentMissCount, maxMissAllowed);
        }
    }

    private void TakeDamage()
    {
        Combo = 0;
        currentMissCount++;
        CameraShake.Shake(0.14f, 0.18f);
        PlayerJuice.instance?.Hurt();

        if (HealthBar.instance != null)
        {
            HealthBar.instance.UpdateHealth(currentMissCount, maxMissAllowed);
        }

        if (currentMissCount >= maxMissAllowed)
        {
            TriggerGameOver();
        }

        UpdateUI();
    }

    private void TriggerGameOver()
    {
        isGameOver = true;

        if (FMOD_Spawner.instance != null)
        {
            // Đánh dấu kết thúc trước khi dừng nhạc, nếu không nhạc dừng sẽ bị tính là thắng.
            FMOD_Spawner.instance.EndGame(won: false, panel: gameOverPanel);

            FMOD_Spawner.instance.StopMusic();
        }
        else if (gameOverPanel != null)
        {
            gameOverPanel.SetActive(true);
        }

        Time.timeScale = 0f;
    }

    // Gọi một lần khi màn kết thúc. Chỉ lần thắng mới được ghi điểm cao.
    public void FinalizeResult(bool won)
    {
        if (won && score > HighScore)
        {
            HighScore = score;
            IsNewHighScore = true;
            PlayerPrefs.SetInt(HighScoreKey, HighScore);
        }

        // Hạng tốt nhất từng đạt, để hiện ở danh sách bài.
        if (won)
        {
            string rankKey = GameSession.BestRankKeyFromHighScoreKey(HighScoreKey);
            string rank = GetRank(true);
            if (GameSession.IsBetterRank(rank, PlayerPrefs.GetString(rankKey, string.Empty)))
            {
                PlayerPrefs.SetString(rankKey, rank);
            }
            PlayerPrefs.Save();
        }
    }

    public string GetRank(bool won)
    {
        if (!won) return "F";

        float accuracy = Accuracy;
        if (accuracy >= 95f) return "S";
        if (accuracy >= 90f) return "A";
        if (accuracy >= 80f) return "B";
        if (accuracy >= 70f) return "C";
        return "D";
    }

    private void AddScore(int basePoints)
    {
        int multiplier = 1 + (Combo / COMBO_STEP);
        float feverMultiplier = (FeverManager.instance != null) ? FeverManager.instance.ScoreMultiplier : 1f;
        score += Mathf.RoundToInt(basePoints * multiplier * feverMultiplier);
        Combo++;
        if (Combo > MaxCombo) MaxCombo = Combo;
        UpdateUI();
    }

    private void UpdateUI()
    {
        if (scoreText != null)
        {
            scoreText.text = $"<size=45%>SCORE</size>\n{score:N0}";
        }

        if (comboText != null)
        {
            comboText.text = (Combo >= MIN_COMBO_DISPLAY) ? $"<size=45%>COMBO</size>\n{Combo}" : string.Empty;
        }
    }
}
