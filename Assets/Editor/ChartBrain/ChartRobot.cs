using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Cho "người chơi máy" chơi thử một chart ngay trong game thật. Nó bấm phím (qua PlayerController.DebugKeys) theo đúng
// kế hoạch mà ChartCheck dùng lúc soạn chart, rồi ghi lại game chấm ra sao. Nếu game cho MISS / trúng gai ở chỗ mà
// bản chơi thử trên giấy bảo là qua được thì luật ghi trong ChartCheck đang lệch so với game và cần sửa lại cho khớp.
//
// Cách dùng: vào Play mode (màn nào cũng được) rồi gọi ChartRobot.Begin(chart, kiểu bấm, file ghi kết quả).
// Robot tự dừng Play ngay sau note cuối, trước khi hết bài, nên không ghi đè điểm cao của người chơi.
public static class ChartRobot
{
    public static readonly string[] StyleNames = { "đúng nhịp, nhặt cả nốt trên cao", "trễ tay, nhảy qua gai sát nút", "sớm tay, nhảy sớm", "lệch ngẫu nhiên, thấy gai là nhảy" };

    private static List<ChartCheck.Press> presses;
    private static int nextPress;
    private static readonly int[] heldUntil = { int.MinValue, int.MinValue };

    private static SongChart chart;
    private static string logPath, styleName;
    private static ChartCheck.Outcome predicted;
    private static readonly StringBuilder events = new StringBuilder();

    private static bool running;
    private static double startedAt;
    private static int stopAtMs;
    private static int lastSongTime, frames, slowFrames, worstFrameMs;
    private static float frameMs = 16f;
    private static int lastMiss, lastDamage, hurts;

    private static int[] shotTimes;
    private static string shotFolder;
    private static int nextShot;

    // Điểm cao và hạng của người chơi ở bài này trước khi robot chơi, để trả lại nguyên vẹn sau đó
    // (nếu nhạc tắt giữa chừng, game coi là thắng và sẽ ghi điểm của robot đè lên).
    private static string scoreKey, rankKey, savedRank;
    private static bool hadScore, hadRank;
    private static int savedScore;

    #region Chạy nhiều lượt nối tiếp
    // Mỗi lượt chơi thử là một lần vào Play riêng, mà vào Play thì Unity nạp lại toàn bộ script,
    // nên hàng đợi phải gửi ở SessionState mới còn sau mỗi lần nạp lại.
    private const string QueueKey = "ChartRobot.Queue";
    private const string FolderKey = "ChartRobot.Folder";
    private const string StartScene = "Assets/Scenes/LevelSelectScene.unity";

    [InitializeOnLoadMethod]
    private static void WatchPlayMode()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    // queue: "TênChart:kiểu;TênChart:kiểu;..." (kiểu = chỉ số trong StyleNames). Kết quả từng lượt ghi vào
    // resultFolder/TênChart_kiểu.txt. Gọi lúc KHÔNG ở Play mode.
    public static string RunQueue(string queue, string resultFolder)
    {
        if (Application.isPlaying) return "Đang ở Play mode, hãy dừng trước.";
        if (SceneManager.GetActiveScene().isDirty) return "Scene đang mở có thay đổi chưa lưu.";

        Directory.CreateDirectory(resultFolder);
        SessionState.SetString(QueueKey, queue ?? string.Empty);
        SessionState.SetString(FolderKey, resultFolder);
        if (SceneManager.GetActiveScene().path != StartScene) UnityEditor.SceneManagement.EditorSceneManager.OpenScene(StartScene);
        EditorApplication.isPlaying = true;
        return "Đã xếp hàng: " + queue;
    }

    public static string PendingQueue { get { return SessionState.GetString(QueueKey, string.Empty); } }

    private static void OnPlayModeChanged(PlayModeStateChange change)
    {
        string queue = SessionState.GetString(QueueKey, string.Empty);

        if (change == PlayModeStateChange.EnteredPlayMode && queue.Length > 0)
        {
            int cut = queue.IndexOf(';');
            string item = cut >= 0 ? queue.Substring(0, cut) : queue;
            SessionState.SetString(QueueKey, cut >= 0 ? queue.Substring(cut + 1) : string.Empty);

            string[] parts = item.Split(':');
            int style = 0;
            if (parts.Length > 1) int.TryParse(parts[1], out style);
            SongChart target = AssetDatabase.LoadAssetAtPath<SongChart>("Assets/Charts/" + parts[0].Trim() + ".asset");
            string folder = SessionState.GetString(FolderKey, string.Empty);
            string result = Begin(target, style, Path.Combine(folder, parts[0].Trim() + "_" + style + ".txt"));
            Debug.Log(result);
            // Chart không mở được thì bỏ qua lượt này, sang lượt sau.
            if (!running) EditorApplication.isPlaying = false;
        }
        else if (change == PlayModeStateChange.ExitingPlayMode && running)
        {
            Finish("Play bị dừng giữa chừng");
        }
        else if (change == PlayModeStateChange.EnteredPlayMode && !running)
        {
            // Phiên Play bình thường của người chơi: chắc chắn bàn phím thật đang được dùng.
            PlayerController.DebugKeys = null;
        }
        else if (change == PlayModeStateChange.EnteredEditMode && queue.Length > 0)
        {
            EditorApplication.delayCall += () =>
            {
                if (!Application.isPlaying && SessionState.GetString(QueueKey, string.Empty).Length > 0) EditorApplication.isPlaying = true;
            };
            // Cửa sổ Unity không được chọn thì Editor gần như đứng yên; vẽ lại mọi cửa sổ để nó chạy tiếp lượt sau.
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
    }
    #endregion

    public static string Begin(SongChart target, int style, string resultPath, int[] screenshotTimesMs = null, string screenshotFolder = null)
    {
        if (!Application.isPlaying) return "Phải đang ở Play mode.";
        if (target == null || target.notes == null || target.notes.Count == 0) return "Chart trống.";

        chart = target;
        logPath = resultPath;
        style = Mathf.Clamp(style, 0, StyleNames.Length - 1);
        styleName = StyleNames[style];

        var notes = new List<BrainNote>();
        foreach (ChartNote n in chart.notes)
        {
            notes.Add(new BrainNote { timeMs = n.timeMs, lane = (int)n.lane, type = (int)n.type, holdMs = n.holdMs });
        }
        notes.Sort((a, b) => a.timeMs.CompareTo(b.timeMs));

        // Các kiểu bấm chừa lại chừng 30 ms so với mép cửa sổ của game: trong game thật phím chỉ được đọc
        // mỗi khung hình một lần nên cú bấm nào cũng lệch thêm tới một khung hình.
        var options = new ChartOptions { level = chart.level };
        var random = new System.Random(2024);
        var jitter = new int[notes.Count];
        for (int i = 0; i < jitter.Length; i++) jitter[i] = random.Next(-80, 81);

        Func<int, int> offset;
        int mashOverrunMs = 0, jumpLeadMs = 150, collectLeadMs = ChartCheck.NoCollect;
        bool alwaysJump = false;
        switch (style)
        {
            case 1: offset = i => 45; jumpLeadMs = -45; break;
            case 2: offset = i => -50; jumpLeadMs = 270; collectLeadMs = 190; break;
            case 3: offset = i => jitter[i]; mashOverrunMs = 200; jumpLeadMs = 130; alwaysJump = true; break;
            default: offset = i => 0; collectLeadMs = 60; break;
        }

        presses = ChartCheck.Plan(notes, options, offset, mashOverrunMs, jumpLeadMs, alwaysJump, collectLeadMs);
        predicted = ChartCheck.Run(notes, options, styleName, offset, mashOverrunMs, jumpLeadMs, alwaysJump, collectLeadMs);

        int lastEnd = 0;
        foreach (BrainNote n in notes) lastEnd = Math.Max(lastEnd, n.EndMs);
        // Dừng trước khi nhạc hết: hết nhạc là game tính thắng và ghi điểm cao.
        stopAtMs = Math.Min(lastEnd + 900, chart.lengthMs - 250);

        nextPress = 0;
        heldUntil[0] = heldUntil[1] = int.MinValue;
        events.Length = 0;
        frames = slowFrames = worstFrameMs = 0;
        lastSongTime = int.MinValue;
        lastMiss = lastDamage = hurts = 0;
        shotTimes = screenshotTimesMs;
        shotFolder = screenshotFolder;
        nextShot = 0;
        if (shotTimes != null && !string.IsNullOrEmpty(shotFolder)) Directory.CreateDirectory(shotFolder);

        scoreKey = GameSession.HighScoreKeyFor(chart);
        rankKey = GameSession.BestRankKeyFromHighScoreKey(scoreKey);
        hadScore = PlayerPrefs.HasKey(scoreKey);
        savedScore = PlayerPrefs.GetInt(scoreKey, 0);
        hadRank = PlayerPrefs.HasKey(rankKey);
        savedRank = PlayerPrefs.GetString(rankKey, string.Empty);

        running = true;
        startedAt = EditorApplication.timeSinceStartup;
        Application.runInBackground = true;
        PlayerController.DebugKeys = Feed;
        EditorApplication.update -= Watchdog;
        EditorApplication.update += Watchdog;

        Time.timeScale = 1f;
        GameSession.SelectedChart = chart;
        SceneManager.LoadScene("Level1");
        return string.Format("Robot bắt đầu: {0}, kiểu \"{1}\", {2} lần bấm, dừng ở {3} ms.", chart.name, styleName, presses.Count, stopAtMs);
    }

    // PlayerController gọi hàm này mỗi khung hình, ngay trước khi nó xử lý phím.
    private static void Feed(int songTimeMs, bool[] pressed, bool[] held)
    {
        if (!running) return;

        if (lastSongTime != int.MinValue && songTimeMs > 1500)
        {
            int delta = songTimeMs - lastSongTime;
            frames++;
            frameMs = Mathf.Lerp(frameMs, Mathf.Clamp(delta, 1, 60), 0.05f);
            if (delta > 34) slowFrames++;
            if (delta > worstFrameMs) worstFrameMs = delta;
            // Khung hình khựng lâu thì cú bấm rơi vào lúc đó chắc chắn trễ: ghi lại để khỏi đổ oan cho chart.
            if (delta > 100) events.AppendLine(string.Format("  {0} ms: Editor khựng {1} ms", songTimeMs, delta));
        }
        lastSongTime = songTimeMs;

        // Bấm ở khung hình gần thời điểm định bấm nhất (sớm hoặc trễ tối đa nửa khung hình).
        int reach = songTimeMs + Mathf.RoundToInt(frameMs * 0.5f);
        while (nextPress < presses.Count && presses[nextPress].time <= reach)
        {
            ChartCheck.Press press = presses[nextPress];
            if (pressed[press.lane]) break;     // mỗi khung hình một phím chỉ bấm được một lần
            nextPress++;
            pressed[press.lane] = true;
            heldUntil[press.lane] = Math.Max(heldUntil[press.lane], press.release);
        }
        held[0] = pressed[0] || heldUntil[0] >= songTimeMs;
        held[1] = pressed[1] || heldUntil[1] >= songTimeMs;

        ScoreManager score = ScoreManager.instance;
        if (score != null)
        {
            // Robot phải chơi hết bài để soi được mọi chỗ, kể cả khi có chỗ sai.
            if (score.maxMissAllowed < 9999) score.maxMissAllowed = 9999;

            int missed = score.MissCount - lastMiss;
            int damage = score.currentMissCount - lastDamage;
            if (missed > 0) events.AppendLine(string.Format("  {0} ms: MISS x{1}", songTimeMs, missed));
            if (damage > missed)
            {
                hurts += damage - Math.Max(0, missed);
                events.AppendLine(string.Format("  {0} ms: TRÚNG GAI x{1}", songTimeMs, damage - Math.Max(0, missed)));
            }
            lastMiss = score.MissCount;
            lastDamage = score.currentMissCount;
        }

        if (shotTimes != null && nextShot < shotTimes.Length && songTimeMs >= shotTimes[nextShot])
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(shotFolder, string.Format("{0}_{1:D6}.png", chart.name, shotTimes[nextShot])));
            nextShot++;
        }

        if (songTimeMs >= stopAtMs) Finish("chơi hết bài");
    }

    private static void Watchdog()
    {
        if (!running) { EditorApplication.update -= Watchdog; return; }

        if (!Application.isPlaying) { Finish("Play bị dừng giữa chừng"); return; }

        FMOD_Spawner spawner = FMOD_Spawner.instance;
        if (spawner != null && spawner.IsGameEnded) { Finish("game tự kết thúc"); return; }

        double limit = chart.lengthMs / 1000.0 + 45.0;
        if (EditorApplication.timeSinceStartup - startedAt > limit) Finish("quá giờ");
    }

    // Trả điểm cao / hạng của bài về đúng như trước khi robot chơi. Trả về true nếu game đã kịp ghi đè.
    private static bool RestoreRecords()
    {
        if (string.IsNullOrEmpty(scoreKey)) return false;

        bool changed = PlayerPrefs.HasKey(scoreKey) != hadScore || PlayerPrefs.GetInt(scoreKey, 0) != savedScore
            || PlayerPrefs.HasKey(rankKey) != hadRank || PlayerPrefs.GetString(rankKey, string.Empty) != savedRank;
        if (!changed) return false;

        if (hadScore) PlayerPrefs.SetInt(scoreKey, savedScore); else PlayerPrefs.DeleteKey(scoreKey);
        if (hadRank) PlayerPrefs.SetString(rankKey, savedRank); else PlayerPrefs.DeleteKey(rankKey);
        PlayerPrefs.Save();
        return true;
    }

    private static void Finish(string reason)
    {
        if (!running) return;
        running = false;
        PlayerController.DebugKeys = null;
        EditorApplication.update -= Watchdog;

        bool restored = RestoreRecords();

        ScoreManager score = ScoreManager.instance;
        var sb = new StringBuilder();
        if (restored) sb.AppendLine("(game đã ghi điểm của robot vào điểm cao; đã trả lại điểm cao và hạng cũ của người chơi)");
        FMOD_Spawner spawner = FMOD_Spawner.instance;
        if (spawner != null && spawner.IsGameEnded)
        {
            sb.AppendLine(spawner.PlayerWon
                ? "(game tự kết thúc và tính là THẮNG: nhạc đã dừng trước khi robot chơi xong)"
                : "(game tự kết thúc và tính là THUA)");
        }
        sb.AppendLine(string.Format("{0} | kiểu bấm: {1} | kết thúc: {2} (bài hát tới {3} ms / dừng ở {4} ms)", chart.name, styleName, reason, lastSongTime, stopAtMs));
        sb.AppendLine(string.Format("  dự đoán : perfect {0}, great {1}, MISS {2}, trúng gai {3}, nốt thưởng {4}/{5}, cú đập {6}",
            predicted.perfect, predicted.great, predicted.miss, predicted.hurt, predicted.pickups, predicted.pickupTotal, predicted.mashes));
        if (score != null)
        {
            sb.AppendLine(string.Format("  game    : perfect {0}, great {1}, MISS {2}, trúng gai {3}, nốt thưởng {4}/{5}, điểm {6}, combo dài nhất {7}",
                score.PerfectCount, score.GreatCount, score.MissCount, hurts, score.PickupCount, predicted.pickupTotal, score.score, score.MaxCombo));
        }
        else
        {
            sb.AppendLine("  game    : không có ScoreManager");
        }
        sb.AppendLine(string.Format("  đã bấm {0}/{1} lần; {2} khung hình, trung bình {3:0.0} ms, chậm nhất {4} ms, {5} khung hình chậm hơn 34 ms",
            nextPress, presses.Count, frames, frameMs, worstFrameMs, slowFrames));
        if (events.Length > 0) sb.Append(events);
        foreach (string problem in predicted.problems) sb.AppendLine("  (dự đoán) " + problem);

        if (!string.IsNullOrEmpty(logPath)) File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false));
        Debug.Log(sb.ToString());

        if (Application.isPlaying) EditorApplication.isPlaying = false;
    }
}
