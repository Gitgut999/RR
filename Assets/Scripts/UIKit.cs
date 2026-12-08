using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Bộ đồ nghề dựng UI bằng code: màu chung, khung bo góc, nhãn, nút.
// Mọi màn hình dùng chung để giao diện đồng bộ.
public static class UIKit
{
    // Dự án dùng không gian màu Linear nên lớp phủ tối trông nhạt hơn con số alpha; vì vậy alpha đặt cao.
    public static readonly Color PanelColor = new Color(0.05f, 0.04f, 0.1f, 0.95f);
    public static readonly Color CardColor = new Color(1f, 1f, 1f, 0.1f);
    public static readonly Color DimColor = new Color(0.02f, 0.01f, 0.05f, 0.82f);
    public static readonly Color Yellow = new Color(1f, 0.82f, 0.25f, 1f);
    public static readonly Color Pink = new Color(1f, 0.38f, 0.6f, 1f);
    public static readonly Color Cyan = new Color(0.35f, 0.85f, 1f, 1f);
    public static readonly Color TextDark = new Color(0.13f, 0.1f, 0.2f, 1f);
    public static readonly Color TextSoft = new Color(1f, 1f, 1f, 0.7f);

    // Kích thước thiết kế chung của mọi canvas (trùng với canvas màn chơi).
    public static readonly Vector2 ReferenceSize = new Vector2(872f, 408f);

    private static Sprite rounded;
    private static Sprite circle;

    // Hình tròn trắng mép mịn, dùng cho đĩa nhạc và các chấm trang trí.
    public static Sprite Circle
    {
        get
        {
            if (circle != null) return circle;

            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.hideFlags = HideFlags.HideAndDontSave;

            var pixels = new Color32[size * size];
            float center = (size - 1) * 0.5f;
            float radius = size * 0.5f - 1f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
                    float alpha = Mathf.Clamp01(radius - d + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply();

            circle = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            circle.hideFlags = HideFlags.HideAndDontSave;
            return circle;
        }
    }

    public static Image Disc(string name, Transform parent, Color color)
    {
        Image image = Rect(name, parent).gameObject.AddComponent<Image>();
        image.sprite = Circle;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    // Màu riêng, ổn định cho từng bài (suy ra từ tên) để phân biệt các bài khi chưa có hình bìa.
    public static Color SongColor(string key)
    {
        unchecked
        {
            int hash = 17;
            foreach (char c in key ?? string.Empty) hash = hash * 31 + c;
            float hue = ((hash % 360) + 360) % 360 / 360f;
            return Color.HSVToRGB(hue, 0.6f, 1f);
        }
    }

    // Neo theo tỉ lệ của khung cha, kèm lề tính bằng đơn vị canvas.
    public static RectTransform Anchor(RectTransform rect, float minX, float minY, float maxX, float maxY,
        float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
    {
        rect.anchorMin = new Vector2(minX, minY);
        rect.anchorMax = new Vector2(maxX, maxY);
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
        return rect;
    }

    // Hình chữ nhật bo góc trắng, kéo giãn kiểu 9-slice nên dùng được cho mọi kích cỡ.
    public static Sprite Rounded
    {
        get
        {
            if (rounded != null) return rounded;

            const int size = 48;
            const float radius = 12f;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.hideFlags = HideFlags.HideAndDontSave;

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Khoảng cách tới mép hình bo góc, dùng để làm mịn viền.
                    float dx = Mathf.Max(0f, Mathf.Max(radius - (x + 0.5f), (x + 0.5f) - (size - radius)));
                    float dy = Mathf.Max(0f, Mathf.Max(radius - (y + 0.5f), (y + 0.5f) - (size - radius)));
                    float alpha = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply();

            rounded = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(16f, 16f, 16f, 16f));
            rounded.hideFlags = HideFlags.HideAndDontSave;
            return rounded;
        }
    }

    // Canvas của chính scene đó (bỏ qua canvas chuyển cảnh sống xuyên scene).
    public static Canvas FindCanvas(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            Canvas canvas = root.GetComponentInChildren<Canvas>(true);
            if (canvas != null) return canvas.rootCanvas;
        }
        return null;
    }

    // UI co giãn theo màn hình thay vì giữ nguyên số pixel (nếu không, lên màn hình lớn sẽ bé xíu).
    public static void ScaleWithScreen(Canvas canvas)
    {
        if (canvas == null || !canvas.TryGetComponent(out CanvasScaler scaler)) return;
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = ReferenceSize;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
    }

    public static RectTransform Rect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    // Đặt theo một điểm neo: anchor và pivot trùng nhau, vị trí tính từ điểm đó.
    public static RectTransform Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    public static RectTransform Stretch(RectTransform rect, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
        return rect;
    }

    public static Image Panel(string name, Transform parent, Color color)
    {
        Image image = Rect(name, parent).gameObject.AddComponent<Image>();
        image.sprite = Rounded;
        image.type = Image.Type.Sliced;
        image.color = color;
        return image;
    }

    public static TextMeshProUGUI Label(string name, Transform parent, string text, float fontSize,
        FontStyles style = FontStyles.Normal, TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
    {
        TextMeshProUGUI label = Rect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = fontSize;
        label.fontStyle = style;
        label.alignment = alignment;
        label.color = Color.white;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Truncate;
        label.raycastTarget = false;
        return label;
    }

    // Viền tối quanh chữ để đọc được trên nền nhiều màu.
    public static void Outline(TMP_Text text, float width = 0.2f)
    {
        if (text == null) return;
        text.outlineColor = new Color32(20, 14, 36, 255);
        text.outlineWidth = width;
    }

    public static Button Button(string name, Transform parent, string text, Color color, UnityAction onClick, float fontSize = 14f)
    {
        Image image = Panel(name, parent, color);

        Button button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        if (onClick != null) button.onClick.AddListener(onClick);
        image.gameObject.AddComponent<ButtonFeel>();

        TextMeshProUGUI label = Label("Label", image.transform, text, fontSize, FontStyles.Bold, TextAlignmentOptions.Center);
        label.color = TextDark;
        Stretch(label.rectTransform);
        return button;
    }

    public static Slider Slider(string name, Transform parent, float min, float max, float value, bool wholeNumbers, UnityAction<float> onChanged)
    {
        RectTransform root = Rect(name, parent);
        Slider slider = root.gameObject.AddComponent<Slider>();

        Image background = Rect("Background", root).gameObject.AddComponent<Image>();
        background.color = new Color(1f, 1f, 1f, 0.22f);
        background.rectTransform.anchorMin = new Vector2(0f, 0.36f);
        background.rectTransform.anchorMax = new Vector2(1f, 0.64f);
        background.rectTransform.offsetMin = background.rectTransform.offsetMax = Vector2.zero;

        RectTransform fillArea = Rect("Fill Area", root);
        fillArea.anchorMin = new Vector2(0f, 0.36f);
        fillArea.anchorMax = new Vector2(1f, 0.64f);
        fillArea.offsetMin = fillArea.offsetMax = Vector2.zero;

        Image fill = Rect("Fill", fillArea).gameObject.AddComponent<Image>();
        fill.color = Yellow;
        fill.rectTransform.offsetMin = fill.rectTransform.offsetMax = Vector2.zero;

        RectTransform handleArea = Rect("Handle Slide Area", root);
        Stretch(handleArea, 8f, 0f, 8f, 0f);

        Image handle = Panel("Handle", handleArea, Color.white);
        handle.rectTransform.sizeDelta = new Vector2(16f, 0f);

        slider.fillRect = fill.rectTransform;
        slider.handleRect = handle.rectTransform;
        slider.targetGraphic = handle;
        slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        slider.wholeNumbers = wholeNumbers;
        slider.value = value;
        if (onChanged != null) slider.onValueChanged.AddListener(onChanged);
        slider.onValueChanged.AddListener(_ => UISound.Tick());
        return slider;
    }

    // Đổi một nút có sẵn trong scene sang kiểu chung.
    public static void Restyle(Button button, Color color, string text = null)
    {
        if (button == null) return;

        if (button.targetGraphic is Image image)
        {
            image.sprite = Rounded;
            image.type = Image.Type.Sliced;
            image.color = color;
        }

        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            if (text != null) label.text = text;
            label.color = TextDark;
            label.fontStyle = FontStyles.Bold;
            label.fontSize = 14f;
        }

        if (!button.TryGetComponent(out ButtonFeel _)) button.gameObject.AddComponent<ButtonFeel>();
    }

    public static string FormatTime(int milliseconds)
    {
        int seconds = Mathf.Max(0, milliseconds) / 1000;
        return $"{seconds / 60}:{seconds % 60:00}";
    }
}
