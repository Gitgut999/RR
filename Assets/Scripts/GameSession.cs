using UnityEngine;

// Lựa chọn của người chơi được giữ qua các lần chuyển scene, cùng các khoá lưu thành tích.
public static class GameSession
{
    // Chart đã chọn ở màn chọn bài. Null = chơi màn gốc dùng marker FMOD.
    public static SongChart SelectedChart;

    private const string RankOrder = "FDCBAS";

    public static string HighScoreKeyFor(SongChart chart)
    {
        return "HighScore_Chart_" + chart.name;
    }

    public static string BestRankKeyFor(SongChart chart)
    {
        return BestRankKeyFromHighScoreKey(HighScoreKeyFor(chart));
    }

    public static string BestRankKeyFromHighScoreKey(string highScoreKey)
    {
        return "BestRank_" + highScoreKey;
    }

    public static bool IsBetterRank(string rank, string than)
    {
        return RankValue(rank) > RankValue(than);
    }

    private static int RankValue(string rank)
    {
        return string.IsNullOrEmpty(rank) ? -1 : RankOrder.IndexOf(rank);
    }

    public static Color RankColor(string rank)
    {
        switch (rank)
        {
            case "S": return UIKit.Yellow;
            case "A": return UIKit.Pink;
            case "B": return UIKit.Cyan;
            case "C": return new Color(0.6f, 1f, 0.6f, 1f);
            default: return UIKit.TextSoft;
        }
    }
}
