using System;
using System.Collections.Generic;
using System.Text;

// Kiểm tra một chart bằng cách cho "người chơi máy" chơi thử theo đúng luật phán định của game
// (PlayerController.TryHitNote, Note.JudgeIfPassed...). Người chơi máy bấm mọi note, mỗi lượt lệch nhịp một kiểu
// (sớm, trễ, lúc sớm lúc trễ). Chart công bằng thì dù lệch kiểu nào, miễn còn trong cửa sổ Great,
// cũng không được mất note oan hay đụng gai.
public static class ChartCheck
{
    public const int IssueMiss = 0, IssueRelease = 1, IssueHurt = 2, IssueMasher = 3;

    public class Issue
    {
        public int timeMs, lane, kind;
        public bool fromCollect;    // chỉ xảy ra khi người chơi nhảy lên nhặt nốt thưởng treo trên cao
    }

    public class Outcome
    {
        public string name;
        public int perfect, great, miss, hurt;
        public int pickups, pickupTotal, hearts, heartTotal, mashes;
        public bool collect;
        public List<string> problems = new List<string>();
        public List<Issue> issues = new List<Issue>();

        public void Add(int kind, BrainNote note, string text)
        {
            issues.Add(new Issue { timeMs = note.timeMs, lane = note.lane, kind = kind, fromCollect = collect });
            problems.Add(string.Format("{0}: {1}", note.timeMs, text));
        }
    }

    // Một lần bấm phím của người chơi máy: bấm làn nào, lúc nào, giữ tới lúc nào.
    public class Press
    {
        public int time, lane, release;
    }

    private class State
    {
        public BrainNote note;
        public bool judged, holding;
        public int mashCount;
    }

    private const int Top = BrainNote.Top, Bottom = BrainNote.Bottom;

    public static List<Outcome> RunAll(List<BrainNote> notes, ChartOptions options)
    {
        var results = new List<Outcome>();
        results.Add(Run(notes, options, "đúng nhịp", i => 0, 0, 150, false));
        results.Add(Run(notes, options, "trễ 100", i => 100, 0, 150, false));
        results.Add(Run(notes, options, "sớm 100", i => -100, 0, 150, false));
        results.Add(Run(notes, options, "trễ 55", i => 55, 0, 100, false));
        results.Add(Run(notes, options, "sớm 55", i => -55, 0, 220, false));
        results.Add(Run(notes, options, "sớm trễ xen kẽ", i => i % 2 == 0 ? 100 : -100, 0, 150, false));
        var random = new Random(12345);
        var jitter = new int[notes.Count];
        for (int i = 0; i < jitter.Length; i++) jitter[i] = random.Next(-100, 101);
        results.Add(Run(notes, options, "lệch ngẫu nhiên", i => jitter[i], 0, 150, false));
        results.Add(Run(notes, options, "đập quá tay", i => 0, 220, 150, false));
        results.Add(Run(notes, options, "đập quá tay, bấm sớm", i => -100, 220, 150, false));
        results.Add(Run(notes, options, "thấy gai là nhảy", i => jitter[i] / 2, 0, 130, true));
        // Nhảy qua gai như đánh một note: bấm đúng lúc gai tới, trễ tay một chút; và kiểu ngược lại, nhảy thật sớm.
        results.Add(Run(notes, options, "nhảy sát nút", i => 55, 0, -55, false));
        results.Add(Run(notes, options, "nhảy sớm", i => -55, 0, 280, false));
        // Tham nốt thưởng: thấy nốt treo trên cao là bấm nhảy lên nhặt, lúc sớm tay lúc trễ tay.
        results.Add(Run(notes, options, "nhặt nốt trên cao", i => 0, 0, 150, false, 60));
        results.Add(Run(notes, options, "nhặt nốt trên cao, trễ", i => 55, 0, 100, false, -80));
        results.Add(Run(notes, options, "nhặt nốt trên cao, sớm", i => -55, 0, 220, false, 200));
        return results;
    }

    public const int NoCollect = int.MinValue;

    // collectLeadMs: người chơi máy bấm nhảy sớm chừng này trước mỗi nốt thưởng treo trên cao (NoCollect = không nhặt).
    public static Outcome Run(List<BrainNote> source, ChartOptions options, string name, Func<int, int> offset, int mashOverrunMs, int jumpLeadMs, bool alwaysJump, int collectLeadMs = NoCollect)
    {
        var outcome = new Outcome { name = name, collect = collectLeadMs != NoCollect };
        var notes = new List<BrainNote>(source);
        notes.Sort((a, b) => a.timeMs.CompareTo(b.timeMs));

        List<Press> presses = Plan(notes, options, offset, mashOverrunMs, jumpLeadMs, alwaysJump, collectLeadMs);

        var states = new State[notes.Count];
        for (int i = 0; i < notes.Count; i++)
        {
            states[i] = new State { note = notes[i] };
            if (notes[i].type == BrainNote.Pickup) outcome.pickupTotal++;
            if (notes[i].type == BrainNote.Heart) outcome.heartTotal++;
        }

        int endTime = 0;
        foreach (BrainNote n in notes) if (n.EndMs + 1000 > endTime) endTime = n.EndMs + 1000;

        int lastTopPress = int.MinValue / 2;
        bool airCancelled = false;
        var keyDownUntil = new int[2] { int.MinValue, int.MinValue };
        var held = new State[2];
        int nextPress = 0, firstActive = 0;
        const int Step = 4;

        for (int now = 0; now <= endTime; now += Step)
        {
            // Bấm phím.
            while (nextPress < presses.Count && presses[nextPress].time <= now)
            {
                Press p = presses[nextPress++];
                keyDownUntil[p.lane] = Math.Max(keyDownUntil[p.lane], p.release);
                if (p.lane == Top) { lastTopPress = now; airCancelled = false; }
                else airCancelled = true;
                TryHit(states, firstActive, p.lane, now, options, outcome, held);
            }

            // Nhả phím trong lúc đang giữ note.
            for (int lane = 0; lane < 2; lane++)
            {
                State h = held[lane];
                if (h == null || !h.holding) { held[lane] = null; continue; }
                if (keyDownUntil[lane] >= now) continue;
                h.holding = false; h.judged = true;
                if (now >= h.note.EndMs - options.greatWindowMs) outcome.perfect++;
                else { outcome.miss++; outcome.Add(IssueRelease, h.note, "nhả note giữ sớm"); }
                held[lane] = null;
            }

            bool heldTop = held[Top] != null && held[Top].holding;
            bool airborne = heldTop || (!airCancelled && (keyDownUntil[Top] >= now || now - lastTopPress <= options.airTimeMs));
            int playerLane = airborne ? Top : Bottom;

            // Từng note tự phán định khi tới lượt.
            while (firstActive < states.Length && states[firstActive].judged && states[firstActive].note.EndMs < now - 3000) firstActive++;
            for (int i = firstActive; i < states.Length; i++)
            {
                State s = states[i];
                BrainNote n = s.note;
                if (n.timeMs > now + 200) break;
                if (s.judged) continue;

                switch (n.type)
                {
                    case BrainNote.Obstacle:
                        if (now >= n.timeMs)
                        {
                            // Gai tới nơi: không đứng trong làn của nó là qua. Còn đứng đó thì có thêm một nhịp ngắn để kịp đổi làn.
                            if (playerLane != n.lane) s.judged = true;
                            else if (now >= n.timeMs + options.obstacleGraceMs)
                            {
                                s.judged = true;
                                outcome.hurt++;
                                outcome.Add(IssueHurt, n, "đụng gai làn " + (n.lane == Top ? "trên" : "dưới"));
                            }
                        }
                        break;
                    case BrainNote.Pickup:
                        if (now >= n.timeMs - options.pickupWindowMs)
                        {
                            if (playerLane == n.lane) { s.judged = true; outcome.pickups++; }
                            else if (now > n.timeMs + options.pickupWindowMs) s.judged = true;
                        }
                        break;
                    case BrainNote.Heart:
                        if (now > n.timeMs + options.greatWindowMs) s.judged = true;
                        break;
                    case BrainNote.Masher:
                        if (now >= n.EndMs)
                        {
                            s.judged = true;
                            if (s.mashCount > 0) outcome.perfect++;
                            else { outcome.miss++; outcome.Add(IssueMasher, n, "không đập được quái to"); }
                        }
                        break;
                    default:
                        if (s.holding)
                        {
                            if (now >= n.EndMs) { s.holding = false; s.judged = true; outcome.perfect++; }
                        }
                        else if (now > n.timeMs + options.greatWindowMs)
                        {
                            s.judged = true; outcome.miss++;
                            outcome.Add(IssueMiss, n, "note làn " + (n.lane == Top ? "trên" : "dưới") + " trôi qua");
                        }
                        break;
                }
            }
        }
        return outcome;
    }

    // Kế hoạch bấm của người chơi máy cho cả bài. notes phải xếp sẵn theo thời gian; offset(i) là độ lệch tay
    // (ms, dương = trễ) ở note thứ i. Dùng chung cho bản chơi thử trên giấy ở trên và bản chơi thử trong game (ChartRobot).
    public static List<Press> Plan(List<BrainNote> notes, ChartOptions options, Func<int, int> offset, int mashOverrunMs, int jumpLeadMs, bool alwaysJump, int collectLeadMs = NoCollect)
    {
        var presses = new List<Press>();
        for (int i = 0; i < notes.Count; i++)
        {
            BrainNote n = notes[i];
            switch (n.type)
            {
                case BrainNote.Normal:
                case BrainNote.Heart:
                    presses.Add(new Press { time = n.timeMs + offset(i), lane = n.lane, release = n.timeMs + offset(i) + 50 });
                    break;
                case BrainNote.Hold:
                    presses.Add(new Press { time = n.timeMs + offset(i), lane = n.lane, release = n.EndMs + 30 });
                    break;
                case BrainNote.Masher:
                    int lane = Bottom;
                    for (int t = n.timeMs - 60; t <= n.EndMs + mashOverrunMs; t += 85)
                    {
                        presses.Add(new Press { time = t, lane = lane, release = t + 40 });
                        lane = lane == Top ? Bottom : Top;
                    }
                    break;
                case BrainNote.Obstacle:
                    if (n.lane != Bottom) break;
                    // Gai dưới đất: nếu chưa chắc đang ở trên không lúc nó tới thì chủ động nhảy.
                    bool underHold = false, afterTap = false;
                    for (int j = 0; j < notes.Count; j++)
                    {
                        BrainNote o = notes[j];
                        if (o.lane != Top) continue;
                        if (o.type == BrainNote.Hold && n.timeMs >= o.timeMs + options.greatWindowMs && n.timeMs <= o.EndMs) underHold = true;
                        int gap = n.timeMs - o.timeMs;
                        if ((o.type == BrainNote.Normal || o.type == BrainNote.Heart || o.type == BrainNote.Hold) && gap >= options.greatWindowMs - 5 && gap <= options.airTimeMs - options.greatWindowMs + 5) afterTap = true;
                    }
                    if (underHold) break;       // đang giữ phím trên, không bấm thêm được
                    if (!afterTap) presses.Add(new Press { time = n.timeMs - jumpLeadMs, lane = Top, release = n.timeMs - jumpLeadMs + 50 });
                    // Người chơi cẩn thận: vừa đánh note trên xong vẫn bấm nhảy thêm một cái cho chắc.
                    else if (alwaysJump) presses.Add(new Press { time = n.timeMs - 60, lane = Top, release = n.timeMs - 10 });
                    break;
                case BrainNote.Pickup:
                    if (collectLeadMs == NoCollect || n.lane != Top) break;
                    // Nốt thưởng treo trên cao: bấm nhảy lên nhặt, trừ khi đang bay sẵn theo note giữ
                    // hoặc ngay dưới nó là gai (lúc đó đã có cú nhảy qua gai rồi).
                    bool flying = false;
                    for (int j = 0; j < notes.Count; j++)
                    {
                        BrainNote o = notes[j];
                        if (o.type == BrainNote.Hold && o.lane == Top && n.timeMs >= o.timeMs && n.timeMs <= o.EndMs) flying = true;
                        if (o.type == BrainNote.Obstacle && o.lane == Bottom && o.timeMs == n.timeMs) flying = true;
                    }
                    if (!flying) presses.Add(new Press { time = n.timeMs - collectLeadMs, lane = Top, release = n.timeMs - collectLeadMs + 50 });
                    break;
            }
        }
        presses.Sort((a, b) => a.time != b.time ? a.time.CompareTo(b.time) : a.lane.CompareTo(b.lane));
        return presses;
    }

    private static void TryHit(State[] states, int firstActive, int lane, int now, ChartOptions options, Outcome outcome, State[] held)
    {
        // Quái to đang đứng trước mặt: phím nào cũng là một cú đập.
        for (int i = firstActive; i < states.Length; i++)
        {
            State s = states[i];
            if (s.note.timeMs > now + 2000) break;
            if (s.note.type != BrainNote.Masher || s.judged) continue;
            if (now >= s.note.timeMs - options.greatWindowMs && now <= s.note.EndMs) { s.mashCount++; outcome.mashes++; return; }
        }

        State closest = null;
        int minDifference = int.MaxValue;
        for (int i = firstActive; i < states.Length; i++)
        {
            State s = states[i];
            BrainNote n = s.note;
            if (n.timeMs > now + 2000) break;
            if (n.lane != lane || s.judged || s.holding) continue;
            if (n.type == BrainNote.Obstacle || n.type == BrainNote.Masher || n.type == BrainNote.Pickup) continue;
            int difference = Math.Abs(n.timeMs - now);
            if (difference < minDifference) { minDifference = difference; closest = s; }
        }
        if (closest == null) return;

        if (closest.note.type == BrainNote.Heart)
        {
            if (minDifference <= options.greatWindowMs) { closest.judged = true; outcome.hearts++; }
            return;
        }

        if (minDifference <= options.greatWindowMs)
        {
            if (minDifference <= 60) outcome.perfect++; else outcome.great++;
            if (closest.note.type == BrainNote.Hold && closest.note.holdMs > 0) { closest.holding = true; held[lane] = closest; }
            else closest.judged = true;
        }
        else if (minDifference <= options.earlyMissWindowMs)
        {
            closest.judged = true;
            outcome.miss++;
            outcome.Add(IssueMiss, closest.note, string.Format("bấm lúc {0} làm mất note làn {1}", now, lane == Top ? "trên" : "dưới"));
        }
    }

    // Lặp lại đúng cách game quyết định note nào do boss bắn ra và note nào thành đòn lao tới
    // (FMOD_Spawner.SpawnNote + BossController.CanFire / TryClaimCharge). notes phải xếp sẵn theo thời gian.
    // chargeMs: danh sách đòn lao tới do chart chỉ định; để trống thì boss tự chọn theo nhịp 6.5 giây.
    public static void SimulateBoss(List<BrainNote> notes, int bossStartMs, int bossEndMs, List<int> chargeMs, ChartOptions options, out bool[] fired, out bool[] charge)
    {
        fired = new bool[notes.Count];
        charge = new bool[notes.Count];
        if (bossEndMs <= bossStartMs) return;

        bool explicitCharges = chargeMs != null && chargeMs.Count > 0;
        int blockFrom = int.MaxValue, blockTo = int.MinValue, lastCharge = -1000000;
        for (int i = 0; i < notes.Count; i++)
        {
            BrainNote n = notes[i];
            if (n.type == BrainNote.Masher) continue;
            int launch = n.timeMs - options.bossTravelMs;
            if (launch < bossStartMs || n.timeMs > bossEndMs) continue;
            if (launch >= blockFrom && launch <= blockTo) continue;
            fired[i] = true;

            if (n.type != BrainNote.Normal) continue;
            if (explicitCharges)
            {
                if (!chargeMs.Contains(n.timeMs)) continue;
            }
            else
            {
                if (n.timeMs < bossStartMs + options.bossChargeFirstMs || n.timeMs > bossEndMs - options.bossChargeLastMs) continue;
                if (n.timeMs - lastCharge < options.bossChargeSpacingMs) continue;
            }
            lastCharge = n.timeMs;
            charge[i] = true;
            blockFrom = launch - options.bossChargeWindupMs;
            blockTo = n.timeMs + options.bossChargeRecoverMs;
        }
    }

    // Những con số để người làm chart nhìn nhanh: bao nhiêu note mỗi loại, dày cỡ nào, cân làn ra sao.
    public static string Describe(List<BrainNote> notes, int lengthMs)
    {
        var count = new int[6];
        int top = 0, taps = 0, fastest = int.MaxValue, fastestSame = int.MaxValue;
        var times = new List<int>();
        var lastInLane = new int[2] { int.MinValue / 2, int.MinValue / 2 };
        var sorted = new List<BrainNote>(notes);
        sorted.Sort((a, b) => a.timeMs.CompareTo(b.timeMs));
        foreach (BrainNote n in sorted)
        {
            count[n.type]++;
            if (n.type == BrainNote.Normal || n.type == BrainNote.Hold || n.type == BrainNote.Heart)
            {
                int sameGap = n.timeMs - lastInLane[n.lane];
                if (sameGap > 0 && sameGap < fastestSame) fastestSame = sameGap;
                lastInLane[n.lane] = n.type == BrainNote.Hold ? n.EndMs : n.timeMs;
            }
            if (n.type == BrainNote.Normal || n.type == BrainNote.Hold)
            {
                taps++;
                if (n.lane == Top) top++;
                times.Add(n.timeMs);
            }
        }
        for (int i = 1; i < times.Count; i++)
        {
            int gap = times[i] - times[i - 1];
            if (gap > 0 && gap < fastest) fastest = gap;
        }

        var sb = new StringBuilder();
        sb.AppendFormat("{0} note: {1} thường, {2} giữ, {3} gai, {4} tim, {5} quái to, {6} nốt thưởng; ", notes.Count, count[0], count[1], count[2], count[3], count[4], count[5]);
        sb.AppendFormat("làn trên {0:0}%, hai note sát nhất {1} ms (cùng làn {2} ms), trung bình {3:0.00} note/giây\n",
            taps > 0 ? top * 100.0 / taps : 0, fastest == int.MaxValue ? 0 : fastest, fastestSame == int.MaxValue ? 0 : fastestSame, taps / Math.Max(1.0, lengthMs / 1000.0));

        // Mật độ theo từng 10 giây.
        sb.Append("  note bấm mỗi 10 giây:");
        for (int from = 0; from < lengthMs; from += 10000)
        {
            int inside = 0;
            foreach (int t in times) if (t >= from && t < from + 10000) inside++;
            sb.Append(' ').Append(inside);
        }
        sb.Append('\n');
        return sb.ToString();
    }
}
