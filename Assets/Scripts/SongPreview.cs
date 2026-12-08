using FMODUnity;
using UnityEngine;

// Phát thử một đoạn của bài hát ở màn chọn bài (khi rê chuột vào thẻ bài).
// Dùng FMOD Core phát thẳng file trong StreamingAssets, giống cách màn chơi phát nhạc.
public class SongPreview : MonoBehaviour
{
    [Tooltip("Bắt đầu nghe thử từ vị trí này của bài (0-1), thường là gần điệp khúc.")]
    [Range(0f, 0.9f)] public float startAt = 0.3f;
    [Range(0f, 1f)] public float volume = 0.7f;
    public float fadeTime = 0.35f;

    private FMOD.Sound sound;
    private FMOD.Channel channel;
    private SongChart current;
    private float fade;
    private bool stopping;

    public void Play(SongChart chart)
    {
        if (chart == null || chart == current) return;
        StopImmediate();

        // Người chơi đã tắt tiếng thì không tự phát gì cả.
        if (PlayerPrefs.GetInt("AudioEnabled", 1) != 1) return;

        string path = System.IO.Path.Combine(Application.streamingAssetsPath, chart.audioFile);
        FMOD.System core = RuntimeManager.CoreSystem;

        if (core.createSound(path, FMOD.MODE.CREATESTREAM | FMOD.MODE.LOOP_NORMAL | FMOD.MODE._2D, out sound) != FMOD.RESULT.OK)
        {
            return;
        }

        if (core.playSound(sound, default(FMOD.ChannelGroup), true, out channel) != FMOD.RESULT.OK)
        {
            sound.release();
            sound.clearHandle();
            return;
        }

        channel.setPosition((uint)Mathf.Max(0f, chart.lengthMs * startAt), FMOD.TIMEUNIT.MS);
        channel.setVolume(0f);
        channel.setPaused(false);

        current = chart;
        fade = 0f;
        stopping = false;
    }

    // Tắt dần rồi dừng.
    public void Stop()
    {
        if (current != null) stopping = true;
    }

    void Update()
    {
        if (current == null) return;

        float step = Mathf.Min(Time.unscaledDeltaTime, 0.05f) / Mathf.Max(0.01f, fadeTime);
        fade = Mathf.MoveTowards(fade, stopping ? 0f : 1f, step);
        channel.setVolume(fade * volume * PlayerPrefs.GetFloat("MusicVolume", 1f));

        if (stopping && fade <= 0f) StopImmediate();
    }

    private void StopImmediate()
    {
        if (channel.hasHandle())
        {
            channel.stop();
            channel.clearHandle();
        }
        if (sound.hasHandle())
        {
            sound.release();
            sound.clearHandle();
        }
        current = null;
        stopping = false;
    }

    void OnDisable()
    {
        StopImmediate();
    }
}
