using System;
using System.Collections.Generic;
using System.Text;

public class ChartOptions
{
    public int level;                       // 0 = tự động (mức vừa), 1-3 = dễ
    public int firstNoteMs = 2500;          // note đầu tiên không sớm hơn mốc này (quái cần 2 giây để bay tới)
    public int tailMs = 600;                // note cuối cách lúc hết bài ít nhất chừng này

    // Các con số của boss trong game (BossController). Bộ xếp note cần biết để dọn chỗ cho từng đòn lao tới.
    public int bossTravelMs = 1450;         // đạn boss bay từ nòng tới đích
    public int bossEnterMs = 1600;          // boss bay vào trước bossStartMs chừng này
    public int bossChargeWindupMs = 350;
    public int bossChargeRecoverMs = 800;
    // Chỉ dùng cho chart không tự chỉ định đòn lao tới: boss tự chọn theo các mốc này.
    public int bossChargeFirstMs = 3000;
    public int bossChargeSpacingMs = 6500;
    public int bossChargeLastMs = 900;

    // Luật chơi (PlayerController).
    public int greatWindowMs = 120;
    public int earlyMissWindowMs = 180;
    public int airTimeMs = 350;
    public int pickupWindowMs = 90;
    public int obstacleGraceMs = 80;        // gai tới nơi rồi vẫn còn chừng này để kịp đổi làn (Note.ObstacleGraceMs)

    // Hai note cùng làn phải cách nhau hơn hai lần cửa sổ Great: game chấm note GẦN NHẤT trong làn,
    // nên nếu sát hơn thì một cú bấm trễ cho note trước sẽ "ăn" nhầm note sau.
    public int MinSameLaneMs { get { return 2 * greatWindowMs + 10; } }
}

public class ChartResult
{
    public List<BrainNote> notes = new List<BrainNote>();
    public int bossStartMs, bossEndMs;
    public List<int> chargeMs = new List<int>();    // thời điểm các note mà boss tự lao tới thay vì bắn ra
    public float bpm;
    public string report = string.Empty;
    public Dictionary<int, string> barInfo = new Dictionary<int, string>();   // ghi chú từng ô nhịp, để soi lại
}

// Xếp note cho một bài từ "bản đồ" của nó, theo cách người ta làm chart tay:
//   - nhịp của note bám theo tiếng trống và giai điệu thật; các ô nhịp có cùng điệu trống dùng chung một mẫu;
//   - kick xuống làn dưới, snare lên làn trên; chỗ trống đánh đều thì hai tay luân phiên theo phách;
//   - mật độ đi theo độ sôi động của từng đoạn; chỗ nhạc ngân thành note giữ, chỗ dồn vào đoạn mới thành quái to;
//   - boss vào ở đoạn cao trào cuối, lao tới đúng phách đầu các câu nhạc và gục ở cú chốt của bài;
//   - tim, gai, nốt thưởng đặt theo những thế mà người chơi né / nhặt được chắc chắn;
//   - cuối cùng cho "người chơi máy" chơi thử, chỗ nào còn oan thì gỡ.
public class ChartComposer
{
    private const int Beat = BeatGrid.CellsPerBeat;
    private const int Half = Beat / 2;
    private const int Bar = BeatGrid.CellsPerBar;
    private const int Top = BrainNote.Top, Bottom = BrainNote.Bottom;

    private readonly SongMap map;
    private readonly BeatGrid grid;
    private readonly ChartOptions options;
    private readonly double cellMs, beatMs, barMs;
    private readonly int level;
    private readonly bool easy;

    // Phong cách theo mức độ khó.
    private float densityLow, densityHigh;  // note mỗi giây ở đoạn lắng nhất / sôi động nhất
    private int stepCells;                  // hai note gần nhau nhất cách nhau chừng này ô
    private int maxFastRun;                 // số note nhanh (cách nhau nửa phách) liền nhau tối đa
    private bool allowDoubles;
    private bool tapsUnderHolds;

    private class BarPlan
    {
        public int bar;
        public SongSection section;
        public float intensity;
        public int tier;
        public int budget;
        public bool allowHalf;
        public bool warmup;
        public bool playable;
        public bool fill;           // ô nhịp cuối câu: thêm một note láy dẫn sang câu sau
    }

    private class Mark
    {
        public int slot;
        public int lane = -1;
        public int type = BrainNote.Normal;
        public int cells;           // độ dài note giữ / quái to, tính theo ô
        public float evidence;      // nhạc "ủng hộ" có note ở đây tới đâu
        public float pref;          // dương = hợp làn trên, âm = hợp làn dưới
        public bool locked;         // làn đã chốt, không đổi nữa
        public bool pinned;         // note không được bỏ (đòn lao tới, cú chốt)
        public bool charge;         // note này là đòn lao tới của boss
        public bool underHold;
        public bool synco;          // nằm trong một nhóm lệch phách kiểu 3-3-2
        public bool lure;           // nốt thưởng treo trên cao ở phách trống: người chơi sẽ bấm nhảy để nhặt
        public int EndSlot { get { return slot + cells; } }
    }

    private BarPlan[] plans;
    private readonly List<Mark> marks = new List<Mark>();
    private readonly List<int[]> blocked = new List<int[]>();   // [từ ô, tới ô]: không đặt note bấm
    private readonly List<int> dropSlots = new List<int>();
    private readonly List<int> chargeSlots = new List<int>();
    private readonly StringBuilder log = new StringBuilder();

    private int firstSlot, lastSlot;        // khoảng được phép có note
    private bool hasBoss;
    private int bossFirstSlot, bossEndSlot, finalSlot;
    private int bossStartMs;

    public static ChartResult Compose(SongMap map, ChartOptions options)
    {
        var composer = new ChartComposer(map, options ?? new ChartOptions());
        composer.PlanBars();
        composer.PlanStructure();
        composer.WriteRhythm();
        composer.Syncopate();
        composer.LimitRuns();
        composer.PlaceHolds();
        composer.ShapeBossFight();
        composer.AssignLanes();
        composer.PlaceHearts();
        composer.PlaceDoubles();
        composer.PlaceSpikes();
        composer.PlacePickups();
        composer.Repair();
        return composer.Finish();
    }

    private ChartComposer(SongMap map, ChartOptions options)
    {
        this.map = map;
        this.options = options;
        grid = map.grid;
        cellMs = grid.cellMs;
        beatMs = grid.BeatMs;
        barMs = grid.BarMs;
        level = options.level;
        easy = level >= 1 && level <= 3;

        double halfMs = cellMs * Half;
        if (easy)
        {
            // Mức dễ: note chỉ nằm đúng phách, không có note đôi ở mức 1-2.
            densityLow = 0.8f;
            densityHigh = level == 1 ? 1.7f : (level == 2 ? 2.05f : 2.3f);
            stepCells = Beat;
            while (stepCells * cellMs < 400.0) stepCells *= 2;
            maxFastRun = 0;
            allowDoubles = level == 3;
            tapsUnderHolds = false;
        }
        else
        {
            densityLow = 1.1f;
            densityHigh = 3.1f;
            stepCells = halfMs >= 150.0 ? Half : Beat;
            maxFastRun = halfMs >= 200.0 ? 4 : 3;
            allowDoubles = true;
            tapsUnderHolds = true;
        }

        firstSlot = (int)Math.Ceiling((options.firstNoteMs - grid.offsetMs) / cellMs - 1e-6);
        lastSlot = (int)Math.Floor((map.audio.lengthMs - options.tailMs - grid.offsetMs) / cellMs + 1e-6);
    }

    #region Tiện ích
    private int TimeOf(int slot) { return (int)Math.Round(grid.SlotTime(slot)); }
    private int CellsFor(double ms) { return (int)Math.Ceiling(ms / cellMs - 1e-6); }
    private static bool IsTap(Mark m) { return m.type == BrainNote.Normal || m.type == BrainNote.Hold || m.type == BrainNote.Heart; }
    private static bool IsHit(Mark m) { return m.type == BrainNote.Normal || m.type == BrainNote.Hold; }
    private static int Other(int lane) { return lane == Top ? Bottom : Top; }
    private static float Clamp(float v, float low, float high) { return v < low ? low : (v > high ? high : v); }

    private bool IsBlocked(int slot)
    {
        if (slot < firstSlot || slot > lastSlot) return true;
        foreach (int[] range in blocked) if (slot >= range[0] && slot <= range[1]) return true;
        return false;
    }

    private BarPlan PlanOf(int slot)
    {
        int index = grid.BarOf(slot) - map.firstBar;
        return index >= 0 && index < plans.Length ? plans[index] : null;
    }

    private void SortMarks()
    {
        marks.Sort((a, b) => a.slot != b.slot ? a.slot.CompareTo(b.slot) : (a.type != b.type ? a.type.CompareTo(b.type) : a.lane.CompareTo(b.lane)));
    }

    private Mark TapAt(int slot)
    {
        foreach (Mark m in marks) if (m.slot == slot && IsTap(m)) return m;
        return null;
    }

    // Có note bấm nào (ở làn lane, hoặc bất kỳ nếu lane < 0) với đầu note nằm trong [from, to] không.
    private bool AnyTap(int from, int to, int lane = -1, Mark except = null)
    {
        foreach (Mark m in marks)
        {
            if (m == except || !IsTap(m)) continue;
            if (lane >= 0 && m.lane != lane) continue;
            if (m.slot >= from && m.slot <= to) return true;
        }
        return false;
    }

    // Làn lane có đang bị một note giữ / quái to chiếm trong [from, to] không.
    private bool AnyBody(int from, int to, int lane = -1, Mark except = null)
    {
        foreach (Mark m in marks)
        {
            if (m == except) continue;
            if (m.type == BrainNote.Masher) { if (m.slot <= to && m.EndSlot >= from) return true; continue; }
            if (m.type != BrainNote.Hold) continue;
            if (lane >= 0 && m.lane != lane) continue;
            if (m.slot <= to && m.EndSlot >= from) return true;
        }
        return false;
    }

    private bool AnyOfType(int type, int from, int to, int lane = -1)
    {
        foreach (Mark m in marks)
        {
            if (m.type != type) continue;
            if (lane >= 0 && m.lane != lane) continue;
            if (m.slot >= from && m.slot <= to) return true;
        }
        return false;
    }

    private bool AnyPinned(int from, int to)
    {
        foreach (Mark m in marks) if (m.pinned && m.slot >= from && m.slot <= to) return true;
        if (hasBoss)
        {
            if (finalSlot >= from && finalSlot <= to) return true;
            foreach (int c in chargeSlots) if (c >= from && c <= to) return true;
        }
        return false;
    }

    private bool InBoss(int slot) { return hasBoss && slot >= bossFirstSlot && slot <= finalSlot; }

    // Độ mạnh của cú nhấn ở một ô: kick là chính, cộng snare và giai điệu.
    private float Accent(int slot)
    {
        return Math.Min(1.2f, map.Kick(slot)) + 0.6f * Math.Min(1.2f, map.Snare(slot)) + 0.3f * Math.Min(1.2f, map.Mel(slot));
    }

    // Tiếng rõ nhất vang lên đúng ô này (không tính hi-hat vì nó thường chạy đều từng ô).
    private float Punch(int slot)
    {
        return Math.Max(Math.Min(1.2f, map.Kick(slot)), Math.Max(0.9f * Math.Min(1.2f, map.Snare(slot)), Math.Min(1.2f, map.Mel(slot))));
    }
    #endregion

    #region 1. Độ sôi động và số note của từng ô nhịp
    private void PlanBars()
    {
        int count = map.BarCount;
        plans = new BarPlan[count];

        // Độ sôi động thô của từng ô nhịp, rồi làm mượt bằng trung vị 5 ô trong cùng một đoạn.
        var raw = new float[count];
        for (int b = 0; b < count; b++)
        {
            raw[b] = map.barSilent[b] ? 0f :
                0.4f * Dsp.Clamp01((map.barRel[b] + 9f) / 8.5f) + 0.25f * Dsp.Clamp01(map.barKick[b] / 5f) + 0.35f * Dsp.Clamp01((map.barDrive[b] - 0.2f) / 0.75f);
        }

        var window = new List<float>();
        var playableValues = new List<float>();
        int firstPlayable = -1, lastPlayable = -1;
        for (int b = 0; b < count; b++)
        {
            int bar = map.firstBar + b;
            SongSection section = map.sections[map.barSection[b]];
            window.Clear();
            for (int j = b - 2; j <= b + 2; j++)
            {
                if (j < 0 || j >= count || map.barSection[j] != map.barSection[b]) continue;
                window.Add(raw[j]);
            }

            var plan = new BarPlan { bar = bar, section = section, intensity = Dsp.Percentile(window, 0.5f) };
            int from = grid.BarStart(bar), to = from + Bar - 1;
            plan.playable = !map.barSilent[b] && to >= firstSlot && from <= lastSlot;
            plans[b] = plan;

            if (plan.playable)
            {
                if (firstPlayable < 0) firstPlayable = b;
                lastPlayable = b;
                playableValues.Add(plan.intensity);
            }
        }
        if (firstPlayable < 0) return;

        // Bài đều một mạch từ đầu tới cuối (nhạc nền lặp): tự tạo đường cong, vào nhẹ rồi tăng dần.
        bool flat = Dsp.Percentile(playableValues, 0.9f) - Dsp.Percentile(playableValues, 0.1f) < 0.2f;
        int playableCount = lastPlayable - firstPlayable + 1;
        double openingStart = Math.Max(options.firstNoteMs, grid.SlotTime(grid.BarStart(map.firstBar + firstPlayable)));

        // Trong một đoạn, các ô nhịp sôi động ngang nhau thì dùng chung một mức, để cả đoạn cùng một số note mỗi ô nhịp
        // (mẫu nhịp nhờ vậy lặp lại đều, không chỗ 4 chỗ 5 note). Bài không "đều một mạch" thì mức đó còn đi theo
        // tiến trình của bài: những đoạn đầu nhẹ hơn một chút, tới ba phần tư bài mới bung hết, dành cao trào cho trận boss.
        var sectionLevel = new Dictionary<int, float>();
        var sectionFactor = new Dictionary<int, float>();
        for (int s = 0; s < map.sections.Count; s++)
        {
            var values = new List<float>();
            int firstIndex = -1, lastIndex = -1;
            for (int b = firstPlayable; b <= lastPlayable; b++)
            {
                if (map.barSection[b] != s || !plans[b].playable) continue;
                values.Add(plans[b].intensity);
                if (firstIndex < 0) firstIndex = b;
                lastIndex = b;
            }
            if (values.Count == 0) continue;
            sectionLevel[s] = Dsp.Percentile(values, 0.5f);
            float middle = ((firstIndex + lastIndex) * 0.5f - firstPlayable) / Math.Max(1, playableCount);
            sectionFactor[s] = Dsp.Lerp(0.84f, 1f, Dsp.Clamp01(middle / 0.75f));
        }

        for (int b = firstPlayable; b <= lastPlayable; b++)
        {
            BarPlan plan = plans[b];
            if (!plan.playable) continue;

            float shared;
            if (sectionLevel.TryGetValue(map.barSection[b], out shared) && Math.Abs(plan.intensity - shared) <= 0.12f) plan.intensity = shared;

            if (flat)
            {
                float position = (b - firstPlayable) / (float)Math.Max(1, playableCount);
                if (position < 0.3f) plan.intensity *= 0.66f;
                else if (position < 0.5f) plan.intensity *= 0.84f;
            }
            else
            {
                float factor;
                if (sectionFactor.TryGetValue(map.barSection[b], out factor)) plan.intensity *= factor;
            }

            // Mở bài: 6 giây đầu luôn nhẹ tay để người chơi bắt nhịp, 10 giây sau đó mới thả dần lên hết cỡ,
            // kể cả khi nhạc đã to ngay từ đầu.
            double age = grid.SlotTime(grid.BarStart(plan.bar)) - openingStart;
            if (age < 6000.0)
            {
                plan.warmup = true;
                plan.intensity = Math.Min(plan.intensity, 0.45f);
            }
            else if (age < 16000.0)
            {
                plan.intensity = Math.Min(plan.intensity, Dsp.Lerp(0.55f, 1f, (float)((age - 6000.0) / 10000.0)));
            }

            plan.tier = plan.intensity < 0.3f ? 0 : (plan.intensity < 0.78f ? 1 : 2);
            plan.allowHalf = !easy && stepCells == Half && plan.tier >= 1 && !plan.warmup;

            float density = Dsp.Lerp(densityLow, densityHigh, (float)Math.Pow(plan.intensity, 1.2));
            plan.budget = (int)Math.Floor(density * barMs / 1000.0 + 0.5);
            int room = Bar / (plan.allowHalf ? Half : stepCells);
            plan.budget = Math.Max(1, Math.Min(room, plan.budget));
            if (plan.section.isBreak) plan.budget = Math.Min(plan.budget, 2);

            // Đoạn sôi động mà note chỉ rơi đều vào phách: cứ cuối mỗi câu 4 ô nhịp thêm một note láy cho đỡ đều tay.
            int barInSection = plan.bar - plan.section.firstBar;
            plan.fill = plan.allowHalf && plan.tier >= 2 && barInSection % 4 == 3 && plan.budget <= Bar / Beat;
        }
    }
    #endregion

    #region 2. Bố cục: chỗ vào đoạn mới, boss, quái to
    private void PlanStructure()
    {
        // Chỗ "vào đoạn": ô nhịp đầu của một đoạn sôi động hơn hẳn đoạn trước nó, hoặc ngay sau một đoạn ngắt.
        var dropJump = new Dictionary<int, float>();
        for (int s = 1; s < map.sections.Count; s++)
        {
            SongSection section = map.sections[s], previous = map.sections[s - 1];
            if (section.tier < 1 || section.Bars < 2) continue;
            float jump = section.intensity - previous.intensity;
            if (!(previous.isBreak || previous.tier < 0 || jump >= 0.2f)) continue;
            int slot = grid.BarStart(section.firstBar);
            if (slot < firstSlot || slot > lastSlot) continue;
            dropSlots.Add(slot);
            dropJump[slot] = previous.tier < 0 ? 1f : Math.Max(jump, 0.2f);
        }

        PlanBoss(dropJump);
        PlanMashers(dropJump);
    }

    private void PlanBoss(Dictionary<int, float> dropJump)
    {
        hasBoss = false;
        int lengthMs = map.audio.lengthMs;
        if (lengthMs < 20000) return;

        // Boss bị hạ ở cuối đoạn sôi động cuối cùng (đoạn kết ngắn sau đó vẫn tính vào).
        int finale = -1;
        for (int s = map.sections.Count - 1; s >= 0; s--) if (map.sections[s].tier >= 1) { finale = s; break; }
        if (finale < 0) return;
        int endBar = map.sections[finale].lastBar + 1;
        if (finale + 1 < map.sections.Count && map.sections[finale + 1].tier >= 0 && map.sections[finale + 1].Bars <= 2) endBar = map.sections[finale + 1].lastBar + 1;
        int endSlot = Math.Min(lastSlot, grid.BarStart(endBar));
        double endTime = grid.SlotTime(endSlot);

        double firstMusic = grid.SlotTime(Math.Max(firstSlot, grid.BarStart(map.firstBar)));
        double musicLength = endTime - firstMusic;
        double minLength = lengthMs >= 60000 ? 14000.0 : 8000.0;
        double maxLength = lengthMs >= 60000 ? 36000.0 : musicLength * 0.55;
        double target = Math.Max(12000.0, Math.Min(27000.0, musicLength * 0.2));

        int best = int.MinValue;
        double bestScore = double.MinValue;
        foreach (SongSection section in map.sections)
        {
            if (section.tier < 1) continue;
            // Đầu đoạn, và nếu đoạn dài thì cả các mốc 8 ô nhịp bên trong.
            for (int bar = section.firstBar; bar <= section.lastBar; bar += 8)
            {
                if (bar != section.firstBar && section.lastBar - bar + 1 < 4) break;
                int slot = grid.BarStart(bar);
                double time = grid.SlotTime(slot);
                double length = endTime - time;
                if (slot < firstSlot || time < lengthMs * 0.3 || length < minLength || length > maxLength) continue;

                double score = -Math.Abs(length - target) / 1000.0;
                if (bar == section.firstBar && dropJump.ContainsKey(slot)) score += 6.0;
                if (bar != section.firstBar) score -= 4.0;
                if (section.tier >= 2) score += 3.0;
                if (score > bestScore) { bestScore = score; best = slot; }
            }
        }
        if (best == int.MinValue) return;

        hasBoss = true;
        bossFirstSlot = best;
        bossEndSlot = endSlot;
        finalSlot = FindFinalBlow(bossFirstSlot, bossEndSlot);

        // Boss đứng vào chỗ vừa kịp để phát đạn đầu tiên rơi đúng phách đầu của đoạn.
        bossStartMs = TimeOf(bossFirstSlot) - options.bossTravelMs - 110;

        // Lúc boss đã vào tới nơi mà chưa ra đòn: không còn note nào bay ngang.
        int restFrom = grid.SlotIndex(bossStartMs);
        while (TimeOf(restFrom) <= bossStartMs) restFrom++;
        blocked.Add(new[] { restFrom, bossFirstSlot - 1 });
        // Sau cú chốt: boss rơi, người chơi nghỉ tay trọn một ô nhịp.
        blocked.Add(new[] { finalSlot + 1, Math.Max(bossEndSlot - 1, finalSlot + Bar) });

        PlanCharges();
        log.AppendFormat("boss: ô nhịp {0} ({1:0.0}s), cú chốt {2:0.0}s, {3} đòn lao tới\n", grid.BarOf(bossFirstSlot), TimeOf(bossFirstSlot) / 1000.0, TimeOf(finalSlot) / 1000.0, chargeSlots.Count);
    }

    // Cú chốt hạ boss: cú nhấn mạnh sau cùng của đoạn (thường là tiếng "bùm" kết bài, có khi rơi vào phách đầu của ô nhịp kế).
    private int FindFinalBlow(int first, int end)
    {
        int to = Math.Min(lastSlot, end);
        int from = Math.Min(to, Math.Max(first + 2 * Bar, end - 2 * Bar));
        float max = 0f;
        for (int s = from; s <= to; s++)
        {
            if (grid.CellInBar(s) % stepCells != 0 || grid.CellInBar(s) % Beat != 0) continue;
            max = Math.Max(max, Accent(s));
        }
        for (int s = to; s >= from; s--)
        {
            if (grid.CellInBar(s) % stepCells != 0 || grid.CellInBar(s) % Beat != 0) continue;
            if (max > 0f && Accent(s) >= 0.7f * max && map.Presence(s) >= 0.12f) return s;
        }
        int fallback = to;
        while (fallback > from && grid.CellInBar(fallback) % Math.Max(Beat, stepCells) != 0) fallback--;
        return fallback;
    }

    // Đòn lao tới của boss rơi vào phách đầu ô nhịp, ưu tiên chỗ vào đoạn mới và đầu các câu 4 ô nhịp,
    // hai đòn cách nhau ít nhất 5.4 giây. Chọn bộ mốc có tổng điểm cao nhất.
    private void PlanCharges()
    {
        chargeSlots.Clear();
        int firstBar = grid.BarOf(bossFirstSlot);
        // Đòn cuối phải xong đủ sớm để boss kịp về chỗ và tự tay bắn ra cú chốt.
        int latest = finalSlot - CellsFor(options.bossTravelMs + options.bossChargeRecoverMs + 60.0);
        var slots = new List<int>();
        var scores = new List<float>();
        for (int bar = firstBar + 2; ; bar++)
        {
            int slot = grid.BarStart(bar);
            if (slot > latest) break;
            BarPlan plan = PlanOf(slot);
            if (plan == null || !plan.playable || plan.tier < 1 || IsBlocked(slot) || map.Presence(slot) < 0.12f) continue;

            int origin = Math.Max(plan.section.firstBar, firstBar);
            int phrase = bar - origin;
            float score = 1f + 0.5f * Math.Min(1f, map.Kick(slot));
            if (phrase == 0 && dropSlots.Contains(slot)) score += 2.5f;
            else if (phrase % 4 == 0) score += 1f;
            else if (phrase % 2 == 0) score += 0.3f;
            else score -= 0.6f;
            slots.Add(slot);
            scores.Add(score);
        }
        if (slots.Count == 0) return;

        int spacing = CellsFor(5400.0);
        var best = new float[slots.Count];
        var back = new int[slots.Count];
        int last = -1;
        for (int i = 0; i < slots.Count; i++)
        {
            best[i] = scores[i];
            back[i] = -1;
            for (int j = 0; j < i; j++)
            {
                if (slots[i] - slots[j] < spacing) continue;
                if (best[j] + scores[i] > best[i]) { best[i] = best[j] + scores[i]; back[i] = j; }
            }
            if (last < 0 || best[i] > best[last]) last = i;
        }
        for (int i = last; i >= 0; i = back[i]) chargeSlots.Add(slots[i]);
        chargeSlots.Sort();
    }

    // Quái to đặt vào ô nhịp ngay trước chỗ vào đoạn: đập liên tục suốt đoạn dồn, quái văng đi đúng phách đầu của đoạn mới.
    private void PlanMashers(Dictionary<int, float> dropJump)
    {
        var candidates = new List<KeyValuePair<int, float>>();
        foreach (KeyValuePair<int, float> drop in dropJump)
        {
            SongSection section = map.SectionOfBar(grid.BarOf(drop.Key));
            if (section == null || section.intensity < 0.6f) continue;
            candidates.Add(new KeyValuePair<int, float>(drop.Key, drop.Value + 1f));
        }

        // Thêm các ô nhịp "lấy đà" nằm giữa một đoạn dài: tiếng gõ thưa hẳn đi rồi bung lại.
        for (int b = 3; b < map.BarCount - 2; b++)
        {
            if (map.barSilent[b] || map.barSection[b] != map.barSection[b + 1] || map.barSection[b] != map.barSection[b - 1]) continue;
            float before = (map.barDrive[b - 1] + map.barDrive[b - 2]) * 0.5f, after = (map.barDrive[b + 1] + map.barDrive[b + 2]) * 0.5f;
            if (after - map.barDrive[b] < 0.2f || before - map.barDrive[b] < 0.08f) continue;
            if (plans[b + 1].intensity < 0.6f) continue;
            int slot = grid.BarStart(map.firstBar + b + 1);
            if (!dropJump.ContainsKey(slot)) candidates.Add(new KeyValuePair<int, float>(slot, after - map.barDrive[b]));
        }
        candidates.Sort((a, b) => b.Value.CompareTo(a.Value));

        int wanted = Math.Max(1, Math.Min(4, (int)Math.Round(map.audio.lengthMs / 40000.0)));
        int spacing = CellsFor(22000.0);
        var placed = new List<int>();

        // Quái to dài chừng một ô nhịp, trong khoảng 0.9 - 1.9 giây.
        int length = Bar;
        while (length * cellMs > 1900.0 && length > Beat) length -= Beat;
        while (length * cellMs < 900.0) length += Beat;

        foreach (KeyValuePair<int, float> candidate in candidates)
        {
            if (placed.Count >= wanted) break;
            int end = candidate.Key, start = end - length;
            if (hasBoss && end >= grid.SlotIndex(bossStartMs - options.bossEnterMs - 500.0) && start <= bossEndSlot) continue;
            if (TimeOf(start) < options.firstNoteMs + 2500 || end > lastSlot - CellsFor(450.0)) continue;

            bool tooClose = false;
            foreach (int other in placed) if (Math.Abs(other - end) < spacing) tooClose = true;
            if (tooClose) continue;

            // Phải có tiếng nhạc để đập theo: đoạn im lặng thì để nghỉ tay.
            if (!HasSound(start, end))
            {
                start = end - length / 2;
                if ((end - start) * cellMs < 800.0 || !HasSound(start, end)) continue;
            }

            marks.Add(new Mark { slot = start, cells = end - start, type = BrainNote.Masher, lane = Bottom, locked = true, pinned = true, evidence = 2f });
            // Lúc đập thì phím nào cũng tính vào quái to: dọn sạch note quanh nó, và chừa thời gian thả tay sau khi nó văng đi.
            blocked.Add(new[] { start - CellsFor(300.0), end + CellsFor(450.0) - 1 });
            placed.Add(end);
            log.AppendFormat("quái to: {0:0.0}s - {1:0.0}s\n", TimeOf(start) / 1000.0, TimeOf(end) / 1000.0);
        }
    }

    private bool HasSound(int from, int to)
    {
        int audible = 0, total = 0;
        double sum = 0;
        for (int k = from; k < to; k++)
        {
            float rel = map.Loud(k) - map.loudRef;
            sum += rel; total++;
            if (rel > -22f) audible++;
        }
        return total > 0 && sum / total > -17.0 && audible >= total * 0.7;
    }
    #endregion

    #region 3. Nhịp của note
    private readonly Dictionary<int, int[]> grooves = new Dictionary<int, int[]>();
    private static readonly float[] Prior = BuildPrior();

    private static float[] BuildPrior()
    {
        var prior = new float[Bar];
        for (int c = 0; c < Bar; c++)
        {
            if (c == 0) prior[c] = 0.30f;
            else if (c == Bar / 2) prior[c] = 0.22f;
            else if (c % Beat == 0) prior[c] = 0.15f;
            else if (c % Half == 0) prior[c] = 0f;
            else prior[c] = -0.3f;
        }
        return prior;
    }

    // Một ô có "đáng" đặt note không: gộp các tiếng vang lên ở đó. Đoạn có trống thì trống là chính,
    // đoạn không trống thì nghe theo nhạc cụ giai điệu.
    private static float Evidence(float k, float s, float h, float m, bool drums)
    {
        float sum = drums ? k + 0.9f * s + 0.3f * h + 0.55f * m : k + s + 0.35f * h + m;
        return Math.Min(1.4f, sum) / 1.4f;
    }

    private float OwnEvidence(int slot, bool drums)
    {
        return Evidence(Math.Min(1.2f, map.Kick(slot)), Math.Min(1.2f, map.Snare(slot)), Math.Min(1.2f, map.Hat(slot)), Math.Min(1.2f, map.Mel(slot)), drums);
    }

    private float CentroidEvidence(int cluster, int cell, bool drums)
    {
        float[] c = map.clusterCentroid[cluster];
        return Evidence(c[cell], c[Bar + cell], c[2 * Bar + cell], c[3 * Bar + cell], drums);
    }

    private static bool ClusterHasDrums(float[] centroid)
    {
        float kicks = 0f;
        for (int c = 0; c < Bar; c++) kicks += centroid[c];
        return kicks >= 1.2f;
    }

    // Mẫu nhịp của một nhóm ô nhịp: danh sách ô xếp theo thứ tự ưu tiên. Ô nhịp cần N note thì lấy N ô đầu,
    // nên đoạn thưa luôn là "bản rút gọn" của đoạn dày chứ không phải một mẫu khác hẳn.
    private int[] Groove(int cluster, bool allowHalf)
    {
        int key = cluster * 2 + (allowHalf ? 1 : 0);
        int[] cached;
        if (grooves.TryGetValue(key, out cached)) return cached;

        bool drums = ClusterHasDrums(map.clusterCentroid[cluster]);
        int step = allowHalf ? Half : stepCells;
        var available = new List<int>();
        var evidence = new float[Bar];
        for (int c = 0; c < Bar; c += step)
        {
            evidence[c] = CentroidEvidence(cluster, c, drums);
            bool onBeat = c % Beat == 0;
            if (evidence[c] >= (onBeat ? 0.2f : 0.45f)) available.Add(c);
        }

        var chosen = new List<int>();
        var taken = new bool[Bar];
        while (available.Count > 0)
        {
            int best = 0;
            for (int i = 1; i < available.Count; i++)
            {
                if (evidence[available[i]] + Prior[available[i]] > evidence[available[best]] + Prior[available[best]]) best = i;
            }
            int cell = available[best];
            available.RemoveAt(best);

            // Không để chuỗi note nhanh dài quá mức (tính cả khi mẫu lặp nối sang ô nhịp sau).
            taken[cell] = true;
            if (allowHalf && LongestRun(taken) > maxFastRun) { taken[cell] = false; continue; }
            chosen.Add(cell);
        }

        cached = chosen.ToArray();
        grooves[key] = cached;
        return cached;
    }

    private static int LongestRun(bool[] taken)
    {
        int best = 0, run = 0;
        // Đi hai vòng để bắt được chuỗi vắt qua vạch ô nhịp.
        for (int i = 0; i < 2 * Bar; i += Half)
        {
            if (taken[i % Bar]) { run++; if (run > best) best = run; }
            else run = 0;
        }
        return Math.Min(best, Bar / Half);
    }

    // Ô láy cuối câu: ưu tiên nốt móc đơn sát vạch nhịp (dẫn thẳng vào phách đầu câu sau), rồi lùi dần về trước.
    private static readonly int[] FillCells = { 14, 10, 6 };

    private void WriteRhythm()
    {
        int lastWritten = int.MinValue / 2;
        foreach (BarPlan plan in plans)
        {
            if (plan == null || !plan.playable || plan.budget <= 0) continue;
            int index = plan.bar - map.firstBar;
            int cluster = map.barCluster[index];
            bool drums = ClusterHasDrums(map.clusterCentroid[cluster]);
            int[] groove = Groove(cluster, plan.allowHalf);
            int barStart = grid.BarStart(plan.bar);
            int step = plan.allowHalf ? Half : stepCells;
            // Ô nhịp nhẹ tay (mở bài, đoạn lắng): note vẫn bám tiếng nhạc lệch phách nếu có, nhưng không dồn sát nhau.
            int minGap = plan.allowHalf ? step : Math.Max(Beat, stepCells);

            // Ô nhịp bị che mất một phần (đầu bài, quanh quái to, lúc boss vào): số note giảm theo phần còn lại.
            int beats = Bar / Beat, freeBeats = 0;
            for (int c = 0; c < Bar; c += Beat) if (!IsBlocked(barStart + c)) freeBeats++;
            if (freeBeats == 0) continue;
            int budget = plan.budget;
            if (freeBeats < beats) budget = Math.Max(1, (int)Math.Floor(budget * freeBeats / (double)beats + 0.5));

            var chosen = new List<int>();
            int next = 0;
            for (; next < groove.Length && chosen.Count < budget; next++)
            {
                int slot = barStart + groove[next];
                if (IsBlocked(slot)) continue;
                // Mẫu chung có note ở đây nhưng riêng ô nhịp này nhạc lại ngưng: bỏ.
                if (map.Presence(slot) < 0.12f) continue;
                if (!Roomy(chosen, groove[next], minGap, barStart, lastWritten)) continue;
                chosen.Add(groove[next]);
            }

            // Biến tấu: cặp ô nhịp lẻ (tính từ đầu đoạn) đổi note "chót bảng" lấy một tiếng cùng loại, mạnh ngang nó mà mẫu
            // chưa dùng tới (hai cú kick lệch phách, hay hai tiếng vỗ ở phách 2 và 4). Mẫu nhịp nhờ vậy đi theo kiểu A A B B
            // chứ không lặp y một mẫu suốt cả đoạn. Không bao giờ đổi phách chính lấy nốt lệch phách hay ngược lại.
            int unit = Math.Max(0, plan.bar - plan.section.firstBar) / 2;
            if (unit % 2 == 1 && chosen.Count == budget && chosen.Count >= 2 && freeBeats == beats)
            {
                int lastCell = chosen[chosen.Count - 1];
                float lastEvidence = CentroidEvidence(cluster, lastCell, drums);
                List<int> others = chosen.GetRange(0, chosen.Count - 1);
                int swap = -1;
                float swapEvidence = lastEvidence - 0.12f;
                for (int j = next; j < groove.Length && lastCell != 0; j++)
                {
                    int cell = groove[j];
                    if ((cell % Beat == 0) != (lastCell % Beat == 0)) continue;
                    float evidence = CentroidEvidence(cluster, cell, drums);
                    if (evidence < swapEvidence) continue;
                    int slot = barStart + cell;
                    if (IsBlocked(slot) || map.Presence(slot) < 0.12f) continue;
                    if (!Roomy(others, cell, minGap, barStart, lastWritten)) continue;
                    swap = cell;
                    swapEvidence = evidence;
                }
                if (swap >= 0) chosen[chosen.Count - 1] = swap;
            }

            // Điểm nhấn riêng của ô nhịp này (fill, nốt lạ) mà mẫu chung không có.
            int extra = plan.tier >= 2 ? 2 : 1;
            var additions = new List<int>();
            for (int c = 0; c < Bar; c += step)
            {
                if (chosen.Contains(c) || IsBlocked(barStart + c)) continue;
                float own = OwnEvidence(barStart + c, drums);
                if (own < 0.7f || own - CentroidEvidence(cluster, c, drums) < 0.35f) continue;
                additions.Add(c);
            }
            additions.Sort((a, b) => OwnEvidence(barStart + b, drums).CompareTo(OwnEvidence(barStart + a, drums)));
            foreach (int c in additions)
            {
                if (extra <= 0) break;
                if (!Roomy(chosen, c, minGap, barStart, lastWritten)) continue;
                chosen.Add(c);
                extra--;
            }

            // Note láy cuối câu, chỉ khi cả ô nhịp đang toàn note đúng phách và ở đó thật sự có tiếng.
            if (plan.fill && freeBeats == beats && chosen.TrueForAll(c => c % Beat == 0))
            {
                int best = -1;
                float bestScore = 0.4f;
                foreach (int c in FillCells)
                {
                    int slot = barStart + c;
                    if (chosen.Contains(c) || IsBlocked(slot) || map.Presence(slot) < 0.12f) continue;
                    float score = OwnEvidence(slot, drums) + (c == 14 ? 0.1f : (c == 10 ? 0.05f : 0f));
                    if (score > bestScore) { bestScore = score; best = c; }
                }
                if (best >= 0) chosen.Add(best);
            }

            foreach (int c in chosen)
            {
                int slot = barStart + c;
                marks.Add(new Mark { slot = slot, evidence = Math.Max(OwnEvidence(slot, drums), 0.5f * CentroidEvidence(cluster, c, drums)) + Prior[c] * 0.5f });
                if (slot > lastWritten) lastWritten = slot;
            }
        }

        // Các mốc của trận boss luôn phải có note.
        if (hasBoss)
        {
            EnsureNormal(finalSlot).pinned = true;
            foreach (int slot in chargeSlots) EnsureNormal(slot).pinned = true;
        }
        SortMarks();
    }

    // Ô cell có cách mọi note đã chọn (trong ô nhịp này và note cuối của ô nhịp trước) ít nhất minGap ô không.
    private static bool Roomy(List<int> chosen, int cell, int minGap, int barStart, int lastWritten)
    {
        foreach (int other in chosen) if (Math.Abs(other - cell) < minGap) return false;
        return barStart + cell - lastWritten >= minGap;
    }

    private Mark EnsureNormal(int slot)
    {
        foreach (Mark m in marks) if (m.slot == slot && m.type == BrainNote.Normal) return m;
        var mark = new Mark { slot = slot, evidence = OwnEvidence(slot, true) + 0.2f };
        marks.Add(mark);
        return mark;
    }

    // Nhịp lệch phách kiểu 3-3-2 (ba cú nhấn cách đều nhau một phách rưỡi chia đôi: ô 0-3-6 hoặc 8-11-14):
    // cú giữa rơi vào ô lẻ mà lưới nửa phách không có. Chỉ nhận khi cả ba cú đều rõ và hai ô kề cú giữa lặng,
    // để không nhầm một nốt hát vào trễ thành nhịp lệch.
    private void Syncopate()
    {
        if (easy || stepCells != Half || 3 * cellMs < 230.0) return;
        SortMarks();
        int count = 0;
        for (int c = firstSlot + 3; c <= lastSlot - 3; c++)
        {
            if (grid.CellInBar(c) % 2 == 0) continue;
            BarPlan plan = PlanOf(c);
            if (plan == null || !plan.playable || plan.warmup || plan.tier < 1) continue;

            int a = c - 3, b = c + 3;
            bool free = true;
            for (int k = a; k <= b && free; k++) if (IsBlocked(k)) free = false;
            if (!free || AnyPinned(c - 2, c + 2)) continue;

            float punch = Punch(c);
            if (punch < 0.6f || Punch(a) < 0.45f || Punch(b) < 0.45f) continue;
            if (punch < Math.Max(Punch(c - 1), Punch(c + 1)) + 0.3f) continue;

            bool clash = false;
            foreach (Mark m in marks) if (m.synco && m.slot >= c - 2 && m.slot <= c + 2) clash = true;
            if (clash) continue;

            marks.RemoveAll(m => m.type == BrainNote.Normal && m.slot >= c - 2 && m.slot <= c + 2);
            EnsureNormal(a).synco = true;
            EnsureNormal(c).synco = true;
            EnsureNormal(b).synco = true;
            count++;
        }
        if (count > 0) log.AppendFormat("nhịp lệch phách 3-3-2: {0} chỗ\n", count);
        SortMarks();
    }

    // Chuỗi note nhanh (cách nhau nửa phách) vắt qua nhiều ô nhịp vẫn có thể dài quá mức: bỏ bớt note yếu nhất ở giữa.
    private void LimitRuns()
    {
        if (maxFastRun <= 0) return;

        // Note ở ô lẻ luôn đứng cách hai bên ít nhất ba ô (không bao giờ thành cặp móc kép).
        SortMarks();
        for (int i = marks.Count - 1; i >= 0; i--)
        {
            Mark m = marks[i];
            if (m.type != BrainNote.Normal || m.synco || m.pinned) continue;
            foreach (Mark other in marks)
            {
                if (other == m || other.type != BrainNote.Normal || !other.synco || grid.CellInBar(other.slot) % 2 == 0) continue;
                if (Math.Abs(other.slot - m.slot) <= 2) { marks.RemoveAt(i); break; }
            }
        }

        bool changed = true;
        while (changed)
        {
            changed = false;
            SortMarks();
            var taps = marks.FindAll(m => m.type == BrainNote.Normal);
            int runStart = 0;
            for (int i = 1; i <= taps.Count; i++)
            {
                bool continues = i < taps.Count && taps[i].slot - taps[i - 1].slot <= Half;
                if (continues) continue;

                int length = i - runStart;
                if (length > maxFastRun)
                {
                    // Bỏ note yếu nhất không nằm ở hai đầu chuỗi, ưu tiên bỏ note lệch phách.
                    Mark weakest = null;
                    float weakestScore = float.MaxValue;
                    for (int j = runStart + 1; j < i - 1; j++)
                    {
                        Mark m = taps[j];
                        if (m.pinned) continue;
                        float score = m.evidence + (grid.CellInBar(m.slot) % Beat == 0 ? 0.3f : 0f) + (m.synco ? 0.5f : 0f);
                        if (score < weakestScore) { weakestScore = score; weakest = m; }
                    }
                    if (weakest != null) { marks.Remove(weakest); changed = true; break; }
                }
                runStart = i;
            }
        }
    }
    #endregion

    #region 4. Note giữ
    private void PlaceHolds()
    {
        double minHoldMs = Math.Max(520.0, beatMs * 1.25);
        int release = AfterHoldCells();
        int positionStep = easy ? stepCells : Half;
        int clear = ChargeClearCells();

        // Ứng viên: một nốt giai điệu vang lên đúng ô lưới rồi ngân đủ lâu.
        var candidates = new List<Mark>();
        for (int slot = firstSlot; slot <= lastSlot; slot++)
        {
            if (grid.CellInBar(slot) % positionStep != 0 || IsBlocked(slot)) continue;
            if (map.Mel(slot) < 0.4f) continue;
            BarPlan plan = PlanOf(slot);
            if (plan == null || !plan.playable || plan.warmup) continue;

            int cells = (int)Math.Floor(map.Sustain(slot) / cellMs);
            cells = Math.Min(cells, 6 * Beat);
            // Đuôi note giữ kết thúc trên lưới nửa phách cho dễ cảm.
            cells -= Dsp.Mod(grid.CellInBar(slot + cells), Half);
            if (cells * cellMs < minHoldMs) continue;
            // Nốt đã vang từ ô trước thì ô này không phải chỗ bắt đầu.
            if (map.Sustain(slot - 1) > map.Sustain(slot) + cellMs * 0.5 && map.Mel(slot - 1) >= map.Mel(slot)) continue;

            candidates.Add(new Mark { slot = slot, cells = cells, type = BrainNote.Hold, evidence = map.Mel(slot) * (float)(cells * cellMs / 1000.0) });
        }
        candidates.Sort((a, b) => b.evidence.CompareTo(a.evidence));

        int wanted = (int)Math.Round(map.audio.lengthMs / 9000.0);
        var placed = new List<Mark>();
        foreach (Mark hold in candidates)
        {
            if (placed.Count >= wanted) break;
            BarPlan plan = PlanOf(hold.slot);
            int spacing = plan.tier >= 2 ? 2 * Bar : Bar + Bar / 2;

            bool fits = true;
            foreach (Mark other in placed)
            {
                if (hold.slot < other.EndSlot + Bar / 2 && other.slot < hold.EndSlot + Bar / 2) fits = false;
                if (Math.Abs(hold.slot - other.slot) < spacing) fits = false;
            }
            for (int k = hold.slot; k <= hold.EndSlot + release && fits; k++) if (IsBlocked(k)) fits = false;
            // Không trùm lên đòn lao tới hay cú chốt của trận boss.
            if (fits && AnyPinned(hold.slot - clear, hold.EndSlot + clear)) fits = false;
            if (!fits) continue;

            // Đầu note giữ thay cho note thường ở đúng ô đó; note quá sát đầu nó thì bỏ.
            marks.RemoveAll(m => m.type == BrainNote.Normal && Math.Abs(m.slot - hold.slot) < positionStep);

            // Trong lúc giữ: mức vừa ở đoạn cao trào cho phép gõ thêm tối đa hai note đúng phách ở làn kia
            // (một tay giữ giai điệu, một tay giữ nhịp); còn lại thì dọn sạch.
            bool keepTaps = tapsUnderHolds && plan.tier >= 2;
            int kept = 0;
            marks.RemoveAll(m => m.type == BrainNote.Normal && m.slot > hold.slot && m.slot < hold.EndSlot + release);
            if (keepTaps)
            {
                for (int k = hold.slot + Beat; k <= hold.EndSlot - Half && kept < 2; k++)
                {
                    if (grid.CellInBar(k) % Beat != 0 || IsBlocked(k)) continue;
                    if (map.Presence(k) < 0.3f || map.Kick(k) + map.Snare(k) < 0.35f) continue;
                    marks.Add(new Mark { slot = k, evidence = OwnEvidence(k, true), underHold = true });
                    kept++;
                }
            }

            marks.Add(hold);
            placed.Add(hold);
        }

        // Làn của note giữ đi theo cao độ: nốt cao bay trên, nốt trầm chạy dưới; lưng chừng thì luân phiên.
        placed.Sort((a, b) => a.slot.CompareTo(b.slot));
        int lane = Bottom;
        foreach (Mark hold in placed)
        {
            float pitch = map.Pitch(hold.slot), center = PitchCenter(hold.slot);
            if (pitch > 0f && center > 0f && Math.Abs(pitch - center) >= 0.75f) lane = pitch > center ? Top : Bottom;
            else lane = Other(lane);
            hold.lane = lane;
            hold.locked = true;
        }
        SortMarks();
    }

    // Sau đuôi note giữ, cùng làn đó cần chừng này ô để nhả phím rồi bấm lại.
    private int AfterHoldCells() { return Math.Max(Half, CellsFor(300.0)); }

    private readonly Dictionary<int, float> pitchCenters = new Dictionary<int, float>();
    private float globalPitch = -1f;

    // Cao độ "ở giữa" quanh một ô nhịp: trung vị của giai điệu trong 5 ô nhịp quanh đó.
    private float PitchCenter(int slot)
    {
        int bar = grid.BarOf(slot);
        float center;
        if (pitchCenters.TryGetValue(bar, out center)) return center;

        var near = new List<float>();
        for (int k = grid.BarStart(bar - 2); k < grid.BarStart(bar + 3); k += Half)
        {
            float p = map.Pitch(k);
            if (p > 0f && map.Mel(k) >= 0.2f) near.Add(p);
        }
        if (near.Count >= 4) center = Dsp.Percentile(near, 0.5f);
        else
        {
            if (globalPitch < 0f)
            {
                var all = new List<float>();
                for (int k = firstSlot; k <= lastSlot; k += Half)
                {
                    float p = map.Pitch(k);
                    if (p > 0f && map.Mel(k) >= 0.2f) all.Add(p);
                }
                globalPitch = all.Count > 0 ? Dsp.Percentile(all, 0.5f) : 0f;
            }
            center = globalPitch;
        }
        pitchCenters[bar] = center;
        return center;
    }
    #endregion

    #region 5. Trận boss
    private int ChargeClearCells() { return CellsFor(Math.Max(beatMs, 400.0)); }

    // Mỗi đòn lao tới đứng một mình: trước và sau nó một phách không có note nào, để người chơi thấy rõ
    // thân boss lao vào và đỡ đúng một cú. Các đòn đổi làn luân phiên dưới - trên.
    private void ShapeBossFight()
    {
        if (!hasBoss) return;
        int clear = ChargeClearCells();
        int lane = Bottom;
        foreach (int slot in chargeSlots)
        {
            Mark charge = EnsureNormal(slot);
            marks.RemoveAll(m => m != charge && IsTap(m) && !m.pinned && Math.Abs(m.slot - slot) < clear);
            marks.RemoveAll(m => m.type == BrainNote.Hold && m.slot < slot && m.EndSlot > slot - clear);
            charge.charge = true;
            charge.pinned = true;
            charge.locked = true;
            charge.underHold = false;
            charge.lane = lane;
            lane = Other(lane);
        }
        SortMarks();
    }
    #endregion

    #region 6. Làn
    private const float Forbidden = 1000f;

    // Chọn làn cho cả bài một lượt bằng quy hoạch động: mỗi note có "sở thích" làn (theo tiếng trống, phách, cao độ),
    // còn giữa hai note liền nhau có luật: cùng làn mà quá sát thì cấm, dồn mãi một làn thì bị trừ điểm.
    private void AssignLanes()
    {
        SortMarks();
        var hits = marks.FindAll(m => IsHit(m));
        int n = hits.Count;
        if (n == 0) return;

        ComputePreferences(hits);

        // Luật cứng quanh note giữ: note bấm trong lúc giữ và ngay sau đuôi phải nằm ở làn kia.
        var forbid = new bool[n, 2];
        int release = AfterHoldCells();
        for (int i = 0; i < n; i++)
        {
            Mark m = hits[i];
            if (m.locked && m.lane >= 0) forbid[i, Other(m.lane)] = true;
            if (m.type != BrainNote.Hold) continue;
            for (int j = 0; j < n; j++)
            {
                if (j == i) continue;
                Mark o = hits[j];
                if (o.slot >= m.slot && o.slot < m.EndSlot + release) forbid[j, m.lane] = true;
            }
        }

        const int MaxRun = 8;
        float switchCost = level == 1 ? 0.35f : 0f;
        int streakFree = level == 1 ? 4 : 3;
        double minSame = options.MinSameLaneMs;

        var cost = new float[n, 2, MaxRun + 1];
        var backLane = new int[n, 2, MaxRun + 1];
        var backRun = new int[n, 2, MaxRun + 1];
        for (int i = 0; i < n; i++)
            for (int l = 0; l < 2; l++)
                for (int r = 0; r <= MaxRun; r++) cost[i, l, r] = float.MaxValue;

        for (int l = 0; l < 2; l++) cost[0, l, 1] = Unary(hits[0], l, forbid[0, l]);

        for (int i = 1; i < n; i++)
        {
            double gapMs = (hits[i].slot - hits[i - 1].slot) * cellMs;
            for (int l = 0; l < 2; l++)
            {
                float unary = Unary(hits[i], l, forbid[i, l]);
                for (int pl = 0; pl < 2; pl++)
                {
                    for (int pr = 1; pr <= MaxRun; pr++)
                    {
                        float previous = cost[i - 1, pl, pr];
                        if (previous == float.MaxValue) continue;

                        int run;
                        float step;
                        if (pl == l)
                        {
                            run = Math.Min(MaxRun, pr + 1);
                            step = 0f;
                            if (gapMs < minSame - 0.5) step += Forbidden;                   // sát quá: cú bấm trễ sẽ ăn nhầm note
                            else if (gapMs <= beatMs * 0.6) step += 0.5f;                   // một ngón gõ dồn
                            if (run > streakFree) step += 0.3f * (run - streakFree);
                            if (run >= MaxRun) step += 3f;
                        }
                        else
                        {
                            run = 1;
                            step = switchCost;
                        }

                        float total = previous + unary + step;
                        if (total < cost[i, l, run])
                        {
                            cost[i, l, run] = total;
                            backLane[i, l, run] = pl;
                            backRun[i, l, run] = pr;
                        }
                    }
                }
            }
        }

        int bestLane = 0, bestRun = 1;
        float best = float.MaxValue;
        for (int l = 0; l < 2; l++)
            for (int r = 1; r <= MaxRun; r++)
                if (cost[n - 1, l, r] < best) { best = cost[n - 1, l, r]; bestLane = l; bestRun = r; }

        for (int i = n - 1; i >= 0; i--)
        {
            hits[i].lane = bestLane;
            int pl = backLane[i, bestLane, bestRun], pr = backRun[i, bestLane, bestRun];
            bestLane = pl; bestRun = pr;
        }
    }

    private static float Unary(Mark m, int lane, bool forbidden)
    {
        if (forbidden) return Forbidden;
        return lane == Top ? -m.pref : m.pref;
    }

    // Các "dáng" làn cho bốn phách của một ô nhịp, và thứ tự dùng chúng (mỗi dáng kéo dài hai ô nhịp).
    // Dáng luân phiên dưới - trên (bùm - chát) là nhà, cứ sau mỗi dáng lạ lại quay về nó.
    private static readonly int[][] Motifs =
    {
        new[] { Bottom, Top, Bottom, Top },         // 0: luân phiên
        new[] { Bottom, Bottom, Top, Top },         // 1: từng cặp
        new[] { Bottom, Top, Top, Bottom },         // 2: đối xứng
        new[] { Bottom, Bottom, Bottom, Top },      // 3: ba dưới, một trên
        new[] { Top, Top, Bottom, Bottom },         // 4: cặp ngược
    };
    private static readonly int[] MotifCycle = { 0, 1, 0, 2, 0, 3, 1, 4 };

    private void ComputePreferences(List<Mark> hits)
    {
        // Mức mạnh điển hình của kick, snare, hi-hat trong bài, để so "tiếng này thiên về kick hay snare".
        var kicks = new List<float>(); var snares = new List<float>(); var hats = new List<float>();
        foreach (Mark m in hits)
        {
            if (map.Kick(m.slot) > 0.15f) kicks.Add(map.Kick(m.slot));
            if (map.Snare(m.slot) > 0.15f) snares.Add(map.Snare(m.slot));
            if (map.Hat(m.slot) > 0.15f) hats.Add(map.Hat(m.slot));
        }
        float kickRef = Math.Max(0.3f, Dsp.Percentile(kicks, 0.75f));
        float snareRef = Math.Max(0.3f, Dsp.Percentile(snares, 0.75f));
        float hatRef = Math.Max(0.3f, Dsp.Percentile(hats, 0.75f));

        var drum = new float[hits.Count];
        var hasDrum = new bool[hits.Count];
        for (int i = 0; i < hits.Count; i++)
        {
            Mark m = hits[i];
            int index = grid.BarOf(m.slot) - map.firstBar;
            int cell = grid.CellInBar(m.slot);
            float[] centroid = map.clusterCentroid[map.barCluster[index]];
            // Trộn tiếng của riêng ô này với mẫu chung của nhóm để các ô nhịp giống nhau ra cùng một kiểu làn.
            float k = 0.5f * (map.Kick(m.slot) + centroid[cell]) / kickRef;
            float s = 0.5f * (map.Snare(m.slot) + centroid[Bar + cell]) / snareRef;
            float h = 0.5f * (map.Hat(m.slot) + centroid[2 * Bar + cell]) / hatRef;
            hasDrum[i] = k >= 0.3f || s >= 0.45f;
            drum[i] = Math.Min(1.3f, 0.85f * s + 0.15f * h) - Math.Min(1.3f, k);
        }

        float parityWeight = level == 1 ? 0f : 0.35f;
        float motifWeight = level == 1 ? 0f : 0.6f;
        int start = 0;
        while (start < hits.Count)
        {
            int bar = grid.BarOf(hits[start].slot);
            int end = start;
            while (end + 1 < hits.Count && grid.BarOf(hits[end + 1].slot) == bar) end++;

            // Ô nhịp mà note chỉ rơi đều vào phách: nhịp đã đơn giản thì làn phải có "dáng". Cứ hai ô nhịp đổi một kiểu
            // (luân phiên, từng cặp, đối xứng...), tính từ đầu đoạn, nên đoạn nào lặp lại thì dáng làn cũng lặp lại.
            int[] motif = null;
            if (motifWeight > 0f)
            {
                bool plain = true;
                for (int i = start; i <= end; i++) if (grid.CellInBar(hits[i].slot) % Beat != 0) plain = false;
                BarPlan barPlan = PlanOf(hits[start].slot);
                if (plain && barPlan != null)
                {
                    int unit = Math.Max(0, bar - barPlan.section.firstBar) / 2;
                    motif = Motifs[MotifCycle[unit % MotifCycle.Length]];
                }
            }

            // Trong ô nhịp này, các phách có khác nhau rõ giữa "bùm" và "chát" không?
            float low = float.MaxValue, high = float.MinValue;
            int onBeatDrums = 0;
            for (int i = start; i <= end; i++)
            {
                if (!hasDrum[i] || grid.CellInBar(hits[i].slot) % Beat != 0) continue;
                onBeatDrums++;
                low = Math.Min(low, drum[i]);
                high = Math.Max(high, drum[i]);
            }
            bool contrast = onBeatDrums >= 2 && high - low >= 0.45f;
            float middle = (low + high) * 0.5f;

            for (int i = start; i <= end; i++)
            {
                Mark m = hits[i];
                int cell = grid.CellInBar(m.slot);
                bool onBeat = cell % Beat == 0;
                float parity = onBeat ? ((cell / Beat) % 2 == 0 ? -1f : 1f) : 0f;

                float pitch = map.Pitch(m.slot), center = PitchCenter(m.slot);
                float pitchTerm = pitch > 0f && center > 0f ? Clamp((pitch - center) / 2.5f, -1f, 1f) : 0f;

                if (motif != null && onBeat)
                {
                    m.pref = (motif[(cell / Beat) % motif.Length] == Top ? 1f : -1f) * motifWeight;
                }
                else if (onBeat && hasDrum[i] && contrast)
                {
                    // Kick xuống dưới, snare lên trên.
                    m.pref = Clamp((drum[i] - middle) / 0.4f, -1f, 1f);
                }
                else if (onBeat && hasDrum[i])
                {
                    // Trống đánh đều các phách: hai tay luân phiên (phách 1, 3 dưới; 2, 4 trên), giai điệu lên xuống thì nhích theo.
                    m.pref = parity * parityWeight + pitchTerm * 0.3f;
                }
                else if (hasDrum[i])
                {
                    // Note lệch phách: nghe là kick thì xuống, là snare thì lên.
                    m.pref = Clamp(drum[i] / 0.6f, -1f, 1f) * 0.7f;
                }
                else
                {
                    // Không có trống: đi theo cao độ giai điệu.
                    m.pref = pitchTerm * 0.6f + parity * parityWeight * 0.6f;
                }
            }
            start = end + 1;
        }
    }
    #endregion

    #region 7. Tim
    private void PlaceHearts()
    {
        SortMarks();
        // Chỉ được trượt 5 lần nên tim phải tới đều tay: chừng 13 giây một quả.
        double interval = 13000.0;
        int isolation = CellsFor(300.0);
        double due = options.firstNoteMs + 12000.0;
        double last = TimeOf(lastSlot);

        while (due < last - 3000.0)
        {
            // Đổi một note thường gần mốc này thành tim: nó vẫn rơi đúng một tiếng nhạc nên bấm vẫn "vào nhịp".
            Mark best = null;
            double bestScore = double.MaxValue;
            foreach (Mark m in marks)
            {
                if (m.type != BrainNote.Normal || m.underHold || m.pinned || m.synco) continue;
                double distance = Math.Abs(TimeOf(m.slot) - due);
                if (distance > 5000.0) continue;
                if (grid.CellInBar(m.slot) % Beat != 0) continue;
                // Tim cần đứng riêng trong làn của nó, nếu không cú bấm cho note bên cạnh có thể "ăn" nhầm.
                if (AnyTap(m.slot - isolation, m.slot + isolation, m.lane, m)) continue;
                if (AnyBody(m.slot - isolation, m.slot + isolation, m.lane)) continue;
                if (AnyTap(m.slot, m.slot, Other(m.lane), m)) continue;

                double score = distance / 1000.0 + m.evidence * 2.0 + (grid.CellInBar(m.slot) == 0 ? 1.5 : 0.0);
                if (score < bestScore) { bestScore = score; best = m; }
            }

            if (best != null)
            {
                best.type = BrainNote.Heart;
                best.locked = true;
                due = TimeOf(best.slot) + interval;
            }
            else due += 4000.0;
        }
    }
    #endregion

    #region 8. Note đôi
    private void PlaceDoubles()
    {
        if (!allowDoubles) return;
        SortMarks();
        int lastDouble = int.MinValue / 2;
        int same = CellsFor(options.MinSameLaneMs);
        var normals = marks.FindAll(m => m.type == BrainNote.Normal);

        foreach (Mark m in normals)
        {
            if (m.charge || m.underHold || m.synco) continue;
            BarPlan plan = PlanOf(m.slot);
            if (plan == null || plan.warmup) continue;
            int cell = grid.CellInBar(m.slot);

            bool isFinal = hasBoss && m.slot == finalSlot;
            if (!isFinal)
            {
                if (plan.tier < 2 || cell != 0) continue;
                bool isDrop = dropSlots.Contains(m.slot);
                int barInSection = plan.bar - plan.section.firstBar;
                // Phách đầu của đoạn mới, và phách đầu mỗi câu 8 ô nhịp nếu ở đó có cú đánh thật mạnh.
                bool accent = barInSection % 8 == 0 && m.evidence >= 0.95f && map.Kick(m.slot) >= 0.5f;
                if (!isDrop && !accent) continue;
                if (m.slot - lastDouble < 4 * Bar && !isDrop) continue;
            }

            // Tay cần rảnh trước và sau: không có note nào trong vòng một phách trước, nửa phách sau,
            // và làn kia không có note nào sát tới mức bấm nhầm.
            if (AnyTap(m.slot - Beat + 1, m.slot - 1) || AnyTap(m.slot + 1, m.slot + Half - 1)) continue;
            if (AnyTap(m.slot - same + 1, m.slot + same - 1, Other(m.lane))) continue;
            if (AnyBody(m.slot - Half, m.slot + AfterHoldCells())) continue;

            marks.Add(new Mark { slot = m.slot, lane = Other(m.lane), evidence = m.evidence, locked = true, pinned = m.pinned });
            m.locked = true;
            lastDouble = m.slot;
        }
        SortMarks();
    }
    #endregion

    #region 9. Gai
    // Bốn thế đặt gai, thế nào cũng né được chắc chắn nếu chơi đúng:
    //   A. gai lăn dưới đất trong lúc đang giữ note trên: cứ giữ là bay qua;
    //   B. gai dưới đất ngay sau một note trên: đánh trúng note là đã nhảy qua nó;
    //   C. gai bay trên đầu đúng lúc đánh một note dưới đất: đừng nhảy là qua;
    //   D. gai đứng một mình dưới đất ở một phách trống: chủ động bấm nhảy qua (có nốt thưởng treo phía trên).
    private void PlaceSpikes()
    {
        SortMarks();
        double minTime = options.firstNoteMs + 9000.0;
        int spacing = CellsFor(easy ? 13000.0 : 9500.0);
        int lastSpike = int.MinValue / 2;
        int events = 0, jumps = 0;
        // Gai phải chủ động nhảy qua là thứ duy nhất có thể làm mất máu oan, nên dùng dè: chừng nửa phút một cái.
        int maxJumps = Math.Max(1, (int)Math.Round(map.audio.lengthMs / 32000.0));
        int afterMasher = CellsFor(1500.0), beforeMasher = CellsFor(600.0);

        int afterTop = Half;
        double afterTopMs = afterTop * cellMs;
        bool afterTopSafe = afterTopMs >= options.greatWindowMs && afterTopMs <= options.airTimeMs - options.greatWindowMs - 10;

        int before = CellsFor(Math.Max(beatMs, 340.0)), after = CellsFor(Math.Max(beatMs, 320.0));
        int from = Math.Max(firstSlot, grid.SlotIndex(minTime));

        for (int slot = from; slot <= lastSlot; slot++)
        {
            if (slot - lastSpike < spacing) continue;
            BarPlan plan = PlanOf(slot);
            if (plan == null || !plan.playable || plan.warmup) continue;
            if (NearCharge(slot) || (hasBoss && Math.Abs(slot - finalSlot) <= Bar)) continue;
            // Lúc boss vừa vào và ra đòn đầu tiên: để người chơi nhìn boss, chưa thả gai.
            if (hasBoss && slot >= grid.SlotIndex(bossStartMs - options.bossEnterMs - 700.0) && slot < bossFirstSlot + Bar) continue;
            // Quanh quái to tay còn đang đập loạn hai phím, chưa biết đang ở trên không hay dưới đất.
            bool nearMasher = false;
            foreach (Mark m in marks)
            {
                if (m.type != BrainNote.Masher) continue;
                if (slot >= m.slot - beforeMasher && slot <= m.EndSlot + afterMasher) nearMasher = true;
            }
            if (nearMasher) continue;

            bool placed = false;
            // Xoay vòng thứ tự ưu tiên để mỗi lần gặp gai là một thế khác.
            for (int attempt = 0; attempt < 4 && !placed; attempt++)
            {
                int pattern = (events + attempt) % 4;
                Mark tap = TapAt(slot);

                if (pattern == 0 && jumps < maxJumps && grid.CellInBar(slot) % Beat == 0)
                {
                    // D: phách trống, hai bên cách note ít nhất một phách.
                    if (tap != null || IsBlocked(slot)) continue;
                    if (easy && plan.tier >= 2 && grid.CellInBar(slot) % (2 * Beat) != 0) continue;
                    if (AnyTap(slot - before + 1, slot + after - 1) || AnyBody(slot - before, slot + after)) continue;
                    if (AnyOfType(BrainNote.Obstacle, slot - Bar, slot + Bar)) continue;
                    // Phải nằm giữa hai note (không bỏ gai trơ trọi trong khoảng lặng dài, nơi người chơi đang lơi tay).
                    if (!AnyTap(slot - 2 * Bar, slot - 1) || !AnyTap(slot + 1, slot + 2 * Bar)) continue;
                    if (map.Presence(slot) < 0.12f) continue;
                    marks.Add(new Mark { slot = slot, lane = Bottom, type = BrainNote.Obstacle, locked = true });
                    jumps++;
                    placed = true;
                }
                else if (pattern == 1 && tap != null && tap.type == BrainNote.Hold && tap.lane == Top && tap.cells >= 2 * Beat)
                {
                    // A: tối đa ba gai lăn dưới chân, mỗi phách một gai.
                    int count = 0;
                    for (int k = tap.slot + Beat; k <= tap.EndSlot - Half && count < 3; k += Beat)
                    {
                        if (AnyTap(k - Half, k + Half, Bottom)) continue;
                        marks.Add(new Mark { slot = k, lane = Bottom, type = BrainNote.Obstacle, locked = true });
                        count++;
                    }
                    placed = count > 0;
                }
                else if (pattern == 2 && tap != null && tap.type == BrainNote.Normal && tap.lane == Top && afterTopSafe && !tap.underHold && !tap.charge)
                {
                    // B.
                    int spike = slot + afterTop;
                    int clearBefore = CellsFor(options.airTimeMs + options.greatWindowMs), clearAfter = CellsFor(options.MinSameLaneMs);
                    if (IsBlocked(spike)) continue;
                    if (AnyTap(spike - clearBefore, spike + clearAfter, Bottom) || AnyBody(spike - clearBefore, spike + clearAfter, Bottom)) continue;
                    if (AnyTap(slot + 1, spike + CellsFor(options.earlyMissWindowMs + 20.0), Top) || AnyTap(slot - Half, slot - 1)) continue;
                    if (AnyBody(slot - Half, spike + Half, Top)) continue;
                    marks.Add(new Mark { slot = spike, lane = Bottom, type = BrainNote.Obstacle, locked = true });
                    placed = true;
                }
                else if (pattern == 3 && tap != null && tap.type == BrainNote.Normal && tap.lane == Bottom && !tap.underHold && !tap.charge)
                {
                    // C.
                    int clearBefore = CellsFor(options.airTimeMs + options.greatWindowMs + 10.0), clearAfter = CellsFor(options.greatWindowMs + 30.0);
                    if (AnyTap(slot - clearBefore, slot + clearAfter, Top) || AnyBody(slot - clearBefore, slot + clearAfter, Top)) continue;
                    if (AnyOfType(BrainNote.Obstacle, slot - Bar, slot + Bar)) continue;
                    marks.Add(new Mark { slot = slot, lane = Top, type = BrainNote.Obstacle, locked = true });
                    placed = true;
                }
            }

            if (placed) { lastSpike = slot; events++; }
        }
        SortMarks();
    }

    private bool NearCharge(int slot)
    {
        foreach (int c in chargeSlots) if (Math.Abs(c - slot) <= Bar) return true;
        return false;
    }
    #endregion

    #region 10. Nốt nhạc thưởng
    private const int MaxPickupsPerGap = 4;

    private void PlacePickups()
    {
        SortMarks();
        var pickups = new List<Mark>();
        // Nhịp quá nhanh thì rải thưa gấp đôi cho dễ nhìn.
        int step = beatMs < 320.0 ? 2 * Beat : Beat;

        // Bay lượn: dọc theo note giữ ở làn trên, nhặt được hết miễn là còn giữ.
        foreach (Mark m in marks)
        {
            if (m.type != BrainNote.Hold || m.lane != Top) continue;
            for (int k = m.slot + Beat; k <= m.EndSlot - Half; k += Beat) pickups.Add(new Mark { slot = k, lane = Top, type = BrainNote.Pickup });
        }

        // Vòng cung: ngay trên mỗi gai dưới đất mà người chơi phải nhảy qua, nhảy là nhặt luôn.
        foreach (Mark m in marks)
        {
            if (m.type != BrainNote.Obstacle || m.lane != Bottom) continue;
            if (AnyBody(m.slot, m.slot, Top)) continue;   // đã có dải nốt của note giữ
            pickups.Add(new Mark { slot = m.slot, lane = Top, type = BrainNote.Pickup });
        }

        // Phách trống: giữa hai note cách nhau từ hai phách trở lên, mỗi phách trống một nốt thưởng, để chỗ nghỉ tay
        // vẫn có cái mà nhặt. Phần lớn nằm dưới đất (chạy qua là nhặt); cứ ba khoảng thì một khoảng treo trên cao,
        // muốn ăn phải bấm nhảy đúng phách - như một note không bắt buộc. Chỉ treo ở chỗ nhảy lên không vướng gì.
        var busy = new List<int[]>();
        foreach (Mark m in marks)
        {
            if (m.type == BrainNote.Pickup) continue;
            busy.Add(new[] { m.slot, m.type == BrainNote.Hold || m.type == BrainNote.Masher ? m.EndSlot : m.slot });
        }
        busy.Sort((a, b) => a[0].CompareTo(b[0]));

        int busyUntil = int.MinValue, gapIndex = 0;
        var gap = new List<int>();
        foreach (int[] range in busy)
        {
            if (busyUntil != int.MinValue && range[0] - busyUntil >= 2 * step)
            {
                gap.Clear();
                int from = busyUntil + step, to = range[0] - step;
                from += Dsp.Mod(-grid.CellInBar(from), Beat);   // bắt đầu đúng phách
                for (int k = from; k <= to && gap.Count < MaxPickupsPerGap; k += step)
                {
                    if (k < firstSlot || k > lastSlot) continue;
                    if (map.Loud(k) - map.loudRef < -30f) continue;                     // chỗ im hẳn thì thôi
                    if (hasBoss && TimeOf(k) > bossStartMs - options.bossEnterMs - 2200 && k < bossFirstSlot) continue;   // lúc boss bay vào
                    if (hasBoss && k > finalSlot && k <= finalSlot + Bar) continue;                                         // lúc boss rơi
                    bool nearCharge = false;
                    foreach (int c in chargeSlots) if (k >= c - 2 * Beat && k <= c + Beat) nearCharge = true;             // đòn lao tới đứng một mình
                    if (nearCharge) continue;
                    gap.Add(k);
                }

                if (gap.Count > 0)
                {
                    bool high = gapIndex % 3 == 2;
                    foreach (int k in gap) if (high && !SafeToJumpAt(k)) high = false;
                    foreach (int k in gap) pickups.Add(new Mark { slot = k, lane = high ? Top : Bottom, type = BrainNote.Pickup, lure = high });
                    gapIndex++;
                }
            }
            if (range[1] > busyUntil) busyUntil = range[1];
        }

        int aloft = 0;
        foreach (Mark p in pickups) if (p.lane == Top) aloft++;
        log.AppendFormat("nốt thưởng: {0} dưới đất, {1} trên cao (trong đó {2} cái phải bấm nhảy mới nhặt được)\n", pickups.Count - aloft, aloft, pickups.FindAll(p => p.lure).Count);
        marks.AddRange(pickups);
        SortMarks();
    }

    // Bấm nhảy ở ô này (để nhặt nốt treo trên cao) có an toàn không: không sát một note làn trên nào (cú nhảy sẽ bị tính
    // là đánh hụt note đó), và không có gai bay trên đầu trong lúc còn lơ lửng.
    private bool SafeToJumpAt(int slot)
    {
        BarPlan plan = PlanOf(slot);
        if (plan == null || plan.warmup) return false;
        if (AnyTap(slot - CellsFor(260.0), slot + CellsFor(400.0), Top)) return false;
        if (AnyBody(slot - Half, slot + CellsFor(400.0), Top)) return false;
        // Người chơi có thể nhảy sớm tới gần nửa giây mà vẫn nhặt được, nên gai trên đầu trước đó cũng phải tính.
        if (AnyOfType(BrainNote.Obstacle, slot - CellsFor(options.airTimeMs + options.pickupWindowMs + 120.0), slot + CellsFor(options.airTimeMs + 220.0), Top)) return false;
        return true;
    }
    #endregion

    #region 11. Chơi thử và gỡ chỗ oan
    private List<BrainNote> BuildNotes()
    {
        SortMarks();
        var notes = new List<BrainNote>();
        foreach (Mark m in marks)
        {
            if (m.lane < 0) m.lane = Bottom;
            var note = new BrainNote { timeMs = TimeOf(m.slot), lane = m.lane, type = m.type };
            if (m.type == BrainNote.Hold || m.type == BrainNote.Masher) note.holdMs = TimeOf(m.EndSlot) - note.timeMs;
            notes.Add(note);
        }
        return notes;
    }

    // Cho người chơi máy chơi thử đủ kiểu lệch nhịp. Còn chỗ nào mất note oan hay đụng gai thì gỡ đúng thứ gây ra nó
    // rồi thử lại, tới khi sạch.
    private void Repair()
    {
        int removed = 0, lowered = 0;
        for (int round = 0; round < 80; round++)
        {
            List<BrainNote> notes = BuildNotes();
            ChartCheck.Issue issue = null;
            foreach (ChartCheck.Outcome outcome in ChartCheck.RunAll(notes, options))
            {
                foreach (ChartCheck.Issue i in outcome.issues)
                {
                    if (issue == null || i.timeMs < issue.timeMs) issue = i;
                }
            }
            if (issue == null) break;

            int slot = grid.SlotIndex(issue.timeMs);
            Mark victim = null;
            if (issue.fromCollect)
            {
                // Chỉ hỏng khi nhảy lên nhặt nốt thưởng: hạ nốt treo gần đó xuống đất là xong.
                Mark lure = null;
                foreach (Mark m in marks)
                {
                    if (!m.lure || m.lane != Top) continue;
                    if (m.slot < slot - CellsFor(700.0) || m.slot > slot + CellsFor(300.0)) continue;
                    if (lure == null || Math.Abs(m.slot - slot) < Math.Abs(lure.slot - slot)) lure = m;
                }
                if (lure != null)
                {
                    lure.lane = Bottom;
                    lure.lure = false;
                    lowered++;
                    continue;
                }
            }
            if (issue.kind == ChartCheck.IssueHurt)
            {
                foreach (Mark m in marks) if (m.type == BrainNote.Obstacle && m.slot == slot && m.lane == issue.lane) victim = m;
            }
            else
            {
                // Gai gần đó bắt người chơi nhảy / đáp sai lúc?
                int near = CellsFor(450.0);
                foreach (Mark m in marks) if (m.type == BrainNote.Obstacle && Math.Abs(m.slot - slot) <= near) victim = m;
                if (victim == null)
                {
                    // Hai note cùng làn quá sát: bỏ note yếu hơn.
                    int same = CellsFor(options.MinSameLaneMs);
                    Mark self = null, neighbour = null;
                    foreach (Mark m in marks)
                    {
                        if (!IsTap(m) || m.lane != issue.lane) continue;
                        if (m.slot == slot) self = m;
                        else if (Math.Abs(m.slot - slot) < same + 1 && (neighbour == null || Math.Abs(m.slot - slot) < Math.Abs(neighbour.slot - slot))) neighbour = m;
                    }
                    if (neighbour != null && self != null) victim = Weaker(self, neighbour);
                    else victim = self != null && !self.pinned ? self : neighbour;
                }
            }
            if (victim == null || (victim.pinned && victim.type != BrainNote.Obstacle)) break;

            marks.Remove(victim);
            // Nốt thưởng treo trên gai đi theo gai.
            if (victim.type == BrainNote.Obstacle) marks.RemoveAll(m => m.type == BrainNote.Pickup && m.slot == victim.slot && m.lane != victim.lane);
            removed++;
        }
        if (removed > 0) log.AppendFormat("chơi thử: gỡ {0} chỗ dễ mất oan\n", removed);
        if (lowered > 0) log.AppendFormat("chơi thử: hạ {0} nốt thưởng treo xuống đất\n", lowered);
    }

    private static Mark Weaker(Mark a, Mark b)
    {
        if (a.pinned != b.pinned) return a.pinned ? b : a;
        if ((a.type == BrainNote.Hold) != (b.type == BrainNote.Hold)) return a.type == BrainNote.Hold ? b : a;
        return a.evidence <= b.evidence ? a : b;
    }
    #endregion

    #region Kết quả
    private ChartResult Finish()
    {
        var result = new ChartResult { bpm = grid.bpm, notes = BuildNotes() };

        if (hasBoss)
        {
            // Boss gục ngay sau cú chốt.
            result.bossStartMs = bossStartMs;
            result.bossEndMs = Math.Min(map.audio.lengthMs - 100, TimeOf(finalSlot) + options.greatWindowMs + 20);
            foreach (Mark m in marks) if (m.charge && m.type == BrainNote.Normal && !result.chargeMs.Contains(TimeOf(m.slot))) result.chargeMs.Add(TimeOf(m.slot));
        }

        foreach (BarPlan plan in plans)
        {
            if (plan == null) continue;
            result.barInfo[plan.bar] = plan.playable
                ? string.Format("t{0} n{1}{2} i{3:0.00}{4}", plan.tier, plan.budget, plan.allowHalf ? "h" : "", plan.intensity, plan.warmup ? " w" : "")
                : "-";
        }

        result.report = log.ToString();
        return result;
    }
    #endregion
}
