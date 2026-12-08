using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class ChartNote
{
    [Tooltip("Thời điểm note chạm điểm hit, tính bằng ms từ đầu bài.")]
    public int timeMs;
    public NoteLane lane;
    public NoteType type;
    [Tooltip("Chỉ dùng cho note giữ.")]
    public int holdMs;
}

// Một màn chơi: file nhạc + danh sách note. Tạo bằng Tools > Rhythm > Generate Charts,
// sau đó có thể sửa tay từng note trong Inspector.
[CreateAssetMenu(menuName = "Rhythm/Song Chart", fileName = "NewSongChart")]
public class SongChart : ScriptableObject
{
    public string songTitle;
    public string difficulty;

    [Tooltip("Mức độ khó mong muốn (1-10), 0 = để bộ sinh chart tự quyết. Đổi số này rồi sinh lại chart của bài.")]
    public int level;

    [Tooltip("Đường dẫn file nhạc tính từ thư mục StreamingAssets, ví dụ Songs/bai-hat.mp3.")]
    public string audioFile;

    public float bpm;
    public int lengthMs;

    [Tooltip("Thời điểm (ms) của một phách trong bài, để hiệu ứng nhún theo nhạc rơi đúng phách. Âm = chưa biết, lấy theo note đầu tiên.")]
    public float beatOffsetMs = -1f;

    [Tooltip("Đoạn boss xuất hiện và bắn note ra (ms). Hai số bằng nhau = bài không có boss.")]
    public int bossStartMs;
    public int bossEndMs;
    public bool HasBoss => bossEndMs > bossStartMs;

    [Tooltip("Thời điểm (ms) của những note mà boss tự lao tới thay vì bắn ra: phải trùng timeMs của một note thường. " +
             "Để trống = boss tự chọn, cứ khoảng 6,5 giây lao một lần.")]
    public List<int> bossChargeMs = new List<int>();

    [Tooltip("Chart do bộ soạn theo nhạc xếp trọn vẹn (đã có sẵn quái to, nốt thưởng, boss): ChartExtras không thêm thắt gì nữa.")]
    public bool composed;

    public List<ChartNote> notes = new List<ChartNote>();

    public string DisplayName => string.IsNullOrEmpty(difficulty) ? songTitle : $"{songTitle} [{difficulty}]";
}
