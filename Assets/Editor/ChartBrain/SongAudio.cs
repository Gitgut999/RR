using System;
using System.Collections.Generic;

// Mọi thứ đo được từ file nhạc, trước khi nghĩ tới chuyện xếp note:
//   - đường bao onset "mịn" (cửa sổ rất ngắn) để dò lưới nhịp chính xác tới vài ms;
//   - phần trống tách khỏi phần giai điệu (HPSS), chia ba dải: kick, snare, hi-hat;
//   - cao độ của giai điệu chính, hoà âm (chroma) và độ to theo thời gian.
public class SongAudio
{
    public int sampleRate;
    public int lengthMs;

    // Đường bao onset mịn. Chỉ số i ứng với thời điểm i * fineHopMs + fineOffsetMs.
    public float fineHopMs;
    public float fineOffsetMs;
    public float[] fineFlux;

    // Khung phân tích chính, 10 ms một khung. Khung f ứng với thời điểm f * hopMs + frameOffsetMs.
    public float hopMs;
    public float frameOffsetMs;
    public int frames;

    public float[] loudDb;                      // độ to (dB)
    public float[] kick, snare, hat;            // onset của phần trống theo dải, đã chuẩn hoá (đỉnh mạnh ~ 1)
    public float[] harm;                        // onset của phần giai điệu / hoà âm
    public float[] percLow, percMid, percHigh;  // năng lượng phần trống theo dải
    public float[] harmEnergy;                  // năng lượng phần giai điệu
    public float[] pitch;                       // nốt MIDI của giai điệu chính (0 = không rõ)
    public float[] pitchSalience;               // độ nổi của giai điệu (0..1)
    public float[][] chroma;                    // 12 lớp cao độ mỗi khung

    public float TimeOfFrame(float frame) { return frame * hopMs + frameOffsetMs; }
    public float FrameOfTime(double timeMs) { return (float)((timeMs - frameOffsetMs) / hopMs); }

    // Giá trị lớn nhất của một đường bao trong khoảng [timeMs - radiusMs, timeMs + radiusMs].
    public float MaxAround(float[] envelope, double timeMs, double radiusMs)
    {
        int from = Math.Max(0, (int)Math.Ceiling(FrameOfTime(timeMs - radiusMs)));
        int to = Math.Min(frames - 1, (int)Math.Floor(FrameOfTime(timeMs + radiusMs)));
        float best = 0f;
        for (int f = from; f <= to; f++) if (envelope[f] > best) best = envelope[f];
        return best;
    }

    public float MeanBetween(float[] envelope, double fromMs, double toMs)
    {
        int from = Math.Max(0, (int)Math.Round(FrameOfTime(fromMs)));
        int to = Math.Min(frames - 1, (int)Math.Round(FrameOfTime(toMs)));
        if (to < from) return 0f;
        double sum = 0;
        for (int f = from; f <= to; f++) sum += envelope[f];
        return (float)(sum / (to - from + 1));
    }

    public static SongAudio Analyze(float[] mono, int sampleRate)
    {
        var audio = new SongAudio
        {
            sampleRate = sampleRate,
            lengthMs = (int)Math.Round(mono.Length * 1000.0 / sampleRate),
        };

        audio.BuildFineFlux(mono);
        audio.BuildMain(mono);
        audio.BuildPitch(mono);
        return audio;
    }

    #region Onset mịn
    // Cửa sổ ~10 ms, bước ~2.7 ms. Dùng biên độ tuyến tính (không nén log): với tiếng gõ đột ngột,
    // độ dốc năng lượng lớn nhất đúng lúc tâm cửa sổ đi qua onset, nên thời điểm không bị lệch sớm
    // tuỳ theo độ to như khi nén log.
    private void BuildFineFlux(float[] mono)
    {
        int n = sampleRate >= 40000 ? 512 : 256;
        int hop = n / 4;
        int count = (mono.Length - n) / hop;
        if (count < 8) { fineFlux = new float[0]; fineHopMs = 1f; return; }

        float[] window = Dsp.Hann(n);
        var re = new float[n];
        var im = new float[n];
        int bins = n / 2;
        var previous = new float[bins];
        var flux = new float[count];

        for (int f = 0; f < count; f++)
        {
            int start = f * hop;
            for (int i = 0; i < n; i++) { re[i] = mono[start + i] * window[i]; im[i] = 0f; }
            Dsp.Fft(re, im);

            float sum = 0f;
            for (int k = 1; k < bins; k++)
            {
                float magnitude = (float)Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                float rise = magnitude - previous[k];
                previous[k] = magnitude;
                if (rise > 0f && f > 0) sum += rise;
            }
            flux[f] = sum;
        }

        fineFlux = flux;
        fineHopMs = hop * 1000f / sampleRate;
        // flux[f] đo mức tăng giữa khung f-1 và f, tức quanh điểm giữa hai tâm cửa sổ.
        fineOffsetMs = (n * 0.5f - hop * 0.5f) * 1000f / sampleRate;
    }
    #endregion

    #region Khung chính: tách trống / giai điệu
    private void BuildMain(float[] mono)
    {
        int n = sampleRate >= 40000 ? 2048 : 1024;
        int hop = (int)Math.Round(sampleRate / 100.0);
        frames = Math.Max(0, (mono.Length - n) / hop);
        hopMs = hop * 1000f / sampleRate;
        frameOffsetMs = n * 0.5f * 1000f / sampleRate;

        float binHz = (float)sampleRate / n;
        int bins = Math.Min(n / 2, (int)(12000f / binHz));

        float[][] magnitude = Stft(mono, n, hop, frames, bins, out float[] power);

        loudDb = new float[frames];
        for (int f = 0; f < frames; f++) loudDb[f] = 10f * (float)Math.Log10(power[f] + 1e-9f);

        // Trung vị theo thời gian giữ lại vạch ngang (âm ngân), theo tần số giữ lại vạch dọc (tiếng gõ).
        float[][] harmonic = SplitHarmonicPercussive(magnitude, 10, 10);
        float[][] percussive = magnitude;

        int lowFrom = Math.Max(1, (int)(30f / binHz)), lowTo = (int)(150f / binHz);
        int midFrom = (int)(200f / binHz), midTo = (int)(3000f / binHz);
        int highFrom = (int)(5000f / binHz), highTo = bins - 1;
        int harmFrom = (int)(150f / binHz), harmTo = Math.Min(bins - 1, (int)(5000f / binHz));

        percLow = new float[frames]; percMid = new float[frames]; percHigh = new float[frames];
        harmEnergy = new float[frames];
        kick = new float[frames]; snare = new float[frames]; hat = new float[frames];
        harm = new float[frames];

        for (int f = 0; f < frames; f++)
        {
            float[] p = percussive[f];
            float[] h = harmonic[f];
            percLow[f] = Sum(p, lowFrom, lowTo);
            percMid[f] = Sum(p, midFrom, midTo);
            percHigh[f] = Sum(p, highFrom, highTo);
            harmEnergy[f] = Sum(h, harmFrom, harmTo);

            if (f >= 1)
            {
                float[] p1 = percussive[f - 1];
                kick[f] = Rise(p, p1, lowFrom, lowTo);
                snare[f] = Rise(p, p1, midFrom, midTo);
                hat[f] = Rise(p, p1, highFrom, highTo);
            }
            if (f >= 3)
            {
                // Nốt nhạc vang lên chậm hơn tiếng gõ nên so với khung cách 30 ms.
                harm[f] = Rise(h, harmonic[f - 3], harmFrom, harmTo);
            }
        }

        Normalize(kick); Normalize(snare); Normalize(hat); Normalize(harm);
    }

    private static float Sum(float[] values, int from, int to)
    {
        float sum = 0f;
        for (int k = from; k <= to; k++) sum += values[k];
        return sum;
    }

    private static float Rise(float[] now, float[] before, int from, int to)
    {
        float sum = 0f;
        for (int k = from; k <= to; k++)
        {
            float d = now[k] - before[k];
            if (d > 0f) sum += d;
        }
        return sum;
    }

    // Chia cho mức của các đỉnh mạnh (phân vị 98 của các cực đại) để đỉnh mạnh điển hình ~ 1.
    private static void Normalize(float[] envelope)
    {
        var maxima = new List<float>();
        for (int i = 1; i < envelope.Length - 1; i++)
        {
            if (envelope[i] > 0f && envelope[i] >= envelope[i - 1] && envelope[i] > envelope[i + 1]) maxima.Add(envelope[i]);
        }
        float scale = Dsp.Percentile(maxima, 0.98f);
        if (scale <= 0f) return;
        for (int i = 0; i < envelope.Length; i++) envelope[i] /= scale;
    }

    private static float[][] Stft(float[] mono, int n, int hop, int count, int bins, out float[] power)
    {
        float[] window = Dsp.Hann(n);
        var re = new float[n];
        var im = new float[n];
        var result = new float[count][];
        power = new float[count];

        for (int f = 0; f < count; f++)
        {
            int start = f * hop;
            double energy = 0;
            for (int i = 0; i < n; i++)
            {
                float s = mono[start + i];
                energy += s * s;
                re[i] = s * window[i];
                im[i] = 0f;
            }
            Dsp.Fft(re, im);

            var row = new float[bins];
            for (int k = 0; k < bins; k++) row[k] = (float)Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
            result[f] = row;
            power[f] = (float)(energy / n);
        }
        return result;
    }

    // Tách phổ thành phần ngân (trả về) và phần gõ (ghi đè lên magnitude) bằng mặt nạ mềm.
    private static float[][] SplitHarmonicPercussive(float[][] magnitude, int radiusTime, int radiusFrequency)
    {
        int count = magnitude.Length;
        if (count == 0) return new float[0][];
        int bins = magnitude[0].Length;

        var harmonic = new float[count][];
        for (int f = 0; f < count; f++) harmonic[f] = new float[bins];

        var series = new float[count];
        var filtered = new float[count];
        var sorted = new float[2 * Math.Max(radiusTime, radiusFrequency) + 2];

        for (int k = 0; k < bins; k++)
        {
            for (int f = 0; f < count; f++) series[f] = magnitude[f][k];
            Dsp.SlidingMedian(series, filtered, count, radiusTime, sorted);
            for (int f = 0; f < count; f++) harmonic[f][k] = filtered[f];
        }

        var acrossFrequency = new float[bins];
        for (int f = 0; f < count; f++)
        {
            float[] row = magnitude[f];
            float[] h = harmonic[f];
            Dsp.SlidingMedian(row, acrossFrequency, bins, radiusFrequency, sorted);
            for (int k = 0; k < bins; k++)
            {
                float hh = h[k] * h[k], pp = acrossFrequency[k] * acrossFrequency[k];
                float mask = hh / (hh + pp + 1e-12f);
                float value = row[k];
                h[k] = value * mask;
                row[k] = value * (1f - mask);
            }
        }
        return harmonic;
    }
    #endregion

    #region Cao độ giai điệu và hoà âm
    private const int PitchLow = 48;          // C3
    private const int PitchHigh = 96;         // C7
    private const int BinsPerSemitone = 4;

    // Cộng dồn hài âm: mỗi đỉnh phổ ở tần số f ủng hộ các nốt gốc f, f/2, f/3...; nốt nào được nhiều
    // đỉnh ủng hộ nhất là giai điệu nổi nhất. Sau đó chọn đường đi mượt qua thời gian (Viterbi).
    private void BuildPitch(float[] mono)
    {
        pitch = new float[frames];
        pitchSalience = new float[frames];
        chroma = new float[frames][];
        for (int f = 0; f < frames; f++) chroma[f] = new float[12];
        if (frames == 0) return;

        int n = sampleRate >= 40000 ? 4096 : 2048;
        int mainHop = (int)Math.Round(sampleRate / 100.0);
        int hop = mainHop * 2;
        int count = Math.Max(0, (mono.Length - n) / hop);
        if (count < 4) return;

        float binHz = (float)sampleRate / n;
        int bins = Math.Min(n / 2, (int)(6000f / binHz));
        float[][] spectrum = Stft(mono, n, hop, count, bins, out _);
        float[][] harmonic = SplitHarmonicPercussive(spectrum, 6, 12);

        int states = (PitchHigh - PitchLow) * BinsPerSemitone + 1;
        var salience = new float[count][];
        var frameChroma = new float[count][];

        for (int f = 0; f < count; f++)
        {
            float[] row = harmonic[f];
            var s = new float[states];
            var c = new float[12];

            float top = 0f;
            for (int k = 2; k < bins - 1; k++) if (row[k] > top) top = row[k];

            if (top > 0f)
            {
                for (int k = 2; k < bins - 1; k++)
                {
                    float m = row[k];
                    if (m < row[k - 1] || m <= row[k + 1] || m < top * 0.02f) continue;

                    // Nội suy parabol để có tần số đỉnh mịn hơn bề rộng một bin.
                    float a = row[k - 1], b = m, cc = row[k + 1];
                    float denominator = a - 2f * b + cc;
                    float shift = Math.Abs(denominator) > 1e-12f ? 0.5f * (a - cc) / denominator : 0f;
                    float frequency = (k + shift) * binHz;
                    if (frequency < 100f) continue;
                    float weight = (float)Math.Sqrt(m);

                    double midi = 69.0 + 12.0 * Math.Log(frequency / 440.0, 2.0);
                    if (midi >= 36 && midi <= 108) c[Dsp.Mod((int)Math.Round(midi), 12)] += weight;

                    float harmonicWeight = 1f;
                    for (int h = 1; h <= 8; h++)
                    {
                        double fundamental = midi - 12.0 * Math.Log(h, 2.0);
                        if (fundamental < PitchLow) break;
                        if (fundamental <= PitchHigh)
                        {
                            double position = (fundamental - PitchLow) * BinsPerSemitone;
                            int index = (int)Math.Round(position);
                            s[index] += weight * harmonicWeight;
                            if (index > 0) s[index - 1] += weight * harmonicWeight * 0.5f;
                            if (index < states - 1) s[index + 1] += weight * harmonicWeight * 0.5f;
                        }
                        harmonicWeight *= 0.8f;
                    }
                }
            }

            salience[f] = s;
            frameChroma[f] = c;
        }

        // Chuẩn hoá theo mức nổi quanh đó (±1.5 s) để đoạn nhỏ tiếng vẫn dò được.
        var peak = new float[count];
        for (int f = 0; f < count; f++)
        {
            float best = 0f;
            for (int i = 0; i < states; i++) if (salience[f][i] > best) best = salience[f][i];
            peak[f] = best;
        }
        float[] localPeak = Dsp.LocalMax(peak, 75);
        float globalPeak = Dsp.Percentile(peak, 0.95f) + 1e-9f;

        // Viterbi: ưu tiên nốt nổi, phạt bước nhảy xa.
        const float StepPenalty = 0.035f;   // mỗi 1/4 cung
        const float JumpPenalty = 0.6f;     // nhảy tự do tới bất kỳ đâu
        const int Reach = 12 * BinsPerSemitone / 2;

        var score = new float[states];
        var next = new float[states];
        var back = new int[count][];
        for (int f = 0; f < count; f++)
        {
            back[f] = new int[states];
            float scale = Math.Max(localPeak[f], globalPeak * 0.15f);

            int bestPrevious = 0;
            for (int i = 1; i < states; i++) if (score[i] > score[bestPrevious]) bestPrevious = i;

            for (int i = 0; i < states; i++)
            {
                float best = score[bestPrevious] - JumpPenalty;
                int from = bestPrevious;
                int lo = Math.Max(0, i - Reach), hi = Math.Min(states - 1, i + Reach);
                for (int j = lo; j <= hi; j++)
                {
                    float candidate = score[j] - StepPenalty * Math.Abs(i - j);
                    if (candidate > best) { best = candidate; from = j; }
                }
                next[i] = best + salience[f][i] / scale;
                back[f][i] = from;
            }

            float[] swap = score; score = next; next = swap;
        }

        var path = new int[count];
        int state = 0;
        for (int i = 1; i < states; i++) if (score[i] > score[state]) state = i;
        for (int f = count - 1; f >= 0; f--)
        {
            path[f] = state;
            state = back[f][state];
        }

        // Đưa về khung chính (10 ms). Tâm cửa sổ lệch nhau nên phải quy đổi theo thời gian.
        float pitchOffsetMs = n * 0.5f * 1000f / sampleRate;
        float pitchHopMs = hop * 1000f / sampleRate;
        for (int f = 0; f < frames; f++)
        {
            float time = TimeOfFrame(f);
            int j = (int)Math.Round((time - pitchOffsetMs) / pitchHopMs);
            if (j < 0) j = 0;
            if (j >= count) j = count - 1;

            float strength = salience[j][path[j]] / globalPeak;
            pitchSalience[f] = Math.Min(1f, strength);
            pitch[f] = PitchLow + path[j] / (float)BinsPerSemitone;

            float norm = 0f;
            for (int c = 0; c < 12; c++) norm += frameChroma[j][c] * frameChroma[j][c];
            norm = (float)Math.Sqrt(norm) + 1e-9f;
            for (int c = 0; c < 12; c++) chroma[f][c] = frameChroma[j][c] / norm;
        }
    }
    #endregion
}
