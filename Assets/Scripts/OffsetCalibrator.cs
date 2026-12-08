using System.Collections.Generic;
using FMODUnity;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Màn tự căn độ trễ âm thanh: game phát tiếng tích đều đặn, người chơi gõ phím theo,
// độ lệch trung bình giữa lúc gõ và lúc tiếng tích phát ra chính là độ trễ cần bù.
// Tiếng tích được tạo bằng code và phát qua FMOD Core, cùng đường với nhạc trong màn chơi.
public class OffsetCalibrator : MonoBehaviour
{
    private const int BeatMs = 600;         // 100 BPM
    private const int SampleRate = 48000;
    private const int WarmupTaps = 2;       // vài cú đầu để bắt nhịp, không tính
    private const int NeededTaps = 10;
    private const float MaxSpreadMs = 45f;  // gõ lệch nhau quá mức này thì coi như chưa đều tay

    // Gọi khi người chơi bấm Áp dụng, kèm độ trễ đo được (ms).
    public System.Action<int> onApply;

    private FMOD.Sound sound;
    private FMOD.Channel channel;
    private int latencyMs;

    private uint lastPosition;
    private float lastPositionTime;

    private readonly List<float> deviations = new List<float>();
    private int taps;
    private bool finished;
    private int result;

    private Image pulse;
    private TextMeshProUGUI status;
    private TextMeshProUGUI resultLabel;
    private Button applyButton;

    public static OffsetCalibrator Build(Canvas canvas)
    {
        Image dim = UIKit.Rect("CalibrationPopup", canvas.transform).gameObject.AddComponent<Image>();
        dim.color = UIKit.DimColor;
        UIKit.Stretch(dim.rectTransform);

        // Tắt trước khi gắn script để tiếng tích không tự phát lúc đang dựng giao diện.
        GameObject popup = dim.gameObject;
        popup.SetActive(false);
        OffsetCalibrator calibrator = popup.AddComponent<OffsetCalibrator>();

        // Nền đặc hẳn, vì bảng này nằm chồng lên bảng Cài đặt.
        Image card = UIKit.Panel("Card", dim.transform, new Color(0.06f, 0.05f, 0.13f, 1f));
        UIKit.Place(card.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(390f, 250f));

        TextMeshProUGUI title = UIKit.Label("Title", card.transform, "CĂN ĐỘ TRỄ", 22f, FontStyles.Bold, TextAlignmentOptions.Center);
        title.color = UIKit.Yellow;
        UIKit.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(360f, 30f));

        TextMeshProUGUI guide = UIKit.Label("Guide", card.transform,
            "Nghe tiếng tích rồi bấm Space đúng theo từng tiếng, như đang gõ nhịp. Nhắm mắt lại sẽ chính xác hơn.",
            11f, FontStyles.Normal, TextAlignmentOptions.Center);
        guide.color = UIKit.TextSoft;
        guide.enableWordWrapping = true;
        UIKit.Place(guide.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -48f), new Vector2(350f, 34f));

        calibrator.pulse = UIKit.Disc("Pulse", card.transform, UIKit.Yellow);
        RectTransform pulseRect = calibrator.pulse.rectTransform;
        pulseRect.anchorMin = pulseRect.anchorMax = new Vector2(0.5f, 1f);
        pulseRect.pivot = new Vector2(0.5f, 0.5f);
        pulseRect.anchoredPosition = new Vector2(0f, -116f);
        pulseRect.sizeDelta = new Vector2(44f, 44f);

        calibrator.status = UIKit.Label("Status", card.transform, string.Empty, 12f, FontStyles.Normal, TextAlignmentOptions.Center);
        UIKit.Place(calibrator.status.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -148f), new Vector2(350f, 18f));

        calibrator.resultLabel = UIKit.Label("Result", card.transform, string.Empty, 15f, FontStyles.Bold, TextAlignmentOptions.Center);
        calibrator.resultLabel.color = UIKit.Yellow;
        UIKit.Place(calibrator.resultLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -170f), new Vector2(350f, 22f));

        calibrator.applyButton = UIKit.Button("ApplyButton", card.transform, "Áp dụng", UIKit.Yellow, calibrator.Apply, 13f);
        UIKit.Place((RectTransform)calibrator.applyButton.transform, new Vector2(0.5f, 0f), new Vector2(-104f, 14f), new Vector2(94f, 30f));

        Button retry = UIKit.Button("RetryButton", card.transform, "Đo lại", Color.white, calibrator.Restart, 13f);
        UIKit.Place((RectTransform)retry.transform, new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(94f, 30f));

        Button close = UIKit.Button("CloseButton", card.transform, "Đóng", Color.white, () => popup.SetActive(false), 13f);
        UIKit.Place((RectTransform)close.transform, new Vector2(0.5f, 0f), new Vector2(104f, 14f), new Vector2(94f, 30f));

        return calibrator;
    }

    void OnEnable()
    {
        StartClick();
        Restart();
    }

    void OnDisable()
    {
        StopClick();
    }

    public void Restart()
    {
        // Bỏ chọn nút vừa bấm, nếu không Space sẽ bị hệ thống UI hiểu là bấm nút đó lần nữa.
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);

        deviations.Clear();
        taps = 0;
        finished = false;
        if (resultLabel != null) resultLabel.text = string.Empty;
        if (applyButton != null) applyButton.interactable = false;
        UpdateStatus();
    }

    private void Apply()
    {
        if (!finished) return;
        onApply?.Invoke(result);
        gameObject.SetActive(false);
    }

    #region Tiếng tích
    private void StartClick()
    {
        StopClick();
        FMOD.System core = RuntimeManager.CoreSystem;

        if (core.getDSPBufferSize(out uint bufferLength, out int bufferCount) == FMOD.RESULT.OK &&
            core.getSoftwareFormat(out int outputRate, out _, out _) == FMOD.RESULT.OK && outputRate > 0)
        {
            latencyMs = Mathf.RoundToInt(bufferLength * bufferCount * 1000f / outputRate);
        }

        // Một vòng lặp dài đúng một phách: tiếng tích ngắn ở đầu, phần còn lại im lặng.
        int samples = SampleRate * BeatMs / 1000;
        var data = new byte[samples * 2];
        int clickSamples = SampleRate * 40 / 1000;
        for (int i = 0; i < clickSamples; i++)
        {
            float t = i / (float)SampleRate;
            float envelope = Mathf.Exp(-t * 90f);
            short value = (short)(Mathf.Sin(2f * Mathf.PI * 1500f * t) * envelope * 26000f);
            data[i * 2] = (byte)(value & 0xff);
            data[i * 2 + 1] = (byte)((value >> 8) & 0xff);
        }

        var info = new FMOD.CREATESOUNDEXINFO();
        info.cbsize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(FMOD.CREATESOUNDEXINFO));
        info.length = (uint)data.Length;
        info.numchannels = 1;
        info.defaultfrequency = SampleRate;
        info.format = FMOD.SOUND_FORMAT.PCM16;

        FMOD.RESULT created = core.createSound(data,
            FMOD.MODE.OPENMEMORY | FMOD.MODE.OPENRAW | FMOD.MODE.LOOP_NORMAL | FMOD.MODE._2D, ref info, out sound);
        if (created != FMOD.RESULT.OK)
        {
            Debug.LogWarning("Không tạo được tiếng tích để căn độ trễ: " + created);
            return;
        }

        if (core.playSound(sound, default(FMOD.ChannelGroup), true, out channel) != FMOD.RESULT.OK)
        {
            sound.release();
            sound.clearHandle();
            return;
        }

        channel.setVolume(Mathf.Max(0.35f, PlayerPrefs.GetFloat("MusicVolume", 1f)));
        channel.setPaused(false);
        lastPosition = 0;
        lastPositionTime = Time.realtimeSinceStartup;
    }

    private void StopClick()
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
    }

    // Vị trí (ms, trong một phách) của âm thanh đang thực sự phát ra loa theo ước lượng của FMOD.
    // FMOD chỉ cập nhật vị trí theo từng khối âm thanh nên tự nội suy thêm giữa hai lần cập nhật.
    private float HeardPhaseMs()
    {
        if (!channel.hasHandle()) return -1f;
        if (channel.getPosition(out uint position, FMOD.TIMEUNIT.MS) != FMOD.RESULT.OK) return -1f;

        float now = Time.realtimeSinceStartup;
        if (position != lastPosition)
        {
            lastPosition = position;
            lastPositionTime = now;
        }

        float estimated = position + Mathf.Min((now - lastPositionTime) * 1000f, 30f) - latencyMs;
        return Mathf.Repeat(estimated, BeatMs);
    }
    #endregion

    void Update()
    {
        float phase = HeardPhaseMs();
        if (phase < 0f) return;

        // Chấm tròn loé lên theo từng tiếng tích.
        if (pulse != null)
        {
            float flash = Mathf.Exp(-phase / 110f);
            pulse.rectTransform.localScale = Vector3.one * (1f + 0.45f * flash);
            Color color = UIKit.Yellow;
            color.a = 0.35f + 0.65f * flash;
            pulse.color = color;
        }

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            gameObject.SetActive(false);
            return;
        }

        if (finished) return;

        bool tapped = Input.GetKeyDown(KeyCode.Space)
            || Input.GetKeyDown(GameSettings.Key(GameAction.Top))
            || Input.GetKeyDown(GameSettings.Key(GameAction.Bottom));
        if (!tapped) return;

        taps++;
        if (taps > WarmupTaps)
        {
            // Lệch so với tiếng tích gần nhất: dương = gõ sau tiếng tích.
            deviations.Add(phase < BeatMs * 0.5f ? phase : phase - BeatMs);
        }

        if (deviations.Count >= NeededTaps) Finish();
        else UpdateStatus();
    }

    private void Finish()
    {
        var sorted = new List<float>(deviations);
        sorted.Sort();
        float median = (sorted[sorted.Count / 2] + sorted[(sorted.Count - 1) / 2]) * 0.5f;

        // Bỏ những cú gõ hụt hẳn rồi lấy trung bình phần còn lại.
        float sum = 0f, sumSquares = 0f;
        int kept = 0;
        foreach (float value in sorted)
        {
            if (Mathf.Abs(value - median) > 100f) continue;
            sum += value;
            sumSquares += value * value;
            kept++;
        }

        float mean = sum / Mathf.Max(1, kept);
        float spread = Mathf.Sqrt(Mathf.Max(0f, sumSquares / Mathf.Max(1, kept) - mean * mean));

        if (kept < NeededTaps - 3 || spread > MaxSpreadMs)
        {
            deviations.Clear();
            taps = 0;
            resultLabel.text = string.Empty;
            status.text = "Gõ chưa đều tay nên kết quả chưa tin được. Hãy gõ lại theo tiếng tích.";
            return;
        }

        result = Mathf.Clamp(Mathf.RoundToInt(mean), GameSettings.MinAudioOffsetMs, GameSettings.MaxAudioOffsetMs);
        finished = true;
        status.text = "Xong. Bấm Áp dụng để dùng giá trị này.";
        resultLabel.text = $"Độ trễ đo được: {result:+0;-0;0} ms";
        applyButton.interactable = true;
    }

    private void UpdateStatus()
    {
        if (status == null) return;
        status.text = (taps <= WarmupTaps && deviations.Count == 0)
            ? "Bắt đầu gõ khi đã bắt được nhịp."
            : $"Đã gõ {deviations.Count} / {NeededTaps}";
    }
}
