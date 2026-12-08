using UnityEngine;

// Quái bị đánh trúng văng ra sau theo đường cong, xoay tít và mờ dần thay vì biến mất tại chỗ.
public class HitFlyOff : MonoBehaviour
{
    private const float Lifetime = 0.45f;
    private const float Gravity = -28f;

    private Vector3 velocity;
    private float spin;
    private float age;
    private Vector3 startScale;
    private SpriteRenderer[] renderers;
    private Color[] startColors;

    public static void Launch(GameObject target, bool upward)
    {
        HitFlyOff fly = target.AddComponent<HitFlyOff>();
        fly.velocity = new Vector3(Random.Range(9f, 12f), upward ? Random.Range(7f, 10f) : Random.Range(4f, 6f), 0f);
        fly.spin = Random.Range(540f, 900f) * (Random.value < 0.5f ? -1f : 1f);
    }

    void Awake()
    {
        startScale = transform.localScale;
        renderers = GetComponentsInChildren<SpriteRenderer>(true);
        startColors = new Color[renderers.Length];
        for (int i = 0; i < renderers.Length; i++) startColors[i] = renderers[i].color;

        // Quái đã chết không còn hoạt ảnh bay.
        foreach (Animator animator in GetComponentsInChildren<Animator>(true)) animator.enabled = false;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        age += dt;
        float t = age / Lifetime;
        if (t >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        velocity.y += Gravity * dt;
        transform.position += velocity * dt;
        transform.Rotate(0f, 0f, spin * dt);
        transform.localScale = startScale * Mathf.Lerp(1f, 0.6f, t);

        float alpha = 1f - Mathf.Clamp01((t - 0.4f) / 0.6f);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            Color c = startColors[i];
            c.a *= alpha;
            renderers[i].color = c;
        }
    }
}

// Vòng sáng nở ra tại điểm đánh trúng.
public class HitBurst : MonoBehaviour
{
    private const float Lifetime = 0.22f;

    private static Sprite ringSprite;

    private SpriteRenderer spriteRenderer;
    private Color color;
    private float age;

    public static void Spawn(Vector3 position, Color color)
    {
        var go = new GameObject("HitBurst");
        go.transform.position = position;

        HitBurst burst = go.AddComponent<HitBurst>();
        burst.color = color;
        burst.spriteRenderer = go.AddComponent<SpriteRenderer>();
        burst.spriteRenderer.sprite = Ring;
        burst.spriteRenderer.sortingOrder = 200;
        burst.spriteRenderer.color = color;
        go.transform.localScale = Vector3.one * 0.7f;
    }

    private static Sprite Ring
    {
        get
        {
            if (ringSprite != null) return ringSprite;

            const int size = 96;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.hideFlags = HideFlags.HideAndDontSave;

            var pixels = new Color32[size * size];
            float center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Vành tròn dày khoảng 6px, mép mềm, bên trong hơi sáng.
                    float d = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
                    float ring = Mathf.Clamp01(1f - Mathf.Abs(d - 40f) / 5f);
                    float glow = Mathf.Clamp01(1f - d / 40f) * 0.25f;
                    float alpha = Mathf.Max(ring, glow);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply();

            ringSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 64f);
            ringSprite.hideFlags = HideFlags.HideAndDontSave;
            return ringSprite;
        }
    }

    void Update()
    {
        age += Time.deltaTime;
        float t = age / Lifetime;
        if (t >= 1f)
        {
            Destroy(gameObject);
            return;
        }

        transform.localScale = Vector3.one * Mathf.Lerp(0.7f, 2.1f, 1f - (1f - t) * (1f - t));
        Color c = color;
        c.a *= 1f - t;
        spriteRenderer.color = c;
    }
}

// Rung camera ngắn khi mất máu. Tự gắn vào camera chính lần đầu được gọi.
public class CameraShake : MonoBehaviour
{
    private static CameraShake instance;

    private Vector3 offset;
    private float amplitude;
    private float duration;
    private float timeLeft;

    public static void Shake(float amplitude, float duration)
    {
        if (instance == null)
        {
            Camera camera = Camera.main;
            if (camera == null) return;
            instance = camera.gameObject.AddComponent<CameraShake>();
        }

        instance.amplitude = amplitude;
        instance.duration = duration;
        instance.timeLeft = duration;
    }

    void LateUpdate()
    {
        // Trả camera về chỗ cũ trước khi áp độ lệch mới, để không trôi dần.
        transform.localPosition -= offset;
        offset = Vector3.zero;

        if (timeLeft <= 0f || Time.timeScale == 0f) return;

        timeLeft -= Time.unscaledDeltaTime;
        float strength = amplitude * Mathf.Clamp01(timeLeft / duration);
        offset = new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), 0f) * strength;
        transform.localPosition += offset;
    }
}

// Tia lửa toé ra tại điểm đánh trúng: các vệt sáng bắn toả tròn rồi rơi xuống, vài đốm sáng trôi chậm
// và một chớp sáng ngắn ở tâm. Dùng chung hai ParticleSystem cho cả màn nên không tạo object mới mỗi lần đánh.
public class HitSparks : MonoBehaviour
{
    private static HitSparks instance;
    private static Texture2D dotTexture;

    private ParticleSystem streaks;
    private ParticleSystem dots;
    private Material material;

    // strong = true cho Perfect: nhiều tia hơn, bắn xa hơn.
    public static void Spawn(Vector3 position, Color color, bool strong)
    {
        if (instance == null)
        {
            var go = new GameObject("HitSparks");
            instance = go.AddComponent<HitSparks>();
            instance.Build();
        }
        instance.Emit(position, color, strong);
    }

    private void Build()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        material = new Material(shader);
        material.mainTexture = Dot;

        streaks = CreateSystem("Streaks", stretched: true);
        dots = CreateSystem("Dots", stretched: false);
    }

    private ParticleSystem CreateSystem(string name, bool stretched)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);

        ParticleSystem system = go.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 600;
        main.gravityModifier = stretched ? 1.6f : 0f;

        // Hạt chỉ sinh ra khi gọi Emit, không tự phun.
        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;

        // Sáng trọn lúc đầu, mờ dần ở nửa sau.
        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = system.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.35f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = system.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, stretched ? 0.25f : 0f));

        // Bắn ra nhanh rồi hãm lại, cho cảm giác "nổ".
        ParticleSystem.LimitVelocityOverLifetimeModule limit = system.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 1000f;
        limit.dampen = 0f;
        limit.drag = stretched ? 3.5f : 5f;

        ParticleSystemRenderer particleRenderer = go.GetComponent<ParticleSystemRenderer>();
        particleRenderer.sharedMaterial = material;
        particleRenderer.sortingOrder = stretched ? 190 : 189;
        if (stretched)
        {
            particleRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            particleRenderer.velocityScale = 0.055f;
            particleRenderer.lengthScale = 1f;
        }

        system.Play();
        return system;
    }

    private void Emit(Vector3 position, Color color, bool strong)
    {
        var emit = new ParticleSystem.EmitParams();

        // Chớp sáng ở tâm.
        emit.position = position;
        emit.velocity = Vector3.zero;
        emit.startLifetime = 0.13f;
        emit.startSize = strong ? 3.2f : 2.4f;
        emit.startColor = Color.Lerp(color, Color.white, 0.6f);
        dots.Emit(emit, 1);

        // Các vệt lửa toả tròn, hơi lệch về phía quái bị đánh văng (bên phải).
        int streakCount = strong ? 22 : 13;
        float power = strong ? 1f : 0.75f;
        for (int i = 0; i < streakCount; i++)
        {
            float angle = Random.Range(0f, Mathf.PI * 2f);
            float speed = Random.Range(6f, 15f) * power;
            emit.position = position;
            emit.velocity = new Vector3(Mathf.Cos(angle) * speed + 3f, Mathf.Sin(angle) * speed + 1.5f, 0f);
            emit.startLifetime = Random.Range(0.22f, 0.45f);
            emit.startSize = Random.Range(0.16f, 0.3f);
            emit.startColor = Color.Lerp(color, Color.white, Random.Range(0f, 0.7f));
            streaks.Emit(emit, 1);
        }

        // Vài đốm sáng tròn trôi chậm hơn.
        int dotCount = strong ? 8 : 5;
        for (int i = 0; i < dotCount; i++)
        {
            float angle = Random.Range(0f, Mathf.PI * 2f);
            float speed = Random.Range(2f, 6f) * power;
            emit.position = position + (Vector3)(Random.insideUnitCircle * 0.25f);
            emit.velocity = new Vector3(Mathf.Cos(angle) * speed, Mathf.Sin(angle) * speed, 0f);
            emit.startLifetime = Random.Range(0.3f, 0.55f);
            emit.startSize = Random.Range(0.25f, 0.5f);
            emit.startColor = Color.Lerp(color, Color.white, Random.Range(0.1f, 0.5f));
            dots.Emit(emit, 1);
        }
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (material != null) Destroy(material);
    }

    private static Texture2D Dot
    {
        get
        {
            if (dotTexture != null) return dotTexture;

            const int size = 48;
            dotTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            dotTexture.wrapMode = TextureWrapMode.Clamp;
            dotTexture.hideFlags = HideFlags.HideAndDontSave;

            var pixels = new Color32[size * size];
            float center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Lõi đặc, mép mềm.
                    float d = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center)) / center;
                    float alpha = Mathf.Clamp01((1f - d) * 2.2f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            dotTexture.SetPixels32(pixels);
            dotTexture.Apply();
            return dotTexture;
        }
    }
}

// Tìm màu chủ đạo của một sprite (ong thì cam, quái xanh thì xanh lá...) để tia lửa toé ra đúng màu con quái bị đánh.
// Kết quả được nhớ lại theo từng sprite nên mỗi loại quái chỉ phải tính một lần.
public static class SpriteColor
{
    private const int SampleSize = 48;

    private static readonly System.Collections.Generic.Dictionary<Sprite, Color> cache =
        new System.Collections.Generic.Dictionary<Sprite, Color>();

    public static Color Of(SpriteRenderer spriteRenderer, Color fallback)
    {
        if (spriteRenderer == null || spriteRenderer.sprite == null) return fallback;

        Sprite sprite = spriteRenderer.sprite;
        Color color;
        if (!cache.TryGetValue(sprite, out color))
        {
            color = Compute(sprite, fallback);
            cache[sprite] = color;
        }
        return color;
    }

    private static Color Compute(Sprite sprite, Color fallback)
    {
        Texture2D source = sprite.texture;
        if (source == null) return fallback;

        // Texture của sprite thường không cho đọc pixel trực tiếp, nên vẽ thu nhỏ nó ra một texture tạm rồi đọc ở đó.
        RenderTexture target = RenderTexture.GetTemporary(SampleSize, SampleSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture previous = RenderTexture.active;
        Graphics.Blit(source, target);
        RenderTexture.active = target;

        var copy = new Texture2D(SampleSize, SampleSize, TextureFormat.RGBA32, false);
        copy.ReadPixels(new Rect(0, 0, SampleSize, SampleSize), 0, 0);
        copy.Apply();
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(target);

        // Chỉ xét vùng của sprite này trong tấm texture (texture có thể chứa nhiều khung hình).
        Rect rect = sprite.textureRect;
        int xMin = Mathf.Clamp(Mathf.FloorToInt(rect.xMin / source.width * SampleSize), 0, SampleSize - 1);
        int xMax = Mathf.Clamp(Mathf.CeilToInt(rect.xMax / source.width * SampleSize), xMin + 1, SampleSize);
        int yMin = Mathf.Clamp(Mathf.FloorToInt(rect.yMin / source.height * SampleSize), 0, SampleSize - 1);
        int yMax = Mathf.Clamp(Mathf.CeilToInt(rect.yMax / source.height * SampleSize), yMin + 1, SampleSize);

        // Trung bình có trọng số: pixel càng đậm màu càng được tính nhiều, để viền đen và mảng trắng không kéo màu về xám.
        Color[] pixels = copy.GetPixels();
        Object.Destroy(copy);

        Vector3 sum = Vector3.zero;
        float weightSum = 0f;
        for (int y = yMin; y < yMax; y++)
        {
            for (int x = xMin; x < xMax; x++)
            {
                Color p = pixels[y * SampleSize + x];
                if (p.a < 0.5f) continue;

                float h, s, v;
                Color.RGBToHSV(p, out h, out s, out v);
                float weight = s * s * v + 0.001f;
                sum += new Vector3(p.r, p.g, p.b) * weight;
                weightSum += weight;
            }
        }

        if (weightSum <= 0.01f) return fallback;

        // Đẩy độ sáng và độ đậm lên để tia lửa nổi trên nền.
        Vector3 average = sum / weightSum;
        float hue, saturation, value;
        Color.RGBToHSV(new Color(average.x, average.y, average.z), out hue, out saturation, out value);
        return Color.HSVToRGB(hue, Mathf.Clamp01(saturation * 1.15f), Mathf.Max(value, 0.95f));
    }
}
