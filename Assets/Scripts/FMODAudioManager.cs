using UnityEngine;
using UnityEngine.UI;
using FMODUnity;

public class FMODAudioManager : MonoBehaviour
{
    [Header("UI Panels")]
    public GameObject settingsPanel;

    [Header("UI Controls")]
    public Slider musicSlider;
    public Slider sfxSlider;
    public Toggle muteToggle;
    public Slider offsetSlider;
    public TMPro.TextMeshProUGUI offsetLabel;

    private const string MusicVolumeKey = "MusicVolume";
    private const string SfxVolumeKey = "SfxVolume";
    private const string AudioEnabledKey = "AudioEnabled";

    [Header("Tiếp tục sau tạm dừng")]
    [Tooltip("Đếm ngược mấy số trước khi chạy lại (0 = chạy lại ngay).")]
    public int resumeCountdown = 3;
    public float countdownStepSeconds = 0.55f;

    private bool resuming;
    private TMPro.TextMeshProUGUI countdownLabel;

    private FMOD.Studio.VCA musicVCA;
    private FMOD.Studio.VCA sfxVCA;

    void Start()
    {
        musicVCA = RuntimeManager.GetVCA("vca:/Music");
        sfxVCA = RuntimeManager.GetVCA("vca:/SFX");

        InitializeUIControls();

        if (settingsPanel != null)
        {
            settingsPanel.SetActive(false);
        }
    }

    private void InitializeUIControls()
    {
        // Đọc lại cài đặt đã lưu để không bị reset về 100% mỗi lần vào màn.
        float musicVolume = PlayerPrefs.GetFloat(MusicVolumeKey, 1f);
        float sfxVolume = PlayerPrefs.GetFloat(SfxVolumeKey, 1f);
        bool audioEnabled = PlayerPrefs.GetInt(AudioEnabledKey, 1) == 1;

        if (musicSlider != null)
        {
            musicSlider.onValueChanged.RemoveAllListeners();
            musicSlider.value = musicVolume;
            musicSlider.onValueChanged.AddListener(SetMusicVolume);
        }

        if (sfxSlider != null)
        {
            sfxSlider.onValueChanged.RemoveAllListeners();
            sfxSlider.value = sfxVolume;
            sfxSlider.onValueChanged.AddListener(SetSFXVolume);
        }

        if (muteToggle != null)
        {
            muteToggle.onValueChanged.RemoveAllListeners();
            muteToggle.isOn = audioEnabled;
            muteToggle.onValueChanged.AddListener(SetMute);
        }

        if (offsetSlider != null)
        {
            offsetSlider.onValueChanged.RemoveAllListeners();
            offsetSlider.wholeNumbers = true;
            offsetSlider.minValue = GameSettings.MinAudioOffsetMs;
            offsetSlider.maxValue = GameSettings.MaxAudioOffsetMs;
            offsetSlider.value = GameSettings.AudioOffsetMs;
            offsetSlider.onValueChanged.AddListener(SetAudioOffset);
        }
        UpdateOffsetLabel();

        musicVCA.setVolume(musicVolume);
        sfxVCA.setVolume(sfxVolume);
        RuntimeManager.MuteAllEvents(!audioEnabled);
    }

    void Update()
    {
        // Không mở bảng Settings nếu game đã kết thúc
        if (FMOD_Spawner.instance != null && FMOD_Spawner.instance.IsGameEnded) return;

        // Bảng đổi phím đang mở thì Esc thuộc về nó (huỷ chờ phím / đóng bảng), không bỏ tạm dừng.
        if (Input.GetKeyDown(KeyCode.Escape) && !KeyRebinder.CapturesEscape)
        {
            ToggleSettingsPanel();
        }
    }

    public void ToggleSettingsPanel()
    {
        if (settingsPanel == null || resuming) return;

        bool isOpening = !settingsPanel.activeSelf;
        settingsPanel.SetActive(isOpening);
        if (isOpening) UISound.Pause();
        else UISound.Resume();

        if (isOpening)
        {
            Time.timeScale = 0f;
            RuntimeManager.PauseAllEvents(true);
        }
        else
        {
            // Không chạy lại ngay: đếm ngược để người chơi kịp đặt tay và bắt lại nhịp.
            StartCoroutine(ResumeAfterCountdown());
        }
    }

    private System.Collections.IEnumerator ResumeAfterCountdown()
    {
        resuming = true;
        PlayerPrefs.Save();

        TMPro.TextMeshProUGUI label = GetCountdownLabel();
        for (int n = resumeCountdown; n >= 1; n--)
        {
            if (label != null)
            {
                label.gameObject.SetActive(true);
                label.text = n.ToString();
            }

            // Mỗi số phóng to rồi thu về trong lúc chờ.
            float t = 0f;
            while (t < countdownStepSeconds)
            {
                t += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                if (label != null) label.transform.localScale = Vector3.one * Mathf.Lerp(1.5f, 1f, Mathf.Clamp01(t / 0.2f));
                yield return null;
            }
        }

        if (label != null) label.gameObject.SetActive(false);
        resuming = false;

        // Trong lúc đếm, người chơi có thể đã bấm Chơi lại / Chọn bài và rời màn.
        if (FMOD_Spawner.instance != null && FMOD_Spawner.instance.IsGameEnded) yield break;

        Time.timeScale = (PlayerController.instance != null) ? PlayerController.instance.ActiveTimeScale : 1f;
        RuntimeManager.PauseAllEvents(false);
    }

    private TMPro.TextMeshProUGUI GetCountdownLabel()
    {
        if (countdownLabel != null) return countdownLabel;

        Canvas canvas = UIKit.FindCanvas(gameObject.scene);
        if (canvas == null) return null;

        countdownLabel = UIKit.Label("ResumeCountdown", canvas.transform, string.Empty, 120f,
            TMPro.FontStyles.Bold, TMPro.TextAlignmentOptions.Center);
        countdownLabel.color = UIKit.Yellow;
        UIKit.Outline(countdownLabel, 0.25f);
        UIKit.Place(countdownLabel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 20f), new Vector2(300f, 160f));
        return countdownLabel;
    }

    public void SetMusicVolume(float volume)
    {
        musicVCA.setVolume(volume);
        FMOD_Spawner.instance?.SetChartMusicVolume(volume);
        PlayerPrefs.SetFloat(MusicVolumeKey, volume);
    }

    public void SetSFXVolume(float volume)
    {
        sfxVCA.setVolume(volume);
        PlayerPrefs.SetFloat(SfxVolumeKey, volume);
    }

    // Độ trễ âm thanh (ms). Dương = note đến muộn hơn, dùng khi bạn thấy mình hay bấm trễ.
    public void SetAudioOffset(float offsetMs)
    {
        GameSettings.AudioOffsetMs = Mathf.RoundToInt(offsetMs);
        UpdateOffsetLabel();
    }

    private void UpdateOffsetLabel()
    {
        if (offsetLabel != null)
        {
            offsetLabel.text = $"{GameSettings.AudioOffsetMs:+0;-0;0} ms";
        }
    }

    public void SetMute(bool isAudioEnabled)
    {
        // Giữ nguyên logic Toggle của bạn: tích chọn (true) = Bật tiếng, bỏ tích (false) = Tắt tiếng
        RuntimeManager.MuteAllEvents(!isAudioEnabled);
        PlayerPrefs.SetInt(AudioEnabledKey, isAudioEnabled ? 1 : 0);
    }
}