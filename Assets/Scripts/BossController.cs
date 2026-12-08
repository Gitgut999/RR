using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Boss cuối bài: bay vào ở mép phải, lơ lửng và "bắn" note của đoạn đó ra từ chỗ nó đứng, hết đoạn thì bị hạ.
// Hình boss mượn sprite quái thường phóng to và nhuộm tím; muốn hình riêng thì thay sprite ở hàm Create.
// Đoạn boss lấy từ bossStartMs / bossEndMs của chart.
public class BossController : MonoBehaviour
{
    public static BossController instance { get; private set; }

    private const int EnterMs = 1600;
    private const float BodyScale = 3.2f;
    private const int DefeatBonus = 500;

    // Nhuộm tím khi boss chỉ là quái thường phóng to; có hình rồng riêng thì giữ màu gốc.
    private static Color BodyTint = new Color(0.8f, 0.55f, 1f, 1f);
    private static readonly Color BorrowedTint = new Color(0.8f, 0.55f, 1f, 1f);
    private static readonly Color AuraColor = new Color(0.75f, 0.2f, 1f, 0.6f);
    private static readonly Color WarningColor = new Color(1f, 0.35f, 0.35f);

    // Note do boss bắn sẽ xuất phát từ hoành độ này.
    public float MuzzleX => homeX - 1.7f;

    private int startMs;
    private int endMs;
    private float homeX;
    private float topY;
    private float bottomY;

    private Transform body;
    private SpriteRenderer[] renderers;
    private SpriteRenderer aura;
    private Vector3 bodyScale;

    private float recoil;
    private float aimY;
    private float currentY;
    private bool announced;
    private bool defeated;

    // Phản ứng khi trúng đòn.
    private float hitShake;
    private float flash;
    private Material flashMaterial;
    private MaterialPropertyBlock block;

    // Kiểu đạn.
    private const int ShotPatternMs = 3200;
    private const float LobHeight = 0.9f;
    private static readonly Color MuzzleColor = new Color(0.85f, 0.45f, 1f, 1f);
    private static readonly Color DefeatSparkColor = new Color(0.85f, 0.45f, 1f, 1f);
    private static readonly Color HealthColor = new Color(0.85f, 0.25f, 1f, 1f);

    // Đòn lao tới.
    private enum ChargeState { None, Pending, Dash, Knocked, Return }
    private const int ChargeFirstDelayMs = 3000;  // boss vào được chừng này mới lao lần đầu
    private const int ChargeLastMarginMs = 900;   // không lao sát lúc bị hạ
    private const int ChargeSpacingMs = 6500;     // khoảng cách giữa hai lần lao
    private const int ChargeWindupMs = 350;
    private const int ChargeRecoverMs = 800;
    private const int ChargeBonus = 100;
    private const float ChargeScale = 0.72f;
    private ChargeState chargeState;
    private Note chargeNote;
    private int chargeLaunchMs;
    private int chargeBlockFromMs = int.MaxValue;
    private int chargeBlockToMs = int.MinValue;
    private int lastChargeTargetMs = -1000000;
    // Chart tự chỉ định note nào là đòn lao tới (SongChart.bossChargeMs). Trống = boss tự chọn theo các mốc ở trên.
    private List<int> chargeTimes;
    private Vector3 chargeFrom;
    private float chargeClock;
    private bool chargeWarned;
    private float headOffset = 1.5f;
    private SpriteRenderer warning;

    // Rơi khi bị hạ.
    private const float FallHoldSeconds = 0.28f;
    private const float FallGravity = -24f;
    private Vector3 fallVelocity;
    private float fallClock;
    private int fallBursts;

    private GameObject healthRoot;
    private RectTransform healthFill;
    private Image healthImage;

    public static void Create(SongChart chart, GameObject visualPrefab, Vector3 topSpawn, Vector3 bottomSpawn)
    {
        if (visualPrefab == null) return;

        var root = new GameObject("Boss");
        BossController boss = root.AddComponent<BossController>();
        boss.startMs = chart.bossStartMs;
        boss.endMs = chart.bossEndMs;
        boss.chargeTimes = chart.bossChargeMs;
        boss.homeX = topSpawn.x - 2.7f;
        boss.topY = topSpawn.y;
        boss.bottomY = bottomSpawn.y;
        boss.currentY = (topSpawn.y + bottomSpawn.y) * 0.5f;

        // Thân boss: một con quái thường, bỏ phần logic note, giữ hoạt ảnh.
        GameObject visual = Instantiate(visualPrefab, new Vector3(boss.homeX + 8f, boss.currentY, 0f), Quaternion.identity);
        visual.name = "BossBody";
        foreach (Note note in visual.GetComponentsInChildren<Note>(true)) Destroy(note);

        MonsterSkinLibrary skins = MonsterSkinLibrary.Instance;
        // Ưu tiên bộ hình boss riêng; chưa có thì mượn rồng xanh.
        bool isDragon = false;
        if (skins != null && skins.HasBoss)
        {
            isDragon = MonsterSkin.Apply(visual, skins.bossFly, null, 1.5f) != null;
            // Đuôi của hình này dài về bên phải: lùi vào trong để không bị cắt ở mép màn hình.
            if (isDragon) boss.homeX -= 0.55f;
        }
        else if (skins != null && skins.HasDragon) isDragon = MonsterSkin.Apply(visual, skins.dragonFly, null, 1.6f) != null;
        BodyTint = isDragon ? Color.white : BorrowedTint;

        boss.body = visual.transform;
        boss.bodyScale = visual.transform.localScale * BodyScale;
        boss.body.localScale = boss.bodyScale;
        boss.renderers = visual.GetComponentsInChildren<SpriteRenderer>(true);
        // Shader loé màu để boss nháy trắng được khi trúng đòn (nhuộm màu thường chỉ làm tối đi).
        Shader flashShader = Resources.Load<Shader>("SpriteFlash");
        if (flashShader != null) boss.flashMaterial = new Material(flashShader);

        foreach (SpriteRenderer sr in boss.renderers)
        {
            sr.color = BodyTint;
            sr.sortingOrder = 5; // note chui ra từ phía sau boss
            if (boss.flashMaterial != null) sr.sharedMaterial = boss.flashMaterial;
        }
        boss.ApplyLook(0f);

        var auraObject = new GameObject("BossAura");
        boss.aura = auraObject.AddComponent<SpriteRenderer>();
        boss.aura.sprite = PlayerJuice.Glow;
        boss.aura.color = AuraColor;
        boss.aura.sortingOrder = 4;

        boss.BuildHealthBar();
        boss.SetVisible(false);
        instance = boss;
    }

    private void BuildHealthBar()
    {
        Canvas canvas = UIKit.FindCanvas(gameObject.scene);
        if (canvas == null) return;

        Image background = UIKit.Panel("BossHealth", canvas.transform, new Color(0f, 0f, 0f, 0.6f));
        background.raycastTarget = false;
        UIKit.Place(background.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -36f), new Vector2(230f, 11f));
        healthRoot = background.gameObject;

        Image fill = UIKit.Panel("Fill", background.transform, HealthColor);
        fill.raycastTarget = false;
        healthImage = fill;
        healthFill = fill.rectTransform;
        healthFill.anchorMin = Vector2.zero;
        healthFill.anchorMax = Vector2.one;
        healthFill.offsetMin = healthFill.offsetMax = Vector2.zero;

        TextMeshProUGUI label = UIKit.Label("Label", background.transform, "BOSS", 8f, FontStyles.Bold, TextAlignmentOptions.Center);
        UIKit.Stretch(label.rectTransform);

        healthRoot.SetActive(false);
    }

    // Boss chỉ bắn được note khi nó đã vào vị trí lúc note rời nòng và còn đó lúc note tới đích.
    // Trong lúc boss đang lao tới thì nó không bắn: note của quãng đó bay vào từ ngoài màn hình như thường.
    public bool CanFire(int launchTimeMs, int targetTimeMs)
    {
        if (defeated || launchTimeMs < startMs || targetTimeMs > endMs) return false;
        return launchTimeMs < chargeBlockFromMs || launchTimeMs > chargeBlockToMs;
    }

    #region Bắn đạn
    // Gọi đúng lúc một note rời nòng: boss giật lùi và nghiêng về phía làn vừa bắn.
    public void Fire(NoteLane lane, Note note)
    {
        if (defeated || body == null) return;

        if (note != null && note == chargeNote)
        {
            chargeState = ChargeState.Dash;
            chargeFrom = body.position;
            chargeClock = 0f;
            return;
        }

        recoil = 1f;
        aimY = (lane == NoteLane.Top) ? topY * 0.45f : bottomY * 0.45f;

        // Ba kiểu đạn, đổi kiểu sau mỗi vài giây: bắn thẳng theo làn, phun từ miệng rồi nhập làn,
        // và ném vồng. Chỉ áp dụng cho quái thường; note giữ, gai, vật phẩm luôn bay thẳng cho dễ đọc.
        if (note != null && note.type == NoteType.Normal)
        {
            int kind = Mathf.Abs((note.TargetTimeMs - startMs) / ShotPatternMs) % 3;
            if (kind == 1) note.SetCurve(body.position.y - note.spawnPos.y, 0f);
            else if (kind == 2) note.SetCurve(0f, LobHeight);
        }

        if (note != null) HitBurst.Spawn(new Vector3(MuzzleX, note.transform.position.y, 0f), MuzzleColor);
    }

    // Một note boss bắn ra vừa bị đánh văng: boss rung lắc và loé trắng.
    public void TakeHit()
    {
        if (defeated) return;
        hitShake = 1f;
        flash = Mathf.Max(flash, 0.75f);
    }
    #endregion

    #region Đòn lao tới
    // Spawner hỏi trước khi bắn một note: nếu được nhận, note đó thành đòn lao tới của boss.
    public bool TryClaimCharge(Note note, int launchTimeMs, int targetTimeMs)
    {
        if (defeated || note == null || note.type != NoteType.Normal) return false;

        if (chargeTimes != null && chargeTimes.Count > 0)
        {
            // Chart đã chọn sẵn: chỉ đúng những note đó (thường là phách đầu câu nhạc) mới thành đòn lao tới.
            if (targetTimeMs == lastChargeTargetMs || !chargeTimes.Contains(targetTimeMs)) return false;
        }
        else
        {
            if (targetTimeMs < startMs + ChargeFirstDelayMs || targetTimeMs > endMs - ChargeLastMarginMs) return false;
            if (targetTimeMs - lastChargeTargetMs < ChargeSpacingMs) return false;
        }

        lastChargeTargetMs = targetTimeMs;
        chargeNote = note;
        chargeLaunchMs = launchTimeMs;
        chargeBlockFromMs = launchTimeMs - ChargeWindupMs;
        chargeBlockToMs = targetTimeMs + ChargeRecoverMs;
        chargeState = ChargeState.Pending;
        note.HideAlways();
        return true;
    }

    // Người chơi đánh trúng lúc boss lao tới: boss bị hất ngược về chỗ cũ.
    public void ChargeRepelled()
    {
        if (defeated || body == null) return;

        chargeNote = null;
        chargeState = ChargeState.Knocked;
        chargeFrom = body.position;
        chargeClock = 0f;
        hitShake = 1f;
        flash = 1f;

        ScoreManager.instance?.AddBonus(ChargeBonus);
        CameraShake.Shake(0.18f, 0.25f);
        HitSparks.Spawn(body.position, Color.white, true);
        JudgementText.instance?.Show("COUNTER!", new Color(1f, 0.85f, 0.2f));
    }

    // Vị trí thân boss trong lúc đang lao tới / quay về. Trả về false nếu boss đang đứng yên ở chỗ cũ.
    private bool TickCharge(int now, Vector3 home, out Vector3 position, out float scale, out float tilt)
    {
        position = home;
        scale = 1f;
        tilt = 0f;
        float dt = Time.deltaTime;

        switch (chargeState)
        {
            case ChargeState.Pending:
            {
                if (chargeNote == null) { chargeState = ChargeState.None; return false; }
                int untilLaunch = chargeLaunchMs - now;
                if (untilLaunch > ChargeWindupMs) return false;

                if (!chargeWarned)
                {
                    chargeWarned = true;
                    JudgementText.instance?.Show("CHARGE!", WarningColor);
                }

                // Lấy đà: lùi ra sau, hạ về đúng làn sắp lao tới.
                float w = 1f - Mathf.Clamp01(untilLaunch / (float)ChargeWindupMs);
                position = new Vector3(home.x + 0.9f * w, Mathf.Lerp(home.y, chargeNote.hitPos.y, w), 0f);
                scale = 1f - 0.12f * w;
                tilt = -8f * w;
                ShowWarning(chargeNote.hitPos, w);
                return true;
            }

            case ChargeState.Dash:
            {
                // Note bị huỷ hoặc đã trượt: boss lao hụt, quay về.
                if (chargeNote == null || chargeNote.IsJudged)
                {
                    chargeNote = null;
                    chargeState = ChargeState.Return;
                    chargeFrom = body.position;
                    chargeClock = 0f;
                    position = chargeFrom;
                    scale = ChargeScale;
                    return true;
                }

                chargeClock += dt;
                float blend = Mathf.Clamp01(chargeClock / 0.15f);
                Vector3 target = chargeNote.transform.position + new Vector3(headOffset * ChargeScale, 0f, 0f);
                position = Vector3.Lerp(chargeFrom, target, blend);
                scale = Mathf.Lerp(0.88f, ChargeScale, blend);
                tilt = 10f;
                ShowWarning(chargeNote.hitPos, 1f);
                return true;
            }

            case ChargeState.Knocked:
            case ChargeState.Return:
            {
                bool knocked = chargeState == ChargeState.Knocked;
                float duration = knocked ? 0.6f : 0.5f;
                chargeClock += dt;
                float t = Mathf.Clamp01(chargeClock / duration);
                float eased = 1f - (1f - t) * (1f - t);

                position = Vector3.Lerp(chargeFrom, home, eased);
                scale = Mathf.Lerp(ChargeScale, 1f, eased);
                if (knocked)
                {
                    // Bị hất văng: bay vồng lên và lộn một vòng.
                    position.y += Mathf.Sin(t * Mathf.PI) * 1.1f;
                    tilt = -360f * eased;
                }
                HideWarning();

                if (t >= 1f)
                {
                    chargeState = ChargeState.None;
                    chargeWarned = false;
                    currentY = home.y;
                    return false;
                }
                return true;
            }
        }

        return false;
    }

    // Vòng đỏ nhấp nháy ở điểm đánh của làn boss sắp lao vào.
    private void ShowWarning(Vector3 position, float strength)
    {
        if (warning == null)
        {
            var warningObject = new GameObject("BossChargeWarning");
            warning = warningObject.AddComponent<SpriteRenderer>();
            warning.sprite = PlayerJuice.Glow;
            warning.sortingOrder = 4;
        }

        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 22f);
        warning.enabled = true;
        warning.transform.position = position;
        warning.transform.localScale = Vector3.one * (1.6f + 0.5f * pulse);
        warning.color = new Color(1f, 0.2f, 0.2f, strength * (0.45f + 0.4f * pulse));
    }

    private void HideWarning()
    {
        if (warning != null) warning.enabled = false;
    }
    #endregion

    void Update()
    {
        if (defeated)
        {
            TickFall();
            return;
        }

        FMOD_Spawner spawner = FMOD_Spawner.instance;
        if (spawner == null) return;

        if (spawner.IsGameEnded)
        {
            if (healthRoot != null) healthRoot.SetActive(false);
            HideWarning();
            return;
        }

        int now = spawner.SongTimeMs;
        if (now < startMs - EnterMs) return;

        if (!announced)
        {
            announced = true;
            SetVisible(true);
            if (healthRoot != null) healthRoot.SetActive(true);
            JudgementText.instance?.Show("BOSS!", WarningColor);
            // Nửa bề ngang thân: lúc lao tới, đầu boss (mép trái) phải nằm đúng chỗ của note.
            if (renderers.Length > 0 && renderers[0] != null) headOffset = renderers[0].bounds.extents.x * 0.8f;
        }

        if (now >= endMs)
        {
            Defeat();
            return;
        }

        float dt = Time.deltaTime;
        recoil = Mathf.MoveTowards(recoil, 0f, dt * 5f);
        hitShake = Mathf.MoveTowards(hitShake, 0f, dt * 4.5f);
        flash = Mathf.MoveTowards(flash, 0f, dt * 5f);
        aimY = Mathf.MoveTowards(aimY, 0f, dt * 1.2f);
        currentY = Mathf.Lerp(currentY, aimY, 1f - Mathf.Exp(-6f * dt));

        // Bay vào chậm dần rồi lơ lửng.
        float enter = Mathf.Clamp01((now - (startMs - EnterMs)) / (float)EnterMs);
        float eased = 1f - (1f - enter) * (1f - enter) * (1f - enter);
        var home = new Vector3(Mathf.Lerp(homeX + 8f, homeX, eased) + 0.45f * recoil, currentY + Mathf.Sin(Time.time * 2.2f) * 0.35f, 0f);

        Vector3 position;
        float scale, tilt;
        if (!TickCharge(now, home, out position, out scale, out tilt))
        {
            position = home;
            scale = 1f;
            tilt = 0f;
            HideWarning();
        }

        // Trúng đòn: rung lắc và co giật nhẹ.
        if (hitShake > 0f)
        {
            position += new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), 0f) * (0.16f * hitShake);
            if (chargeState == ChargeState.None || chargeState == ChargeState.Pending) tilt += Mathf.Sin(Time.time * 55f) * 7f * hitShake;
        }

        body.position = position;
        body.rotation = Quaternion.Euler(0f, 0f, tilt);
        body.localScale = bodyScale * (scale * (1f + 0.08f * recoil - 0.06f * hitShake));
        ApplyLook(flash);

        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 6f);
        aura.transform.position = body.position;
        aura.transform.localScale = Vector3.one * ((5.2f + 0.5f * pulse + 0.8f * recoil) * scale);

        if (healthFill != null)
        {
            float left = 1f - Mathf.Clamp01((now - startMs) / (float)Mathf.Max(1, endMs - startMs));
            healthFill.anchorMax = new Vector2(left, 1f);
            // Thanh máu cũng loé trắng theo mỗi đòn trúng.
            if (healthImage != null) healthImage.color = Color.Lerp(HealthColor, Color.white, flash);
        }
    }

    // Màu thân boss: nhuộm (BodyTint) cộng với loé trắng theo mức flash.
    private void ApplyLook(float flashAmount)
    {
        if (flashMaterial != null)
        {
            if (block == null) block = new MaterialPropertyBlock();
            foreach (SpriteRenderer sr in renderers)
            {
                if (sr == null) continue;
                sr.GetPropertyBlock(block);
                block.SetColor("_Tint", BodyTint);
                block.SetColor("_FlashColor", Color.white);
                block.SetFloat("_FlashAmount", flashAmount);
                sr.SetPropertyBlock(block);
            }
            return;
        }

        Color tint = Color.Lerp(BodyTint, Color.white, flashAmount);
        foreach (SpriteRenderer sr in renderers)
        {
            if (sr != null) sr.color = tint;
        }
    }

    #region Bị hạ
    private void Defeat()
    {
        defeated = true;
        chargeNote = null;
        HideWarning();

        JudgementText.instance?.Show("BOSS DOWN!", new Color(1f, 0.85f, 0.2f));
        ScoreManager.instance?.AddBonus(DefeatBonus);
        CameraShake.Shake(0.25f, 0.35f);

        Vector3 center = body.position;
        HitBurst.Spawn(center, new Color(1f, 0.85f, 0.2f, 1f));
        HitSparks.Spawn(center, DefeatSparkColor, true);

        // Thân boss khựng lại, nổ lốp bốp rồi rơi xoay xuống khỏi màn hình (xem TickFall).
        if (body.TryGetComponent(out MonsterSkin skin)) skin.enabled = false;
        // Bật nhẹ về phía trong màn hình để người chơi thấy trọn cảnh nó rơi.
        fallVelocity = new Vector3(-1.6f, 6.5f, 0f);
        fallClock = 0f;
        fallBursts = 0;

        if (aura != null) Destroy(aura.gameObject);
        if (healthRoot != null) Destroy(healthRoot);
    }

    private void TickFall()
    {
        if (body == null) return;

        float dt = Time.deltaTime;
        fallClock += dt;

        // Khựng lại một nhịp ngắn trước khi rơi.
        if (fallClock > FallHoldSeconds)
        {
            fallVelocity.y += FallGravity * dt;
            body.position += fallVelocity * dt;
            body.Rotate(0f, 0f, -(160f + 420f * (fallClock - FallHoldSeconds)) * dt);
        }
        else
        {
            body.position += new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), 0f) * 0.05f;
        }

        // Nổ nối tiếp ở vài chỗ trên thân.
        if (fallBursts < 5 && fallClock >= fallBursts * 0.16f)
        {
            fallBursts++;
            Vector3 at = body.position + new Vector3(Random.Range(-1.2f, 1.2f), Random.Range(-0.9f, 0.9f), 0f);
            HitSparks.Spawn(at, (fallBursts % 2 == 0) ? Color.white : DefeatSparkColor, true);
            HitBurst.Spawn(at, new Color(1f, 0.85f, 0.2f, 1f));
        }

        ApplyLook(0.35f + 0.45f * Mathf.Abs(Mathf.Sin(fallClock * 26f)));

        if (body.position.y < -9f || fallClock > 3f)
        {
            Destroy(body.gameObject);
            body = null;
        }
    }
    #endregion

    private void SetVisible(bool visible)
    {
        if (body != null) body.gameObject.SetActive(visible);
        if (aura != null) aura.enabled = visible;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (flashMaterial != null) Destroy(flashMaterial);
        if (warning != null) Destroy(warning.gameObject);
    }
}
