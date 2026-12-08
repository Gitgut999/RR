using UnityEngine;
using TMPro;
using UnityEngine.SceneManagement;
using FMODUnity;

// Bảng tổng kết cuối màn. Cũng được dùng khi thua nếu chưa có bảng Game Over riêng.
public class VictoryManager : MonoBehaviour
{
    public TextMeshProUGUI scoreText;

    [Header("Bảng kết quả (không bắt buộc)")]
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI rankText;
    public TextMeshProUGUI detailText;

    public EventReference victorySound;
    public EventReference replayClickSound;

    void OnEnable()
    {
        bool lost = FMOD_Spawner.instance != null && FMOD_Spawner.instance.IsGameEnded && !FMOD_Spawner.instance.PlayerWon;
        ScoreManager sm = ScoreManager.instance;

        if (titleText != null)
        {
            titleText.text = lost ? "THUA CUỘC" : "CHIẾN THẮNG";
            titleText.color = lost ? UIKit.Pink : UIKit.Yellow;
        }

        if (rankText != null)
        {
            rankText.color = GameSession.RankColor(sm != null ? sm.GetRank(!lost) : "F");
        }

        if (sm != null)
        {
            if (scoreText != null)
            {
                // Không có dòng tiêu đề thì báo thua ngay trong dòng điểm.
                string prefix = (lost && titleText == null) ? "Thua cuộc! " : string.Empty;
                scoreText.text = $"{prefix}Điểm số: {sm.score:N0}";
            }

            if (rankText != null)
            {
                string badge = string.Empty;
                if (!lost && sm.IsAllPerfect) badge = "   <color=#FFD140>ALL PERFECT</color>";
                else if (!lost && sm.IsFullCombo) badge = "   <color=#59D9FF>FULL COMBO</color>";

                rankText.text = $"Hạng {sm.GetRank(!lost)}{badge}";
                rankText.textWrappingMode = TextWrappingModes.NoWrap;
                rankText.overflowMode = TextOverflowModes.Overflow;
            }

            if (detailText != null)
            {
                string record = sm.IsNewHighScore ? "  <color=#FFD140>KỶ LỤC MỚI!</color>" : string.Empty;
                detailText.text =
                    $"Perfect {sm.PerfectCount}   Great {sm.GreatCount}   Miss {sm.MissCount}\n" +
                    $"Combo cao nhất: {sm.MaxCombo}   Chính xác: {sm.Accuracy:0.0}%\n" +
                    $"Điểm cao: {sm.HighScore:N0}{record}";
            }
        }

        if (!lost && !victorySound.IsNull)
        {
            RuntimeManager.PlayOneShot(victorySound);
        }
    }

    public void ReplayGame()
    {
        if (!replayClickSound.IsNull)
        {
            RuntimeManager.PlayOneShot(replayClickSound);
        }

        UIBootstrap.LeaveGameplay(null);
    }
}
