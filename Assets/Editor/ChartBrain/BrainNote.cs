// Một note do bộ soạn chart sinh ra. lane và type dùng đúng thứ tự của NoteLane / NoteType trong game
// (lane: 0 = trên, 1 = dưới; type: 0 thường, 1 giữ, 2 chướng ngại, 3 tim, 4 đập liên tục, 5 nốt thưởng).
public class BrainNote
{
    public const int Top = 0, Bottom = 1;
    public const int Normal = 0, Hold = 1, Obstacle = 2, Heart = 3, Masher = 4, Pickup = 5;

    public int timeMs;
    public int lane;
    public int type;
    public int holdMs;

    public int EndMs { get { return timeMs + ((type == Hold || type == Masher) ? holdMs : 0); } }
}
