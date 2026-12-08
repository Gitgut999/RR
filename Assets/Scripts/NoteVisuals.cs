using UnityEngine;

// Hình riêng cho tim hồi máu và chướng ngại vật, vẽ bằng code để phân biệt hẳn với quái thường.
// Khi có sprite thật: gán prefab vào Heart Prefab / Obstacle Prefab của FMOD_Spawner, phần này sẽ tự nhường chỗ.
public class NoteDecor : MonoBehaviour
{
    private const int TextureSize = 128;
    private const float PixelsPerUnit = 110f;
    private const int Samples = 3;

    private static Sprite heartSprite;
    private static Sprite spikeSprite;
    private static Sprite musicNoteSprite;

    private NoteType type;
    private Vector3 baseScale;

    // Thay hình của một note (đang mượn prefab quái) bằng hình tim hoặc quả cầu gai.
    public static void Apply(GameObject note, NoteType type)
    {
        SpriteRenderer spriteRenderer = note.GetComponentInChildren<SpriteRenderer>(true);
        if (spriteRenderer == null) return;

        // Hoạt ảnh của quái sẽ ghi đè sprite mỗi frame nên phải tắt.
        foreach (Animator animator in note.GetComponentsInChildren<Animator>(true)) animator.enabled = false;

        float size;
        switch (type)
        {
            case NoteType.Heart: spriteRenderer.sprite = Heart; size = 0.95f; break;
            case NoteType.Pickup: spriteRenderer.sprite = MusicNote; size = 0.8f; break;
            default: spriteRenderer.sprite = Spike; size = 1.05f; break;
        }
        spriteRenderer.color = Color.white;
        spriteRenderer.flipX = false;
        spriteRenderer.transform.localRotation = Quaternion.identity;

        NoteDecor decor = note.AddComponent<NoteDecor>();
        decor.type = type;
        decor.baseScale = Vector3.one * size;
        note.transform.localScale = decor.baseScale;
    }

    void Update()
    {
        if (type == NoteType.Pickup)
        {
            // Nốt nhạc lắc lư qua lại và phập phồng nhẹ.
            transform.localRotation = Quaternion.Euler(0f, 0f, 14f * Mathf.Sin(Time.time * 7f));
            transform.localScale = baseScale * (1f + 0.08f * Mathf.Sin(Time.time * 10f));
        }
        else if (type == NoteType.Heart)
        {
            // Tim đập: hai nhịp nhanh rồi nghỉ.
            float t = Mathf.Repeat(Time.time * 1.6f, 1f);
            float beat = Mathf.Max(Pulse(t, 0.08f), 0.7f * Pulse(t, 0.3f));
            transform.localScale = baseScale * (1f + 0.14f * beat);
        }
        else
        {
            // Cầu gai lăn về phía người chơi.
            transform.Rotate(0f, 0f, 220f * Time.deltaTime);
        }
    }

    private static float Pulse(float t, float center)
    {
        return Mathf.Clamp01(1f - Mathf.Abs(t - center) / 0.09f);
    }

    #region Vẽ sprite
    internal static Sprite Heart
    {
        get
        {
            if (heartSprite == null) heartSprite = Draw(HeartColor);
            return heartSprite;
        }
    }

    internal static Sprite Spike
    {
        get
        {
            if (spikeSprite == null) spikeSprite = Draw(SpikeColor);
            return spikeSprite;
        }
    }

    internal static Sprite MusicNote
    {
        get
        {
            if (musicNoteSprite == null) musicNoteSprite = Draw(MusicNoteColor);
            return musicNoteSprite;
        }
    }

    // Nốt móc đơn: đầu nốt hình bầu dục nghiêng, thân thẳng và một cái móc. grow nới rộng hình ra để vẽ viền.
    private static bool InMusicNote(float u, float v, float grow)
    {
        // Đầu nốt (bầu dục xoay khoảng 20 độ).
        float hx = u + 0.2f, hy = v + 0.5f;
        float rx = hx * 0.94f + hy * 0.34f;
        float ry = -hx * 0.34f + hy * 0.94f;
        float a = 0.36f + grow, b = 0.26f + grow;
        if (rx * rx / (a * a) + ry * ry / (b * b) <= 1f) return true;

        // Thân.
        if (u >= 0.06f - grow && u <= 0.17f + grow && v >= -0.5f && v <= 0.78f + grow) return true;

        // Móc: dải chéo đi xuống từ đỉnh thân, thon dần về cuối.
        if (u >= 0.17f - grow && u <= 0.62f + grow)
        {
            float t = (u - 0.17f) / 0.45f;
            float top = 0.78f - 0.55f * t;
            float thickness = Mathf.Lerp(0.3f, 0.1f, Mathf.Clamp01(t));
            if (v <= top + grow && v >= top - thickness - grow) return true;
        }
        return false;
    }

    private static Color MusicNoteColor(float u, float v)
    {
        if (!InMusicNote(u, v, 0.075f)) return Color.clear;
        if (!InMusicNote(u, v, 0f)) return new Color(0.35f, 0.2f, 0.02f, 1f); // viền đậm

        // Vàng, sáng hơn ở phía trên.
        return Color.Lerp(new Color(1f, 0.72f, 0.1f), new Color(1f, 0.95f, 0.5f), Mathf.InverseLerp(-0.8f, 0.8f, v));
    }

    // Vẽ một hình cho bởi hàm màu trên hệ toạ độ [-1, 1], lấy nhiều mẫu mỗi pixel để mép mịn.
    private static Sprite Draw(System.Func<float, float, Color> shade)
    {
        var texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.hideFlags = HideFlags.HideAndDontSave;

        var pixels = new Color[TextureSize * TextureSize];
        for (int py = 0; py < TextureSize; py++)
        {
            for (int px = 0; px < TextureSize; px++)
            {
                Vector3 rgb = Vector3.zero;
                float alpha = 0f;
                for (int sy = 0; sy < Samples; sy++)
                {
                    for (int sx = 0; sx < Samples; sx++)
                    {
                        float u = ((px + (sx + 0.5f) / Samples) / TextureSize) * 2f - 1f;
                        float v = ((py + (sy + 0.5f) / Samples) / TextureSize) * 2f - 1f;
                        Color c = shade(u, v);
                        rgb += new Vector3(c.r, c.g, c.b) * c.a;
                        alpha += c.a;
                    }
                }

                if (alpha > 0f) rgb /= alpha;
                pixels[py * TextureSize + px] = new Color(rgb.x, rgb.y, rgb.z, alpha / (Samples * Samples));
            }
        }

        texture.SetPixels(pixels);
        texture.Apply();

        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, TextureSize, TextureSize), new Vector2(0.5f, 0.5f), PixelsPerUnit);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    private static bool InHeart(float u, float v, float scale)
    {
        float x = u * 1.28f / scale;
        float y = (v * 1.28f + 0.12f) / scale;
        float a = x * x + y * y - 1f;
        return a * a * a - x * x * y * y * y <= 0f;
    }

    private static Color HeartColor(float u, float v)
    {
        if (!InHeart(u, v, 1f)) return Color.clear;
        if (!InHeart(u, v, 0.84f)) return new Color(0.38f, 0.04f, 0.16f, 1f); // viền đậm

        Color fill = Color.Lerp(new Color(0.93f, 0.12f, 0.32f), new Color(1f, 0.45f, 0.58f), Mathf.InverseLerp(-0.6f, 0.7f, v));

        // Đốm sáng ở thuỳ trái cho có khối.
        float hx = (u + 0.34f) / 0.2f;
        float hy = (v - 0.36f) / 0.13f;
        float highlight = Mathf.Clamp01(1.3f - (hx * hx + hy * hy));
        return Color.Lerp(fill, Color.white, highlight * 0.8f);
    }

    private static Color SpikeColor(float u, float v)
    {
        const float body = 0.54f;
        const float spikeLength = 0.4f;
        const float outline = 0.06f;

        float r = Mathf.Sqrt(u * u + v * v);
        float angle = Mathf.Atan2(v, u) / (2f * Mathf.PI) * 8f;
        float f = Mathf.Abs(Mathf.Repeat(angle, 1f) - 0.5f);

        float edge = body + spikeLength * Mathf.Max(0f, 1f - 3.2f * f);
        float outer = Mathf.Max(body + outline, edge + outline * (1f + 3f * f));
        if (r > outer) return Color.clear;
        if (r > edge) return new Color(0.09f, 0.07f, 0.13f, 1f); // viền đậm

        if (r < 0.13f) return new Color(1f, 0.8f, 0.35f, 1f);    // lõi sáng
        if (r < 0.27f) return new Color(0.95f, 0.2f, 0.2f, 1f);   // lõi đỏ cảnh báo
        if (r < 0.32f) return new Color(0.09f, 0.07f, 0.13f, 1f);

        if (r > body)
        {
            // Gai: sáng dần về phía mũi.
            return Color.Lerp(new Color(0.55f, 0.55f, 0.66f), new Color(0.95f, 0.95f, 1f), (r - body) / spikeLength);
        }

        // Thân: tối, hơi sáng ở phía trên bên trái.
        float light = Mathf.Clamp01(0.5f + 0.9f * (v - u) * 0.5f);
        return Color.Lerp(new Color(0.2f, 0.17f, 0.3f), new Color(0.42f, 0.38f, 0.55f), light);
    }
    #endregion
}
