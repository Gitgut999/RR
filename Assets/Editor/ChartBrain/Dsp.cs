using System;
using System.Collections.Generic;

// Các phép xử lý tín hiệu dùng chung cho bộ phân tích nhạc. Không phụ thuộc Unity
// để có thể chạy thử ngoài Editor.
public static class Dsp
{
    public static float[] Hann(int n)
    {
        var w = new float[n];
        for (int i = 0; i < n; i++) w[i] = 0.5f - 0.5f * (float)Math.Cos(2.0 * Math.PI * i / (n - 1));
        return w;
    }

    // FFT cơ số 2, tại chỗ.
    public static void Fft(float[] re, float[] im)
    {
        int n = re.Length;

        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;

            if (i < j)
            {
                float tr = re[i]; re[i] = re[j]; re[j] = tr;
                float ti = im[i]; im[i] = im[j]; im[j] = ti;
            }
        }

        for (int length = 2; length <= n; length <<= 1)
        {
            double angle = -2.0 * Math.PI / length;
            float wr = (float)Math.Cos(angle), wi = (float)Math.Sin(angle);

            for (int i = 0; i < n; i += length)
            {
                float cr = 1f, ci = 0f;
                int halfLength = length / 2;
                for (int k = 0; k < halfLength; k++)
                {
                    int a = i + k, b = a + halfLength;
                    float xr = re[b] * cr - im[b] * ci;
                    float xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi;
                    re[a] += xr; im[a] += xi;

                    float nextCr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = nextCr;
                }
            }
        }
    }

    public static float[] LocalMean(float[] values, int radius)
    {
        var prefix = new double[values.Length + 1];
        for (int i = 0; i < values.Length; i++) prefix[i + 1] = prefix[i] + values[i];

        var result = new float[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            int from = Math.Max(0, i - radius);
            int to = Math.Min(values.Length, i + radius + 1);
            result[i] = (float)((prefix[to] - prefix[from]) / (to - from));
        }
        return result;
    }

    public static float[] LocalMax(float[] values, int radius)
    {
        var result = new float[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            int from = Math.Max(0, i - radius);
            int to = Math.Min(values.Length - 1, i + radius);
            float m = values[from];
            for (int j = from + 1; j <= to; j++) if (values[j] > m) m = values[j];
            result[i] = m;
        }
        return result;
    }

    // Phân vị (0..1) của một dãy; không làm đổi dãy gốc.
    public static float Percentile(IList<float> values, float fraction)
    {
        int n = values.Count;
        if (n == 0) return 0f;
        var copy = new float[n];
        for (int i = 0; i < n; i++) copy[i] = values[i];
        Array.Sort(copy);
        int index = (int)Math.Round(fraction * (n - 1));
        return copy[Math.Max(0, Math.Min(n - 1, index))];
    }

    // Trung vị trượt với cửa sổ 2 * radius + 1, giữ một mảng đã sắp xếp để mỗi bước chỉ tốn O(cửa sổ).
    // sorted là bộ đệm dài ít nhất 2 * radius + 1.
    public static void SlidingMedian(float[] source, float[] target, int count, int radius, float[] sorted)
    {
        int size = 0, lo = 0, hi = -1;
        for (int i = 0; i < count; i++)
        {
            int wantLo = Math.Max(0, i - radius), wantHi = Math.Min(count - 1, i + radius);
            while (hi < wantHi)
            {
                hi++;
                float v = source[hi];
                int p = size;
                while (p > 0 && sorted[p - 1] > v) { sorted[p] = sorted[p - 1]; p--; }
                sorted[p] = v;
                size++;
            }
            while (lo < wantLo)
            {
                float v = source[lo];
                int p = Array.BinarySearch(sorted, 0, size, v);
                if (p < 0)
                {
                    p = 0;
                    while (p < size - 1 && sorted[p] != v) p++;
                }
                for (int q = p; q < size - 1; q++) sorted[q] = sorted[q + 1];
                size--;
                lo++;
            }
            target[i] = sorted[size / 2];
        }
    }

    public static int Mod(int value, int modulus)
    {
        int r = value % modulus;
        return r < 0 ? r + modulus : r;
    }

    public static int FloorDiv(int value, int divisor)
    {
        return (value - Mod(value, divisor)) / divisor;
    }

    public static float Clamp01(float v)
    {
        return v < 0f ? 0f : (v > 1f ? 1f : v);
    }

    public static float Lerp(float a, float b, float t)
    {
        return a + (b - a) * t;
    }
}
