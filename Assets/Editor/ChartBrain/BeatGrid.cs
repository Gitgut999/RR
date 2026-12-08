using System;
using System.Collections.Generic;

public class OnsetPeak
{
    public double timeMs;
    public float strength;   // so với mức nền quanh đó
}

// Lưới nhịp của bài: ô thứ k nằm ở offsetMs + k * cellMs, một phách = 4 ô, một ô nhịp = 16 ô.
// Giả định bài giữ nguyên tempo từ đầu tới cuối (đúng với hầu hết nhạc điện tử / pop thu phòng).
public class BeatGrid
{
    public const int CellsPerBeat = 4;
    public const int CellsPerBar = 16;

    public double cellMs;
    public double offsetMs;
    public float bpm;
    public float quality;     // 0 = onset rải ngẫu nhiên, 1 = khớp lưới tuyệt đối
    public float driftMs;     // lệch pha lớn nhất giữa các phần của bài (bài đổi tempo sẽ lệch nhiều)
    public int beatPhase;     // ô nào (mod 4) là đầu phách
    public int barPhase;      // ô nào (mod 16) là đầu ô nhịp
    public float barConfidence;
    public List<OnsetPeak> peaks = new List<OnsetPeak>();
    public string notes = string.Empty;

    public double BeatMs { get { return cellMs * CellsPerBeat; } }
    public double BarMs { get { return cellMs * CellsPerBar; } }

    public double SlotTime(int k) { return offsetMs + k * cellMs; }
    public int SlotIndex(double timeMs) { return (int)Math.Round((timeMs - offsetMs) / cellMs); }
    public int BarOf(int k) { return Dsp.FloorDiv(k - barPhase, CellsPerBar); }
    public int BarStart(int bar) { return barPhase + bar * CellsPerBar; }
    public int CellInBar(int k) { return Dsp.Mod(k - barPhase, CellsPerBar); }

    public static BeatGrid Fit(SongAudio audio)
    {
        var grid = new BeatGrid();
        grid.peaks = PickPeaks(audio);
        if (grid.peaks.Count < 16)
        {
            grid.cellMs = 125; grid.bpm = 120f;
            return grid;
        }

        double beatMs = EstimateBeat(audio);
        grid.FitCell(beatMs / CellsPerBeat);
        grid.RefineOffset();
        grid.MeasureDrift(audio.lengthMs);
        grid.bpm = (float)(60000.0 / grid.BeatMs);
        grid.FindBeatPhase(audio);
        grid.FindBarPhase(audio);
        return grid;
    }

    #region Đỉnh onset
    private static List<OnsetPeak> PickPeaks(SongAudio audio)
    {
        float[] flux = audio.fineFlux;
        var peaks = new List<OnsetPeak>();
        if (flux.Length < 32) return peaks;

        int nearRadius = Math.Max(1, (int)Math.Round(120f / audio.fineHopMs));
        int wideRadius = Math.Max(1, (int)Math.Round(2500f / audio.fineHopMs));
        int guard = Math.Max(2, (int)Math.Round(30f / audio.fineHopMs));

        float[] near = Dsp.LocalMean(flux, nearRadius);
        float[] wide = Dsp.LocalMean(flux, wideRadius);
        float floor = Dsp.Percentile(wide, 0.5f) * 0.1f + 1e-9f;

        for (int i = guard; i < flux.Length - guard; i++)
        {
            float v = flux[i];
            if (v <= near[i] * 1.5f) continue;

            bool isMax = true;
            for (int d = 1; d <= guard && isMax; d++)
            {
                if (flux[i - d] > v || flux[i + d] >= v) isMax = false;
            }
            if (!isMax) continue;

            float strength = (v - near[i]) / (wide[i] + floor);
            if (strength < 1.0f) continue;

            float a = flux[i - 1], b = v, c = flux[i + 1];
            float denominator = a - 2f * b + c;
            float shift = Math.Abs(denominator) > 1e-12f ? Math.Max(-0.5f, Math.Min(0.5f, 0.5f * (a - c) / denominator)) : 0f;

            peaks.Add(new OnsetPeak { timeMs = (i + shift) * audio.fineHopMs + audio.fineOffsetMs, strength = strength });
        }
        return peaks;
    }
    #endregion

    #region Tempo
    // Tự tương quan của đường bao onset: độ trễ lặp lại mạnh nhất là một phách.
    // Chọn phách trong khoảng 330-660 ms (91-182 BPM); gấp đôi hay chia đôi chỉ là cách gọi tên,
    // lưới 1/4 phách vẫn như nhau.
    private static double EstimateBeat(SongAudio audio)
    {
        // Gộp 2 mẫu một cho nhẹ (~5.3 ms).
        int step = 2;
        int count = audio.fineFlux.Length / step;
        var envelope = new float[count];
        for (int i = 0; i < count; i++) envelope[i] = audio.fineFlux[i * step] + audio.fineFlux[i * step + 1];
        float hopMs = audio.fineHopMs * step;

        float[] mean = Dsp.LocalMean(envelope, Math.Max(1, (int)(400f / hopMs)));
        for (int i = 0; i < count; i++) envelope[i] = Math.Max(0f, envelope[i] - mean[i]);

        int minLag = (int)Math.Floor(160.0 / hopMs);
        int maxLag = (int)Math.Ceiling(1340.0 / hopMs);
        if (count < maxLag * 3) return 500.0;

        var acf = new double[maxLag + 2];
        for (int lag = minLag; lag <= maxLag + 1; lag++)
        {
            double sum = 0;
            int n = count - lag;
            for (int i = 0; i < n; i++) sum += envelope[i] * envelope[i + lag];
            acf[lag] = sum / n;
        }

        int from = (int)Math.Ceiling(330.0 / hopMs), to = (int)Math.Floor(660.0 / hopMs);
        int best = from;
        double bestScore = double.MinValue;
        for (int lag = from; lag <= to; lag++)
        {
            double score = acf[lag] + 0.5 * acf[Math.Min(maxLag, lag * 2)] + 0.25 * acf[Math.Max(minLag, lag / 2)];
            if (score > bestScore) { bestScore = score; best = lag; }
        }

        double a = acf[best - 1], b = acf[best], c = acf[best + 1];
        double denominator = a - 2 * b + c;
        double shift = Math.Abs(denominator) > 1e-12 ? Math.Max(-0.5, Math.Min(0.5, 0.5 * (a - c) / denominator)) : 0;
        return (best + shift) * hopMs;
    }

    // Dò thật mịn quanh chu kỳ ước lượng: chu kỳ nào làm các onset "đồng pha" nhất.
    // Sai 0.01% là cuối bài đã lệch hơn chục ms nên bước dò cuối cùng là một phần triệu.
    private void FitCell(double roughCell)
    {
        var weights = new double[peaks.Count];
        double total = 0;
        for (int i = 0; i < peaks.Count; i++)
        {
            weights[i] = Math.Min(peaks[i].strength, 6f);
            total += weights[i];
        }

        double bestScale = 0, bestScore = -1, bestAngle = 0;
        Search(roughCell, weights, total, -0.03, 0.03, 2e-5, ref bestScale, ref bestScore, ref bestAngle);
        Search(roughCell, weights, total, bestScale - 3e-5, bestScale + 3e-5, 1e-6, ref bestScale, ref bestScore, ref bestAngle);

        cellMs = roughCell * (1.0 + bestScale);
        quality = (float)bestScore;

        double offset = bestAngle / (2.0 * Math.PI) * cellMs;
        if (offset < 0) offset += cellMs;
        offsetMs = offset;
    }

    private void Search(double roughCell, double[] weights, double total, double from, double to, double step,
        ref double bestScale, ref double bestScore, ref double bestAngle)
    {
        for (double scale = from; scale <= to; scale += step)
        {
            double omega = 2.0 * Math.PI / (roughCell * (1.0 + scale));
            double re = 0, im = 0;
            for (int i = 0; i < peaks.Count; i++)
            {
                double angle = omega * peaks[i].timeMs;
                re += weights[i] * Math.Cos(angle);
                im += weights[i] * Math.Sin(angle);
            }
            double score = Math.Sqrt(re * re + im * im) / total;
            if (score > bestScore)
            {
                bestScore = score;
                bestScale = scale;
                bestAngle = Math.Atan2(im, re);
            }
        }
    }

    // Điểm bắt đầu lưới lấy theo trung vị độ lệch của các onset mạnh: không bị vài tiếng lạc kéo đi.
    private void RefineOffset()
    {
        var deviations = new List<float>();
        foreach (OnsetPeak peak in peaks)
        {
            if (peak.strength < 2f) continue;
            double d = peak.timeMs - SlotTime(SlotIndex(peak.timeMs));
            if (Math.Abs(d) < cellMs * 0.25) deviations.Add((float)d);
        }
        if (deviations.Count < 8) return;
        offsetMs += Dsp.Percentile(deviations, 0.5f);
    }

    private void MeasureDrift(int lengthMs)
    {
        const int Parts = 6;
        var medians = new List<float>();
        for (int part = 0; part < Parts; part++)
        {
            double from = lengthMs * part / (double)Parts, to = lengthMs * (part + 1) / (double)Parts;
            var deviations = new List<float>();
            foreach (OnsetPeak peak in peaks)
            {
                if (peak.timeMs < from || peak.timeMs >= to || peak.strength < 2f) continue;
                double d = peak.timeMs - SlotTime(SlotIndex(peak.timeMs));
                if (Math.Abs(d) < cellMs * 0.25) deviations.Add((float)d);
            }
            if (deviations.Count >= 8) medians.Add(Dsp.Percentile(deviations, 0.5f));
        }

        float lo = float.MaxValue, hi = float.MinValue;
        foreach (float m in medians) { if (m < lo) lo = m; if (m > hi) hi = m; }
        driftMs = medians.Count >= 2 ? hi - lo : 0f;
    }
    #endregion

    #region Phách và ô nhịp
    // Đầu phách: trong 4 ô của một phách, ô nào gom nhiều tiếng trống nhất (kick nặng ký hơn).
    private void FindBeatPhase(SongAudio audio)
    {
        var score = new double[CellsPerBeat];
        int last = SlotIndex(audio.lengthMs);
        double radius = cellMs * 0.3;
        for (int k = 0; k <= last; k++)
        {
            double t = SlotTime(k);
            float value = Math.Min(2f, audio.MaxAround(audio.kick, t, radius)) + 0.6f * Math.Min(2f, audio.MaxAround(audio.snare, t, radius));
            score[Dsp.Mod(k, CellsPerBeat)] += value;
        }

        int best = 0;
        for (int p = 1; p < CellsPerBeat; p++) if (score[p] > score[best]) best = p;
        beatPhase = best;
        notes += string.Format("beatPhase scores: {0:0} {1:0} {2:0} {3:0}\n", score[0], score[1], score[2], score[3]);
    }

    // Đầu ô nhịp: trong 4 phách, phách nào hay có đổi hợp âm, kick mạnh, và đứng trước snare (phách 2, 4).
    private void FindBarPhase(SongAudio audio)
    {
        int last = SlotIndex(audio.lengthMs - 200);
        double beat = BeatMs;
        double radius = cellMs * 0.3;

        var chord = new double[4];
        var low = new double[4];
        var back = new double[4];
        var loud = new double[4];

        for (int k = beatPhase; k <= last; k += CellsPerBeat)
        {
            if (k < 0) continue;
            double t = SlotTime(k);
            if (t < beat || t > audio.lengthMs - beat) continue;
            int which = Dsp.Mod((k - beatPhase) / CellsPerBeat, 4);

            // Đổi hợp âm: chroma của phách trước và phách sau khác nhau bao nhiêu.
            float[] before = MeanChroma(audio, t - beat, t - 20);
            float[] after = MeanChroma(audio, t + 20, t + beat);
            double dot = 0, na = 0, nb = 0;
            for (int c = 0; c < 12; c++) { dot += before[c] * after[c]; na += before[c] * before[c]; nb += after[c] * after[c]; }
            double distance = 1.0 - dot / (Math.Sqrt(na * nb) + 1e-9);
            chord[which] += distance;

            float kickHere = Math.Min(2f, audio.MaxAround(audio.kick, t, radius));
            float snareHere = Math.Min(2f, audio.MaxAround(audio.snare, t, radius));
            low[which] += kickHere;
            // Snare "sạch" (không kèm kick) rơi vào phách 2 và 4.
            back[which] += Math.Max(0f, snareHere - kickHere);

            // Độ to đổi đột ngột giữa hai ô nhịp (vào điệp khúc, ngắt nhạc...).
            float louderBefore = audio.MeanBetween(audio.loudDb, t - BarMs, t);
            float louderAfter = audio.MeanBetween(audio.loudDb, t, t + BarMs);
            loud[which] += Math.Abs(louderAfter - louderBefore);
        }

        var score = new double[4];
        double[] zc = Standardize(chord), zl = Standardize(low), zb = Standardize(back), zd = Standardize(loud);
        for (int j = 0; j < 4; j++)
        {
            // Phách j là phách 1 thì snare sạch nằm ở j+1 và j+3, kick ở j và j+2.
            double backbeat = zb[(j + 1) % 4] + zb[(j + 3) % 4] - zb[j] - zb[(j + 2) % 4];
            score[j] = 1.0 * zc[j] + 0.5 * zl[j] + 0.35 * backbeat + 0.7 * zd[j];
        }

        int best = 0;
        for (int j = 1; j < 4; j++) if (score[j] > score[best]) best = j;
        double second = double.MinValue;
        for (int j = 0; j < 4; j++) if (j != best && score[j] > second) second = score[j];

        barPhase = Dsp.Mod(beatPhase + best * CellsPerBeat, CellsPerBar);
        barConfidence = (float)(score[best] - second);
        notes += string.Format("bar cues chord [{0:0.00} {1:0.00} {2:0.00} {3:0.00}] low [{4:0} {5:0} {6:0} {7:0}] back [{8:0} {9:0} {10:0} {11:0}] loud [{12:0.0} {13:0.0} {14:0.0} {15:0.0}] => score [{16:0.00} {17:0.00} {18:0.00} {19:0.00}]\n",
            chord[0], chord[1], chord[2], chord[3], low[0], low[1], low[2], low[3], back[0], back[1], back[2], back[3],
            loud[0], loud[1], loud[2], loud[3], score[0], score[1], score[2], score[3]);
    }

    private static float[] MeanChroma(SongAudio audio, double fromMs, double toMs)
    {
        var mean = new float[12];
        int from = Math.Max(0, (int)Math.Round(audio.FrameOfTime(fromMs)));
        int to = Math.Min(audio.frames - 1, (int)Math.Round(audio.FrameOfTime(toMs)));
        for (int f = from; f <= to; f++)
        {
            float[] c = audio.chroma[f];
            for (int i = 0; i < 12; i++) mean[i] += c[i];
        }
        return mean;
    }

    private static double[] Standardize(double[] values)
    {
        double mean = 0;
        foreach (double v in values) mean += v;
        mean /= values.Length;
        double variance = 0;
        foreach (double v in values) variance += (v - mean) * (v - mean);
        double deviation = Math.Sqrt(variance / values.Length) + 1e-9;
        var result = new double[values.Length];
        for (int i = 0; i < values.Length; i++) result[i] = (values[i] - mean) / deviation;
        return result;
    }
    #endregion
}
