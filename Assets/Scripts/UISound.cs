using FMODUnity;
using UnityEngine;

// Âm thanh giao diện: rê chuột, bấm nút, chuyển lựa chọn, xác nhận.
// Tiếng được tổng hợp bằng code rồi phát thẳng qua FMOD nên không cần file âm thanh nào.
public static class UISound
{
    private const int SampleRate = 44100;

    private static FMOD.Sound hover, click, move, confirm, assign, pause, resume;
    private static bool ready;
    private static int lastHoverFrame = -1;
    private static float lastTickTime = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        // Mỗi lần vào Play, FMOD được tạo lại nên các tiếng cũ không còn dùng được.
        ready = false;
        hover.clearHandle();
        click.clearHandle();
        move.clearHandle();
        confirm.clearHandle();
        assign.clearHandle();
        pause.clearHandle();
        resume.clearHandle();
        lastHoverFrame = -1;
        lastTickTime = -1f;
    }

    public static void Hover()
    {
        // Nhiều nút chồng nhau có thể báo rê chuột trong cùng một khung hình.
        if (lastHoverFrame == Time.frameCount) return;
        lastHoverFrame = Time.frameCount;
        Play(ref hover, 0.35f);
    }

    // Kéo thanh trượt: tiếng tích nhỏ, giãn cách để không thành tràng liên thanh.
    public static void Tick()
    {
        if (Time.unscaledTime - lastTickTime < 0.07f) return;
        lastTickTime = Time.unscaledTime;
        Play(ref hover, 0.3f);
    }

    public static void Assign() { Play(ref assign, 0.65f); }  // gán xong một phím
    public static void Pause() { Play(ref pause, 0.6f); }     // mở bảng tạm dừng
    public static void Resume() { Play(ref resume, 0.6f); }   // đóng bảng tạm dừng

    public static void Click() { Play(ref click, 0.7f); }
    public static void Move() { Play(ref move, 0.55f); }
    public static void Confirm() { Play(ref confirm, 0.75f); }

    private static void Play(ref FMOD.Sound sound, float volume)
    {
        if (!Application.isPlaying) return;
        if (PlayerPrefs.GetInt("AudioEnabled", 1) != 1) return;

        float sfx = PlayerPrefs.GetFloat("SfxVolume", 1f);
        if (sfx <= 0.001f) return;

        if (!ready) Build();
        if (!sound.hasHandle()) return;

        FMOD.System core = RuntimeManager.CoreSystem;
        FMOD.Channel channel;
        if (core.playSound(sound, default(FMOD.ChannelGroup), true, out channel) != FMOD.RESULT.OK) return;
        channel.setVolume(volume * sfx);
        channel.setPaused(false);
    }

    private static void Build()
    {
        ready = true;
        // Rê chuột: tiếng tách rất ngắn, cao.
        hover = Create(0.035f, t => Tone(t, 1700f, 0f, 110f) * 0.5f);
        // Bấm: tiếng "bíp" trượt nhẹ lên.
        click = Create(0.09f, t => (Tone(t, 720f, 2600f, 38f) + 0.35f * Tone(t, 1440f, 5200f, 55f)) * 0.6f);
        // Chuyển lựa chọn: tiếng gõ trầm hơn tiếng bấm.
        move = Create(0.06f, t => Tone(t, 520f, 900f, 60f) * 0.6f);
        // Xác nhận: ba nốt đi lên.
        confirm = Create(0.34f, t =>
            (Tone(t, 660f, 0f, 16f) + Tone(t - 0.07f, 880f, 0f, 16f) + Tone(t - 0.14f, 1320f, 0f, 11f)) * 0.42f);
        // Gán phím xong: hai nốt đi lên, ngắn.
        assign = Create(0.16f, t => (Tone(t, 780f, 0f, 30f) + Tone(t - 0.06f, 1170f, 0f, 26f)) * 0.45f);
        // Tạm dừng: hai nốt đi xuống; tiếp tục: hai nốt đi lên.
        pause = Create(0.2f, t => (Tone(t, 620f, 0f, 24f) + Tone(t - 0.08f, 415f, 0f, 20f)) * 0.45f);
        resume = Create(0.2f, t => (Tone(t, 415f, 0f, 24f) + Tone(t - 0.08f, 620f, 0f, 20f)) * 0.45f);
    }

    // Một nốt sin bắt đầu tại t = 0: tần số trượt theo "slide" (Hz mỗi giây), tắt dần theo "decay".
    internal static float Tone(float t, float frequency, float slide, float decay)
    {
        if (t < 0f) return 0f;
        float attack = Mathf.Clamp01(t / 0.003f); // vào êm để không bị lụp bụp
        float phase = 2f * Mathf.PI * (frequency * t + 0.5f * slide * t * t);
        return Mathf.Sin(phase) * Mathf.Exp(-t * decay) * attack;
    }

    internal static FMOD.Sound Create(float seconds, System.Func<float, float> wave)
    {
        int samples = Mathf.CeilToInt(SampleRate * seconds);
        var data = new byte[samples * 2];
        int fadeStart = samples - SampleRate / 200; // 5 ms cuối hạ về 0
        for (int i = 0; i < samples; i++)
        {
            float value = Mathf.Clamp(wave(i / (float)SampleRate), -1f, 1f);
            if (i > fadeStart) value *= (samples - i) / (float)(samples - fadeStart);
            short pcm = (short)(value * 30000f);
            data[i * 2] = (byte)(pcm & 0xff);
            data[i * 2 + 1] = (byte)((pcm >> 8) & 0xff);
        }

        var info = new FMOD.CREATESOUNDEXINFO();
        info.cbsize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(FMOD.CREATESOUNDEXINFO));
        info.length = (uint)data.Length;
        info.numchannels = 1;
        info.defaultfrequency = SampleRate;
        info.format = FMOD.SOUND_FORMAT.PCM16;

        FMOD.Sound sound;
        FMOD.RESULT result = RuntimeManager.CoreSystem.createSound(data,
            FMOD.MODE.OPENMEMORY | FMOD.MODE.OPENRAW | FMOD.MODE.CREATESAMPLE | FMOD.MODE.LOOP_OFF | FMOD.MODE._2D,
            ref info, out sound);
        if (result != FMOD.RESULT.OK)
        {
            Debug.LogWarning("Không tạo được âm thanh giao diện: " + result);
            sound.clearHandle();
        }
        return sound;
    }
}
