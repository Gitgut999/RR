using UnityEngine;

public enum NoteLane
{
    Top,
    Bottom
}

public enum NoteType
{
    Normal,   // Đánh đúng nhịp
    Hold,     // Đánh rồi giữ phím tới hết thân note
    Obstacle, // Không đánh được, phải né bằng cách ở làn còn lại
    Heart,    // Đánh trúng thì hồi máu, bỏ lỡ không bị phạt
    Masher,   // Quái to dừng lại trước mặt: đập liên tục bằng phím nào cũng được cho tới khi nó văng đi
    Pickup    // Nốt nhạc thưởng: đang ở đúng làn lúc nó bay tới thì tự nhặt, bỏ lỡ không bị phạt
}

public class Note : MonoBehaviour
{
    public float travelTimeMs = 2000f;

    [Tooltip("Quái bị huỷ khi đi quá điểm hit chừng này (1 = đúng điểm hit, 1.4 = quá 40% quãng đường).")]
    public float despawnProgress = 1.4f;

    [Header("Thân note giữ")]
    public float holdBodyWidth = 0.35f;
    public Color holdBodyColor = new Color(1f, 0.85f, 0.2f, 0.85f);

    [HideInInspector] public int spawnTimeMs;
    [HideInInspector] public NoteLane lane;
    [HideInInspector] public NoteType type;
    [HideInInspector] public int holdDurationMs;
    [HideInInspector] public Vector3 spawnPos;
    [HideInInspector] public Vector3 hitPos;

    // Thời điểm (ms) đầu note chạm điểm hit, và thời điểm thân note giữ kết thúc.
    public int TargetTimeMs => spawnTimeMs + Mathf.RoundToInt(travelTimeMs);
    public int EndTimeMs => TargetTimeMs + holdDurationMs;

    // Đã phán định xong (trúng, trượt hoặc bay qua): không còn đánh được nữa.
    public bool IsJudged { get; private set; }
    public bool IsHolding { get; private set; }
    public bool CanBeHit => !IsJudged && !IsHolding && type != NoteType.Obstacle && type != NoteType.Masher && type != NoteType.Pickup;

    // Note đập liên tục.
    public const int MashScore = 20;
    public int MashCount { get; private set; }
    private float mashPunch;
    private bool mashAnnounced;
    private Vector3 baseScale;

    // Vật phẩm: được nhặt nếu người chơi ở đúng làn trong khoảng này quanh thời điểm nó tới.
    private const int PickupWindowMs = 90;

    // Chướng ngại: lúc nó tới nơi mà người chơi còn ở trong làn thì chưa tính trúng ngay, cho thêm chừng này
    // để kịp đổi làn. Nhờ vậy bấm nhảy đúng phách (hoặc trễ một chút) vẫn né được, không bị "trúng oan".
    private const int ObstacleGraceMs = 80;

    // Note do boss bắn ra: ẩn cho tới đúng lúc rời nòng.
    private bool launched = true;
    private System.Action onLaunch;

    // Gọi khi note bị đánh văng (boss dùng để biết nó vừa trúng đòn).
    private System.Action onKnocked;
    // Note "vô hình": chính thân boss đóng vai nó (đòn lao tới).
    private bool hidden;
    // Đường bay cong của đạn boss: lệch dọc lúc xuất phát (tắt dần) và độ vồng giữa đường.
    private float curveStartY;
    private float curveLob;

#if UNITY_EDITOR
    // Chỉ để chạy thử trong Editor: tự đánh trúng mọi note đúng lúc.
    public static bool DebugAutoHit;
#endif

    // Màu chủ đạo của con quái này, để tia lửa lúc đánh trúng toé ra đúng màu của nó.
    public Color MainColor
    {
        get
        {
            SpriteRenderer main = (renderers != null && renderers.Length > 0) ? renderers[0] : null;
            return SpriteColor.Of(main, Color.white);
        }
    }

    private SpriteRenderer[] renderers;
    private LineRenderer holdBody;
    private Material holdBodyMaterial;

    public void Initialize(Vector3 spawn, Vector3 hit, NoteLane noteLane, NoteType noteType, int holdMs, int markerTimeMs)
    {
        spawnPos = spawn;
        hitPos = hit;
        lane = noteLane;
        type = noteType;
        holdDurationMs = (noteType == NoteType.Hold || noteType == NoteType.Masher) ? Mathf.Max(0, holdMs) : 0;
        spawnTimeMs = markerTimeMs;
        transform.position = spawnPos;
        baseScale = transform.localScale;

        renderers = GetComponentsInChildren<SpriteRenderer>(true);

        if (type == NoteType.Hold && holdDurationMs > 0)
        {
            CreateHoldBody();
        }

        if (PlayerController.instance != null)
        {
            PlayerController.instance.RegisterNote(this);
        }
    }

    // Giấu note cho tới thời điểm xuất phát rồi mới hiện ra (dùng cho note boss bắn).
    public void DelayLaunch(System.Action whenLaunched)
    {
        launched = false;
        onLaunch = whenLaunched;
        SetVisible(false);
    }

    private void SetVisible(bool visible)
    {
        if (renderers == null) return;
        foreach (SpriteRenderer sr in renderers)
        {
            if (sr != null) sr.enabled = visible && !hidden;
        }
    }

    public void OnKnocked(System.Action callback)
    {
        onKnocked = callback;
    }

    // Giấu hẳn hình của note (vẫn đánh được như thường).
    public void HideAlways()
    {
        hidden = true;
        SetVisible(false);
    }

    // startOffsetY: note xuất phát lệch khỏi làn chừng này rồi nhập làn trong nửa đầu đường bay.
    // lob: độ vồng lên ở giữa đường. Cả hai đều về 0 tại điểm hit nên không ảnh hưởng phán định.
    public void SetCurve(float startOffsetY, float lob)
    {
        curveStartY = startOffsetY;
        curveLob = lob;
    }

    private Vector3 CurveOffset(float progress)
    {
        if (curveStartY == 0f && curveLob == 0f) return Vector3.zero;
        float p = Mathf.Clamp01(progress);
        float y = curveStartY * (1f - Mathf.SmoothStep(0f, 1f, p * 2f)) + curveLob * Mathf.Sin(p * Mathf.PI);
        return new Vector3(0f, y, 0f);
    }

    #region Note đập liên tục
    public bool CanBeMashed(int currentTimeMs, int earlyWindowMs)
    {
        return type == NoteType.Masher && !IsJudged && currentTimeMs >= TargetTimeMs - earlyWindowMs && currentTimeMs <= EndTimeMs;
    }

    // Một cú đập: cộng điểm thưởng, quái giật lên, toé lửa.
    public void Mash()
    {
        MashCount++;
        mashPunch = 1f;
        ScoreManager.instance?.AddBonus(MashScore);
        PlayerController.instance?.PlayHitFeedback(transform.position);
        HitSparks.Spawn(transform.position, MainColor, false);
        JudgementText.instance?.Show("x" + MashCount, new Color(1f, 0.85f, 0.2f));
    }

    private void TickMasher(int currentTimeMs)
    {
        // Bay tới rồi đứng lại trước mặt người chơi cho tới hết thời lượng.
        float progress = Mathf.Clamp01((currentTimeMs - spawnTimeMs) / travelTimeMs);
        mashPunch = Mathf.MoveTowards(mashPunch, 0f, Time.deltaTime * 7f);

        Vector3 position = Vector3.Lerp(spawnPos, hitPos, progress);
        if (mashPunch > 0f)
        {
            position += new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), 0f) * (0.14f * mashPunch);
        }
        transform.position = position;
        transform.localScale = baseScale * (1f + 0.16f * mashPunch);

        int earlyWindowMs = (PlayerController.instance != null) ? PlayerController.instance.greatWindowMs : 120;
        if (!mashAnnounced && currentTimeMs >= TargetTimeMs - earlyWindowMs)
        {
            mashAnnounced = true;
            JudgementText.instance?.Show("MASH!", new Color(1f, 0.85f, 0.2f));
        }

        if (currentTimeMs >= EndTimeMs)
        {
            FinishMasher();
        }
    }

    // Hết giờ: đã đập được ít nhất một cú thì tính là trúng và quái văng đi, không thì tính trượt.
    private void FinishMasher()
    {
        if (MashCount > 0)
        {
            ScoreManager.instance?.HitPerfect();
            PlayerController.instance?.PlayHitFeedback(transform.position);
            HitBurst.Spawn(transform.position, new Color(1f, 0.85f, 0.2f, 1f));
            HitSparks.Spawn(transform.position, MainColor, true);
            KnockAway();
        }
        else
        {
            IsJudged = true;
            ScoreManager.instance?.Miss();
            PlayerController.instance?.PlayMissSound();
            DestroyNote();
        }
    }
    #endregion

    public void TickUpdate(int currentTimeMs)
    {
        if (type == NoteType.Masher)
        {
            if (!IsJudged) TickMasher(currentTimeMs);
            return;
        }

        if (!launched)
        {
            if (currentTimeMs < spawnTimeMs) return;
            launched = true;
            SetVisible(true);
            onLaunch?.Invoke();
        }

        if (IsHolding)
        {
            // Đang giữ: đầu note đứng tại điểm hit, thân note rút ngắn dần.
            transform.position = hitPos;
            UpdateHoldBody(currentTimeMs);

            if (currentTimeMs >= EndTimeMs)
            {
                CompleteHold();
            }
            return;
        }

        float progress = (currentTimeMs - spawnTimeMs) / travelTimeMs;

        // Unclamped để quái bay xuyên qua điểm hit với cùng tốc độ thay vì đứng khựng lại.
        transform.position = Vector3.LerpUnclamped(spawnPos, hitPos, progress) + CurveOffset(progress);
        UpdateHoldBody(currentTimeMs);

#if UNITY_EDITOR
        if (DebugAutoHit && CanBeHit && type != NoteType.Heart && currentTimeMs >= TargetTimeMs)
        {
            ScoreManager.instance?.HitPerfect();
            HitBurst.Spawn(transform.position, new Color(1f, 0.85f, 0.2f, 1f));
            KnockAway();
            return;
        }
#endif

        if (!IsJudged)
        {
            JudgeIfPassed(currentTimeMs);
        }

        // Note giữ chỉ biến mất khi cả đuôi đã bay qua.
        float tailProgress = (currentTimeMs - spawnTimeMs - holdDurationMs) / travelTimeMs;
        if (tailProgress > despawnProgress)
        {
            DestroyNote();
        }
    }

    private void JudgeIfPassed(int currentTimeMs)
    {
        PlayerController player = PlayerController.instance;
        int lateWindowMs = (player != null) ? player.greatWindowMs : 120;

        switch (type)
        {
            case NoteType.Obstacle:
                if (currentTimeMs >= TargetTimeMs)
                {
                    bool inLane = player != null && player.GetCurrentLane(currentTimeMs) == lane;
                    if (!inLane)
                    {
                        // Đã né được.
                        IsJudged = true;
                    }
                    else if (currentTimeMs >= TargetTimeMs + ObstacleGraceMs)
                    {
                        IsJudged = true;
                        ScoreManager.instance?.HitByObstacle();
                        player.PlayMissSound();
                    }
                }
                break;

            case NoteType.Pickup:
                if (currentTimeMs >= TargetTimeMs - PickupWindowMs)
                {
                    if (player != null && player.GetCurrentLane(currentTimeMs) == lane)
                    {
                        IsJudged = true;
                        ScoreManager.instance?.CollectPickup();
                        HitSparks.Spawn(transform.position, MainColor, false);
                        DestroyNote();
                    }
                    else if (currentTimeMs > TargetTimeMs + PickupWindowMs)
                    {
                        IsJudged = true;
                        Fade();
                    }
                }
                break;

            case NoteType.Heart:
                if (currentTimeMs > TargetTimeMs + lateWindowMs)
                {
                    IsJudged = true;
                    Fade();
                }
                break;

            default:
                if (currentTimeMs > TargetTimeMs + lateWindowMs)
                {
                    IsJudged = true;
                    Fade();
                    ScoreManager.instance?.Miss();
                }
                break;
        }
    }

    #region Note giữ
    public void BeginHold()
    {
        IsHolding = true;
    }

    // Gọi khi người chơi nhả phím trong lúc đang giữ.
    public void ReleaseHold(int currentTimeMs)
    {
        if (!IsHolding) return;

        int lateWindowMs = (PlayerController.instance != null) ? PlayerController.instance.greatWindowMs : 120;

        if (currentTimeMs >= EndTimeMs - lateWindowMs)
        {
            CompleteHold();
            return;
        }

        IsHolding = false;
        IsJudged = true;
        ScoreManager.instance?.Miss();
        PlayerController.instance?.PlayMissSound();
        DestroyNote();
    }

    private void CompleteHold()
    {
        IsHolding = false;
        IsJudged = true;
        ScoreManager.instance?.HitPerfect();
        PlayerController.instance?.PlayHitFeedback(transform.position);
        HitBurst.Spawn(transform.position, new Color(1f, 0.85f, 0.2f, 1f));
        HitSparks.Spawn(transform.position, MainColor, true);
        KnockAway();
    }

    // Bị đánh trúng: thôi là note (không còn được phán định hay di chuyển theo nhịp) và văng đi.
    public void KnockAway()
    {
        IsJudged = true;
        IsHolding = false;
        if (PlayerController.instance != null)
        {
            PlayerController.instance.UnregisterNote(this);
        }

        if (holdBody != null) holdBody.enabled = false;
        if (TryGetComponent(out MonsterSkin skin)) skin.Dizzy();
        onKnocked?.Invoke();
        HitFlyOff.Launch(gameObject, lane == NoteLane.Top);
    }

    private void CreateHoldBody()
    {
        GameObject bodyObject = new GameObject("HoldBody");
        bodyObject.transform.SetParent(transform, false);

        Shader shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        holdBodyMaterial = new Material(shader);

        holdBody = bodyObject.AddComponent<LineRenderer>();
        holdBody.useWorldSpace = true;
        holdBody.positionCount = 2;
        holdBody.startWidth = holdBodyWidth;
        holdBody.endWidth = holdBodyWidth;
        holdBody.numCapVertices = 4;
        holdBody.sharedMaterial = holdBodyMaterial;
        holdBody.startColor = holdBodyColor;
        holdBody.endColor = holdBodyColor;

        // Vẽ thân ngay phía sau sprite quái.
        if (renderers != null && renderers.Length > 0)
        {
            holdBody.sortingLayerID = renderers[0].sortingLayerID;
            holdBody.sortingOrder = renderers[0].sortingOrder - 1;
        }

        holdBody.SetPosition(0, spawnPos);
        holdBody.SetPosition(1, spawnPos);
    }

    private void UpdateHoldBody(int currentTimeMs)
    {
        if (holdBody == null) return;

        // Đuôi xuất phát muộn hơn đầu đúng bằng thời lượng giữ; kẹp trong đoạn spawn → hit
        // để thân mọc dần từ điểm spawn và rút về điểm hit khi đang giữ.
        float tailProgress = (currentTimeMs - spawnTimeMs - holdDurationMs) / travelTimeMs;
        if (IsHolding) tailProgress = Mathf.Clamp01(tailProgress);
        else tailProgress = Mathf.Max(0f, tailProgress);

        holdBody.SetPosition(0, transform.position);
        holdBody.SetPosition(1, Vector3.LerpUnclamped(spawnPos, hitPos, tailProgress));
    }
    #endregion

    // Làm mờ note đã trượt để người chơi biết nó không còn đánh được.
    private void Fade()
    {
        if (renderers != null)
        {
            foreach (SpriteRenderer sr in renderers)
            {
                Color c = sr.color;
                c.a *= 0.4f;
                sr.color = c;
            }
        }

        if (holdBody != null)
        {
            Color c = holdBodyColor;
            c.a *= 0.4f;
            holdBody.startColor = c;
            holdBody.endColor = c;
        }
    }

    public void DestroyNote()
    {
        IsJudged = true;
        IsHolding = false;
        if (PlayerController.instance != null)
        {
            PlayerController.instance.UnregisterNote(this);
        }
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (PlayerController.instance != null)
        {
            PlayerController.instance.UnregisterNote(this);
        }

        if (holdBodyMaterial != null)
        {
            Destroy(holdBodyMaterial);
        }
    }
}
