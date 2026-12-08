using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Bổ sung phần "gia vị" cho chart mà không đụng tới các note thường đã có:
//   - đổi vài note giữ dài, không vướng note khác, thành note đập liên tục (Masher);
//   - rải nốt nhạc thưởng (Pickup) vào những khoảng trống giữa các note;
//   - đánh dấu đoạn cuối bài là đoạn boss.
// Chạy lại nhiều lần vẫn cho cùng kết quả. ChartGenerator tự gọi phần này mỗi khi tạo chart mới.
public static class ChartExtras
{
    private const string LibraryPath = "Assets/Resources/SongLibrary.asset";

    [MenuItem("Tools/Rhythm/Add Masher, Pickup, Boss To All Charts")]
    public static void ApplyToAllMenu()
    {
        SongLibrary library = AssetDatabase.LoadAssetAtPath<SongLibrary>(LibraryPath);
        if (library == null || library.charts == null)
        {
            Debug.LogWarning("Không tìm thấy " + LibraryPath);
            return;
        }

        foreach (SongChart chart in library.charts)
        {
            if (chart == null) continue;
            Debug.Log($"{chart.name}: {Apply(chart)}");
        }
        AssetDatabase.SaveAssets();
    }

    // Trả về một dòng tóm tắt những gì đã thêm.
    public static string Apply(SongChart chart)
    {
        if (chart == null || chart.notes == null) return "bỏ qua";

        // Chart do bộ soạn theo nhạc xếp đã có đủ quái to, nốt thưởng và boss đặt đúng chỗ theo bài:
        // thêm lần nữa ở đây sẽ phá mất các thế đã được chơi thử.
        if (chart.composed) return "chart soạn theo nhạc, giữ nguyên";

        float beatMs = (chart.bpm > 0f) ? 60000f / chart.bpm : 500f;

        chart.notes.RemoveAll(note => note.type == NoteType.Pickup);
        chart.notes.Sort((a, b) => a.timeMs.CompareTo(b.timeMs));

        int mashers = AddMashers(chart);
        int pickups = AddPickups(chart, beatMs);
        SetBossSegment(chart, beatMs);

        chart.notes.Sort((a, b) => a.timeMs.CompareTo(b.timeMs));
        EditorUtility.SetDirty(chart);

        string boss = chart.HasBoss ? $"boss {chart.bossStartMs / 1000f:0.0}s - {chart.bossEndMs / 1000f:0.0}s" : "không có boss";
        return $"{mashers} masher, {pickups} pickup, {boss}";
    }

    #region Masher
    private const int MinMasherMs = 800;
    private const int MasherSpacingMs = 15000;

    private static int AddMashers(SongChart chart)
    {
        List<ChartNote> notes = chart.notes;
        int existing = notes.FindAll(note => note.type == NoteType.Masher).Count;
        if (existing > 0) return existing; // đã có rồi thì giữ nguyên

        int wanted = Mathf.Clamp(Mathf.RoundToInt(chart.lengthMs / 40000f), 1, 5);

        // Ứng viên: note giữ đủ dài mà trong suốt lúc giữ (cộng chút lề) không có note nào khác ở cả hai làn,
        // vì lúc đập thì phím nào cũng tính vào con quái to.
        var candidates = new List<ChartNote>();
        foreach (ChartNote note in notes)
        {
            if (note.type != NoteType.Hold || note.holdMs < MinMasherMs) continue;

            bool clear = true;
            foreach (ChartNote other in notes)
            {
                if (other == note) continue;
                int otherEnd = other.timeMs + ((other.type == NoteType.Hold) ? other.holdMs : 0);
                if (otherEnd >= note.timeMs - 300 && other.timeMs <= note.timeMs + note.holdMs + 400)
                {
                    clear = false;
                    break;
                }
            }
            if (clear) candidates.Add(note);
        }

        // Chọn rải đều theo thời gian, cách nhau đủ xa.
        int converted = 0;
        int lastTime = int.MinValue / 2;
        for (int i = 0; i < wanted && candidates.Count > 0; i++)
        {
            float idealTime = chart.lengthMs * (i + 1f) / (wanted + 1f);
            ChartNote best = null;
            float bestDistance = float.MaxValue;
            foreach (ChartNote candidate in candidates)
            {
                if (candidate.timeMs - lastTime < MasherSpacingMs) continue;
                float distance = Mathf.Abs(candidate.timeMs - idealTime);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
            if (best == null) break;

            best.type = NoteType.Masher;
            best.lane = NoteLane.Bottom;
            lastTime = best.timeMs;
            candidates.Remove(best);
            converted++;
        }
        return converted;
    }
    #endregion

    #region Pickup
    private const int MaxPickupsPerGap = 4;

    private static int AddPickups(SongChart chart, float beatMs)
    {
        // Nhịp quá nhanh thì rải thưa gấp đôi cho dễ nhìn.
        float step = (beatMs < 320f) ? beatMs * 2f : beatMs;

        var sorted = new List<ChartNote>(chart.notes);
        var added = new List<ChartNote>();

        int gapIndex = 0;
        int busyUntil = int.MinValue;
        for (int i = 0; i < sorted.Count; i++)
        {
            ChartNote note = sorted[i];
            if (busyUntil != int.MinValue)
            {
                float gap = note.timeMs - busyUntil;
                if (gap >= step * 2f - 1f)
                {
                    // Cứ ba khoảng trống thì một khoảng nằm ở làn trên (phải nhảy lên mới nhặt được).
                    NoteLane lane = (gapIndex % 3 == 2) ? NoteLane.Top : NoteLane.Bottom;
                    gapIndex++;

                    int count = 0;
                    for (float t = busyUntil + step; t <= note.timeMs - step + 1f && count < MaxPickupsPerGap; t += step)
                    {
                        added.Add(new ChartNote { timeMs = Mathf.RoundToInt(t), lane = lane, type = NoteType.Pickup, holdMs = 0 });
                        count++;
                    }
                }
            }

            int end = note.timeMs + ((note.type == NoteType.Hold || note.type == NoteType.Masher) ? note.holdMs : 0);
            if (end > busyUntil) busyUntil = end;
        }

        chart.notes.AddRange(added);
        return added.Count;
    }
    #endregion

    #region Boss
    private static void SetBossSegment(SongChart chart, float beatMs)
    {
        chart.bossStartMs = 0;
        chart.bossEndMs = 0;
        if (chart.notes.Count == 0 || chart.lengthMs < 20000) return;

        // Boss chiếm đoạn cuối bài: khoảng 28% thời lượng, trong giới hạn 8 - 32 giây, kết thúc ngay sau note cuối.
        int lastNote = 0;
        foreach (ChartNote note in chart.notes)
        {
            if (note.type == NoteType.Pickup) continue;
            int end = note.timeMs + ((note.type == NoteType.Hold || note.type == NoteType.Masher) ? note.holdMs : 0);
            if (end > lastNote) lastNote = end;
        }

        int endMs = Mathf.Min(lastNote + Mathf.RoundToInt(beatMs), chart.lengthMs - 500);
        int length = Mathf.Clamp(Mathf.RoundToInt(chart.lengthMs * 0.28f), 8000, 32000);
        int startMs = endMs - length;
        if (startMs < chart.lengthMs * 0.3f) return;

        chart.bossStartMs = startMs;
        chart.bossEndMs = endMs;
    }
    #endregion
}
