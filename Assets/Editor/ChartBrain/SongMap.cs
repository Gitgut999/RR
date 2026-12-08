using System;
using System.Collections.Generic;

// Một đoạn nhạc liền mạch: dạo đầu, phiên khúc, điệp khúc, đoạn ngắt...
public class SongSection
{
    public int firstBar, lastBar;   // tính cả hai đầu
    public float loud;              // dB so với mức to của bài (0 = ngang đoạn to nhất, âm = nhỏ hơn)
    public float kicks;             // số tiếng kick điển hình mỗi ô nhịp
    public float drive;             // mật độ tiếng gõ / nốt nhạc so với đoạn dày nhất (0..1)
    public float intensity;         // 0..1, gộp từ ba số trên
    public int tier;                // -1 im lặng, 0 lắng, 1 vừa, 2 cao trào
    public bool isBreak;            // đoạn ngắt ngắn lọt giữa hai đoạn sôi động hơn
    public bool hasDrums;

    public int Bars { get { return lastBar - firstBar + 1; } }
}

// Bài hát nhìn theo lưới nhịp: mỗi ô (1/4 phách) có tiếng gì, mỗi ô nhịp to nhỏ ra sao,
// bài chia thành những đoạn nào, ô nhịp nào giống ô nhịp nào. Bộ xếp note chỉ làm việc với lớp này.
public class SongMap
{
    public const int Cells = BeatGrid.CellsPerBar;

    public SongAudio audio;
    public BeatGrid grid;

    public int firstBar, lastBar;   // các ô nhịp phủ kín bài
    public int slot0;               // ô lưới đầu tiên của firstBar
    public int slotCount;

    // Theo từng ô lưới (chỉ số = k - slot0).
    public float[] kick, snare, hat, mel;   // độ mạnh onset rơi đúng ô này (0 = không có)
    public float[] loud;                    // dB
    public float[] pitch;                   // nốt MIDI của giai điệu ngay sau ô này (0 = không rõ)
    public float[] sustainMs;               // âm vang lên ở ô này ngân được bao lâu

    // Theo từng ô nhịp (chỉ số = bar - firstBar).
    public float[] barLoud;         // dB
    public float[] barRel;          // dB so với mức to của bài
    public float[] barDrive;        // 0..1
    public float[] barKick;         // số tiếng kick trong ô nhịp
    public bool[] barSilent;
    public int[] barCluster;        // các ô nhịp cùng số là cùng một kiểu tiết tấu trống
    public int[] barSection;        // chỉ số trong sections
    public float loudRef;           // mức to của bài (phân vị 90 của độ to các ô nhịp)

    public List<float[]> clusterCentroid = new List<float[]>();   // 4 x 16: kick, snare, hat, giai điệu
    public List<int> clusterSize = new List<int>();
    public List<SongSection> sections = new List<SongSection>();

    public int BarCount { get { return lastBar - firstBar + 1; } }
    public bool HasSlot(int slot) { return slot >= slot0 && slot < slot0 + slotCount; }
    public bool HasBar(int bar) { return bar >= firstBar && bar <= lastBar; }
    public int SlotOf(int bar, int cell) { return grid.BarStart(bar) + cell; }
    public double TimeOf(int slot) { return grid.SlotTime(slot); }

    public SongSection SectionOfBar(int bar)
    {
        if (!HasBar(bar)) return null;
        return sections[barSection[bar - firstBar]];
    }

    public float Kick(int slot) { return HasSlot(slot) ? kick[slot - slot0] : 0f; }
    public float Snare(int slot) { return HasSlot(slot) ? snare[slot - slot0] : 0f; }
    public float Hat(int slot) { return HasSlot(slot) ? hat[slot - slot0] : 0f; }
    public float Mel(int slot) { return HasSlot(slot) ? mel[slot - slot0] : 0f; }
    public float Pitch(int slot) { return HasSlot(slot) ? pitch[slot - slot0] : 0f; }
    public float Sustain(int slot) { return HasSlot(slot) ? sustainMs[slot - slot0] : 0f; }
    public float Loud(int slot) { return HasSlot(slot) ? loud[slot - slot0] : -90f; }

    public static SongMap Build(SongAudio audio, BeatGrid grid)
    {
        var map = new SongMap { audio = audio, grid = grid };
        map.firstBar = grid.BarOf(grid.SlotIndex(0));
        map.lastBar = grid.BarOf(grid.SlotIndex(audio.lengthMs));
        map.slot0 = grid.BarStart(map.firstBar);
        map.slotCount = map.BarCount * Cells;

        map.kick = new float[map.slotCount];
        map.snare = new float[map.slotCount];
        map.hat = new float[map.slotCount];
        map.mel = new float[map.slotCount];
        map.PickOnsets(audio.kick, 0.0, map.kick);
        map.PickOnsets(audio.snare, 0.0, map.snare);
        map.PickOnsets(audio.hat, 0.0, map.hat);
        // Đường bao giai điệu so với khung cách 30 ms nên đỉnh của nó trễ hơn tiếng thật một chút.
        map.PickOnsets(audio.harm, 14.0, map.mel);

        map.BuildSlotDetails();
        map.BuildBars();
        map.BuildClusters();
        map.BuildSections();
        return map;
    }

    #region Onset theo ô lưới
    // Lấy các đỉnh của đường bao, đỉnh nào nằm sát một ô lưới thì ghi độ mạnh vào ô đó.
    private void PickOnsets(float[] envelope, double lateMs, float[] target)
    {
        if (audio.frames < 8) return;
        float[] mean = Dsp.LocalMean(envelope, 10);
        double tolerance = Math.Min(40.0, grid.cellMs * 0.4);

        for (int f = 2; f < audio.frames - 2; f++)
        {
            float v = envelope[f];
            if (v < 0.1f || v < mean[f] * 1.35f) continue;
            if (envelope[f - 1] > v || envelope[f - 2] > v || envelope[f + 1] >= v || envelope[f + 2] >= v) continue;

            float a = envelope[f - 1], c = envelope[f + 1];
            float denominator = a - 2f * v + c;
            float shift = Math.Abs(denominator) > 1e-9f ? Math.Max(-0.5f, Math.Min(0.5f, 0.5f * (a - c) / denominator)) : 0f;

            double t = audio.TimeOfFrame(f + shift) - lateMs;
            int k = grid.SlotIndex(t);
            if (Math.Abs(t - grid.SlotTime(k)) > tolerance) continue;
            if (!HasSlot(k)) continue;
            if (v > target[k - slot0]) target[k - slot0] = v;
        }
    }

    private void BuildSlotDetails()
    {
        loud = new float[slotCount];
        pitch = new float[slotCount];
        sustainMs = new float[slotCount];
        var window = new List<float>();

        for (int i = 0; i < slotCount; i++)
        {
            double t = grid.SlotTime(slot0 + i);
            if (t < 0 || t > audio.lengthMs) { loud[i] = -90f; continue; }

            loud[i] = audio.MeanBetween(audio.loudDb, t - grid.cellMs * 0.5, t + grid.cellMs * 0.5);

            // Cao độ: trung vị của các khung nghe rõ ngay sau ô này.
            window.Clear();
            int from = Math.Max(0, (int)Math.Round(audio.FrameOfTime(t + 30)));
            int to = Math.Min(audio.frames - 1, (int)Math.Round(audio.FrameOfTime(t + Math.Max(110.0, grid.cellMs * 1.5))));
            for (int f = from; f <= to; f++) if (audio.pitchSalience[f] > 0.15f) window.Add(audio.pitch[f]);
            pitch[i] = window.Count >= 3 ? Dsp.Percentile(window, 0.5f) : 0f;

            sustainMs[i] = MeasureSustain(t, pitch[i]);
        }
    }

    // Âm bắt đầu ở thời điểm t ngân tới bao lâu: cao độ đứng yên và phần giai điệu chưa tắt.
    private float MeasureSustain(double t, float startPitch)
    {
        if (startPitch <= 0f) return 0f;

        int from = Math.Max(0, (int)Math.Round(audio.FrameOfTime(t + 20)));
        int probe = Math.Min(audio.frames - 1, (int)Math.Round(audio.FrameOfTime(t + 150)));
        float reference = 0f;
        for (int f = from; f <= probe; f++) if (audio.harmEnergy[f] > reference) reference = audio.harmEnergy[f];
        if (reference <= 0f) return 0f;

        int bad = 0, lastGood = probe;
        int limit = Math.Min(audio.frames - 1, (int)Math.Round(audio.FrameOfTime(t + 6000)));
        for (int f = probe + 1; f <= limit; f++)
        {
            bool good = Math.Abs(audio.pitch[f] - startPitch) <= 0.8f && audio.pitchSalience[f] > 0.12f && audio.harmEnergy[f] >= reference * 0.35f;
            if (good) { lastGood = f; bad = 0; }
            else if (++bad > 7) break;   // hơn 70 ms liền không còn nghe thấy
        }
        return (float)Math.Max(0.0, audio.TimeOfFrame(lastGood) - t);
    }

    // Có tiếng gì vang lên quanh ô này không, đo thẳng trên đường bao (lỏng hơn so với lấy đỉnh):
    // dùng để biết một ô nhịp có thật sự "thiếu" một tiếng so với mẫu chung hay không.
    public float Presence(int slot)
    {
        double t = grid.SlotTime(slot);
        if (t < 0 || t > audio.lengthMs) return 0f;
        double radius = Math.Min(35.0, grid.cellMs * 0.35);
        float k = audio.MaxAround(audio.kick, t, radius);
        float s = audio.MaxAround(audio.snare, t, radius);
        float m = audio.MaxAround(audio.harm, t + 14.0, radius);
        return Math.Max(k, Math.Max(0.9f * s, 0.8f * m));
    }
    #endregion

    #region Ô nhịp
    private void BuildBars()
    {
        int count = BarCount;
        barLoud = new float[count];
        barRel = new float[count];
        barDrive = new float[count];
        barKick = new float[count];
        barSilent = new bool[count];

        var audible = new List<float>();
        var drives = new List<float>();
        for (int b = 0; b < count; b++)
        {
            double from = Math.Max(0.0, grid.SlotTime(grid.BarStart(firstBar + b)));
            double to = Math.Min(audio.lengthMs, grid.SlotTime(grid.BarStart(firstBar + b + 1)));
            barLoud[b] = to - from > grid.BarMs * 0.25 ? BarLoudness(from, to) : -90f;
            if (barLoud[b] > -45f) audible.Add(barLoud[b]);

            float drive = 0f, kicks = 0f;
            for (int c = 0; c < Cells; c++)
            {
                int i = b * Cells + c;
                drive += Math.Min(1f, kick[i]) + Math.Min(1f, snare[i]) + 0.5f * Math.Min(1f, hat[i]) + 0.5f * Math.Min(1f, mel[i]);
                if (kick[i] >= 0.3f) kicks += 1f;
            }
            barDrive[b] = drive;
            barKick[b] = kicks;
            drives.Add(drive);
        }

        loudRef = audible.Count > 0 ? Dsp.Percentile(audible, 0.9f) : -20f;
        float driveRef = Math.Max(1e-3f, Dsp.Percentile(drives, 0.9f));
        for (int b = 0; b < count; b++)
        {
            barRel[b] = barLoud[b] - loudRef;
            barDrive[b] = Math.Min(1f, barDrive[b] / driveRef);
            barSilent[b] = barRel[b] < -24f || barLoud[b] < -45f;
        }
    }

    // Độ to của một quãng: trung bình theo dB như tai nghe nhạc nền liên tục. Riêng nhạc toàn tiếng gõ rời (giữa các
    // tiếng là khoảng lặng) thì trung bình dB bị kéo tụt xuống như thể im lặng, nên không cho nó thấp hơn mức năng lượng
    // trung bình quá 8 dB.
    private float BarLoudness(double fromMs, double toMs)
    {
        float mean = audio.MeanBetween(audio.loudDb, fromMs, toMs);
        int from = Math.Max(0, (int)Math.Round(audio.FrameOfTime(fromMs)));
        int to = Math.Min(audio.frames - 1, (int)Math.Round(audio.FrameOfTime(toMs)));
        if (to < from) return mean;
        double power = 0;
        for (int f = from; f <= to; f++) power += Math.Pow(10.0, audio.loudDb[f] / 10.0);
        float energy = 10f * (float)Math.Log10(power / (to - from + 1) + 1e-9);
        return Math.Max(mean, energy - 8f);
    }

    // Vector tiết tấu của một ô nhịp: 4 x 16 (kick, snare, hat, giai điệu).
    public float[] BarVector(int bar)
    {
        var v = new float[4 * Cells];
        int b = bar - firstBar;
        if (b < 0 || b >= BarCount) return v;
        for (int c = 0; c < Cells; c++)
        {
            int i = b * Cells + c;
            v[c] = Math.Min(1.2f, kick[i]);
            v[Cells + c] = Math.Min(1.2f, snare[i]);
            v[2 * Cells + c] = Math.Min(1.2f, hat[i]);
            v[3 * Cells + c] = Math.Min(1.2f, mel[i]);
        }
        return v;
    }

    // Hai ô nhịp "giống nhau" là giống về phần trống: kick nặng ký nhất, giai điệu không tính
    // (cùng một điệu trống thì giai điệu bên trên vẫn đổi liên tục).
    private static readonly float[] VoiceWeight = { 1f, 0.8f, 0.25f, 0f };
    private const float ClusterThreshold = 0.8f;

    public static float Similarity(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            float w = VoiceWeight[i / Cells];
            double x = a[i] * w, y = b[i] * w;
            dot += x * y; na += x * x; nb += y * y;
        }
        if (na < 1e-9 || nb < 1e-9) return 0f;
        return (float)(dot / Math.Sqrt(na * nb));
    }

    // Gom các ô nhịp có tiết tấu giống nhau thành nhóm; mỗi nhóm về sau dùng chung một mẫu note.
    private void BuildClusters()
    {
        int count = BarCount;
        barCluster = new int[count];
        var vectors = new float[count][];
        for (int b = 0; b < count; b++) vectors[b] = BarVector(firstBar + b);

        var sums = new List<float[]>();
        var sizes = new List<int>();

        for (int pass = 0; pass < 2; pass++)
        {
            for (int b = 0; b < count; b++)
            {
                if (pass == 1)
                {
                    // Lượt hai: xếp lại từng ô nhịp vào nhóm hợp nhất với nó sau khi các nhóm đã ổn định.
                    int old = barCluster[b];
                    for (int i = 0; i < vectors[b].Length; i++) sums[old][i] -= vectors[b][i];
                    sizes[old]--;
                }

                int best = -1; float bestSimilarity = ClusterThreshold;
                for (int c = 0; c < sums.Count; c++)
                {
                    if (sizes[c] == 0) continue;
                    float s = Similarity(vectors[b], sums[c]);
                    if (s > bestSimilarity) { bestSimilarity = s; best = c; }
                }
                if (best < 0)
                {
                    for (int c = 0; c < sums.Count; c++) if (sizes[c] == 0) { best = c; break; }
                    if (best < 0) { sums.Add(new float[4 * Cells]); sizes.Add(0); best = sums.Count - 1; }
                    else Array.Clear(sums[best], 0, sums[best].Length);
                }
                for (int i = 0; i < vectors[b].Length; i++) sums[best][i] += vectors[b][i];
                sizes[best]++;
                barCluster[b] = best;
            }
        }

        // Đánh số lại theo thứ tự xuất hiện, bỏ nhóm rỗng.
        var remap = new Dictionary<int, int>();
        clusterCentroid.Clear(); clusterSize.Clear();
        for (int b = 0; b < count; b++)
        {
            int old = barCluster[b];
            int id;
            if (!remap.TryGetValue(old, out id))
            {
                id = clusterCentroid.Count;
                remap[old] = id;
                var centroid = new float[4 * Cells];
                for (int i = 0; i < centroid.Length; i++) centroid[i] = sums[old][i] / Math.Max(1, sizes[old]);
                clusterCentroid.Add(centroid);
                clusterSize.Add(sizes[old]);
            }
            barCluster[b] = id;
        }
    }
    #endregion

    #region Đoạn nhạc
    // Chia bài thành các đoạn sao cho trong mỗi đoạn độ to, lượng kick và độ dày tiếng gõ gần như không đổi.
    // Quy hoạch động: mỗi lần cắt thêm một đoạn phải "đáng" (giảm sai lệch nhiều hơn mức phạt).
    private void BuildSections()
    {
        int count = BarCount;
        barSection = new int[count];
        sections.Clear();
        if (count == 0) return;

        int start = 0;
        while (start < count)
        {
            int end = start;
            while (end + 1 < count && barSilent[end + 1] == barSilent[start]) end++;
            if (barSilent[start]) AddSection(start, end);
            else SplitRun(start, end);
            start = end + 1;
        }

        // Đoạn ngắt: ngắn (tối đa 2 ô nhịp) và trũng hẳn xuống so với đoạn sau nó.
        for (int s = 0; s < sections.Count; s++)
        {
            SongSection section = sections[s];
            if (section.tier < 0 || section.Bars > 2) continue;
            float next = s + 1 < sections.Count && sections[s + 1].tier >= 0 ? sections[s + 1].intensity : -1f;
            float previous = s > 0 && sections[s - 1].tier >= 0 ? sections[s - 1].intensity : -1f;
            if (next - section.intensity >= 0.2f && (previous < 0f || previous - section.intensity >= 0.1f)) section.isBreak = true;
        }
    }

    private void SplitRun(int from, int to)
    {
        const double Penalty = 4.0;
        int n = to - from + 1;
        var prefix = new double[3][];
        var prefixSquare = new double[3][];
        for (int f = 0; f < 3; f++) { prefix[f] = new double[n + 1]; prefixSquare[f] = new double[n + 1]; }

        for (int i = 0; i < n; i++)
        {
            int b = from + i;
            double x0 = Math.Max(-16f, Math.Min(2f, barRel[b])) / 2.0;
            double x1 = Math.Min(6f, barKick[b]) / 3.0;
            double x2 = barDrive[b] / 0.2;
            double[] x = { x0, x1, x2 };
            for (int f = 0; f < 3; f++)
            {
                prefix[f][i + 1] = prefix[f][i] + x[f];
                prefixSquare[f][i + 1] = prefixSquare[f][i] + x[f] * x[f];
            }
        }

        var best = new double[n + 1];
        var back = new int[n + 1];
        for (int j = 1; j <= n; j++)
        {
            best[j] = double.MaxValue;
            for (int i = 0; i < j; i++)
            {
                double cost = 0;
                int length = j - i;
                for (int f = 0; f < 3; f++)
                {
                    double sum = prefix[f][j] - prefix[f][i];
                    cost += prefixSquare[f][j] - prefixSquare[f][i] - sum * sum / length;
                }
                double total = best[i] + cost + Penalty;
                if (total < best[j]) { best[j] = total; back[j] = i; }
            }
        }

        var cuts = new List<int>();
        for (int j = n; j > 0; j = back[j]) cuts.Add(back[j]);
        cuts.Reverse();
        for (int c = 0; c < cuts.Count; c++)
        {
            int segmentEnd = c + 1 < cuts.Count ? cuts[c + 1] - 1 : n - 1;
            AddSection(from + cuts[c], from + segmentEnd);
        }
    }

    private void AddSection(int from, int to)
    {
        var louds = new List<float>();
        var drives = new List<float>();
        var kicks = new List<float>();
        bool silent = true;
        for (int b = from; b <= to; b++)
        {
            louds.Add(barRel[b]); drives.Add(barDrive[b]); kicks.Add(barKick[b]);
            if (!barSilent[b]) silent = false;
        }

        var section = new SongSection
        {
            firstBar = firstBar + from, lastBar = firstBar + to,
            loud = Dsp.Percentile(louds, 0.5f), drive = Dsp.Percentile(drives, 0.5f), kicks = Dsp.Percentile(kicks, 0.5f),
        };
        section.hasDrums = section.kicks >= 2f;

        // Nhạc thu phòng thường nén đều tay nên chỉ độ to thì không đủ phân biệt phiên khúc với điệp khúc:
        // cộng thêm lượng kick và độ dày tiếng gõ.
        section.intensity = silent ? 0f :
            0.4f * Dsp.Clamp01((section.loud + 9f) / 8.5f) + 0.25f * Dsp.Clamp01(section.kicks / 5f) + 0.35f * Dsp.Clamp01((section.drive - 0.2f) / 0.75f);
        section.tier = silent ? -1 : (section.intensity < 0.3f ? 0 : (section.intensity < 0.78f ? 1 : 2));

        sections.Add(section);
        for (int b = from; b <= to; b++) barSection[b] = sections.Count - 1;
    }
    #endregion
}
