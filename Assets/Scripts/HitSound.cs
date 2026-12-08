using FMODUnity;
using UnityEngine;

// Tiếng đánh trúng quái, tổng hợp bằng code: một cú "bốp" đanh gọn kiểu vỗ tay / snare như các game
// nhịp điệu arcade. Không ngân thành nốt nhạc nên không chọi với giai điệu của bài.
public static class HitSound
{
    private static FMOD.Sound top, bottom, miss, fever;
    private static bool ready;
    private static bool failed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        ready = failed = false;
        top.clearHandle();
        bottom.clearHandle();
        miss.clearHandle();
        fever.clearHandle();
    }

    // Các hàm trả về false nếu không phát được (để nơi gọi dùng tiếng dự phòng).
    // Nhỏ hơn nhạc một chút để nghe như một lớp gõ đệm chứ không lấn bài hát.
    public static bool Play(bool topLane) { return Play(topLane ? 0 : 1, 0.6f); }

    // Đánh hụt / bị quái đụng: tiếng "phụp" đục, trầm, nhỏ.
    public static bool Miss() { return Play(2, 0.5f); }

    // Vào Fever: tiếng quét lên kèm chùm nốt sáng.
    public static bool Fever() { return Play(3, 0.7f); }

    private static bool Play(int which, float volume)
    {
        if (failed) return false;
        if (PlayerPrefs.GetInt("AudioEnabled", 1) != 1) return true;

        float sfx = PlayerPrefs.GetFloat("SfxVolume", 1f);
        if (sfx <= 0.001f) return true;

        if (!ready) Build();
        FMOD.Sound sound = which == 0 ? top : (which == 1 ? bottom : (which == 2 ? miss : fever));
        if (!sound.hasHandle())
        {
            failed = true;
            return false;
        }

        FMOD.Channel channel;
        if (RuntimeManager.CoreSystem.playSound(sound, default(FMOD.ChannelGroup), true, out channel) != FMOD.RESULT.OK) return false;
        channel.setVolume(volume * sfx);
        channel.setPaused(false);
        return true;
    }

    private static void Build()
    {
        ready = true;

        // Kiểu tiếng đánh của game nhịp điệu arcade: một cú "bốp" đanh, gọn - lai giữa vỗ tay và trống snare.
        // Gồm ba lớp: tiếng nổ sáng (nhiễu lọc quanh 3 kHz, vài xung dồn sát nhau như vỗ tay),
        // tiếng "tách" rất ngắn lúc chạm, và một cú đấm trầm làm thân tiếng.
        top = Slap(3400f, 250f, 0.6f);     // làn trên sáng hơn một chút
        bottom = Slap(2700f, 190f, 0.85f); // làn dưới dày hơn một chút
        miss = Thud();
        fever = Riser();
    }

    // Tiếng hụt: nhiễu đã lọc mất phần cao (nghe đục) cộng một nốt trầm tụt xuống.
    private static FMOD.Sound Thud()
    {
        const int rate = 44100;
        const float seconds = 0.2f;
        int samples = Mathf.CeilToInt(rate * seconds);

        var random = new System.Random(23);
        var dull = new float[samples];
        float smooth = 0f;
        for (int i = 0; i < samples; i++)
        {
            float white = (float)random.NextDouble() * 2f - 1f;
            smooth += (white - smooth) * 0.07f; // thông thấp quanh 500 Hz
            dull[i] = smooth * 4f;
        }

        return UISound.Create(seconds, t =>
        {
            int i = Mathf.Clamp(Mathf.RoundToInt(t * rate), 0, samples - 1);
            float air = dull[i] * Mathf.Exp(-t * 22f) * 0.5f;
            float drop = UISound.Tone(t, 170f, -520f, 18f) * 0.6f;
            return (float)System.Math.Tanh((air + drop) * 1.2f) * 0.7f;
        });
    }

    // Tiếng vào Fever: nhiễu sáng quét mạnh dần rồi bốn nốt đi lên của một hợp âm trưởng.
    private static FMOD.Sound Riser()
    {
        const int rate = 44100;
        const float seconds = 0.7f;
        int samples = Mathf.CeilToInt(rate * seconds);

        var random = new System.Random(31);
        var bright = new float[samples];
        float previous = 0f;
        for (int i = 0; i < samples; i++)
        {
            float white = (float)random.NextDouble() * 2f - 1f;
            bright[i] = white - previous;
            previous = white;
        }

        float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
        return UISound.Create(seconds, t =>
        {
            int i = Mathf.Clamp(Mathf.RoundToInt(t * rate), 0, samples - 1);
            // Nhiễu to dần trong 0,18 giây đầu rồi tắt.
            float swell = t < 0.18f ? (t / 0.18f) * (t / 0.18f) : Mathf.Exp(-(t - 0.18f) * 14f);
            float sum = bright[i] * swell * 0.16f;
            for (int n = 0; n < notes.Length; n++)
            {
                float start = 0.12f + n * 0.055f;
                sum += UISound.Tone(t - start, notes[n], 0f, 7f) * 0.2f;
                sum += UISound.Tone(t - start, notes[n] * 2f, 0f, 11f) * 0.07f;
            }
            return (float)System.Math.Tanh(sum * 1.3f) * 0.8f;
        });
    }

    private static FMOD.Sound Slap(float snapHz, float bodyHz, float bodyGain)
    {
        const int rate = 44100;
        const float seconds = 0.15f;
        int samples = Mathf.CeilToInt(rate * seconds);

        // Nhiễu trắng qua bộ lọc thông dải (state-variable) để có màu "bốp" thay vì "xì".
        var random = new System.Random(11);
        var band = new float[samples];
        var crack = new float[samples];
        float f = 2f * Mathf.Sin(Mathf.PI * snapHz / rate);
        const float damping = 1.1f;
        float low = 0f, mid = 0f, previous = 0f;
        for (int i = 0; i < samples; i++)
        {
            float white = (float)random.NextDouble() * 2f - 1f;
            low += f * mid;
            float high = white - low - damping * mid;
            mid += f * high;
            band[i] = mid;
            crack[i] = white - previous; // thông cao: phần "tách" lúc chạm
            previous = white;
        }

        return UISound.Create(seconds, t =>
        {
            int i = Mathf.Clamp(Mathf.RoundToInt(t * rate), 0, samples - 1);

            // Ba xung dồn sát nhau (0, 8, 16 ms) rồi một đuôi ngắn: đặc trưng của tiếng vỗ tay.
            float burst = Pulse(t, 0f, 420f) + 0.7f * Pulse(t, 0.008f, 420f) + 0.55f * Pulse(t, 0.016f, 300f);
            float tail = Pulse(t, 0.016f, 48f) * 0.45f;
            float snap = band[i] * (burst + tail) * 0.75f;

            float click = crack[i] * Mathf.Exp(-t * 700f) * 0.45f;
            float body = UISound.Tone(t, bodyHz, -bodyHz * 4f, 42f) * bodyGain;

            // Nén nhẹ để tiếng chắc và không vỡ.
            float mixed = snap + click + body;
            return (float)System.Math.Tanh(mixed * 1.4f) * 0.8f;
        });
    }

    private static float Pulse(float t, float start, float decay)
    {
        return t < start ? 0f : Mathf.Exp(-(t - start) * decay);
    }
}
