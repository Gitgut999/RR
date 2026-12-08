using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Thêm các lớp chuyển động với tốc độ khác nhau quanh ảnh nền (vốn chỉ là một tấm phẳng cuộn đều):
// lá rơi ở nhiều độ sâu, vệt gió, cỏ sát mặt đất và bụi cây tiền cảnh trôi nhanh hơn nền.
// Mọi hình đều tự vẽ bằng code. Tự gắn vào màn nào có LoopBackground2D.
public class ParallaxBackdrop : MonoBehaviour
{
    // Ảnh nền cuộn với tốc độ 3; các lớp gần hơn ở đây đều nhanh hơn số đó.
    private class Item
    {
        public Transform transform;
        public SpriteRenderer renderer;
        public float speed;
        public float fall;        // tốc độ rơi (chỉ lá)
        public float swayAmount;
        public float swaySpeed;
        public float spin;
        public float phase;
        public float baseY;
        public float alpha;
        public bool leaf;
        public bool streak;
    }

    private readonly List<Item> items = new List<Item>();
    private Camera cam;
    private float halfWidth = 9f;
    private float boost = 1f;

    private static Sprite leafSprite, tuftSprite, bushSprite, streakSprite;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (FindFirstObjectByType<LoopBackground2D>() == null) return;
        if (FindFirstObjectByType<ParallaxBackdrop>() != null) return;
        new GameObject("ParallaxBackdrop").AddComponent<ParallaxBackdrop>();
    }

    void Start()
    {
        cam = Camera.main;
        if (cam != null) halfWidth = cam.orthographicSize * cam.aspect;
        var random = new System.Random(12345);

        // Lá rơi: lá xa nhỏ, mờ, chậm; lá gần to, rõ, nhanh.
        Color[] leafColors =
        {
            new Color(0.93f, 0.45f, 0.08f), new Color(0.98f, 0.62f, 0.14f), new Color(0.78f, 0.3f, 0.05f)
        };
        for (int i = 0; i < 16; i++)
        {
            float depth = (float)random.NextDouble(); // 0 = xa, 1 = gần
            Item leaf = Create("Leaf", Leaf, leafColors[i % leafColors.Length], -100 + Mathf.RoundToInt(depth * 20f));
            leaf.leaf = true;
            leaf.speed = Mathf.Lerp(3.6f, 7f, depth);
            leaf.fall = Mathf.Lerp(0.5f, 1.3f, depth);
            leaf.swayAmount = Mathf.Lerp(0.15f, 0.4f, (float)random.NextDouble());
            leaf.swaySpeed = Mathf.Lerp(1.5f, 3f, (float)random.NextDouble());
            leaf.spin = Mathf.Lerp(60f, 200f, (float)random.NextDouble()) * (i % 2 == 0 ? 1f : -1f);
            leaf.phase = (float)random.NextDouble() * 6.28f;
            leaf.alpha = Mathf.Lerp(0.55f, 0.95f, depth);
            leaf.transform.localScale = Vector3.one * Mathf.Lerp(0.16f, 0.34f, depth);
            leaf.transform.position = new Vector3(Range(random, -halfWidth, halfWidth + 6f), Range(random, -3f, 5.5f), 0f);
        }

        // Vệt gió: mảnh, mờ, lướt rất nhanh; rõ hơn khi Fever.
        for (int i = 0; i < 6; i++)
        {
            Item streak = Create("WindStreak", Streak, Color.white, -80);
            streak.streak = true;
            streak.speed = Range(random, 13f, 19f);
            streak.alpha = Range(random, 0.1f, 0.2f);
            streak.transform.localScale = new Vector3(Range(random, 1.6f, 3.2f), Range(random, 0.035f, 0.06f), 1f);
            streak.transform.position = new Vector3(Range(random, -halfWidth, halfWidth * 3f), Range(random, -3f, 4.4f), 0f);
        }

        // Cỏ sát mép trước của mặt đất: nhanh hơn nền một chút.
        Color tuftColor = new Color(0.47f, 0.43f, 0.07f);
        float x = -halfWidth - 2f;
        while (x < halfWidth + 3f)
        {
            Item tuft = Create("GrassTuft", Tuft, tuftColor, 30);
            tuft.speed = 4.8f;
            tuft.alpha = 1f;
            float scale = Range(random, 0.5f, 0.85f);
            tuft.transform.localScale = new Vector3(scale * (random.Next(2) == 0 ? 1f : -1f), scale, 1f);
            tuft.baseY = -4.62f + scale * 0.32f;
            tuft.transform.position = new Vector3(x, tuft.baseY, 0f);
            x += Range(random, 1.6f, 3.4f);
        }

        // Bụi cây tiền cảnh sát mép dưới màn hình: nhanh nhất, tạo cảm giác lao về phía trước.
        Color bushColor = new Color(0.13f, 0.08f, 0.05f);
        x = -halfWidth - 3f;
        while (x < halfWidth + 5f)
        {
            Item bush = Create("FrontBush", Bush, bushColor, 40);
            bush.speed = 8f;
            bush.alpha = 1f;
            // Giữ thấp để không che mặt cỏ nơi nhân vật chạy.
            float scale = Range(random, 0.9f, 1.4f);
            bush.transform.localScale = new Vector3(scale * 1.5f, scale * 0.5f, 1f);
            bush.baseY = -5.12f;
            bush.transform.position = new Vector3(x, bush.baseY, 0f);
            x += Range(random, 3.5f, 7f);
        }
    }

    private Item Create(string itemName, Sprite sprite, Color color, int order)
    {
        var go = new GameObject(itemName);
        go.transform.SetParent(transform, false);
        var item = new Item { transform = go.transform, renderer = go.AddComponent<SpriteRenderer>() };
        item.renderer.sprite = sprite;
        item.renderer.color = color;
        item.renderer.sortingOrder = order;
        items.Add(item);
        return item;
    }

    private static float Range(System.Random random, float min, float max)
    {
        return min + (float)random.NextDouble() * (max - min);
    }

    void Update()
    {
        float dt = Time.deltaTime; // theo timeScale: tạm dừng thì đứng yên, làm chậm thì chậm theo
        if (dt <= 0f) return;

        bool fever = FeverManager.instance != null && FeverManager.instance.IsActive;
        boost = Mathf.MoveTowards(boost, fever ? 1.35f : 1f, dt * 1.5f);

        float left = -halfWidth - 3.5f;
        float width = halfWidth * 2f + 7f;

        foreach (Item item in items)
        {
            Vector3 pos = item.transform.position;
            pos.x -= item.speed * boost * dt;

            if (item.leaf)
            {
                pos.y -= item.fall * dt;
                pos.y += Mathf.Cos(Time.time * item.swaySpeed + item.phase) * item.swayAmount * item.swaySpeed * dt;
                item.transform.Rotate(0f, 0f, item.spin * dt);
                if (pos.x < left || pos.y < -4.2f)
                {
                    // Xuất hiện lại ở phía trên hoặc mép phải.
                    if (UnityEngine.Random.value < 0.5f) pos = new Vector3(UnityEngine.Random.Range(-halfWidth * 0.3f, halfWidth + 3f), 5.6f, 0f);
                    else pos = new Vector3(halfWidth + UnityEngine.Random.Range(0.5f, 3f), UnityEngine.Random.Range(-1f, 5f), 0f);
                }
                // Mờ dần khi sắp chạm đất.
                Color c = item.renderer.color;
                c.a = item.alpha * Mathf.Clamp01((pos.y + 4.2f) / 1.2f);
                item.renderer.color = c;
            }
            else if (item.streak)
            {
                if (pos.x < left - 2f)
                {
                    pos.x += width + UnityEngine.Random.Range(4f, 22f);
                    pos.y = UnityEngine.Random.Range(-3f, 4.4f);
                }
                Color c = item.renderer.color;
                c.a = item.alpha * (fever ? 2.2f : 1f);
                item.renderer.color = c;
            }
            else if (pos.x < left)
            {
                pos.x += width;
            }

            item.transform.position = pos;
        }
    }

    #region Hình tự vẽ
    // shape(u, v) với u, v trong [-1, 1] trả về độ đậm 0..1; lấy mẫu 3x3 mỗi điểm ảnh cho mép mịn.
    private static Sprite Make(int width, int height, float pixelsPerUnit, Vector2 pivot, Func<float, float, float> shape)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.hideFlags = HideFlags.HideAndDontSave;

        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float sum = 0f;
                for (int sy = 0; sy < 3; sy++)
                {
                    for (int sx = 0; sx < 3; sx++)
                    {
                        float u = ((x + (sx + 0.5f) / 3f) / width) * 2f - 1f;
                        float v = ((y + (sy + 0.5f) / 3f) / height) * 2f - 1f;
                        sum += Mathf.Clamp01(shape(u, v));
                    }
                }
                pixels[y * width + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(sum / 9f * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply();

        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, width, height), pivot, pixelsPerUnit);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    // Chiếc lá: hai cung tròn giao nhau, nhọn hai đầu.
    private static Sprite Leaf
    {
        get
        {
            if (leafSprite == null)
            {
                leafSprite = Make(64, 64, 64f, new Vector2(0.5f, 0.5f), (u, v) =>
                {
                    float halfThickness = 0.42f * (1f - u * u);
                    return Mathf.Abs(u) < 0.95f && Mathf.Abs(v) < halfThickness ? 1f : 0f;
                });
            }
            return leafSprite;
        }
    }

    // Vệt gió: thanh ngang mờ dần về hai đầu.
    private static Sprite Streak
    {
        get
        {
            if (streakSprite == null)
            {
                streakSprite = Make(64, 8, 64f, new Vector2(0.5f, 0.5f), (u, v) => (1f - u * u) * (1f - v * v));
            }
            return streakSprite;
        }
    }

    // Bụi cỏ: vài ngọn nhọn xoè ra từ gốc.
    private static Sprite Tuft
    {
        get
        {
            if (tuftSprite == null)
            {
                float[] centers = { -0.62f, -0.3f, 0f, 0.34f, 0.66f };
                float[] heights = { 0.45f, 0.8f, 1f, 0.7f, 0.5f };
                float[] leans = { -0.35f, -0.15f, 0.05f, 0.2f, 0.4f };
                tuftSprite = Make(96, 64, 64f, new Vector2(0.5f, 0f), (u, v) =>
                {
                    float h = (v + 1f) * 0.5f; // 0 ở gốc, 1 ở ngọn
                    for (int i = 0; i < centers.Length; i++)
                    {
                        if (h > heights[i]) continue;
                        float t = h / heights[i];
                        float cx = centers[i] * 0.55f + leans[i] * t * t;
                        float halfWidth = 0.16f * (1f - t);
                        if (Mathf.Abs(u - cx) < halfWidth) return 1f;
                    }
                    return 0f;
                });
            }
            return tuftSprite;
        }
    }

    // Bụi cây: mấy hình tròn chồng lên nhau, đáy phẳng.
    private static Sprite Bush
    {
        get
        {
            if (bushSprite == null)
            {
                float[] cx = { -0.6f, -0.22f, 0.2f, 0.6f };
                float[] cy = { -0.55f, -0.15f, -0.3f, -0.6f };
                float[] radius = { 0.4f, 0.55f, 0.5f, 0.38f };
                bushSprite = Make(128, 64, 64f, new Vector2(0.5f, 0f), (u, v) =>
                {
                    for (int i = 0; i < cx.Length; i++)
                    {
                        // v được kéo dãn gấp đôi vì ảnh rộng gấp đôi cao.
                        float dx = u - cx[i];
                        float dy = (v - cy[i]) * 0.5f;
                        if (dx * dx + dy * dy < radius[i] * radius[i] * 0.5f) return 1f;
                        if (v < cy[i] && Mathf.Abs(dx) < radius[i] * 0.7f) return 1f;
                    }
                    return 0f;
                });
            }
            return bushSprite;
        }
    }
    #endregion
}
