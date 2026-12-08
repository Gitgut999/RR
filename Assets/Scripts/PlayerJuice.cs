using UnityEngine;

// Chuyển động bằng code cho nhân vật, dùng lại ba tư thế sẵn có (chạy, đánh trên, đánh dưới):
// nhún theo nhịp khi chạy, co giãn khi ra đòn, giật lùi và nháy đỏ khi mất máu, loé xanh khi hồi máu,
// hào quang khi Fever. PlayerController tự gắn script này lúc vào màn.
public class PlayerJuice : MonoBehaviour
{
    public static PlayerJuice instance { get; private set; }

    private const int Run = 0, Top = 1, Bottom = 2;
    private const float AttackTime = 0.16f;
    private const float HurtTime = 0.5f;
    private const float HealTime = 0.45f;
    private const float FeverPopTime = 0.3f;

    private static readonly Color HurtColor = new Color(1f, 0.35f, 0.35f, 1f);
    private static readonly Color HealColor = new Color(0.78f, 1f, 0.82f, 1f);

    private static readonly Color FlashRed = new Color(1f, 0.1f, 0.1f, 1f);
    private static readonly int TintId = Shader.PropertyToID("_Tint");
    private static readonly int FlashColorId = Shader.PropertyToID("_FlashColor");
    private static readonly int FlashAmountId = Shader.PropertyToID("_FlashAmount");

    private static Sprite glowSprite;

    private Material flashMaterial;
    private MaterialPropertyBlock block;

    // Độ lệch giật lùi; tư thế đánh trên do PlayerController đặt vị trí nên nó tự cộng giá trị này.
    public Vector3 KnockOffset { get; private set; }

    private readonly Transform[] poses = new Transform[3];
    private readonly SpriteRenderer[] renderers = new SpriteRenderer[3];
    private readonly Vector3[] baseScales = new Vector3[3];
    private readonly Vector3[] basePositions = new Vector3[3];

    private readonly float[] attackTimers = new float[3];
    private float hurtTimer;
    private float healTimer;
    private float feverPopTimer;
    private bool wasFever;

    private SpriteRenderer aura;
    private float beatMs;
    private float beatOriginMs;

    public void Setup(GameObject run, GameObject top, GameObject bottom)
    {
        instance = this;
        block = new MaterialPropertyBlock();
        Shader flash = Resources.Load<Shader>("SpriteFlash");
        if (flash != null && flash.isSupported) flashMaterial = new Material(flash);
        Register(Run, run);
        Register(Top, top);
        Register(Bottom, bottom);

        var auraObject = new GameObject("FeverAura");
        aura = auraObject.AddComponent<SpriteRenderer>();
        aura.sprite = Glow;
        aura.enabled = false;
        if (renderers[Run] != null)
        {
            aura.sortingLayerID = renderers[Run].sortingLayerID;
            aura.sortingOrder = renderers[Run].sortingOrder - 1;
        }
    }

    private void Register(int index, GameObject pose)
    {
        if (pose == null) return;
        poses[index] = pose.transform;
        renderers[index] = pose.GetComponentInChildren<SpriteRenderer>(true);
        if (flashMaterial != null && renderers[index] != null) renderers[index].sharedMaterial = flashMaterial;
        baseScales[index] = pose.transform.localScale;
        basePositions[index] = pose.transform.position;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    public void Attack(NoteLane lane)
    {
        attackTimers[lane == NoteLane.Top ? Top : Bottom] = AttackTime;
    }

    public void Hurt()
    {
        hurtTimer = HurtTime;
        healTimer = 0f;
    }

    public void Heal()
    {
        healTimer = HealTime;
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return; // đang tạm dừng hoặc đã hết màn

        hurtTimer = Mathf.Max(0f, hurtTimer - dt);
        healTimer = Mathf.Max(0f, healTimer - dt);
        feverPopTimer = Mathf.Max(0f, feverPopTimer - dt);
        for (int i = 0; i < attackTimers.Length; i++) attackTimers[i] = Mathf.Max(0f, attackTimers[i] - dt);

        bool fever = FeverManager.instance != null && FeverManager.instance.IsActive;
        if (fever && !wasFever) feverPopTimer = FeverPopTime;
        wasFever = fever;

        float hurt = hurtTimer / HurtTime;
        KnockOffset = new Vector3(-0.45f * hurt * hurt, 0f, 0f);

        float beat = BeatPulse();
        float feverPop = 1f + 0.22f * (feverPopTimer / FeverPopTime);

        // Màu chung cho cả ba tư thế: nháy đỏ khi đau > loé xanh khi hồi máu. Khi Fever giữ nguyên màu gốc
        // (nhuộm hồng làm tóc nhân vật ngả xám), chỉ dùng hào quang phía sau.
        Color tint = Color.white;
        if (healTimer > 0f) tint = Color.Lerp(tint, HealColor, healTimer / HealTime);

        // Nháy đỏ: có shader thì trộn thẳng về màu đỏ (đỏ thật cả ở vùng tóc xanh);
        // không có thì đành nhuộm màu như cũ.
        float blink = hurtTimer > 0f ? Mathf.Sqrt(hurt) * (0.75f + 0.25f * Mathf.Sin(Time.time * 45f)) : 0f;
        if (flashMaterial == null && blink > 0f) tint = Color.Lerp(tint, HurtColor, blink);

        for (int i = 0; i < poses.Length; i++)
        {
            if (poses[i] == null) continue;

            // Ra đòn: phình ngang, dẹt dọc rồi bật về. Chạy: nhún nhẹ theo nhịp nhạc.
            float attack = attackTimers[i] / AttackTime;
            float stretchX = 1f + 0.18f * attack;
            float stretchY = 1f - 0.12f * attack;
            float lift = 0f;

            if (i == Run)
            {
                stretchX *= 1f - 0.03f * beat;
                stretchY *= 1f + 0.05f * beat;
                // Sprite xoay quanh tâm nên phải nâng lên chút để chân vẫn chạm đất khi kéo dãn.
                if (renderers[i] != null && renderers[i].sprite != null)
                {
                    lift = (stretchY - 1f) * renderers[i].sprite.bounds.extents.y * Mathf.Abs(baseScales[i].y);
                }
            }

            // Đau thì co người lại một chút.
            stretchX *= 1f - 0.08f * hurt;
            stretchY *= 1f - 0.08f * hurt;

            Vector3 scale = baseScales[i];
            scale.x *= stretchX * feverPop;
            scale.y *= stretchY * feverPop;
            poses[i].localScale = scale;

            if (i != Top) poses[i].position = basePositions[i] + KnockOffset + new Vector3(0f, lift, 0f);
            if (renderers[i] == null) continue;
            if (flashMaterial != null)
            {
                renderers[i].GetPropertyBlock(block);
                block.SetColor(TintId, tint);
                block.SetColor(FlashColorId, FlashRed);
                block.SetFloat(FlashAmountId, blink * 0.8f);
                renderers[i].SetPropertyBlock(block);
            }
            else
            {
                renderers[i].color = tint;
            }
        }

        UpdateAura(fever);
    }

    // 1 ngay tại phách, tắt dần cho tới phách sau. Chỉ có khi biết BPM của bài.
    private float BeatPulse()
    {
        FMOD_Spawner spawner = FMOD_Spawner.instance;
        if (spawner == null || !spawner.IsChartMode || spawner.ActiveChart == null) return 0f;

        if (beatMs <= 0f)
        {
            SongChart chart = spawner.ActiveChart;
            if (chart.bpm <= 0f) return 0f;
            beatMs = 60000f / chart.bpm;
            // Chart soạn theo nhạc ghi sẵn một phách thật của bài; chart cũ thì coi note đầu tiên là phách.
            if (chart.beatOffsetMs >= 0f) beatOriginMs = chart.beatOffsetMs;
            else beatOriginMs = (chart.notes != null && chart.notes.Count > 0) ? chart.notes[0].timeMs : 0;
        }

        float phase = Mathf.Repeat((spawner.SongTimeMs - beatOriginMs) / beatMs, 1f);
        return Mathf.Exp(-phase * 5f);
    }

    private void UpdateAura(bool fever)
    {
        if (aura == null) return;
        aura.enabled = fever;
        if (!fever) return;

        // Bám theo tư thế đang hiện.
        for (int i = 0; i < poses.Length; i++)
        {
            if (poses[i] != null && poses[i].gameObject.activeInHierarchy)
            {
                aura.transform.position = poses[i].position;
                break;
            }
        }

        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 9f);
        Color color = FeverManager.instance.feverColor;
        color.a = 0.65f + 0.25f * pulse;
        aura.color = color;
        aura.transform.localScale = Vector3.one * (3.3f + 0.35f * pulse);
    }

    public static Sprite Glow
    {
        get
        {
            if (glowSprite != null) return glowSprite;

            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.hideFlags = HideFlags.HideAndDontSave;

            var pixels = new Color32[size * size];
            float center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center)) / center;
                    float alpha = Mathf.Clamp01(1f - d);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply();

            glowSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
            glowSprite.hideFlags = HideFlags.HideAndDontSave;
            return glowSprite;
        }
    }
}
