using UnityEngine;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FMODUnity;

public class FMOD_Spawner : MonoBehaviour
{
    public static FMOD_Spawner instance { get; private set; }

    [Header("UI Tổng kết")]
    public GameObject victoryPanel;
    public bool IsGameEnded { get; private set; } = false;
    public bool PlayerWon { get; private set; } = false;

    [Header("FMOD Settings")]
    public EventReference musicEvent;
    public FMOD.Studio.EventInstance musicInstance;

    [Header("Chơi theo chart (để trống = dùng marker trong event FMOD)")]
    [Tooltip("Chart chọn ở màn chọn bài sẽ được ưu tiên hơn ô này.")]
    public SongChart chart;
    public SongChart ActiveChart { get; private set; }
    public bool IsChartMode => ActiveChart != null;

    private FMOD.Sound chartSound;
    private FMOD.Channel chartChannel;
    private FMOD.DSP chartLowpass;
    private FMOD.Studio.Bus masterBus;
    private bool masterBusLocked;
    private bool hasLowpass;
    private bool chartStarted;
    private List<ChartNote> chartNotes;
    private int nextChartNote;
    private float chartLookAheadMs = 2000f;
    private float chartPitch = 1f;
    private double smoothTimeMs;

    [Header("Spawning")]
    public GameObject topMonsterPrefab;
    public GameObject bottomMonsterPrefab;

    public Transform topSpawn, bottomSpawn;
    public Transform topHit, bottomHit;

    [Header("Loại note đặc biệt (để trống thì dùng prefab quái và nhuộm màu)")]
    public GameObject topObstaclePrefab;
    public GameObject bottomObstaclePrefab;
    public GameObject heartPrefab;

    // Quái của note đập liên tục to gấp chừng này lần quái thường.
    private const float MasherScale = 2.2f;

    [Tooltip("Thời lượng giữ (ms) khi marker Hold không ghi số, ví dụ 'TopHold'.")]
    public int defaultHoldMs = 1000;

    // Vị trí thật trên timeline FMOD.
    public int CurrentTimelineMs { get; private set; }

    // FMOD trộn âm trước rồi mới đẩy ra loa, nên vị trí nó báo luôn đi trước âm thanh
    // thật sự nghe được một khoảng bằng bộ đệm trộn (thường 40-90ms).
    public int OutputLatencyMs { get; private set; }

    // Thời gian dùng cho note và phán định: khớp với âm thanh đang nghe, cộng thêm phần
    // tinh chỉnh riêng của người chơi (thanh Offset).
    public int SongTimeMs => CurrentTimelineMs - OutputLatencyMs - GameSettings.AudioOffsetMs;

    private struct MarkerHit
    {
        public string name;
        public int positionMs;
    }

    private readonly Queue<MarkerHit> markerQueue = new Queue<MarkerHit>();
    private FMOD.Studio.EVENT_CALLBACK markerCallback;

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;

        // Xác định ngay từ Awake để các script khác (điểm cao...) đọc được trong Start.
        ActiveChart = (GameSession.SelectedChart != null) ? GameSession.SelectedChart : chart;
    }

    private void MeasureOutputLatency()
    {
        FMOD.System core = RuntimeManager.CoreSystem;
        if (core.getDSPBufferSize(out uint bufferLength, out int bufferCount) == FMOD.RESULT.OK &&
            core.getSoftwareFormat(out int sampleRate, out _, out _) == FMOD.RESULT.OK && sampleRate > 0)
        {
            OutputLatencyMs = Mathf.RoundToInt(bufferLength * bufferCount * 1000f / sampleRate);
        }
    }

    void Start()
    {
        MeasureOutputLatency();

        if (IsChartMode)
        {
            StartChartSong();
            return;
        }

        musicInstance = RuntimeManager.CreateInstance(musicEvent);

        markerCallback = new FMOD.Studio.EVENT_CALLBACK(MarkerEventCallback);
        musicInstance.setCallback(markerCallback, FMOD.Studio.EVENT_CALLBACK_TYPE.TIMELINE_MARKER);

        musicInstance.start();
    }

    #region Chế độ chart
    // Phát thẳng file nhạc bằng FMOD Core (không cần event trong FMOD Studio) và sinh note theo chart.
    private void StartChartSong()
    {
        string path = System.IO.Path.Combine(Application.streamingAssetsPath, ActiveChart.audioFile);
        FMOD.System core = RuntimeManager.CoreSystem;

        FMOD.RESULT result = core.createSound(
            path, FMOD.MODE.CREATESTREAM | FMOD.MODE.LOOP_OFF | FMOD.MODE._2D | FMOD.MODE.ACCURATETIME, out chartSound);
        if (result != FMOD.RESULT.OK)
        {
            Debug.LogError($"Không mở được file nhạc của chart '{ActiveChart.name}': {path} ({result})");
            return;
        }

        // Phát vào master bus của FMOD Studio để pause / mute toàn cục cũng tác động lên bài này.
        FMOD.ChannelGroup group = default;
        if (RuntimeManager.StudioSystem.getBus("bus:/", out masterBus) == FMOD.RESULT.OK)
        {
            masterBus.lockChannelGroup();
            RuntimeManager.StudioSystem.flushCommands();
            masterBusLocked = true;
            if (masterBus.getChannelGroup(out group) != FMOD.RESULT.OK) group = default;
        }

        result = core.playSound(chartSound, group, true, out chartChannel);
        if (result != FMOD.RESULT.OK)
        {
            Debug.LogError($"Không phát được file nhạc của chart '{ActiveChart.name}' ({result})");
            return;
        }

        chartChannel.setVolume(PlayerPrefs.GetFloat("MusicVolume", 1f));

        chartNotes = new List<ChartNote>(ActiveChart.notes);
        chartNotes.Sort((a, b) => a.timeMs.CompareTo(b.timeMs));
        nextChartNote = 0;

        // Note phải được sinh trước thời điểm chạm đích đúng bằng thời gian bay của prefab.
        chartLookAheadMs = Mathf.Max(GetTravelTimeMs(topMonsterPrefab), GetTravelTimeMs(bottomMonsterPrefab));

        if (ActiveChart.HasBoss && topSpawn != null && bottomSpawn != null)
        {
            BossController.Create(ActiveChart, topMonsterPrefab, topSpawn.position, bottomSpawn.position);
        }

        chartChannel.setPaused(false);
        chartStarted = true;
    }

    private static float GetTravelTimeMs(GameObject prefab)
    {
        return (prefab != null && prefab.TryGetComponent(out Note note)) ? note.travelTimeMs : 2000f;
    }

    private void UpdateChartMode()
    {
        if (!chartStarted) return;

        // Hết bài (hoặc channel không còn hợp lệ) là thắng.
        FMOD.RESULT result = chartChannel.isPlaying(out bool playing);
        if (result != FMOD.RESULT.OK || !playing)
        {
            TriggerVictory();
            return;
        }

        chartChannel.getPosition(out uint positionMs, FMOD.TIMEUNIT.MS);

        // FMOD chỉ cập nhật vị trí theo từng khối âm thanh (~20ms). Tự nội suy giữa các lần
        // cập nhật để quái bay mượt, nhưng không cho lệch xa vị trí thật.
        if (Time.timeScale > 0f)
        {
            smoothTimeMs += Time.unscaledDeltaTime * 1000.0 * chartPitch;
        }
        smoothTimeMs = System.Math.Min(System.Math.Max(smoothTimeMs, positionMs), positionMs + 40.0);
        CurrentTimelineMs = (int)smoothTimeMs;

        int songTimeMs = SongTimeMs;
        while (nextChartNote < chartNotes.Count && chartNotes[nextChartNote].timeMs - chartLookAheadMs <= songTimeMs)
        {
            ChartNote note = chartNotes[nextChartNote++];
            SpawnNote(note.lane, note.type, note.holdMs, note.timeMs, timeIsTarget: true);
        }

        UpdateActiveNotes(songTimeMs);
    }

    private void StopChartSong()
    {
        if (chartChannel.hasHandle()) chartChannel.stop();
    }

    private void ReleaseChartSong()
    {
        StopChartSong();
        if (hasLowpass) { chartLowpass.release(); hasLowpass = false; }
        if (chartSound.hasHandle()) { chartSound.release(); chartSound.clearHandle(); }
        if (masterBusLocked) { masterBus.unlockChannelGroup(); masterBusLocked = false; }
    }
    #endregion

    // Dừng nhạc khi thua, dùng được cho cả hai chế độ.
    public void StopMusic()
    {
        if (IsChartMode)
        {
            StopChartSong();
        }
        else if (musicInstance.isValid())
        {
            musicInstance.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
        }
    }

    // Bài chạy theo chart không đi qua VCA Music nên phải chỉnh âm lượng trực tiếp.
    public void SetChartMusicVolume(float volume)
    {
        if (IsChartMode && chartChannel.hasHandle())
        {
            chartChannel.setVolume(volume);
        }
    }

    void Update()
    {
        if (IsGameEnded) return;

        if (IsChartMode)
        {
            UpdateChartMode();
            return;
        }

        if (!musicInstance.isValid()) return;

        musicInstance.getTimelinePosition(out int timelineMs);
        CurrentTimelineMs = timelineMs;

        ProcessMarkerQueue();

        UpdateActiveNotes(SongTimeMs);

        CheckMusicEnded();
    }

    private void ProcessMarkerQueue()
    {
        lock (markerQueue)
        {
            while (markerQueue.Count > 0)
            {
                MarkerHit marker = markerQueue.Dequeue();

                if (string.Equals(marker.name, "End", System.StringComparison.OrdinalIgnoreCase))
                {
                    TriggerVictory();
                    return;
                }

                SpawnFromMarker(marker);
            }
        }
    }

    #region Đọc marker
    // Tên marker trong FMOD Studio (không phân biệt hoa thường):
    //   Top / Bottom                    quái thường
    //   Both (hoặc Double)              hai quái cùng lúc ở hai làn
    //   TopHold 1500 / BottomHold 1500  note giữ, số là thời lượng giữ tính bằng ms
    //   TopObstacle / BottomObstacle    chướng ngại, phải né
    //   TopHeart / BottomHeart          tim hồi máu
    private void SpawnFromMarker(MarkerHit marker)
    {
        if (!TryParseMarker(marker.name, out string kind, out int number))
        {
            return;
        }

        switch (kind)
        {
            case "top":
                SpawnNote(NoteLane.Top, NoteType.Normal, 0, marker.positionMs);
                break;
            case "bottom":
                SpawnNote(NoteLane.Bottom, NoteType.Normal, 0, marker.positionMs);
                break;
            case "both":
            case "double":
                SpawnNote(NoteLane.Top, NoteType.Normal, 0, marker.positionMs);
                SpawnNote(NoteLane.Bottom, NoteType.Normal, 0, marker.positionMs);
                break;
            case "tophold":
                SpawnNote(NoteLane.Top, NoteType.Hold, number > 0 ? number : defaultHoldMs, marker.positionMs);
                break;
            case "bottomhold":
                SpawnNote(NoteLane.Bottom, NoteType.Hold, number > 0 ? number : defaultHoldMs, marker.positionMs);
                break;
            case "topobstacle":
                SpawnNote(NoteLane.Top, NoteType.Obstacle, 0, marker.positionMs);
                break;
            case "bottomobstacle":
                SpawnNote(NoteLane.Bottom, NoteType.Obstacle, 0, marker.positionMs);
                break;
            case "topheart":
                SpawnNote(NoteLane.Top, NoteType.Heart, 0, marker.positionMs);
                break;
            case "bottomheart":
                SpawnNote(NoteLane.Bottom, NoteType.Heart, 0, marker.positionMs);
                break;
        }
    }

    // Tách "TopHold 1500", "tophold:1500", "Top_Hold_1500"... thành kind = "tophold", number = 1500.
    private static bool TryParseMarker(string markerName, out string kind, out int number)
    {
        kind = string.Empty;
        number = 0;
        if (string.IsNullOrEmpty(markerName)) return false;

        var letters = new System.Text.StringBuilder();
        var digits = new System.Text.StringBuilder();

        foreach (char c in markerName)
        {
            if (char.IsLetter(c))
            {
                // Chữ đứng sau số không thuộc về tên loại note (ví dụ "1500ms").
                if (digits.Length == 0) letters.Append(char.ToLowerInvariant(c));
            }
            else if (char.IsDigit(c))
            {
                digits.Append(c);
            }
        }

        kind = letters.ToString();
        if (digits.Length > 0) int.TryParse(digits.ToString(), out number);
        return kind.Length > 0;
    }
    #endregion

    private void UpdateActiveNotes(int songTimeMs)
    {
        if (PlayerController.instance == null) return;

        List<Note> notes = PlayerController.instance.activeNotes;
        for (int i = notes.Count - 1; i >= 0; i--)
        {
            // Một note bị huỷ có thể kéo theo kết thúc màn và rút ngắn danh sách.
            if (i < notes.Count && notes[i] != null)
            {
                notes[i].TickUpdate(songTimeMs);
            }
        }
    }

    private void CheckMusicEnded()
    {
        musicInstance.getPlaybackState(out FMOD.Studio.PLAYBACK_STATE playbackState);
        if (playbackState == FMOD.Studio.PLAYBACK_STATE.STOPPED)
        {
            TriggerVictory();
        }
    }

    // markerTimeMs là vị trí chính xác của marker trên timeline, không phải thời điểm
    // frame xử lý nó, nên thời điểm note chạm đích không lệch theo FPS.
    // timeIsTarget = true (chế độ chart): thời điểm truyền vào là lúc note chạm đích.
    private void SpawnNote(NoteLane lane, NoteType type, int holdMs, int markerTimeMs, bool timeIsTarget = false)
    {
        bool isTop = (lane == NoteLane.Top);
        Transform spawnPoint = isTop ? topSpawn : bottomSpawn;
        Transform hitPoint = isTop ? topHit : bottomHit;
        GameObject monsterPrefab = isTop ? topMonsterPrefab : bottomMonsterPrefab;

        // Loại đặc biệt chưa có prefab riêng thì mượn prefab quái rồi thay bằng hình vẽ bằng code (NoteDecor).
        GameObject prefabToSpawn = monsterPrefab;
        bool useDecor = false;

        if (type == NoteType.Obstacle)
        {
            GameObject obstaclePrefab = isTop ? topObstaclePrefab : bottomObstaclePrefab;
            if (obstaclePrefab != null) prefabToSpawn = obstaclePrefab;
            else useDecor = true;
        }
        else if (type == NoteType.Heart)
        {
            if (heartPrefab != null) prefabToSpawn = heartPrefab;
            else useDecor = true;
        }
        else if (type == NoteType.Pickup)
        {
            useDecor = true;
        }
        else if (type == NoteType.Masher && bottomMonsterPrefab != null)
        {
            prefabToSpawn = bottomMonsterPrefab;
        }

        if (spawnPoint == null || hitPoint == null || prefabToSpawn == null) return;

        Vector3 spawnPosition = spawnPoint.position;
        Vector3 hitPosition = hitPoint.position;

        // Quái to bay giữa hai làn và dừng ngay trước mặt nhân vật.
        if (type == NoteType.Masher && topSpawn != null && bottomSpawn != null && topHit != null && bottomHit != null)
        {
            spawnPosition = (topSpawn.position + bottomSpawn.position) * 0.5f;
            hitPosition = (topHit.position + bottomHit.position) * 0.5f + Vector3.right * 1.9f;
        }

        GameObject newMonster = Instantiate(prefabToSpawn, spawnPosition, Quaternion.identity);

        // Quái thêm sau: rồng xanh cho quái giữ và quái to; bọ đỏ thay quái thường ở một làn,
        // cứ 8 giây đổi làn một lần để mỗi đoạn có một đội hình khác.
        MonsterSkinLibrary skins = MonsterSkinLibrary.Instance;
        bool borrowsMonster = !useDecor && (prefabToSpawn == monsterPrefab || type == NoteType.Masher);
        if (skins != null && borrowsMonster)
        {
            if ((type == NoteType.Hold || type == NoteType.Masher) && skins.HasDragon)
            {
                MonsterSkin.Apply(newMonster, skins.dragonFly, null, 1.6f);
            }
            else if (type == NoteType.Normal && skins.HasBug && ((markerTimeMs / 8000) + (isTop ? 0 : 1)) % 2 == 0)
            {
                MonsterSkin.Apply(newMonster, skins.bugFly, skins.bugDizzy, 1.05f);
            }
        }

        if (type == NoteType.Masher) newMonster.transform.localScale *= MasherScale;

        // Prefab riêng có thể chưa gắn sẵn script Note.
        if (!newMonster.TryGetComponent(out Note noteScript))
        {
            noteScript = newMonster.AddComponent<Note>();
            if (monsterPrefab != null && monsterPrefab.TryGetComponent(out Note template))
            {
                noteScript.travelTimeMs = template.travelTimeMs;
            }
        }

        int targetTimeMs = timeIsTarget ? markerTimeMs : markerTimeMs + Mathf.RoundToInt(noteScript.travelTimeMs);

        // Đang có boss: note xuất phát từ chỗ boss thay vì từ ngoài màn hình. Quãng đường ngắn hơn nên
        // rút thời gian bay theo đúng tỉ lệ để tốc độ note không đổi.
        BossController boss = BossController.instance;
        bool firedByBoss = false;
        if (boss != null && timeIsTarget && type != NoteType.Masher && spawnPosition.x > boss.MuzzleX)
        {
            float shortened = noteScript.travelTimeMs * (boss.MuzzleX - hitPosition.x) / (spawnPosition.x - hitPosition.x);
            if (boss.CanFire(targetTimeMs - Mathf.RoundToInt(shortened), targetTimeMs))
            {
                spawnPosition.x = boss.MuzzleX;
                noteScript.travelTimeMs = shortened;
                firedByBoss = true;
            }
        }

        int spawnTimeMs = targetTimeMs - Mathf.RoundToInt(noteScript.travelTimeMs);
        noteScript.Initialize(spawnPosition, hitPosition, lane, type, holdMs, spawnTimeMs);
        if (useDecor) NoteDecor.Apply(newMonster, type);
        if (firedByBoss)
        {
            Note fired = noteScript;
            // Thỉnh thoảng boss không bắn mà tự lao tới: note đó vô hình, thân boss đóng vai nó.
            bool charge = boss.TryClaimCharge(fired, spawnTimeMs, targetTimeMs);
            fired.DelayLaunch(() => boss.Fire(lane, fired));
            if (charge) fired.OnKnocked(boss.ChargeRepelled);
            else fired.OnKnocked(boss.TakeHit);
        }
    }

    [AOT.MonoPInvokeCallback(typeof(FMOD.Studio.EVENT_CALLBACK))]
    static FMOD.RESULT MarkerEventCallback(FMOD.Studio.EVENT_CALLBACK_TYPE type, System.IntPtr instancePtr, System.IntPtr parameterPtr)
    {
        var parameter = (FMOD.Studio.TIMELINE_MARKER_PROPERTIES)Marshal.PtrToStructure(
            parameterPtr, typeof(FMOD.Studio.TIMELINE_MARKER_PROPERTIES));

        if (instance != null)
        {
            lock (instance.markerQueue)
            {
                instance.markerQueue.Enqueue(new MarkerHit { name = parameter.name, positionMs = parameter.position });
            }
        }
        return FMOD.RESULT.OK;
    }

    public void SetMusicSpeed(float speedFactor)
    {
        if (IsChartMode)
        {
            chartPitch = speedFactor;
            if (chartChannel.hasHandle()) chartChannel.setPitch(speedFactor);
        }
        else if (musicInstance.isValid())
        {
            musicInstance.setPitch(speedFactor);
        }
    }

    public void SetFilterSkill(float value)
    {
        if (IsChartMode)
        {
            SetChartLowpass(value >= 0.5f);
        }
        else if (musicInstance.isValid())
        {
            musicInstance.setParameterByName("skill", value);
        }
    }

    // Bài theo chart không có tham số "skill" của event, nên kỹ năng Lọc Âm dùng bộ lọc
    // thông thấp: cắt bớt âm cao để nghe rõ tiếng trống / bass giữ nhịp.
    private void SetChartLowpass(bool enabled)
    {
        if (!chartChannel.hasHandle()) return;

        if (!hasLowpass)
        {
            if (!enabled) return;
            if (RuntimeManager.CoreSystem.createDSPByType(FMOD.DSP_TYPE.LOWPASS_SIMPLE, out chartLowpass) != FMOD.RESULT.OK) return;
            chartLowpass.setParameterFloat((int)FMOD.DSP_LOWPASS_SIMPLE.CUTOFF, 700f);
            chartChannel.addDSP(0, chartLowpass);
            hasLowpass = true;
        }

        chartLowpass.setBypass(!enabled);
    }

    private void TriggerVictory()
    {
        EndGame(won: true, panel: victoryPanel);
    }

    // Kết thúc màn chơi đúng một lần. Thua cũng đi qua đây để nhạc dừng (STOPPED)
    // không bị hiểu nhầm thành chiến thắng.
    public void EndGame(bool won, GameObject panel)
    {
        if (IsGameEnded) return;
        IsGameEnded = true;
        PlayerWon = won;

        // Chốt điểm cao trước khi bảng tổng kết bật lên và đọc số liệu.
        ScoreManager.instance?.FinalizeResult(won);

        // Chưa gán bảng thua riêng thì dùng tạm bảng tổng kết.
        if (panel == null) panel = victoryPanel;
        if (panel != null)
        {
            panel.SetActive(true);
        }

        Time.timeScale = 0f;
    }

    void OnDestroy()
    {
        ReleaseChartSong();

        if (musicInstance.isValid())
        {
            musicInstance.stop(FMOD.Studio.STOP_MODE.IMMEDIATE);
            musicInstance.release();
        }
    }
}
