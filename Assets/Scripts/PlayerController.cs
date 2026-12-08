using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using FMODUnity;

public class PlayerController : MonoBehaviour
{
    public static PlayerController instance { get; private set; }
    public List<Note> activeNotes = new List<Note>();

    [Header("Hình ảnh nhân vật (Bật/Tắt)")]
    public GameObject runObject;
    public GameObject hitTopObject;
    public GameObject hitBottomObject;
    public float attackDuration = 0.2f;

    [Header("Kỹ năng Lọc Âm")]
    public float filterDuration = 5f;
    public float filterCooldown = 15f;
    private bool canUseFilter = true;

    [Header("Kỹ năng Slow Motion")]
    public float slowFactor = 0.5f;
    public float slowDuration = 3f;
    public float slowCooldown = 10f;
    private bool canUseSlow = true;
    public EventReference freezeSkillSound;

    // Phím điều khiển do người chơi gán trong Cài đặt (mặc định: Lên, Xuống, Space, F).
    private static KeyCode topKey => GameSettings.Key(GameAction.Top);
    private static KeyCode bottomKey => GameSettings.Key(GameAction.Bottom);

    [Header("Hiệu ứng (Juice)")]
    public EventReference hitSoundEvent;
    public EventReference missSound;

    
    public float ActiveTimeScale { get; private set; } = 1f;

    [Header("Cửa sổ nhịp (ms, lệch so với nhịp về cả hai phía)")]
    public int perfectWindowMs = 60;
    public int greatWindowMs = 120;
    [Tooltip("Bấm sớm trong khoảng này (ngoài Great) sẽ bị tính Miss và mất note.")]
    public int earlyMissWindowMs = 180;

    [Header("Né chướng ngại")]
    [Tooltip("Sau khi bấm phím trên, nhân vật được tính là ở làn trên trong chừng này ms.")]
    public int airTimeMs = 350;

    [Header("Nhảy")]
    [Tooltip("Thời gian (giây) bật lên tới làn trên và rơi về mặt đất.")]
    public float jumpRiseTime = 0.07f;
    public float jumpFallTime = 0.12f;

    private int lastTopPressMs = int.MinValue / 2;
    private readonly Note[] heldNotes = new Note[2];

    // Bấm phím dưới khi đang trên không sẽ đáp xuống ngay.
    private bool airCancelled;
    private float jumpHeight01;
    private float bottomPoseTimer;
    private Vector3 topPoseAirPos;
    private Vector3 topPoseGroundPos;
    private PlayerJuice juice;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
    }

    void Start()
    {
        // Vị trí đặt sẵn của tư thế đánh trên là đỉnh cú nhảy; điểm xuất phát là mặt đất
        // ngay bên dưới nó, lấy theo độ cao của tư thế chạy.
        if (hitTopObject != null)
        {
            topPoseAirPos = hitTopObject.transform.position;
            topPoseGroundPos = topPoseAirPos;
            if (runObject != null) topPoseGroundPos.y = runObject.transform.position.y;
        }

        juice = gameObject.AddComponent<PlayerJuice>();
        juice.Setup(runObject, hitTopObject, hitBottomObject);

        UpdatePose();
    }

    void Update()
    {

        if (Time.timeScale == 0f) return;
        if (FMOD_Spawner.instance != null && FMOD_Spawner.instance.IsGameEnded) return;

        HandleSkillInputs();
        HandleAttackInputs();
        UpdatePose();
    }

    #region Quản lý Danh sách Note & Chiến đấu
    public void RegisterNote(Note note)
    {
        if (!activeNotes.Contains(note))
        {
            activeNotes.Add(note);
        }
    }

    public void UnregisterNote(Note note)
    {
        activeNotes.Remove(note);
    }

#if UNITY_EDITOR
    // Chỉ để chạy thử trong Editor (như Note.DebugAutoHit): một "người chơi máy" đóng vai bàn phím.
    // Mỗi khung hình hàm này được gọi với thời gian bài hát và tự điền hai mảng [làn trên, làn dưới]:
    // pressed = vừa bấm xuống trong khung hình này, held = đang giữ phím.
    public delegate void DebugKeyboard(int songTimeMs, bool[] pressed, bool[] held);
    public static DebugKeyboard DebugKeys;
    private readonly bool[] debugPressed = new bool[2];
    private readonly bool[] debugHeld = new bool[2];
#endif

    private bool KeyPressed(NoteLane lane)
    {
#if UNITY_EDITOR
        if (DebugKeys != null) return debugPressed[(int)lane];
#endif
        return Input.GetKeyDown(lane == NoteLane.Top ? topKey : bottomKey);
    }

    private bool KeyHeld(NoteLane lane)
    {
#if UNITY_EDITOR
        if (DebugKeys != null) return debugHeld[(int)lane];
#endif
        return Input.GetKey(lane == NoteLane.Top ? topKey : bottomKey);
    }

    private void HandleAttackInputs()
    {
#if UNITY_EDITOR
        if (DebugKeys != null)
        {
            debugPressed[0] = debugPressed[1] = false;
            DebugKeys(FMOD_Spawner.instance != null ? FMOD_Spawner.instance.SongTimeMs : 0, debugPressed, debugHeld);
        }
#endif

        if (KeyPressed(NoteLane.Top))
        {
            if (FMOD_Spawner.instance != null) lastTopPressMs = FMOD_Spawner.instance.SongTimeMs;
            airCancelled = false;
            bottomPoseTimer = 0f;
            if (juice != null) juice.Attack(NoteLane.Top);
            TryHitNote(NoteLane.Top);
        }

        if (KeyPressed(NoteLane.Bottom))
        {
            airCancelled = true;
            bottomPoseTimer = attackDuration;
            if (juice != null) juice.Attack(NoteLane.Bottom);
            TryHitNote(NoteLane.Bottom);
        }

        UpdateHeldNote(NoteLane.Top);
        UpdateHeldNote(NoteLane.Bottom);
    }

    // Làn nhân vật đang đứng, dùng để xét va chạm với chướng ngại:
    // ở làn trên khi đang giữ phím trên hoặc vừa bấm nó, còn lại là làn dưới.
    public NoteLane GetCurrentLane(int songTimeMs)
    {
        return IsAirborne(songTimeMs) ? NoteLane.Top : NoteLane.Bottom;
    }

    private bool IsAirborne(int songTimeMs)
    {
        // Đang giữ một note giữ ở làn trên thì chắc chắn đang ở trên không.
        Note heldTop = heldNotes[(int)NoteLane.Top];
        if (heldTop != null && heldTop.IsHolding) return true;

        if (airCancelled) return false;
        return KeyHeld(NoteLane.Top) || (songTimeMs - lastTopPressMs) <= airTimeMs;
    }

    private void TryHitNote(NoteLane lane)
    {
        if (activeNotes.Count == 0 || FMOD_Spawner.instance == null) return;

        int currentTimeMs = FMOD_Spawner.instance.SongTimeMs;

        // Đang có quái to đứng trước mặt: phím nào cũng là một cú đập vào nó.
        foreach (Note note in activeNotes)
        {
            if (note != null && note.CanBeMashed(currentTimeMs, greatWindowMs))
            {
                note.Mash();
                return;
            }
        }

        Note closestNote = null;
        int minDifference = int.MaxValue;

        foreach (Note note in activeNotes)
        {
            // Bỏ qua chướng ngại và những note đã trượt hoặc đang được giữ.
            if (note != null && note.lane == lane && note.CanBeHit)
            {
                int difference = Mathf.Abs(note.TargetTimeMs - currentTimeMs);

                if (difference < minDifference)
                {
                    minDifference = difference;
                    closestNote = note;
                }
            }
        }

        if (closestNote == null) return;

        if (closestNote.type == NoteType.Heart)
        {
            // Tim: đánh trúng thì hồi máu, bấm lệch không bị phạt.
            if (minDifference <= greatWindowMs)
            {
                PlayHitFeedback(closestNote.transform.position);
                HitBurst.Spawn(closestNote.transform.position, new Color(1f, 0.45f, 0.6f, 1f));
                HitSparks.Spawn(closestNote.transform.position, closestNote.MainColor, false);
                ScoreManager.instance?.Heal();
                closestNote.DestroyNote();
            }
            return;
        }

        if (minDifference <= perfectWindowMs)
        {
            ScoreManager.instance?.HitPerfect();
            ResolveHit(closestNote, lane, perfect: true);
        }
        else if (minDifference <= greatWindowMs)
        {
            ScoreManager.instance?.HitGreat(currentTimeMs - closestNote.TargetTimeMs);
            ResolveHit(closestNote, lane, perfect: false);
        }
        else if (minDifference <= earlyMissWindowMs)
        {
            ScoreManager.instance?.Miss();
            PlayMissSound();
            closestNote.DestroyNote();
        }
    }

    private void ResolveHit(Note note, NoteLane lane, bool perfect)
    {
        PlayHitFeedback(note.transform.position);
        Color hitColor = perfect ? new Color(1f, 0.85f, 0.2f, 1f) : new Color(0.4f, 1f, 0.5f, 1f);
        HitBurst.Spawn(note.transform.position, hitColor);
        // Vòng sáng theo màu phán định (vàng Perfect, xanh Great); tia lửa theo màu con quái bị đánh.
        HitSparks.Spawn(note.transform.position, note.MainColor, perfect);

        if (note.type == NoteType.Hold && note.holdDurationMs > 0)
        {
            // Đầu note giữ đã trúng: giữ phím tới hết thân note.
            note.BeginHold();
            heldNotes[(int)lane] = note;
        }
        else
        {
            note.KnockAway();
        }
    }

    private void UpdateHeldNote(NoteLane lane)
    {
        Note held = heldNotes[(int)lane];
        if (held == null || !held.IsHolding)
        {
            heldNotes[(int)lane] = null;
            return;
        }

        if (KeyHeld(lane))
        {
            // Giữ nguyên tư thế đánh dưới trong suốt lúc giữ; làn trên thì nhân vật vốn đang ở trên không.
            if (lane == NoteLane.Bottom) bottomPoseTimer = attackDuration;
        }
        else if (FMOD_Spawner.instance != null)
        {
            held.ReleaseHold(FMOD_Spawner.instance.SongTimeMs);
            heldNotes[(int)lane] = null;
        }
    }

    public void PlayHitFeedback(Vector3 position)
    {
        // Phần hình ảnh do HitBurst và HitSparks lo; ở đây chỉ còn tiếng.
        // Tiếng gõ tổng hợp theo làn (trên cao, dưới trầm); không phát được thì dùng tiếng FMOD cũ.
        if (HitSound.Play(position.y > 0f)) return;

        if (!hitSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(hitSoundEvent);
        }
    }

    public void PlayMissSound()
    {
        if (HitSound.Miss()) return;

        if (!missSound.IsNull)
        {
            RuntimeManager.PlayOneShot(missSound);
        }
    }
    #endregion

    #region Hình ảnh Nhân vật
    // Chọn tư thế mỗi frame: đánh dưới > đang nhảy (bật lên, lơ lửng, rơi xuống) > chạy.
    private void UpdatePose()
    {
        int songTimeMs = (FMOD_Spawner.instance != null) ? FMOD_Spawner.instance.SongTimeMs : 0;
        bool airborne = FMOD_Spawner.instance != null && IsAirborne(songTimeMs);

        float target = airborne ? 1f : 0f;
        float moveTime = (target > jumpHeight01) ? jumpRiseTime : jumpFallTime;
        jumpHeight01 = Mathf.MoveTowards(jumpHeight01, target, Time.deltaTime / Mathf.Max(0.01f, moveTime));

        if (bottomPoseTimer > 0f) bottomPoseTimer -= Time.deltaTime;

        bool showBottom = bottomPoseTimer > 0f;
        bool showTop = !showBottom && jumpHeight01 > 0f;

        // Đánh dưới là đã chạm đất, không rơi tiếp sau khi tư thế đánh kết thúc.
        if (showBottom && !airborne) jumpHeight01 = 0f;

        SetPoseActive(hitBottomObject, showBottom);
        SetPoseActive(hitTopObject, showTop);
        SetPoseActive(runObject, !showBottom && !showTop);

        if (showTop && hitTopObject != null)
        {
            Vector3 knock = (juice != null) ? juice.KnockOffset : Vector3.zero;
            hitTopObject.transform.position = Vector3.Lerp(topPoseGroundPos, topPoseAirPos, Mathf.SmoothStep(0f, 1f, jumpHeight01)) + knock;
        }
    }

    private static void SetPoseActive(GameObject pose, bool active)
    {
        if (pose != null && pose.activeSelf != active) pose.SetActive(active);
    }
    #endregion

    #region Kỹ năng (Skills)
    private void HandleSkillInputs()
    {
        if (Input.GetKeyDown(GameSettings.Key(GameAction.Slow)) && canUseSlow)
        {
            StartCoroutine(ActivateSlowPower());
        }

        if (Input.GetKeyDown(GameSettings.Key(GameAction.Filter)) && canUseFilter)
        {
            StartCoroutine(ActivateFilterPower());
        }
    }

    private IEnumerator ActivateSlowPower()
    {
        canUseSlow = false;
        Debug.Log("<color=cyan>Kích hoạt SLOW MOTION!</color>");

        if (!freezeSkillSound.IsNull)
        {
            RuntimeManager.PlayOneShot(freezeSkillSound);
        }

        ActiveTimeScale = slowFactor;
        if (Time.timeScale > 0f) Time.timeScale = ActiveTimeScale;
        FMOD_Spawner.instance?.SetMusicSpeed(slowFactor);

        
        float elapsed = 0f;
        while (elapsed < slowDuration)
        {
            if (Time.timeScale > 0f) elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        ActiveTimeScale = 1f;
        if (Time.timeScale > 0f) Time.timeScale = ActiveTimeScale;
        FMOD_Spawner.instance?.SetMusicSpeed(1f);
        Debug.Log("<color=orange>Hết Slow Motion.</color>");

        yield return new WaitForSeconds(slowCooldown);
        canUseSlow = true;
        Debug.Log("<color=green>Slow Motion đã sẵn sàng!</color>");
    }

    private IEnumerator ActivateFilterPower()
    {
        canUseFilter = false;
        Debug.Log("<color=magenta>KÍCH HOẠT LỌC ÂM!</color>");

        FMOD_Spawner.instance?.SetFilterSkill(1f);
        yield return new WaitForSeconds(filterDuration);

        FMOD_Spawner.instance?.SetFilterSkill(0f);
        Debug.Log("<color=orange>Hết Lọc Âm.</color>");

        yield return new WaitForSeconds(filterCooldown);
        canUseFilter = true;
        Debug.Log("<color=green>Lọc Âm đã sẵn sàng!</color>");
    }
    #endregion
}