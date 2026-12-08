using FMODUnity;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Tự hoàn thiện giao diện mỗi khi một scene được nạp: menu chính có tiêu đề và nút thoát,
// màn chơi có thanh tiến độ bài hát, bảng tạm dừng và bảng kết quả có đủ nút điều hướng.
// Làm bằng code nên không cần sửa tay trong scene; muốn tắt thì đặt Enabled = false.
public static class UIBootstrap
{
    public static bool Enabled = true;

    // Đổi tên game hiển thị ở menu chính tại đây.
    public const string GameTitle = "RHYTHM RUSH";
    public const string GameTagline = "Bấm theo nhịp, đánh bay quái vật!";

    public const string MenuScene = "Menu";
    public const string SongSelectScene = "LevelSelectScene";

    private static int lastHandledScene = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register()
    {
        lastHandledScene = -1;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void HandleFirstScene()
    {
        Handle(SceneManager.GetActiveScene());
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Handle(scene);
    }

    private static void Handle(Scene scene)
    {
        if (!Enabled || !scene.IsValid() || scene.handle == lastHandledScene) return;
        lastHandledScene = scene.handle;

        if (scene.name == MenuScene)
        {
            BuildMainMenu(scene);
        }
        else if (FMOD_Spawner.instance != null && FMOD_Spawner.instance.gameObject.scene == scene)
        {
            BuildGameplay(scene);
        }
    }

    #region Menu chính
    private static void BuildMainMenu(Scene scene)
    {
        Canvas canvas = UIKit.FindCanvas(scene);
        if (canvas == null) return;
        UIKit.ScaleWithScreen(canvas);

        // Dải tối mờ phía trên để tiêu đề nổi khỏi hình nền.
        Image band = UIKit.Rect("TitleBand", canvas.transform).gameObject.AddComponent<Image>();
        band.color = new Color(0.05f, 0.03f, 0.12f, 0.45f);
        band.raycastTarget = false;
        RectTransform bandRect = band.rectTransform;
        bandRect.anchorMin = new Vector2(0f, 1f);
        bandRect.anchorMax = new Vector2(1f, 1f);
        bandRect.pivot = new Vector2(0.5f, 1f);
        bandRect.offsetMin = new Vector2(0f, -112f);
        bandRect.offsetMax = Vector2.zero;
        bandRect.SetAsFirstSibling();

        TextMeshProUGUI title = UIKit.Label("Title", canvas.transform, GameTitle, 58f, FontStyles.Bold, TextAlignmentOptions.Center);
        title.color = UIKit.Yellow;
        title.characterSpacing = 6f;
        UIKit.Outline(title, 0.22f);
        UIKit.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(800f, 70f));

        TextMeshProUGUI tagline = UIKit.Label("Tagline", canvas.transform, GameTagline, 15f, FontStyles.Normal, TextAlignmentOptions.Center);
        UIKit.Outline(tagline, 0.18f);
        UIKit.Place(tagline.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -80f), new Vector2(800f, 24f));

        // Nút Play có sẵn trong scene: thêm phản hồi và cho "thở" nhẹ để hút mắt.
        foreach (Button existing in canvas.GetComponentsInChildren<Button>(true))
        {
            if (existing.TryGetComponent(out ButtonFeel _)) continue;
            ButtonFeel feel = existing.gameObject.AddComponent<ButtonFeel>();
            feel.pulse = 0.06f;
        }

        TextMeshProUGUI hint = UIKit.Label("Hint", canvas.transform, ControlsHint(), 11f, FontStyles.Normal, TextAlignmentOptions.Center);
        UIKit.Outline(hint, 0.18f);
        // Lệch sang trái để nhường chỗ cho ba nút ở góc dưới phải.
        UIKit.Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(-150f, 18f), new Vector2(520f, 20f));

        Button quit = UIKit.Button("QuitButton", canvas.transform, "Thoát", Color.white, QuitGame, 13f);
        UIKit.Place((RectTransform)quit.transform, new Vector2(1f, 0f), new Vector2(-14f, 14f), new Vector2(84f, 30f));

        GameObject settings = BuildSettingsPopup(canvas);
        settings.GetComponent<KeyRebinder>().onChanged = () => hint.text = ControlsHint();
        Button open = UIKit.Button("SettingsButton", canvas.transform, "Cài đặt", Color.white, () => settings.SetActive(true), 13f);
        UIKit.Place((RectTransform)open.transform, new Vector2(1f, 0f), new Vector2(-106f, 14f), new Vector2(84f, 30f));
        settings.transform.SetAsLastSibling();

        // Hướng dẫn cho người mới: nút "thở" cho tới khi đã mở xem một lần.
        System.Action refreshHowTo;
        GameObject howTo = BuildHowToPopup(canvas, out refreshHowTo);
        Button help = null;
        help = UIKit.Button("HowToButton", canvas.transform, "Hướng dẫn", UIKit.Yellow, () =>
        {
            refreshHowTo();
            howTo.transform.SetAsLastSibling();
            howTo.SetActive(true);
            PlayerPrefs.SetInt("TutorialSeen", 1);
            help.GetComponent<ButtonFeel>().pulse = 0f;
        }, 13f);
        UIKit.Place((RectTransform)help.transform, new Vector2(1f, 0f), new Vector2(-198f, 14f), new Vector2(92f, 30f));
        if (PlayerPrefs.GetInt("TutorialSeen", 0) == 0) help.GetComponent<ButtonFeel>().pulse = 0.08f;
    }

    // Bảng hướng dẫn cách chơi. Chữ được viết lại mỗi lần mở để luôn đúng phím đang gán.
    private static GameObject BuildHowToPopup(Canvas canvas, out System.Action refresh)
    {
        Image dim = UIKit.Rect("HowToPopup", canvas.transform).gameObject.AddComponent<Image>();
        dim.color = UIKit.DimColor;
        UIKit.Stretch(dim.rectTransform);
        GameObject popup = dim.gameObject;

        const float rowHeight = 34f;
        const int rowCount = 7;
        Image card = UIKit.Panel("Card", dim.transform, new Color(0.06f, 0.05f, 0.13f, 1f));
        UIKit.Place(card.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(560f, 54f + rowCount * rowHeight + 54f));

        TextMeshProUGUI title = UIKit.Label("Title", card.transform, "CÁCH CHƠI", 22f, FontStyles.Bold, TextAlignmentOptions.Center);
        title.color = UIKit.Yellow;
        UIKit.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(360f, 30f));

        var labels = new TextMeshProUGUI[rowCount];
        for (int i = 0; i < rowCount; i++)
        {
            float y = -52f - i * rowHeight;

            Image icon;
            if (i == 2) icon = HowToIcon(card.transform, NoteDecor.Spike, Color.white);
            else if (i == 3) icon = HowToIcon(card.transform, NoteDecor.Heart, Color.white);
            else if (i == 4) icon = HowToIcon(card.transform, NoteDecor.MusicNote, Color.white);
            else if (i == 1) icon = HowToIcon(card.transform, UIKit.Rounded, UIKit.Yellow);
            else if (i == 5) icon = HowToIcon(card.transform, UIKit.Circle, new Color(0.7f, 0.45f, 1f, 1f));
            else if (i == 6) icon = HowToIcon(card.transform, UIKit.Rounded, UIKit.Pink);
            else icon = HowToIcon(card.transform, UIKit.Circle, UIKit.Cyan);

            bool bar = (i == 1 || i == 6); // vệt giữ và thanh Fever là hình thanh dẹt
            if (bar) icon.type = Image.Type.Sliced;
            UIKit.Place(icon.rectTransform, new Vector2(0f, 1f), new Vector2(24f, y - (bar ? 9f : 2f)), bar ? new Vector2(26f, 10f) : new Vector2(26f, 26f));

            TextMeshProUGUI label = UIKit.Label("Row" + i, card.transform, string.Empty, 11.5f);
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.richText = true;
            UIKit.Place(label.rectTransform, new Vector2(0f, 1f), new Vector2(62f, y), new Vector2(474f, rowHeight - 4f));
            labels[i] = label;
        }

        refresh = () =>
        {
            string top = Keycap(GameAction.Top), bottom = Keycap(GameAction.Bottom);
            labels[0].text = $"<b>Đánh quái:</b> {top} cho làn trên, {bottom} cho làn dưới. Bấm đúng lúc quái chạm vòng tròn; càng chuẩn càng nhiều điểm.";
            labels[1].text = "<b>Quái kéo vệt vàng:</b> bấm rồi giữ phím tới hết vệt mới thả.";
            labels[2].text = $"<b>Gai:</b> không đánh được, phải né. Gai ở dưới thì bấm {top} nhảy qua; gai ở trên thì đừng nhảy.";
            labels[3].text = "<b>Tim:</b> đánh trúng để hồi máu. Bỏ lỡ không bị phạt.";
            labels[4].text = "<b>Nốt nhạc:</b> đang ở đúng làn lúc nó bay tới là tự nhặt, mỗi nốt +50 điểm.";
            labels[5].text = "<b>Quái to và boss:</b> quái to dừng trước mặt thì bấm liên tục phím nào cũng được. Cuối bài boss xuất hiện và bắn quái ra.";
            labels[6].text = $"<b>Fever và kỹ năng:</b> đánh trúng liên tục cho đầy thanh FEVER để nhân điểm. {Keycap(GameAction.Slow)} làm chậm, {Keycap(GameAction.Filter)} lọc âm, Esc tạm dừng.";
        };
        refresh();

        Button close = UIKit.Button("CloseButton", card.transform, "Đã hiểu", UIKit.Yellow, () => popup.SetActive(false));
        UIKit.Place((RectTransform)close.transform, new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(120f, 30f));

        popup.SetActive(false);
        return popup;
    }

    private static Image HowToIcon(Transform parent, Sprite sprite, Color color)
    {
        Image icon = UIKit.Rect("Icon", parent).gameObject.AddComponent<Image>();
        icon.sprite = sprite;
        icon.color = color;
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        return icon;
    }

    // Tên phím tô vàng để nổi trong câu hướng dẫn.
    private static string Keycap(GameAction action)
    {
        return $"<color=#FFD140><b>[{GameSettings.KeyName(GameSettings.Key(action))}]</b></color>";
    }

    // Dòng hướng dẫn phím ở menu chính, theo đúng phím người chơi đang gán.
    private static string ControlsHint()
    {
        string top = GameSettings.KeyName(GameSettings.Key(GameAction.Top));
        string bottom = GameSettings.KeyName(GameSettings.Key(GameAction.Bottom));
        string slow = GameSettings.KeyName(GameSettings.Key(GameAction.Slow));
        string filter = GameSettings.KeyName(GameSettings.Key(GameAction.Filter));
        return $"{top} / {bottom}: đánh quái      {slow}, {filter}: kỹ năng      Esc: tạm dừng";
    }

    // Bảng cài đặt ở menu chính: âm lượng, độ trễ âm thanh và phím bấm.
    // Âm lượng và độ trễ dùng chung khoá lưu với bảng tạm dừng trong màn chơi.
    private static GameObject BuildSettingsPopup(Canvas canvas)
    {
        Image dim = UIKit.Rect("SettingsPopup", canvas.transform).gameObject.AddComponent<Image>();
        dim.color = UIKit.DimColor;
        UIKit.Stretch(dim.rectTransform);

        Image card = UIKit.Panel("Card", dim.transform, UIKit.PanelColor);
        UIKit.Place(card.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 346f));

        TextMeshProUGUI title = UIKit.Label("Title", card.transform, "CÀI ĐẶT", 24f, FontStyles.Bold, TextAlignmentOptions.Center);
        title.color = UIKit.Yellow;
        UIKit.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(360f, 34f));

        AddSettingRow(card.transform, "Nhạc", -64f, 0f, 1f, PlayerPrefs.GetFloat("MusicVolume", 1f), false,
            value => SetVolume("MusicVolume", "vca:/Music", value), value => $"{Mathf.RoundToInt(value * 100f)}%");
        AddSettingRow(card.transform, "Hiệu ứng", -96f, 0f, 1f, PlayerPrefs.GetFloat("SfxVolume", 1f), false,
            value => SetVolume("SfxVolume", "vca:/SFX", value), value => $"{Mathf.RoundToInt(value * 100f)}%");
        Slider offsetSlider = AddSettingRow(card.transform, "Độ trễ", -128f, GameSettings.MinAudioOffsetMs, GameSettings.MaxAudioOffsetMs, GameSettings.AudioOffsetMs, true,
            value => GameSettings.AudioOffsetMs = Mathf.RoundToInt(value), value => $"{Mathf.RoundToInt(value):+0;-0;0} ms");

        TextMeshProUGUI hint = UIKit.Label("Hint", card.transform,
            "Quái tới sớm hơn tiếng nhạc thì tăng, tới muộn hơn thì giảm. Hoặc để game tự đo.", 9.5f, FontStyles.Italic, TextAlignmentOptions.MidlineLeft);
        hint.color = UIKit.TextSoft;
        hint.enableWordWrapping = true;
        UIKit.Place(hint.rectTransform, new Vector2(0f, 1f), new Vector2(24f, -153f), new Vector2(268f, 28f));

        // Tự căn: gõ theo tiếng tích, kết quả được đưa thẳng vào thanh Độ trễ.
        OffsetCalibrator calibrator = OffsetCalibrator.Build(canvas);
        calibrator.onApply = measured => offsetSlider.value = measured;
        Button calibrate = UIKit.Button("CalibrateButton", card.transform, "Tự căn", UIKit.Yellow,
            () =>
            {
                calibrator.transform.SetAsLastSibling();
                calibrator.gameObject.SetActive(true);
            }, 11f);
        UIKit.Place((RectTransform)calibrate.transform, new Vector2(1f, 1f), new Vector2(-24f, -156f), new Vector2(76f, 22f));

        GameObject popup = dim.gameObject;

        // Phím bấm: bấm vào ô phím rồi bấm phím muốn dùng.
        KeyRebinder rebinder = popup.AddComponent<KeyRebinder>();

        TextMeshProUGUI keysTitle = UIKit.Label("KeysTitle", card.transform, "PHÍM BẤM", 11f, FontStyles.Bold);
        keysTitle.color = UIKit.TextSoft;
        UIKit.Place(keysTitle.rectTransform, new Vector2(0f, 1f), new Vector2(24f, -188f), new Vector2(120f, 18f));

        Button reset = UIKit.Button("ResetKeysButton", card.transform, "Mặc định", Color.white, rebinder.ResetToDefault, 10f);
        UIKit.Place((RectTransform)reset.transform, new Vector2(1f, 1f), new Vector2(-24f, -186f), new Vector2(70f, 20f));

        AddKeyRow(card.transform, rebinder, GameAction.Top, "Làn trên", 24f, -214f);
        AddKeyRow(card.transform, rebinder, GameAction.Bottom, "Làn dưới", 212f, -214f);
        AddKeyRow(card.transform, rebinder, GameAction.Slow, "Làm chậm", 24f, -244f);
        AddKeyRow(card.transform, rebinder, GameAction.Filter, "Lọc âm", 212f, -244f);

        Button close = UIKit.Button("CloseButton", card.transform, "Đóng", UIKit.Yellow, () =>
        {
            PlayerPrefs.Save();
            popup.SetActive(false);
        });
        UIKit.Place((RectTransform)close.transform, new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(120f, 32f));

        popup.SetActive(false);
        return popup;
    }

    private static Slider AddSettingRow(Transform card, string name, float y, float min, float max, float value, bool wholeNumbers,
        UnityEngine.Events.UnityAction<float> apply, System.Func<float, string> format)
    {
        TextMeshProUGUI label = UIKit.Label(name + "Label", card, name, 13f);
        UIKit.Place(label.rectTransform, new Vector2(0f, 1f), new Vector2(24f, y), new Vector2(80f, 22f));

        TextMeshProUGUI valueLabel = UIKit.Label(name + "Value", card, format(value), 12f, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
        valueLabel.color = UIKit.TextSoft;
        UIKit.Place(valueLabel.rectTransform, new Vector2(1f, 1f), new Vector2(-20f, y), new Vector2(60f, 22f));

        Slider slider = UIKit.Slider(name + "Slider", card, min, max, value, wholeNumbers, changed =>
        {
            apply(changed);
            valueLabel.text = format(changed);
        });
        UIKit.Place((RectTransform)slider.transform, new Vector2(0f, 1f), new Vector2(108f, y), new Vector2(206f, 22f));
        return slider;
    }

    private static void AddKeyRow(Transform card, KeyRebinder rebinder, GameAction action, string name, float x, float y)
    {
        TextMeshProUGUI label = UIKit.Label(action + "KeyLabel", card, name, 12f);
        UIKit.Place(label.rectTransform, new Vector2(0f, 1f), new Vector2(x, y), new Vector2(76f, 24f));

        Button button = UIKit.Button(action + "KeyButton", card, string.Empty, Color.white, null, 12f);
        UIKit.Place((RectTransform)button.transform, new Vector2(0f, 1f), new Vector2(x + 76f, y), new Vector2(88f, 24f));
        rebinder.Add(action, button);
    }

    private static void SetVolume(string prefKey, string vcaPath, float volume)
    {
        PlayerPrefs.SetFloat(prefKey, volume);
        try
        {
            RuntimeManager.GetVCA(vcaPath).setVolume(volume);
        }
        catch (System.Exception)
        {
            // Bank chứa VCA chưa nạp ở menu: giá trị đã lưu sẽ được áp dụng khi vào màn chơi.
        }
    }

    private static void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
    #endregion

    #region Màn chơi
    private static void BuildGameplay(Scene scene)
    {
        Canvas canvas = UIKit.FindCanvas(scene);
        if (canvas == null) return;

        ScoreManager score = ScoreManager.instance;
        if (score != null)
        {
            UIKit.Outline(score.scoreText);
            UIKit.Outline(score.comboText);
        }

        canvas.gameObject.AddComponent<HudPolish>().Build(canvas);

        // Màn hình hẹp hơn khung lúc dựng màn (ví dụ 16:9) thì lùi camera để không cắt mất nhân vật.
        Camera camera = Camera.main;
        if (camera != null && !camera.TryGetComponent(out CameraFit _)) camera.gameObject.AddComponent<CameraFit>();

        FMODAudioManager audio = Object.FindFirstObjectByType<FMODAudioManager>();
        if (audio != null && audio.settingsPanel != null) BuildPausePanel(audio);

        GameObject results = FMOD_Spawner.instance.victoryPanel;
        if (results != null) BuildResultsPanel(results);
    }

    private static void BuildPausePanel(FMODAudioManager audio)
    {
        Transform panel = audio.settingsPanel.transform;
        if (panel.TryGetComponent(out Image background))
        {
            background.sprite = null;
            background.color = UIKit.DimColor;
        }

        AddBackCard(panel, new Vector2(0f, -8f), new Vector2(460f, 310f));

        // Nhãn kiểu cũ (UI.Text) của ô tắt tiếng có màu tối, không đọc được trên nền tối.
        foreach (Text legacy in panel.GetComponentsInChildren<Text>(true)) legacy.color = Color.white;

        TextMeshProUGUI title = UIKit.Label("PauseTitle", panel, "TẠM DỪNG", 34f, FontStyles.Bold, TextAlignmentOptions.Center);
        title.color = UIKit.Yellow;
        UIKit.Place(title.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 110f), new Vector2(500f, 46f));

        Button resume = UIKit.Button("ResumeButton", panel, "Tiếp tục", UIKit.Yellow, audio.ToggleSettingsPanel);
        Button retry = UIKit.Button("RetryButton", panel, "Chơi lại", Color.white, () => LeaveGameplay(null));
        Button songs = UIKit.Button("SongsButton", panel, "Chọn bài", Color.white, () => LeaveGameplay(SongSelectScene));

        Vector2 size = new Vector2(120f, 32f);
        UIKit.Place((RectTransform)resume.transform, new Vector2(0.5f, 0.5f), new Vector2(-132f, -125f), size);
        UIKit.Place((RectTransform)retry.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -125f), size);
        UIKit.Place((RectTransform)songs.transform, new Vector2(0.5f, 0.5f), new Vector2(132f, -125f), size);

        // Đổi phím ngay trong lúc tạm dừng: nút nhỏ ở góc trên phải mở một bảng con.
        GameObject keysPopup = BuildKeysPopup(panel);
        Button keys = UIKit.Button("KeysButton", panel, "Phím bấm", Color.white, () =>
        {
            keysPopup.transform.SetAsLastSibling();
            keysPopup.SetActive(true);
        }, 11f);
        UIKit.Place((RectTransform)keys.transform, new Vector2(0.5f, 0.5f), new Vector2(172f, 112f), new Vector2(92f, 26f));
    }

    // Bảng con chỉ chứa phần gán phím, dùng trong bảng tạm dừng (ở menu chính phần này nằm sẵn trong Cài đặt).
    private static GameObject BuildKeysPopup(Transform parent)
    {
        Image dim = UIKit.Rect("KeysPopup", parent).gameObject.AddComponent<Image>();
        dim.color = UIKit.DimColor;
        UIKit.Stretch(dim.rectTransform);

        GameObject popup = dim.gameObject;
        popup.SetActive(false);
        KeyRebinder rebinder = popup.AddComponent<KeyRebinder>();
        rebinder.closeOnEscape = true;

        // Nền đặc hẳn, vì bảng này nằm chồng lên bảng tạm dừng.
        Image card = UIKit.Panel("Card", dim.transform, new Color(0.06f, 0.05f, 0.13f, 1f));
        UIKit.Place(card.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(400f, 212f));

        TextMeshProUGUI title = UIKit.Label("Title", card.transform, "PHÍM BẤM", 22f, FontStyles.Bold, TextAlignmentOptions.Center);
        title.color = UIKit.Yellow;
        UIKit.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(240f, 30f));

        Button reset = UIKit.Button("ResetKeysButton", card.transform, "Mặc định", Color.white, rebinder.ResetToDefault, 10f);
        UIKit.Place((RectTransform)reset.transform, new Vector2(1f, 1f), new Vector2(-24f, -17f), new Vector2(70f, 20f));

        TextMeshProUGUI guide = UIKit.Label("Guide", card.transform,
            "Bấm vào một ô rồi bấm phím muốn dùng. Esc để huỷ.", 10f, FontStyles.Italic, TextAlignmentOptions.Center);
        guide.color = UIKit.TextSoft;
        UIKit.Place(guide.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -50f), new Vector2(360f, 16f));

        AddKeyRow(card.transform, rebinder, GameAction.Top, "Làn trên", 24f, -78f);
        AddKeyRow(card.transform, rebinder, GameAction.Bottom, "Làn dưới", 212f, -78f);
        AddKeyRow(card.transform, rebinder, GameAction.Slow, "Làm chậm", 24f, -110f);
        AddKeyRow(card.transform, rebinder, GameAction.Filter, "Lọc âm", 212f, -110f);

        Button done = UIKit.Button("DoneButton", card.transform, "Xong", UIKit.Yellow, () => popup.SetActive(false));
        UIKit.Place((RectTransform)done.transform, new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(120f, 32f));

        return popup;
    }

    private static void BuildResultsPanel(GameObject results)
    {
        if (results.TryGetComponent(out Image background))
        {
            background.sprite = null;
            background.color = UIKit.DimColor;
        }

        AddBackCard(results.transform, new Vector2(0f, 22f), new Vector2(560f, 300f));

        // Nút Replay có sẵn: đổi kiểu, dời sang trái để nhường chỗ cho nút Chọn bài.
        Button replay = results.GetComponentInChildren<Button>(true);
        Vector2 position = new Vector2(0f, -95f);
        Vector2 size = new Vector2(150f, 32f);

        if (replay != null)
        {
            var replayRect = (RectTransform)replay.transform;
            position = replayRect.anchoredPosition;
            UIKit.Restyle(replay, UIKit.Yellow, "Chơi lại");
            replayRect.sizeDelta = size;
            replayRect.anchoredPosition = position + new Vector2(-(size.x * 0.5f + 8f), 0f);
        }

        Button songs = UIKit.Button("SongsButton", results.transform, "Chọn bài", Color.white, () => LeaveGameplay(SongSelectScene));
        UIKit.Place((RectTransform)songs.transform, new Vector2(0.5f, 0.5f),
            position + new Vector2(replay != null ? size.x * 0.5f + 8f : 0f, 0f), size);
    }

    // Tấm nền bo góc nằm dưới nội dung của một bảng, để chữ không lẫn vào cảnh phía sau.
    private static void AddBackCard(Transform panel, Vector2 position, Vector2 size)
    {
        Image card = UIKit.Panel("Card", panel, UIKit.PanelColor);
        card.raycastTarget = false;
        UIKit.Place(card.rectTransform, new Vector2(0.5f, 0.5f), position, size);
        card.transform.SetAsFirstSibling();
    }

    // Rời màn chơi (hoặc chơi lại khi sceneName = null): bỏ trạng thái tạm dừng của game và của FMOD trước.
    public static void LeaveGameplay(string sceneName)
    {
        RuntimeManager.PauseAllEvents(false);

        if (string.IsNullOrEmpty(sceneName)) ScreenFader.Reload();
        else ScreenFader.Load(sceneName);
    }
    #endregion
}
