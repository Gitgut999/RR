using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Màn chọn bài hai cột: bên phải là danh sách bài, bên trái là khung chi tiết của bài đang chọn
// (đĩa nhạc quay, thông số, hạng và kỷ lục, nút chơi). Chọn bài nào thì bài đó được phát thử.
// Điều khiển: bấm chuột vào bài, hoặc phím Lên / Xuống để chọn và Enter để chơi.
// Dữ liệu lấy từ Assets/Resources/SongLibrary.asset.
public class SongSelect : MonoBehaviour
{
    [Tooltip("Để trống thì tự nạp Resources/SongLibrary.")]
    public SongLibrary library;

    [Tooltip("Scene gameplay dùng chung cho mọi chart.")]
    public string gameplayScene = "Level1";

    [Tooltip("Scene quay về khi bấm nút Quay lại.")]
    public string menuScene = "Menu";

    // Hằng số chứ không phải field công khai: giá trị cũ lưu trong scene sẽ không đè lên được.
    private const float rowHeight = 54f;
    private const float gap = 6f;

    private static readonly Color SelectedRowColor = new Color(1f, 0.82f, 0.25f, 0.32f);
    private static readonly Color HoverRowColor = new Color(1f, 1f, 1f, 0.2f);
    private static readonly Color DiscDark = new Color(0.07f, 0.06f, 0.12f, 1f);

    private List<SongChart> charts;
    private readonly List<Image> rows = new List<Image>();
    private int selected = -1;
    private int hovered = -1;

    private SongPreview preview;
    private SongChart previewing;
    private RectTransform viewport;
    private RectTransform content;

    // Khung chi tiết.
    private RectTransform disc;
    private Image discOuter;
    private Image discLabel;
    private TextMeshProUGUI detailTitle;
    private TextMeshProUGUI detailInfo;
    private TextMeshProUGUI statBpm;
    private TextMeshProUGUI statLength;
    private TextMeshProUGUI statNotes;
    private TextMeshProUGUI rankLetter;
    private TextMeshProUGUI recordValue;

    void Start()
    {
        Canvas canvas = UIKit.FindCanvas(gameObject.scene);
        if (canvas == null) return;
        UIKit.ScaleWithScreen(canvas);

        preview = gameObject.AddComponent<SongPreview>();

        Button back = UIKit.Button("BackButton", canvas.transform, "Quay lại", Color.white, GoBack, 13f);
        UIKit.Place((RectTransform)back.transform, new Vector2(0f, 0f), new Vector2(20f, 14f), new Vector2(96f, 30f));

        TextMeshProUGUI header = UIKit.Label("Header", canvas.transform, "CHỌN BÀI", 26f, FontStyles.Bold);
        header.color = UIKit.Yellow;
        UIKit.Outline(header, 0.22f);
        UIKit.Place(header.rectTransform, new Vector2(0f, 1f), new Vector2(24f, -10f), new Vector2(320f, 34f));

        if (library == null) library = Resources.Load<SongLibrary>("SongLibrary");
        allCharts = (library != null && library.charts != null) ? library.charts.FindAll(chart => chart != null) : new List<SongChart>();
        sortMode = Mathf.Clamp(PlayerPrefs.GetInt("SongSort", 0), 0, SortNames.Length - 1);
        charts = BuildView();

        TextMeshProUGUI hint = UIKit.Label("Hint", canvas.transform,
            charts.Count > 0 ? $"{charts.Count} bài   |   Lên / Xuống: chọn bài   |   Enter: chơi" : "Chưa có bài nào. Dùng Tools > Rhythm > Generate Charts để tạo.", 10.5f);
        UIKit.Outline(hint, 0.18f);
        UIKit.Place(hint.rectTransform, new Vector2(0f, 1f), new Vector2(26f, -43f), new Vector2(420f, 16f));

        if (allCharts.Count == 0) return;

        BuildDetail(canvas.transform);
        BuildList(canvas.transform);

        // Sắp xếp và lọc: hai nút nhỏ phía trên khung chi tiết, sát mép giữa màn hình.
        sortButton = UIKit.Button("SortButton", canvas.transform, string.Empty, Color.white, () =>
        {
            sortMode = (sortMode + 1) % SortNames.Length;
            PlayerPrefs.SetInt("SongSort", sortMode);
            RefreshView();
        }, 10.5f);
        UIKit.Place((RectTransform)sortButton.transform, new Vector2(0.5f, 1f), new Vector2(-63f, -14f), new Vector2(110f, 24f));

        filterButton = UIKit.Button("FilterButton", canvas.transform, string.Empty, Color.white, () =>
        {
            unplayedOnly = !unplayedOnly;
            RefreshView();
        }, 10.5f);
        UIKit.Place((RectTransform)filterButton.transform, new Vector2(0.5f, 1f), new Vector2(-179f, -14f), new Vector2(110f, 24f));

        Canvas.ForceUpdateCanvases();
        RebuildRows();
        int start = charts.IndexOf(GameSession.SelectedChart);
        Select(start >= 0 ? start : 0);
        UpdateViewButtons();
    }

    #region Sắp xếp và lọc
    private static readonly string[] SortNames = { "Tên", "Độ khó", "BPM", "Hạng" };
    private const string RankOrder = "SABCD";

    private List<SongChart> allCharts;
    private int sortMode;
    private bool unplayedOnly;
    private Button sortButton;
    private Button filterButton;

    private static bool IsPlayed(SongChart chart)
    {
        return PlayerPrefs.GetInt(GameSession.HighScoreKeyFor(chart), 0) > 0;
    }

    // Độ khó: mức đặt sẵn nếu có, không thì ước lượng theo số note mỗi giây.
    private static float Difficulty(SongChart chart)
    {
        if (chart.level > 0) return chart.level;
        int notes = (chart.notes != null) ? chart.notes.Count : 0;
        return notes / Mathf.Max(1f, chart.lengthMs / 1000f) * 2f;
    }

    private static int RankValue(SongChart chart)
    {
        string rank = PlayerPrefs.GetString(GameSession.BestRankKeyFor(chart), string.Empty);
        int index = string.IsNullOrEmpty(rank) ? -1 : RankOrder.IndexOf(rank[0]);
        return index < 0 ? RankOrder.Length : index; // chưa có hạng thì xếp cuối
    }

    private List<SongChart> BuildView()
    {
        List<SongChart> view = unplayedOnly ? allCharts.FindAll(chart => !IsPlayed(chart)) : new List<SongChart>(allCharts);
        if (view.Count == 0)
        {
            // Bài nào cũng chơi rồi: bỏ lọc để danh sách không trống trơn.
            unplayedOnly = false;
            view = new List<SongChart>(allCharts);
        }

        view.Sort((a, b) =>
        {
            int result = 0;
            if (sortMode == 1) result = Difficulty(a).CompareTo(Difficulty(b));
            else if (sortMode == 2) result = a.bpm.CompareTo(b.bpm);
            else if (sortMode == 3) result = RankValue(a).CompareTo(RankValue(b));
            return result != 0 ? result : string.Compare(a.DisplayName, b.DisplayName, System.StringComparison.OrdinalIgnoreCase);
        });
        return view;
    }

    private void RefreshView()
    {
        SongChart keep = (selected >= 0 && selected < charts.Count) ? charts[selected] : null;
        charts = BuildView();
        RebuildRows();

        selected = -1; // để lần chọn lại bên dưới không phát tiếng chuyển bài
        int index = charts.IndexOf(keep);
        Select(index >= 0 ? index : 0);
        UpdateViewButtons();
    }

    private void UpdateViewButtons()
    {
        sortButton.GetComponentInChildren<TextMeshProUGUI>().text = "Xếp: " + SortNames[sortMode];
        filterButton.GetComponentInChildren<TextMeshProUGUI>().text = unplayedOnly ? "Lọc: Chưa chơi" : "Lọc: Tất cả";
        if (filterButton.targetGraphic != null) filterButton.targetGraphic.color = unplayedOnly ? UIKit.Yellow : Color.white;
    }

    private void RebuildRows()
    {
        foreach (Image row in rows)
        {
            if (row != null) Destroy(row.gameObject);
        }
        rows.Clear();
        hovered = -1;

        content.sizeDelta = new Vector2(0f, charts.Count * (rowHeight + gap) - gap);
        content.anchoredPosition = Vector2.zero;
        for (int i = 0; i < charts.Count; i++) CreateRow(i);
    }
    #endregion

    void Update()
    {
        if (charts == null || charts.Count == 0) return;

        if (disc != null) disc.Rotate(0f, 0f, -50f * Mathf.Min(Time.unscaledDeltaTime, 0.05f));

        if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) Select(Mathf.Min(selected + 1, charts.Count - 1));
        else if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) Select(Mathf.Max(selected - 1, 0));
        else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) PlaySelected();
        else if (Input.GetKeyDown(KeyCode.Escape)) GoBack();
    }

    public void Play(SongChart chart)
    {
        if (chart == null) return;
        if (preview != null) preview.Stop();
        UISound.Confirm();
        GameSession.SelectedChart = chart;
        ScreenFader.Load(gameplayScene);
    }

    private void PlaySelected()
    {
        if (selected >= 0 && selected < charts.Count) Play(charts[selected]);
    }

    private void GoBack()
    {
        if (preview != null) preview.Stop();
        ScreenFader.Load(menuScene);
    }

    #region Khung chi tiết (trái)
    private void BuildDetail(Transform canvas)
    {
        Image panel = UIKit.Panel("SongDetail", canvas, UIKit.PanelColor);
        UIKit.Anchor(panel.rectTransform, 0f, 0f, 0.5f, 1f, 20f, 52f, 8f, 66f);

        // Đĩa nhạc: tự vẽ bằng các hình tròn lồng nhau, nhuộm theo màu riêng của bài.
        disc = UIKit.Rect("Disc", panel.transform);
        disc.anchorMin = disc.anchorMax = new Vector2(0f, 1f);
        disc.pivot = new Vector2(0.5f, 0.5f);
        disc.sizeDelta = new Vector2(84f, 84f);
        disc.anchoredPosition = new Vector2(16f + 42f, -16f - 42f);

        discOuter = UIKit.Disc("Outer", disc, Color.white);
        UIKit.Stretch(discOuter.rectTransform);
        UIKit.Anchor(UIKit.Disc("Groove", disc, DiscDark).rectTransform, 0.1f, 0.1f, 0.9f, 0.9f);
        discLabel = UIKit.Disc("Label", disc, Color.white);
        UIKit.Anchor(discLabel.rectTransform, 0.3f, 0.3f, 0.7f, 0.7f);
        UIKit.Anchor(UIKit.Disc("Hole", disc, DiscDark).rectTransform, 0.45f, 0.45f, 0.55f, 0.55f);
        // Chấm sáng lệch tâm để thấy được đĩa đang quay.
        UIKit.Anchor(UIKit.Disc("Shine", disc, new Color(1f, 1f, 1f, 0.85f)).rectTransform, 0.46f, 0.74f, 0.54f, 0.82f);

        detailTitle = UIKit.Label("Title", panel.transform, string.Empty, 21f, FontStyles.Bold);
        detailTitle.enableAutoSizing = true;
        detailTitle.fontSizeMin = 12f;
        detailTitle.fontSizeMax = 21f;
        SetRow(detailTitle.rectTransform, 112f, 16f, 26f, 30f);

        detailInfo = UIKit.Label("Info", panel.transform, string.Empty, 11f);
        detailInfo.color = UIKit.TextSoft;
        SetRow(detailInfo.rectTransform, 112f, 16f, 58f, 16f);

        statBpm = CreateStat(panel.transform, 0, "BPM");
        statLength = CreateStat(panel.transform, 1, "THỜI LƯỢNG");
        statNotes = CreateStat(panel.transform, 2, "SỐ NOTE");

        // Thành tích: chữ hạng lớn bên trái, kỷ lục bên phải.
        Image record = UIKit.Panel("Record", panel.transform, UIKit.CardColor);
        record.raycastTarget = false;
        SetRow(record.rectTransform, 16f, 16f, 166f, 48f);

        rankLetter = UIKit.Label("Rank", record.transform, string.Empty, 32f, FontStyles.Bold, TextAlignmentOptions.Center);
        UIKit.Anchor(rankLetter.rectTransform, 0f, 0f, 0f, 1f, 6f, 0f, -62f, 0f);

        TextMeshProUGUI recordCaption = UIKit.Label("Caption", record.transform, "KỶ LỤC", 9.5f, FontStyles.Bold);
        recordCaption.color = UIKit.TextSoft;
        SetRow(recordCaption.rectTransform, 70f, 10f, 7f, 12f);

        recordValue = UIKit.Label("Value", record.transform, string.Empty, 18f, FontStyles.Bold);
        SetRow(recordValue.rectTransform, 70f, 10f, 20f, 22f);

        Button play = UIKit.Button("PlayButton", panel.transform, "CHƠI", UIKit.Yellow, PlaySelected, 18f);
        ((RectTransform)play.transform).pivot = new Vector2(0.5f, 0.5f);
        UIKit.Anchor((RectTransform)play.transform, 0f, 0f, 1f, 0f, 16f, 14f, 16f, -58f);
        play.GetComponent<ButtonFeel>().hoverScale = 1.03f;
        play.GetComponent<ButtonFeel>().silentClick = true; // vào chơi đã có tiếng riêng
    }

    private static TextMeshProUGUI CreateStat(Transform panel, int index, string caption)
    {
        Image box = UIKit.Panel("Stat" + index, panel, UIKit.CardColor);
        box.raycastTarget = false;
        RectTransform rect = box.rectTransform;
        rect.anchorMin = new Vector2(index / 3f, 1f);
        rect.anchorMax = new Vector2((index + 1) / 3f, 1f);
        rect.offsetMin = new Vector2(index == 0 ? 16f : 4f, -(112f + 44f));
        rect.offsetMax = new Vector2(index == 2 ? -16f : -4f, -112f);

        TextMeshProUGUI captionLabel = UIKit.Label("Caption", box.transform, caption, 9f, FontStyles.Bold, TextAlignmentOptions.Center);
        captionLabel.color = UIKit.TextSoft;
        SetRow(captionLabel.rectTransform, 4f, 4f, 6f, 12f);

        TextMeshProUGUI value = UIKit.Label("Value", box.transform, string.Empty, 16f, FontStyles.Bold, TextAlignmentOptions.Center);
        SetRow(value.rectTransform, 4f, 4f, 19f, 20f);
        return value;
    }

    private void ShowDetail(SongChart chart)
    {
        Color color = UIKit.SongColor(chart.name);
        discOuter.color = color;
        discLabel.color = Color.Lerp(color, Color.white, 0.45f);

        int notes = (chart.notes != null) ? chart.notes.Count : 0;
        float seconds = Mathf.Max(1f, chart.lengthMs / 1000f);

        detailTitle.text = chart.DisplayName;
        detailInfo.text = $"Trung bình {notes / seconds:0.0} note mỗi giây";
        statBpm.text = $"{chart.bpm:0.#}";
        statLength.text = UIKit.FormatTime(chart.lengthMs);
        statNotes.text = notes.ToString();

        int highScore = PlayerPrefs.GetInt(GameSession.HighScoreKeyFor(chart), 0);
        string rank = PlayerPrefs.GetString(GameSession.BestRankKeyFor(chart), string.Empty);

        rankLetter.text = string.IsNullOrEmpty(rank) ? "-" : rank;
        rankLetter.color = string.IsNullOrEmpty(rank) ? new Color(1f, 1f, 1f, 0.35f) : GameSession.RankColor(rank);
        recordValue.text = highScore > 0 ? highScore.ToString("N0") : "Chưa chơi";
        recordValue.color = highScore > 0 ? UIKit.Yellow : new Color(1f, 1f, 1f, 0.5f);
    }
    #endregion

    #region Danh sách (phải)
    private void BuildList(Transform canvas)
    {
        Image panel = UIKit.Panel("SongList", canvas, UIKit.PanelColor);
        UIKit.Anchor(panel.rectTransform, 0.5f, 0f, 1f, 1f, 8f, 14f, 20f, 14f);

        // Vùng cuộn: nhiều bài hơn chiều cao khung thì lăn chuột / kéo để xem tiếp.
        viewport = UIKit.Rect("Viewport", panel.transform);
        UIKit.Stretch(viewport, 10f, 10f, 10f, 10f);
        viewport.gameObject.AddComponent<RectMask2D>();
        Image dragArea = viewport.gameObject.AddComponent<Image>();
        dragArea.color = new Color(0f, 0f, 0f, 0f);

        content = UIKit.Rect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = content.offsetMax = Vector2.zero;
        content.sizeDelta = new Vector2(0f, charts.Count * (rowHeight + gap) - gap);

        ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 30f;
    }

    private void CreateRow(int index)
    {
        SongChart chart = charts[index];

        Image row = UIKit.Panel(chart.name, content, UIKit.CardColor);
        RectTransform rect = row.rectTransform;
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -index * (rowHeight + gap));
        rect.sizeDelta = new Vector2(0f, rowHeight);
        rows.Add(row);

        // Bấm lần đầu để chọn, bấm lần nữa vào bài đang chọn để chơi.
        Button button = row.gameObject.AddComponent<Button>();
        button.targetGraphic = row;
        button.transition = Selectable.Transition.None;
        button.onClick.AddListener(() =>
        {
            if (selected == index) PlaySelected();
            else Select(index);
        });

        CardHover hover = row.gameObject.AddComponent<CardHover>();
        hover.onEnter = () => { hovered = index; RefreshRows(); };
        hover.onExit = () => { if (hovered == index) hovered = -1; RefreshRows(); };

        Image tag = UIKit.Panel("Tag", row.transform, UIKit.SongColor(chart.name));
        tag.raycastTarget = false;
        UIKit.Anchor(tag.rectTransform, 0f, 0f, 0f, 1f, 8f, 10f, -13f, 10f);

        TextMeshProUGUI title = UIKit.Label("Title", row.transform, chart.DisplayName, 14.5f, FontStyles.Bold);
        SetRow(title.rectTransform, 24f, 52f, 8f, 20f);

        TextMeshProUGUI info = UIKit.Label("Info", row.transform, (chart.level > 0 ? $"Lv.{chart.level}   |   " : string.Empty) + $"{chart.bpm:0.#} BPM   |   {UIKit.FormatTime(chart.lengthMs)}", 10f);
        info.color = UIKit.TextSoft;
        SetRow(info.rectTransform, 24f, 52f, 30f, 14f);

        string rank = PlayerPrefs.GetString(GameSession.BestRankKeyFor(chart), string.Empty);
        TextMeshProUGUI rankLabel = UIKit.Label("Rank", row.transform, string.IsNullOrEmpty(rank) ? "-" : rank, 20f,
            FontStyles.Bold, TextAlignmentOptions.Center);
        rankLabel.color = string.IsNullOrEmpty(rank) ? new Color(1f, 1f, 1f, 0.3f) : GameSession.RankColor(rank);
        UIKit.Anchor(rankLabel.rectTransform, 1f, 0f, 1f, 1f, -46f, 0f, 8f, 0f);
    }

    private void Select(int index)
    {
        if (index < 0 || index >= charts.Count || index == selected) return;
        if (selected >= 0) UISound.Move(); // lần chọn đầu khi mở màn thì im lặng
        selected = index;

        RefreshRows();
        ShowDetail(charts[index]);
        // Sắp xếp lại mà vẫn là bài đó thì không phát thử lại từ đầu.
        if (preview != null && previewing != charts[index]) preview.Play(charts[index]);
        previewing = charts[index];

        // Cuộn danh sách để bài đang chọn luôn nằm trong khung nhìn.
        float top = index * (rowHeight + gap);
        float bottom = top + rowHeight;
        float visible = viewport.rect.height;
        float y = content.anchoredPosition.y;
        if (top < y) y = top;
        else if (bottom > y + visible) y = bottom - visible;
        content.anchoredPosition = new Vector2(0f, Mathf.Max(0f, y));
    }

    private void RefreshRows()
    {
        for (int i = 0; i < rows.Count; i++)
        {
            rows[i].color = (i == selected) ? SelectedRowColor : (i == hovered ? HoverRowColor : UIKit.CardColor);
        }
    }
    #endregion

    // Một dòng kéo hết chiều ngang khung cha, cách mép trên một khoảng cố định.
    private static void SetRow(RectTransform rect, float left, float right, float top, float height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.offsetMin = new Vector2(left, -top - height);
        rect.offsetMax = new Vector2(-right, -top);
    }
}

// Báo cho một dòng / thẻ biết khi chuột đi vào hoặc ra khỏi nó (kể cả khi đang ở trên phần tử con).
public class CardHover : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
{
    public System.Action onEnter;
    public System.Action onExit;

    public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData eventData) { onEnter?.Invoke(); }
    public void OnPointerExit(UnityEngine.EventSystems.PointerEventData eventData) { onExit?.Invoke(); }
}
