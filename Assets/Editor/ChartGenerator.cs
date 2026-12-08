using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Tự sinh chart từ file nhạc.
//
// Cách chính (thư mục ChartBrain): nghe trống, giai điệu và độ to của bài, dựng lưới nhịp + bản đồ các đoạn,
// rồi xếp note theo đúng nhạc và cho "người chơi máy" chơi thử để gỡ những chỗ dễ trượt oan.
// Cách cũ (phần còn lại của file này) chỉ còn dùng cho bài không có nhịp đều: dò các điểm "onset"
// bằng phổ tần rồi chọn bớt theo độ khó và xếp vào hai làn.
//
// Cách dùng: bỏ file .mp3 / .ogg / .wav (hoặc .m4a, sẽ được tự chuyển sang .mp3) vào Assets/Musics hoặc Assets/StreamingAssets/Songs, rồi chọn
// Tools > Rhythm > Generate Charts For New Songs.
public static class ChartGenerator
{
    private const string MusicFolder = "Assets/Musics";
    private const string ChartFolder = "Assets/Charts";
    private const string ResourcesFolder = "Assets/Resources";
    private const string LibraryPath = "Assets/Resources/SongLibrary.asset";
    private const string SongsFolder = "Assets/StreamingAssets/Songs";

    private static readonly string[] AudioExtensions = { ".mp3", ".ogg", ".wav" };
    private static readonly string[] DifficultyOrder = { "Easy", "Normal", "Hard" };

    // Note đầu tiên không sớm hơn mốc này để quái kịp bay từ điểm spawn tới điểm hit.
    private const int FirstNoteMs = 2500;

    private class Difficulty
    {
        public string name;
        public float gapBeats;       // Khoảng cách tối thiểu giữa hai note, tính theo phách
        public int gapMinMs, gapMaxMs;
        public float holdChance;
        public float bothFraction;   // Tỉ lệ note mạnh nhất được nhân đôi sang cả hai làn
        public float obstacleChance; // Xác suất đặt chướng ngại vào một khoảng trống đủ dài

        // Khi bài có nhịp đều: note chỉ nằm trên lưới, cách nhau gridStep ô (1 ô = 1/4 phách).
        public int gridStep;
        public int gridMinMs;         // Ô lưới ngắn hơn mức này thì gấp đôi bước lên
        public float offbeatPercentile; // Ô lệch phách phải mạnh hơn mức này mới có note
    }

    private static readonly Difficulty[] Difficulties =
    {
        new Difficulty { name = "Easy",   gapBeats = 1f,    gapMinMs = 450, gapMaxMs = 700, holdChance = 0f,    bothFraction = 0f,    obstacleChance = 0f,
                         gridStep = 4, gridMinMs = 400, offbeatPercentile = 0.5f },
        new Difficulty { name = "Normal", gapBeats = 0.5f,  gapMinMs = 260, gapMaxMs = 400, holdChance = 0.35f, bothFraction = 0.05f, obstacleChance = 0.1f,
                         gridStep = 2, gridMinMs = 200, offbeatPercentile = 0.5f },
        new Difficulty { name = "Hard",   gapBeats = 0.25f, gapMinMs = 140, gapMaxMs = 220, holdChance = 0.4f,  bothFraction = 0.1f,  obstacleChance = 0.25f,
                         gridStep = 1, gridMinMs = 120, offbeatPercentile = 0.4f },
    };

    // Lưới nhịp chỉ được dùng khi các onset thật sự bám theo nó (0 = ngẫu nhiên, 1 = khớp tuyệt đối).
    private const float GridQualityThreshold = 0.3f;

    private class Peak
    {
        public int timeMs;
        public float strength;  // Độ mạnh so với đoạn nhạc xung quanh
        public float lowRatio;  // Phần năng lượng nằm ở dải trầm (0..1)
    }

    private class Analysis
    {
        public List<Peak> peaks;
        public float bpm;
        public int lengthMs;

        // Lưới nhịp: ô thứ k nằm ở gridOffsetMs + k * gridCellMs, một phách = 4 ô.
        public bool hasGrid;
        public double gridCellMs;
        public double gridOffsetMs;
        public float gridQuality;
        public int beatPhase;   // Ô nào (0..3) là đầu phách

        public double SlotTime(int k) { return gridOffsetMs + k * gridCellMs; }
        public int SlotIndex(double timeMs) { return (int)Math.Round((timeMs - gridOffsetMs) / gridCellMs); }
    }

    [MenuItem("Tools/Rhythm/Generate Charts For New Songs")]
    public static void GenerateNewMenu()
    {
        string report = Generate(overwrite: false);
        Debug.Log(report);
        EditorUtility.DisplayDialog("Generate Charts", ForDialog(report), "OK");
    }

    // Báo cáo đầy đủ nằm trong Console; hộp thoại chỉ hiện phần đầu nếu nó quá dài.
    private static string ForDialog(string report)
    {
        const int MaxLines = 24;
        string[] lines = report.Split('\n');
        if (lines.Length <= MaxLines) return report;
        return string.Join("\n", lines.Take(MaxLines)) + "\n...\n(Xem đầy đủ trong cửa sổ Console.)";
    }

    [MenuItem("Tools/Rhythm/Regenerate All Charts (overwrite)")]
    public static void RegenerateAllMenu()
    {
        if (!EditorUtility.DisplayDialog("Regenerate All Charts",
            "Sinh lại toàn bộ chart sẽ ghi đè mọi chỉnh sửa tay trong các chart hiện có. Tiếp tục?", "Ghi đè", "Huỷ"))
        {
            return;
        }

        string report = Generate(overwrite: true);
        Debug.Log(report);
        EditorUtility.DisplayDialog("Regenerate All Charts", ForDialog(report), "OK");
    }

    // Trả về bản tóm tắt những gì đã làm. overwrite = false thì bỏ qua bài đã có chart.
    // onlySong: nếu có, chỉ sinh lại (ghi đè) chart của đúng bài đó, tính theo tên file chart.
    public static string Generate(bool overwrite, string onlySong = null)
    {
        var report = new StringBuilder();

        EnsureFolder(ChartFolder);
        EnsureFolder(ResourcesFolder);
        Directory.CreateDirectory(SongsFolder);

        // File FMOD không đọc được (.m4a...) thì chuyển sang .mp3 trước, đặt vào StreamingAssets/Songs.
        if (onlySong == null) ConvertUnsupported(report);

        // Nhận file nhạc ở cả Assets/Musics lẫn StreamingAssets/Songs (nơi game đọc lúc chạy).
        // Trùng tên thì ưu tiên bản đã nằm trong StreamingAssets/Songs.
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in new[] { SongsFolder, MusicFolder })
        {
            if (!Directory.Exists(folder)) continue;
            foreach (string f in Directory.GetFiles(folder))
            {
                if (!AudioExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                string key = Path.GetFileName(f);
                if (!byName.ContainsKey(key)) byName[key] = f;
            }
        }

        string[] files = byName.Values.OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToArray();

        if (files.Length == 0)
        {
            return $"Không có file nhạc nào trong {MusicFolder} hoặc {SongsFolder}.";
        }

        var generated = new List<SongChart>();

        foreach (string file in files)
        {
            string fileName = Path.GetFileName(file);
            string baseName = SanitizeName(Path.GetFileNameWithoutExtension(file));

            if (onlySong != null)
            {
                if (!string.Equals(baseName, onlySong, StringComparison.OrdinalIgnoreCase)) continue;
            }
            else if (File.Exists(ChartPath(baseName)) && !overwrite)
            {
                report.AppendLine($"{fileName}: đã có chart, bỏ qua.");
                continue;
            }

            // Mức độ khó do người dùng đặt trên chart cũ (0 = tự động) được giữ lại khi sinh lại.
            SongChart existing = AssetDatabase.LoadAssetAtPath<SongChart>(ChartPath(baseName));
            int level = existing != null ? existing.level : 0;

            try
            {
                // Game phát nhạc từ StreamingAssets nên cần một bản sao ở đó.
                string songCopy = Path.Combine(SongsFolder, fileName);
                if (Path.GetFullPath(file) != Path.GetFullPath(songCopy))
                {
                    File.Copy(file, songCopy, true);
                }

                float[] mono = Decode(Path.GetFullPath(file), out int sampleRate);

                // Các chart chia theo độ khó của bản cũ không còn dùng nữa.
                foreach (Difficulty old in Difficulties)
                {
                    string oldPath = $"{ChartFolder}/{baseName}_{old.name}.asset";
                    if (File.Exists(oldPath)) AssetDatabase.DeleteAsset(oldPath);
                }

                // Cách chính: soạn theo nhạc thật của bài (thư mục ChartBrain). Bài không có nhịp đều thì
                // bộ soạn từ chối, khi đó mới dùng cách cũ ở dưới.
                SongChart composed = ComposeByMusic(baseName, fileName, mono, sampleRate, level, report);
                if (composed != null)
                {
                    generated.Add(composed);
                    continue;
                }

                Analysis analysis = Analyze(mono, sampleRate);

                report.AppendLine($"  Cách cũ: khoảng {analysis.bpm:0.##} BPM, {analysis.peaks.Count} onset, " +
                    (analysis.hasGrid
                        ? $"xếp theo lưới nhịp (độ khớp {analysis.gridQuality:0.00})."
                        : $"nhịp không đều (độ khớp {analysis.gridQuality:0.00}) nên xếp theo từng điểm nhấn."));

                // Mỗi bài một chart duy nhất. Bài không có nhịp đều thì dùng cách xếp theo từng onset.
                List<ChartNote> notes = analysis.hasGrid
                    ? BuildGridNotes(analysis, baseName, level)
                    : BuildNotes(analysis, Difficulties[level > 0 && level <= 3 ? 0 : 1], baseName);
                if (level > 0) report.AppendLine($"  Mức độ khó đặt sẵn: {level}.");

                generated.Add(SaveChart(baseName, fileName, string.Empty, analysis, notes));
                report.AppendLine($"  {Describe(notes)}");
            }
            catch (Exception e)
            {
                report.AppendLine($"{fileName}: LỖI - {e.Message}");
                Debug.LogException(e);
            }
        }

        UpdateLibrary();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return report.ToString();
    }

    #region Soạn theo nhạc
    // Lưới nhịp phải khớp với nhạc ít nhất chừng này thì mới soạn theo nhạc được. Bài có nhịp đều thường đạt
    // 0,5 - 0,9; bài đổi tempo liên tục hoặc không có nhịp rõ chỉ quanh 0,2.
    private const float MinGridQuality = 0.3f;

    // Soạn chart bằng ChartBrain: nghe nhạc (trống, giai điệu, độ to) -> dựng lưới nhịp và bản đồ các đoạn của bài
    // -> xếp note theo đúng những gì đang vang lên -> cho "người chơi máy" chơi thử nhiều kiểu bấm để gỡ chỗ oan.
    // Trả về null nếu bài không hợp với cách này (không dựng được lưới nhịp, hoặc không xếp được note nào).
    private static SongChart ComposeByMusic(string baseName, string fileName, float[] mono, int sampleRate, int level, StringBuilder report)
    {
        SongAudio audio = SongAudio.Analyze(mono, sampleRate);
        BeatGrid grid = BeatGrid.Fit(audio);

        if (grid.quality < MinGridQuality)
        {
            report.AppendLine($"{fileName}: dài {audio.lengthMs / 1000f:0.0}s, không tìm được nhịp đều (độ khớp lưới {grid.quality:0.00}) nên không soạn theo nhạc được.");
            return null;
        }

        SongMap map = SongMap.Build(audio, grid);
        var options = new ChartOptions { level = level };
        ChartResult result = ChartComposer.Compose(map, options);

        if (result.notes.Count == 0)
        {
            report.AppendLine($"{fileName}: dài {audio.lengthMs / 1000f:0.0}s, bộ soạn theo nhạc không xếp được note nào.");
            return null;
        }

        report.AppendLine($"{fileName}: dài {audio.lengthMs / 1000f:0.0}s, {grid.bpm:0.##} BPM (độ khớp lưới {grid.quality:0.00}), soạn theo nhạc" +
            (level > 0 ? $", mức độ khó đặt sẵn {level}." : "."));
        AppendIndented(report, result.report);
        AppendIndented(report, ChartCheck.Describe(result.notes, audio.lengthMs));

        // Chơi thử: người chơi máy bấm sớm, trễ, lệch ngẫu nhiên, đập quá tay, nhảy né gai, nhảy nhặt nốt thưởng...
        int runs = 0, worstMiss = 0, worstHurt = 0, pickups = int.MaxValue, pickupTotal = 0, hearts = int.MaxValue, heartTotal = 0;
        ChartCheck.Outcome worst = null;
        foreach (ChartCheck.Outcome outcome in ChartCheck.RunAll(result.notes, options))
        {
            runs++;
            if (worst == null || outcome.miss + outcome.hurt > worst.miss + worst.hurt) worst = outcome;
            worstMiss = Math.Max(worstMiss, outcome.miss);
            worstHurt = Math.Max(worstHurt, outcome.hurt);
            pickups = Math.Min(pickups, outcome.pickups);
            pickupTotal = outcome.pickupTotal;
            hearts = Math.Min(hearts, outcome.hearts);
            heartTotal = outcome.heartTotal;
        }

        report.AppendLine($"  Chơi thử {runs} kiểu bấm: tệ nhất trượt oan {worstMiss}, trúng gai oan {worstHurt}; " +
            $"nốt thưởng nhặt được ít nhất {pickups}/{pickupTotal}; tim ít nhất {hearts}/{heartTotal}.");
        if (worst != null && worst.miss + worst.hurt > 0)
        {
            report.AppendLine($"  CẦN XEM LẠI (kiểu bấm \"{worst.name}\"):");
            foreach (string problem in worst.problems.Take(6)) report.AppendLine("    " + problem);
        }

        return SaveComposed(baseName, fileName, audio, grid, result);
    }

    private static void AppendIndented(StringBuilder report, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (string line in text.Split('\n'))
        {
            if (line.Trim().Length > 0) report.AppendLine("  " + line.Trim());
        }
    }

    private static SongChart SaveComposed(string baseName, string fileName, SongAudio audio, BeatGrid grid, ChartResult result)
    {
        string path = ChartPath(baseName);
        SongChart chart = AssetDatabase.LoadAssetAtPath<SongChart>(path);
        if (chart == null)
        {
            chart = ScriptableObject.CreateInstance<SongChart>();
            AssetDatabase.CreateAsset(chart, path);
        }

        chart.songTitle = PrettyTitle(Path.GetFileNameWithoutExtension(fileName));
        chart.difficulty = string.Empty;
        chart.audioFile = "Songs/" + fileName;
        chart.bpm = Mathf.Round(grid.bpm * 1000f) / 1000f;
        chart.lengthMs = audio.lengthMs;

        // Một phách thật của bài (không âm, nằm trong phách đầu tiên) để nhân vật nhún đúng nhịp.
        double beatMs = grid.BeatMs;
        double beatAt = grid.SlotTime(grid.beatPhase);
        if (beatMs > 0.0) beatAt -= Math.Floor(beatAt / beatMs) * beatMs;
        chart.beatOffsetMs = (float)beatAt;

        chart.bossStartMs = result.bossStartMs;
        chart.bossEndMs = result.bossEndMs;
        chart.bossChargeMs = new List<int>(result.chargeMs);
        chart.composed = true;

        chart.notes = result.notes
            .OrderBy(note => note.timeMs)
            .ThenBy(note => note.lane)
            .Select(note => new ChartNote { timeMs = note.timeMs, lane = (NoteLane)note.lane, type = (NoteType)note.type, holdMs = note.holdMs })
            .ToList();

        EditorUtility.SetDirty(chart);
        return chart;
    }
    #endregion

    #region Chuyển định dạng
    // Các định dạng FMOD trên Windows không giải mã được nhưng bộ chuyển mã có sẵn của Windows thì đọc được.
    private static readonly string[] ConvertibleExtensions = { ".m4a", ".aac", ".wma", ".mp4" };

    private const string ConvertScript = @"
param([string]$Source, [string]$TargetFolder, [string]$TargetName)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$methods = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
$asOperation = ($methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
$asProgress = ($methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncActionWithProgress`1' })[0]
function Wait-Operation($operation, $type) { $task = $asOperation.MakeGenericMethod($type).Invoke($null, @($operation)); $task.Wait(-1) | Out-Null; $task.Result }
[void][Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
[void][Windows.Media.Transcoding.MediaTranscoder, Windows.Media, ContentType=WindowsRuntime]
[void][Windows.Media.MediaProperties.MediaEncodingProfile, Windows.Media, ContentType=WindowsRuntime]
$inFile = Wait-Operation ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Source)) ([Windows.Storage.StorageFile])
$folder = Wait-Operation ([Windows.Storage.StorageFolder]::GetFolderFromPathAsync($TargetFolder)) ([Windows.Storage.StorageFolder])
$outFile = Wait-Operation ($folder.CreateFileAsync($TargetName, [Windows.Storage.CreationCollisionOption]::ReplaceExisting)) ([Windows.Storage.StorageFile])
$profile = [Windows.Media.MediaProperties.MediaEncodingProfile]::CreateMp3([Windows.Media.MediaProperties.AudioEncodingQuality]::High)
$transcoder = New-Object Windows.Media.Transcoding.MediaTranscoder
$prepared = Wait-Operation ($transcoder.PrepareFileTranscodeAsync($inFile, $outFile, $profile)) ([Windows.Media.Transcoding.PrepareTranscodeResult])
if (-not $prepared.CanTranscode) { throw ""Windows cannot convert this file: $($prepared.FailureReason)"" }
$task = $asProgress.MakeGenericMethod([double]).Invoke($null, @($prepared.TranscodeAsync()))
$task.Wait(-1) | Out-Null
";

    // Tìm file .m4a (và tương tự) chưa có bản .mp3 cùng tên rồi chuyển. Chỉ chạy được trên Windows.
    private static void ConvertUnsupported(StringBuilder report)
    {
        if (Application.platform != RuntimePlatform.WindowsEditor) return;

        foreach (string folder in new[] { SongsFolder, MusicFolder })
        {
            if (!Directory.Exists(folder)) continue;
            foreach (string file in Directory.GetFiles(folder))
            {
                if (!ConvertibleExtensions.Contains(Path.GetExtension(file).ToLowerInvariant())) continue;

                string targetName = Path.GetFileNameWithoutExtension(file) + ".mp3";
                if (File.Exists(Path.Combine(SongsFolder, targetName)) || File.Exists(Path.Combine(MusicFolder, targetName))) continue;

                try
                {
                    Convert(Path.GetFullPath(file), Path.GetFullPath(SongsFolder), targetName);
                    report.AppendLine($"{Path.GetFileName(file)}: đã chuyển sang {targetName}.");
                }
                catch (Exception e)
                {
                    report.AppendLine($"{Path.GetFileName(file)}: KHÔNG chuyển được sang mp3 - {e.Message}");
                }
            }
        }
    }

    private static void Convert(string source, string targetFolder, string targetName)
    {
        string script = Path.Combine(Path.GetTempPath(), "md_convert_audio.ps1");
        File.WriteAllText(script, ConvertScript, new UTF8Encoding(true));

        var info = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" -Source \"{source}\" -TargetFolder \"{targetFolder}\" -TargetName \"{targetName}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };

        using (System.Diagnostics.Process process = System.Diagnostics.Process.Start(info))
        {
            string error = process.StandardError.ReadToEnd();
            if (!process.WaitForExit(180000))
            {
                process.Kill();
                throw new Exception("quá 3 phút vẫn chưa xong.");
            }

            string target = Path.Combine(targetFolder, targetName);
            bool ok = process.ExitCode == 0 && File.Exists(target) && new FileInfo(target).Length > 1024;
            if (!ok)
            {
                if (File.Exists(target)) File.Delete(target);
                throw new Exception(string.IsNullOrWhiteSpace(error) ? "bộ chuyển mã của Windows báo lỗi." : error.Trim());
            }
        }
    }
    #endregion

    #region Giải mã âm thanh
    // Dùng FMOD (đã có sẵn trong project) để giải mã file thành PCM mono.
    private static float[] Decode(string absolutePath, out int sampleRate)
    {
        Check(FMOD.Factory.System_Create(out FMOD.System system), "System_Create");
        FMOD.Sound sound = default;

        try
        {
            Check(system.setOutput(FMOD.OUTPUTTYPE.NOSOUND_NRT), "setOutput");
            Check(system.init(1, FMOD.INITFLAGS.NORMAL, IntPtr.Zero), "init");
            Check(system.createSound(absolutePath, FMOD.MODE.OPENONLY | FMOD.MODE.ACCURATETIME | FMOD.MODE.LOOP_OFF, out sound), "createSound");

            Check(sound.getFormat(out _, out FMOD.SOUND_FORMAT format, out int channels, out _), "getFormat");
            Check(sound.getDefaults(out float frequency, out _), "getDefaults");
            Check(sound.getLength(out uint lengthPcm, FMOD.TIMEUNIT.PCM), "getLength");

            int bytesPerSample;
            if (format == FMOD.SOUND_FORMAT.PCM16) bytesPerSample = 2;
            else if (format == FMOD.SOUND_FORMAT.PCMFLOAT) bytesPerSample = 4;
            else throw new Exception($"Định dạng PCM chưa hỗ trợ: {format}");

            sampleRate = Mathf.RoundToInt(frequency);
            int frameBytes = bytesPerSample * channels;
            var mono = new List<float>((int)lengthPcm + 4096);
            var buffer = new byte[frameBytes * 8192];

            while (true)
            {
                FMOD.RESULT result = sound.readData(buffer, out uint read);
                int frames = (int)read / frameBytes;

                for (int i = 0; i < frames; i++)
                {
                    float sum = 0f;
                    for (int c = 0; c < channels; c++)
                    {
                        int offset = i * frameBytes + c * bytesPerSample;
                        sum += (bytesPerSample == 2)
                            ? BitConverter.ToInt16(buffer, offset) / 32768f
                            : BitConverter.ToSingle(buffer, offset);
                    }
                    mono.Add(sum / channels);
                }

                if (result != FMOD.RESULT.OK || read == 0) break;
            }

            if (mono.Count < sampleRate) throw new Exception("File nhạc quá ngắn hoặc không đọc được dữ liệu.");
            return mono.ToArray();
        }
        finally
        {
            if (sound.hasHandle()) sound.release();
            system.release();
        }
    }

    private static void Check(FMOD.RESULT result, string what)
    {
        if (result != FMOD.RESULT.OK) throw new Exception($"FMOD {what}: {result}");
    }
    #endregion

    #region Phân tích
    private static Analysis Analyze(float[] samples, int sampleRate)
    {
        const int N = 1024;
        const int Hop = 512;

        int frameCount = (samples.Length - N) / Hop;
        float hopMs = Hop * 1000f / sampleRate;
        float binHz = (float)sampleRate / N;

        int lowMax = Mathf.Max(1, Mathf.FloorToInt(200f / binHz));
        int highMin = Mathf.FloorToInt(2000f / binHz);
        int highMax = Mathf.Min(N / 2 - 1, Mathf.FloorToInt(12000f / binHz));

        var window = new float[N];
        for (int i = 0; i < N; i++) window[i] = 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * i / (N - 1));

        var flux = new float[frameCount];
        var lowFlux = new float[frameCount];
        var highFlux = new float[frameCount];
        var re = new float[N];
        var im = new float[N];
        var previous = new float[N / 2];

        // Spectral flux: tổng phần năng lượng tăng lên ở từng tần số so với khung trước.
        for (int f = 0; f < frameCount; f++)
        {
            int start = f * Hop;
            for (int i = 0; i < N; i++)
            {
                re[i] = samples[start + i] * window[i];
                im[i] = 0f;
            }
            FFT(re, im);

            float full = 0f, low = 0f, high = 0f;
            for (int k = 1; k < N / 2; k++)
            {
                float logMagnitude = Mathf.Log(1f + Mathf.Sqrt(re[k] * re[k] + im[k] * im[k]));
                float rise = logMagnitude - previous[k];
                previous[k] = logMagnitude;

                if (f == 0 || rise <= 0f) continue;
                full += rise;
                if (k <= lowMax) low += rise;
                else if (k >= highMin && k <= highMax) high += rise;
            }

            flux[f] = full;
            lowFlux[f] = low;
            highFlux[f] = high;
        }

        // Trừ mức nền cục bộ để chỉ còn lại các đỉnh nổi bật.
        int meanRadius = Mathf.Max(1, Mathf.RoundToInt(400f / hopMs));
        float[] envelope = SubtractLocalMean(flux, meanRadius);

        // Mức tham chiếu rộng hơn (±4s) để đoạn nhạc nhỏ vẫn có note.
        int wideRadius = Mathf.Max(1, Mathf.RoundToInt(4000f / hopMs));
        float[] wideMean = LocalMean(envelope, wideRadius);

        var localMaxima = new List<int>();
        for (int f = 3; f < frameCount - 3; f++)
        {
            float v = envelope[f];
            if (v <= 0f) continue;

            bool isMax = true;
            for (int d = 1; d <= 3 && isMax; d++)
            {
                if (envelope[f - d] > v || envelope[f + d] >= v) isMax = false;
            }
            if (isMax) localMaxima.Add(f);
        }

        float p95 = Percentile(localMaxima.Select(f => envelope[f]).ToList(), 0.95f);
        var peaks = new List<Peak>();

        foreach (int f in localMaxima)
        {
            float v = envelope[f];
            if (v < 0.12f * p95) continue;

            // Nội suy parabol quanh đỉnh để có thời điểm mịn hơn độ phân giải một khung.
            float a = envelope[f - 1], b = envelope[f], c = envelope[f + 1];
            float denominator = a - 2f * b + c;
            float shift = Mathf.Abs(denominator) > 1e-6f ? Mathf.Clamp(0.5f * (a - c) / denominator, -0.5f, 0.5f) : 0f;

            float low = lowFlux[f - 1] + lowFlux[f] + lowFlux[f + 1];
            float high = highFlux[f - 1] + highFlux[f] + highFlux[f + 1];

            peaks.Add(new Peak
            {
                // Năng lượng mới nằm ở nửa sau của khung f, nên lấy mốc giữa khung.
                timeMs = Mathf.RoundToInt(((f + shift) * Hop + N * 0.5f) * 1000f / sampleRate),
                strength = v / (wideMean[f] * 3f + 0.1f * p95 + 1e-6f),
                lowRatio = low / (low + high + 1e-6f),
            });
        }

        var analysis = new Analysis
        {
            peaks = peaks,
            bpm = EstimateBpm(envelope, hopMs),
            lengthMs = Mathf.RoundToInt(samples.Length * 1000f / sampleRate),
        };
        FitGrid(analysis);
        return analysis;
    }

    // Tìm lưới nhịp (chu kỳ + điểm bắt đầu) mà các onset bám vào chặt nhất. BPM ước lượng từ
    // tự tương quan chỉ đúng tới khoảng 1%, lệch chừng đó là cuối bài đã trượt cả phách, nên
    // phải dò lại thật mịn quanh giá trị đó.
    private static void FitGrid(Analysis analysis)
    {
        List<Peak> peaks = analysis.peaks;
        if (peaks.Count < 16) return;

        double roughBeatMs = 60000.0 / Math.Max(1f, analysis.bpm);
        double totalWeight = 0;
        var weights = new double[peaks.Count];
        for (int i = 0; i < peaks.Count; i++)
        {
            weights[i] = Math.Min(peaks[i].strength, 4f);
            totalWeight += weights[i];
        }
        if (totalWeight <= 0) return;

        double bestScore = -1, bestCell = 0, bestAngle = 0;
        for (int step = -1500; step <= 1500; step++)
        {
            double cell = roughBeatMs * (1.0 + step * 0.00002) / 4.0;
            double omega = 2.0 * Math.PI / cell;
            double re = 0, im = 0;
            for (int i = 0; i < peaks.Count; i++)
            {
                double angle = omega * peaks[i].timeMs;
                re += weights[i] * Math.Cos(angle);
                im += weights[i] * Math.Sin(angle);
            }

            double score = Math.Sqrt(re * re + im * im) / totalWeight;
            if (score > bestScore)
            {
                bestScore = score;
                bestCell = cell;
                bestAngle = Math.Atan2(im, re);
            }
        }

        analysis.gridQuality = (float)bestScore;
        if (bestScore < GridQualityThreshold) return;

        double offset = bestAngle / (2.0 * Math.PI) * bestCell;
        if (offset < 0) offset += bestCell;

        analysis.hasGrid = true;
        analysis.gridCellMs = bestCell;
        analysis.gridOffsetMs = offset;
        analysis.bpm = (float)(60000.0 / (bestCell * 4.0));

        // Đầu phách là ô gom được nhiều điểm nhấn nhất, ưu tiên tiếng trầm (kick, bass).
        var phaseScore = new double[4];
        for (int i = 0; i < peaks.Count; i++)
        {
            int k = analysis.SlotIndex(peaks[i].timeMs);
            if (Math.Abs(peaks[i].timeMs - analysis.SlotTime(k)) > bestCell * 0.3) continue;
            phaseScore[Mod(k, 4)] += weights[i] * (0.4 + peaks[i].lowRatio);
        }

        int bestPhase = 0;
        for (int p = 1; p < 4; p++)
        {
            if (phaseScore[p] > phaseScore[bestPhase]) bestPhase = p;
        }
        analysis.beatPhase = bestPhase;
    }

    private static int Mod(int value, int modulus)
    {
        int r = value % modulus;
        return r < 0 ? r + modulus : r;
    }

    // Tự tương quan của đường bao onset: độ trễ nào lặp lại mạnh nhất chính là một phách.
    private static float EstimateBpm(float[] envelope, float hopMs)
    {
        int minLag = Mathf.Max(1, Mathf.RoundToInt(60000f / 180f / hopMs));
        int maxLag = Mathf.RoundToInt(60000f / 70f / hopMs);
        if (envelope.Length < maxLag * 4) return 120f;

        var score = new float[maxLag + 2];
        for (int lag = minLag - 1; lag <= maxLag + 1; lag++)
        {
            double sum = 0;
            int count = envelope.Length - lag;
            for (int i = 0; i < count; i++) sum += envelope[i] * envelope[i + lag];
            score[lag] = (float)(sum / count);
        }

        int best = minLag;
        for (int lag = minLag; lag <= maxLag; lag++)
        {
            if (score[lag] > score[best]) best = lag;
        }

        float a = score[best - 1], b = score[best], c = score[best + 1];
        float denominator = a - 2f * b + c;
        float shift = Mathf.Abs(denominator) > 1e-9f ? Mathf.Clamp(0.5f * (a - c) / denominator, -0.5f, 0.5f) : 0f;

        return 60000f / ((best + shift) * hopMs);
    }

    private static float[] LocalMean(float[] values, int radius)
    {
        var prefix = new double[values.Length + 1];
        for (int i = 0; i < values.Length; i++) prefix[i + 1] = prefix[i] + values[i];

        var result = new float[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            int from = Mathf.Max(0, i - radius);
            int to = Mathf.Min(values.Length, i + radius + 1);
            result[i] = (float)((prefix[to] - prefix[from]) / (to - from));
        }
        return result;
    }

    private static float[] SubtractLocalMean(float[] values, int radius)
    {
        float[] mean = LocalMean(values, radius);
        var result = new float[values.Length];
        for (int i = 0; i < values.Length; i++) result[i] = Mathf.Max(0f, values[i] - mean[i]);
        return result;
    }

    private static float Percentile(List<float> values, float fraction)
    {
        if (values.Count == 0) return 0f;
        values.Sort();
        return values[Mathf.Clamp(Mathf.RoundToInt(fraction * (values.Count - 1)), 0, values.Count - 1)];
    }

    private static void FFT(float[] re, float[] im)
    {
        int n = re.Length;

        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;

            if (i < j)
            {
                float tr = re[i]; re[i] = re[j]; re[j] = tr;
                float ti = im[i]; im[i] = im[j]; im[j] = ti;
            }
        }

        for (int length = 2; length <= n; length <<= 1)
        {
            double angle = -2.0 * Math.PI / length;
            float wr = (float)Math.Cos(angle), wi = (float)Math.Sin(angle);

            for (int i = 0; i < n; i += length)
            {
                float cr = 1f, ci = 0f;
                for (int k = 0; k < length / 2; k++)
                {
                    int a = i + k, b = i + k + length / 2;
                    float xr = re[b] * cr - im[b] * ci;
                    float xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi;
                    re[a] += xr; im[a] += xi;

                    float nextCr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = nextCr;
                }
            }
        }
    }
    #endregion

    #region Xếp note
    private static List<ChartNote> BuildNotes(Analysis analysis, Difficulty difficulty, string seedName)
    {
        // Cùng một bài + độ khó luôn cho ra cùng một chart.
        var random = new System.Random(StableHash(seedName + difficulty.name));
        float beatMs = 60000f / Mathf.Max(1f, analysis.bpm);
        int lastAllowedMs = analysis.lengthMs - 500;

        // 1. Chọn thời điểm đặt note: theo lưới nhịp nếu bài có nhịp đều, không thì theo từng onset.
        List<Peak> chosen = ChooseFreeOnsets(analysis, difficulty, beatMs, lastAllowedMs);

        var notes = new List<ChartNote>();
        if (chosen.Count == 0) return notes;

        // 2. Làn: onset thiên về âm trầm (trống kick, bass) xuống làn dưới, còn lại lên làn trên.
        float medianLowRatio = Percentile(chosen.Select(p => p.lowRatio).ToList(), 0.5f);
        int run = 0;
        NoteLane previousLane = NoteLane.Top;

        for (int i = 0; i < chosen.Count; i++)
        {
            NoteLane lane = chosen[i].lowRatio > medianLowRatio ? NoteLane.Bottom : NoteLane.Top;

            // Không để quá 4 note liên tiếp cùng một làn.
            run = (i > 0 && lane == previousLane) ? run + 1 : 1;
            if (run > 4)
            {
                lane = (lane == NoteLane.Top) ? NoteLane.Bottom : NoteLane.Top;
                run = 1;
            }
            previousLane = lane;

            notes.Add(new ChartNote { timeMs = chosen[i].timeMs, lane = lane, type = NoteType.Normal });
        }

        // 3. Note giữ: note có khoảng trống dài phía sau được kéo dài thành note giữ.
        for (int i = 0; i < notes.Count - 1; i++)
        {
            int gap = notes[i + 1].timeMs - notes[i].timeMs;
            if (gap < Mathf.Max(700f, beatMs * 1.5f)) continue;
            if (random.NextDouble() >= difficulty.holdChance) continue;

            int holdMs = Mathf.RoundToInt(Mathf.Min(gap - 300f, beatMs * 2f));
            if (analysis.hasGrid)
            {
                // Điểm thả tay cũng rơi đúng nửa phách.
                double halfBeat = analysis.gridCellMs * 2.0;
                holdMs = (int)Math.Round(Math.Floor(holdMs / halfBeat) * halfBeat);
            }
            if (holdMs < 400) continue;

            notes[i].type = NoteType.Hold;
            notes[i].holdMs = holdMs;
        }

        var extras = new List<ChartNote>();

        // 4. Note đôi: những onset mạnh nhất được nhân sang cả hai làn.
        int bothCount = Mathf.RoundToInt(chosen.Count * difficulty.bothFraction);
        if (bothCount > 0)
        {
            var strongest = Enumerable.Range(0, chosen.Count)
                .Where(i => notes[i].type == NoteType.Normal)
                .OrderByDescending(i => chosen[i].strength)
                .Take(bothCount);

            foreach (int i in strongest)
            {
                extras.Add(new ChartNote
                {
                    timeMs = notes[i].timeMs,
                    lane = (notes[i].lane == NoteLane.Top) ? NoteLane.Bottom : NoteLane.Top,
                    type = NoteType.Normal,
                });
            }
        }

        // 5. Khoảng trống dài: đặt tim (khoảng 20 giây một lần) hoặc chướng ngại vào giữa,
        //    cách note hai bên ít nhất nửa giây để không ép người chơi vào thế bí.
        int lastHeartMs = 0;
        for (int i = 0; i < notes.Count - 1; i++)
        {
            int freeStart = notes[i].timeMs + notes[i].holdMs;
            int free = notes[i + 1].timeMs - freeStart;
            if (free < 1000) continue;

            int middle = freeStart + free / 2;
            if (analysis.hasGrid)
            {
                // Kéo về nửa phách gần nhất.
                int k = analysis.SlotIndex(middle);
                k -= Mod(k - analysis.beatPhase, 2);
                middle = (int)Math.Round(analysis.SlotTime(k));
            }
            NoteLane lane = random.Next(2) == 0 ? NoteLane.Top : NoteLane.Bottom;

            if (middle - lastHeartMs >= 20000)
            {
                extras.Add(new ChartNote { timeMs = middle, lane = lane, type = NoteType.Heart });
                lastHeartMs = middle;
            }
            else if (random.NextDouble() < difficulty.obstacleChance)
            {
                extras.Add(new ChartNote { timeMs = middle, lane = lane, type = NoteType.Obstacle });
            }
        }

        // 6. Bài dồn dập không có khoảng trống thì vẫn cần hồi máu: cứ khoảng 20 giây mà
        //    chưa có tim nào gần đó thì đổi một note thường thành tim.
        var heartTimes = extras.Where(n => n.type == NoteType.Heart).Select(n => n.timeMs).ToList();
        var doubledTimes = new HashSet<int>(extras.Where(n => n.type == NoteType.Normal).Select(n => n.timeMs));

        for (int mark = 20000; mark < lastAllowedMs; mark += 20000)
        {
            if (heartTimes.Any(t => Mathf.Abs(t - mark) < 8000)) continue;

            ChartNote nearest = notes
                .Where(n => n.type == NoteType.Normal && !doubledTimes.Contains(n.timeMs))
                .OrderBy(n => Mathf.Abs(n.timeMs - mark))
                .FirstOrDefault();

            if (nearest != null && Mathf.Abs(nearest.timeMs - mark) < 8000)
            {
                nearest.type = NoteType.Heart;
                heartTimes.Add(nearest.timeMs);
            }
        }

        notes.AddRange(extras);
        notes.Sort((a, b) => a.timeMs != b.timeMs ? a.timeMs.CompareTo(b.timeMs) : a.lane.CompareTo(b.lane));
        return notes;
    }

    // Onset mạnh nhất trước, bỏ những cái nằm quá gần cái đã chọn.
    private static List<Peak> ChooseFreeOnsets(Analysis analysis, Difficulty difficulty, float beatMs, int lastAllowedMs)
    {
        int minGapMs = Mathf.RoundToInt(Mathf.Clamp(beatMs * difficulty.gapBeats, difficulty.gapMinMs, difficulty.gapMaxMs));

        var chosen = new List<Peak>();
        foreach (Peak peak in analysis.peaks.OrderByDescending(p => p.strength))
        {
            if (peak.timeMs < FirstNoteMs || peak.timeMs > lastAllowedMs) continue;
            if (chosen.Any(c => Mathf.Abs(c.timeMs - peak.timeMs) < minGapMs)) continue;
            chosen.Add(peak);
        }
        chosen.Sort((a, b) => a.timeMs.CompareTo(b.timeMs));
        return chosen;
    }

    private class GridNote
    {
        public int k;            // Ô lưới
        public float strength;
        public float lowRatio;
        public int level;        // Độ sôi động của ô nhịp chứa note: 0 lắng, 1 vừa, 2 cao trào
        public int holdCells;
        public ChartNote note;
    }

    // Xếp note cho bài có nhịp đều, theo cách người ta thường làm chart tay:
    //  - Mật độ đi theo bài: đoạn lắng chỉ có note ở phách, đoạn cao trào mới dày tới nửa phách.
    //  - Làn đi theo cụm: một chuỗi note liền nhau dùng một mẫu (giữ làn, xen kẽ, đôi một)
    //    thay vì nhảy làn ngẫu nhiên từng note.
    //  - Chỗ nhạc ngân dài thành note giữ, phách mạnh đầu ô nhịp thành note đôi.
    private static List<ChartNote> BuildGridNotes(Analysis analysis, string seedName, int songLevel = 0)
    {
        // Bài mức dễ (1-3): note chỉ nằm đúng phách, đoạn lắng thưa còn hai phách một note,
        // làn đổi theo từng cụm dài, và mức 1-2 không có note đôi.
        bool easy = songLevel >= 1 && songLevel <= 3;

        // Cùng một bài luôn cho ra cùng một chart.
        var random = new System.Random(StableHash(seedName));
        double cell = analysis.gridCellMs;
        int lastAllowedMs = analysis.lengthMs - 500;

        // BPM dò được có thể gấp đôi / bằng nửa thực tế, nên tự chọn đơn vị theo cảm giác tay:
        // "nửa phách" là khoảng note nhanh nhất còn bấm thoải mái (140-280ms).
        int half = 1;
        while (half * cell < 140.0 && half < 16) half *= 2;
        int beat = half * 2;
        int bar = beat * 4;

        int beatPhase = BestPhase(analysis, beat, 0, 1);
        int barPhase = BestPhase(analysis, bar, beatPhase, beat);

        // Onset mạnh nhất của từng ô nửa phách, và tổng năng lượng của từng ô nhịp.
        double tolerance = Math.Min(cell * 0.45, 70.0);
        var slots = new SortedDictionary<int, Peak>();
        var barEnergy = new Dictionary<int, float>();
        foreach (Peak peak in analysis.peaks)
        {
            int k = analysis.SlotIndex(peak.timeMs);
            int b = FloorDiv(k - barPhase, bar);
            barEnergy.TryGetValue(b, out float energy);
            barEnergy[b] = energy + Mathf.Min(peak.strength, 4f);

            if (Mod(k - beatPhase, half) != 0) continue;
            if (Math.Abs(peak.timeMs - analysis.SlotTime(k)) > tolerance) continue;
            if (!slots.TryGetValue(k, out Peak current) || peak.strength > current.strength) slots[k] = peak;
        }
        if (slots.Count == 0) return new List<ChartNote>();

        // Làm mượt qua ô nhịp kề bên để mật độ không giật cục từng ô.
        var smoothed = new Dictionary<int, float>();
        foreach (int b in barEnergy.Keys)
        {
            barEnergy.TryGetValue(b - 1, out float before);
            barEnergy.TryGetValue(b + 1, out float after);
            smoothed[b] = (before + barEnergy[b] * 2f + after) / 4f;
        }
        float lowEnergy = Percentile(smoothed.Values.ToList(), 0.3f);
        float highEnergy = Percentile(smoothed.Values.ToList(), 0.65f);

        var beatStrengths = slots.Where(s => Mod(s.Key - beatPhase, beat) == 0).Select(s => s.Value.strength).ToList();
        var offStrengths = slots.Where(s => Mod(s.Key - beatPhase, beat) != 0).Select(s => s.Value.strength).ToList();
        float quietBeatMin = Percentile(beatStrengths.ToList(), 0.65f);
        float midBeatMin = Percentile(beatStrengths.ToList(), 0.4f);
        float accentMin = Percentile(beatStrengths.ToList(), 0.92f);
        float offMinHigh = Percentile(offStrengths.ToList(), 0.88f);

        // 1. Chọn ô có note.
        var chosen = new List<GridNote>();
        foreach (KeyValuePair<int, Peak> slot in slots)
        {
            int timeMs = (int)Math.Round(analysis.SlotTime(slot.Key));
            if (timeMs < FirstNoteMs || timeMs > lastAllowedMs) continue;

            float energy = smoothed[FloorDiv(slot.Key - barPhase, bar)];
            int level = energy < lowEnergy ? 0 : (energy < highEnergy ? 1 : 2);
            float strength = slot.Value.strength;
            bool onBeat = Mod(slot.Key - beatPhase, beat) == 0;

            bool keep = onBeat
                ? (level == 2 || strength >= (level == 1 ? midBeatMin : quietBeatMin))
                : (level == 2 && strength >= offMinHigh);
            if (easy)
            {
                if (!onBeat) keep = false;
                else if (level == 0) keep = strength >= quietBeatMin && Mod(slot.Key - barPhase, 2 * beat) == 0;
            }
            if (!keep) continue;

            // Mức bình thường: note chủ yếu nằm ở phách. Note nửa phách chỉ là điểm nhấn lẻ,
            // tối đa 3 note nhanh liền nhau (phách - nửa phách - phách) rồi phải có nhịp nghỉ tay.
            if (!onBeat && chosen.Count >= 2 &&
                slot.Key - chosen[chosen.Count - 1].k == half &&
                chosen[chosen.Count - 1].k - chosen[chosen.Count - 2].k == half)
            {
                continue;
            }

            chosen.Add(new GridNote
            {
                k = slot.Key, strength = strength, lowRatio = slot.Value.lowRatio, level = level,
                note = new ChartNote { timeMs = timeMs, type = NoteType.Normal },
            });
        }
        if (chosen.Count == 0) return new List<ChartNote>();

        // 2. Làn theo cụm. Cụm bắt đầu ở làn dưới nếu thiên về âm trầm (kick, bass), không thì làn trên.
        float medianLowRatio = Percentile(chosen.Select(c => c.lowRatio).ToList(), 0.5f);
        for (int i = 0; i < chosen.Count;)
        {
            int j = i;
            while (j + 1 < chosen.Count && chosen[j + 1].k - chosen[j].k == half) j++;
            int length = j - i + 1;

            NoteLane start = chosen[i].lowRatio > medianLowRatio ? NoteLane.Bottom : NoteLane.Top;

            // Note theo phách đi thành từng đôi cùng làn, không đổi làn liên tục từng note.
            if (i > 0 && chosen[i].k - chosen[i - 1].k <= beat &&
                (i < 2 || chosen[i - 1].note.lane != chosen[i - 2].note.lane || chosen[i - 1].k - chosen[i - 2].k > beat))
            {
                start = chosen[i - 1].note.lane;
            }
            NoteLane other = (start == NoteLane.Top) ? NoteLane.Bottom : NoteLane.Top;
            int pattern = -1;

            for (int n = 0; n < length; n++)
            {
                // Chuỗi dài thì cứ 8 note (một ô nhịp) đổi mẫu một lần cho đỡ đơn điệu.
                int m = n % 8;
                if (m == 0)
                {
                    pattern = (length - n >= 3) ? random.Next(3) : -1;
                    if (easy && pattern == 1) pattern = 2; // không xen kẽ làn từng note
                    if (n > 0)
                    {
                        NoteLane swap = start; start = other; other = swap;
                    }
                }

                bool useStart;
                if (pattern == 0) useStart = (m / 4) % 2 == 0;        // giữ làn, 4 note đổi một lần
                else if (pattern == 1) useStart = m % 2 == 0;         // xen kẽ
                else if (pattern == 2) useStart = (m / 2) % 2 == 0;   // đôi một
                else useStart = true;
                chosen[i + n].note.lane = useStart ? start : other;
            }
            i = j + 1;
        }

        // Không để quá 6 note liên tiếp cùng một làn.
        int sameLane = 0;
        for (int i = 0; i < chosen.Count; i++)
        {
            sameLane = (i > 0 && chosen[i].note.lane == chosen[i - 1].note.lane) ? sameLane + 1 : 1;
            if (sameLane > 6)
            {
                chosen[i].note.lane = (chosen[i].note.lane == NoteLane.Top) ? NoteLane.Bottom : NoteLane.Top;
                sameLane = 1;
            }
        }

        // 3. Note giữ: sau note là khoảng nghỉ từ 2 phách trở lên thì kéo dài, chừa lại 1 phách để thả tay.
        for (int i = 0; i < chosen.Count - 1; i++)
        {
            int gap = chosen[i + 1].k - chosen[i].k;
            if (gap < 2 * beat || random.NextDouble() >= 0.55) continue;

            int holdCells = Math.Min(gap - beat, 4 * beat);
            holdCells -= holdCells % half;
            int holdMs = (int)Math.Round(holdCells * cell);
            if (holdMs < 400) continue;

            chosen[i].holdCells = holdCells;
            chosen[i].note.type = NoteType.Hold;
            chosen[i].note.holdMs = holdMs;
        }

        var extras = new List<ChartNote>();

        // 4. Note đôi: phách đầu ô nhịp thật mạnh ở đoạn cao trào.
        for (int i = 0; i < chosen.Count; i++)
        {
            GridNote g = chosen[i];
            if (songLevel == 1 || songLevel == 2) break;
            if (g.note.type != NoteType.Normal || g.level < 2 || g.strength < accentMin) continue;
            if (Mod(g.k - barPhase, bar) != 0) continue;
            if (i > 0 && g.k - chosen[i - 1].k < beat) continue;

            extras.Add(new ChartNote
            {
                timeMs = g.note.timeMs,
                lane = (g.note.lane == NoteLane.Top) ? NoteLane.Bottom : NoteLane.Top,
                type = NoteType.Normal,
            });
        }

        // 5. Khoảng trống từ 2 phách: đặt tim (khoảng 20 giây một lần) hoặc chướng ngại vào giữa,
        //    cách note hai bên ít nhất 1 phách.
        int lastHeartMs = 0;
        for (int i = 0; i < chosen.Count - 1; i++)
        {
            int freeStart = chosen[i].k + chosen[i].holdCells;
            int freeCells = chosen[i + 1].k - freeStart;
            if (freeCells < 2 * beat || freeCells * cell < 700.0) continue;

            int middle = (int)Math.Round(analysis.SlotTime(freeStart + (freeCells / 2 / beat) * beat));
            NoteLane lane = random.Next(2) == 0 ? NoteLane.Top : NoteLane.Bottom;

            if (middle - lastHeartMs >= 20000)
            {
                extras.Add(new ChartNote { timeMs = middle, lane = lane, type = NoteType.Heart });
                lastHeartMs = middle;
            }
            else if (random.NextDouble() < 0.15)
            {
                extras.Add(new ChartNote { timeMs = middle, lane = lane, type = NoteType.Obstacle });
            }
        }

        // 6. Đoạn dồn dập không có khoảng trống vẫn cần hồi máu: khoảng 20 giây mà chưa có tim
        //    nào gần đó thì đổi một note thường thành tim.
        var notes = chosen.Select(c => c.note).ToList();
        var heartTimes = extras.Where(n => n.type == NoteType.Heart).Select(n => n.timeMs).ToList();
        var doubledTimes = new HashSet<int>(extras.Where(n => n.type == NoteType.Normal).Select(n => n.timeMs));

        for (int mark = 20000; mark < lastAllowedMs; mark += 20000)
        {
            if (heartTimes.Any(t => Mathf.Abs(t - mark) < 8000)) continue;

            ChartNote nearest = notes
                .Where(n => n.type == NoteType.Normal && !doubledTimes.Contains(n.timeMs))
                .OrderBy(n => Mathf.Abs(n.timeMs - mark))
                .FirstOrDefault();

            if (nearest != null && Mathf.Abs(nearest.timeMs - mark) < 8000)
            {
                nearest.type = NoteType.Heart;
                heartTimes.Add(nearest.timeMs);
            }
        }

        notes.AddRange(extras);
        notes.Sort((a, b) => a.timeMs != b.timeMs ? a.timeMs.CompareTo(b.timeMs) : a.lane.CompareTo(b.lane));
        return notes;
    }

    // Trong các pha basePhase, basePhase + stride, ... (mod period), pha nào gom được nhiều
    // điểm nhấn nhất, ưu tiên tiếng trầm (kick, bass).
    private static int BestPhase(Analysis analysis, int period, int basePhase, int stride)
    {
        var score = new double[period / stride];
        foreach (Peak peak in analysis.peaks)
        {
            int k = analysis.SlotIndex(peak.timeMs);
            if (Math.Abs(peak.timeMs - analysis.SlotTime(k)) > analysis.gridCellMs * 0.3) continue;

            int r = Mod(k - basePhase, period);
            if (r % stride != 0) continue;
            score[r / stride] += Math.Min(peak.strength, 4f) * (0.4 + peak.lowRatio);
        }

        int best = 0;
        for (int i = 1; i < score.Length; i++)
        {
            if (score[i] > score[best]) best = i;
        }
        return basePhase + best * stride;
    }

    private static int FloorDiv(int value, int divisor)
    {
        return (value - Mod(value, divisor)) / divisor;
    }

    private static string Describe(List<ChartNote> notes)
    {
        int normal = notes.Count(n => n.type == NoteType.Normal);
        int hold = notes.Count(n => n.type == NoteType.Hold);
        int obstacle = notes.Count(n => n.type == NoteType.Obstacle);
        int heart = notes.Count(n => n.type == NoteType.Heart);
        int top = notes.Count(n => n.lane == NoteLane.Top);
        return $"{notes.Count} note ({normal} thường, {hold} giữ, {obstacle} chướng ngại, {heart} tim; {top} trên / {notes.Count - top} dưới)";
    }

    private static int StableHash(string text)
    {
        unchecked
        {
            int hash = 23;
            foreach (char c in text) hash = hash * 31 + c;
            return hash;
        }
    }
    #endregion

    #region Lưu asset
    private static string ChartPath(string baseName)
    {
        return $"{ChartFolder}/{baseName}.asset";
    }

    private static SongChart SaveChart(string baseName, string fileName, string difficulty, Analysis analysis, List<ChartNote> notes)
    {
        string path = ChartPath(baseName);
        SongChart chart = AssetDatabase.LoadAssetAtPath<SongChart>(path);
        if (chart == null)
        {
            chart = ScriptableObject.CreateInstance<SongChart>();
            AssetDatabase.CreateAsset(chart, path);
        }

        chart.songTitle = PrettyTitle(Path.GetFileNameWithoutExtension(fileName));
        chart.difficulty = difficulty;
        // Sinh lại thì xoá các thứ ChartExtras đã thêm lần trước (đoạn boss), nó sẽ tính lại từ đầu.
        chart.bossStartMs = chart.bossEndMs = 0;
        // Chart này xếp theo cách cũ: bỏ các dấu của bản soạn theo nhạc (nếu trước đó từng có).
        chart.composed = false;
        chart.bossChargeMs = new List<int>();
        chart.beatOffsetMs = -1f;
        chart.audioFile = "Songs/" + fileName;
        chart.bpm = Mathf.Round(analysis.bpm * 10f) / 10f;
        chart.lengthMs = analysis.lengthMs;
        chart.notes = notes;

        // Thêm note đập liên tục, nốt nhạc thưởng và đoạn boss.
        ChartExtras.Apply(chart);

        EditorUtility.SetDirty(chart);
        return chart;
    }

    // Thư viện luôn phản ánh đúng những chart đang có trong Assets/Charts.
    private static void UpdateLibrary()
    {
        SongLibrary library = AssetDatabase.LoadAssetAtPath<SongLibrary>(LibraryPath);
        if (library == null)
        {
            library = ScriptableObject.CreateInstance<SongLibrary>();
            AssetDatabase.CreateAsset(library, LibraryPath);
        }

        library.charts = AssetDatabase.FindAssets("t:SongChart", new[] { ChartFolder })
            .Select(guid => AssetDatabase.LoadAssetAtPath<SongChart>(AssetDatabase.GUIDToAssetPath(guid)))
            .Where(chart => chart != null)
            .OrderBy(chart => chart.songTitle)
            .ThenBy(chart => Mathf.Max(0, Array.IndexOf(DifficultyOrder, chart.difficulty)))
            .ToList();

        EditorUtility.SetDirty(library);
    }

    private static void EnsureFolder(string assetPath)
    {
        if (AssetDatabase.IsValidFolder(assetPath)) return;
        string parent = Path.GetDirectoryName(assetPath).Replace('\\', '/');
        AssetDatabase.CreateFolder(parent, Path.GetFileName(assetPath));
    }

    private static string SanitizeName(string name)
    {
        var builder = new StringBuilder();
        foreach (char c in name)
        {
            builder.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
        }
        return builder.ToString();
    }

    // "xtremefreddy-game-music-loop-20-156390" -> "Xtremefreddy Game Music Loop 20"
    private static string PrettyTitle(string name)
    {
        var words = name.Split(new[] { '-', '_', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();

        // Bỏ mã số dài ở cuối tên file tải về.
        if (words.Count > 1 && words[words.Count - 1].Length >= 4 && words[words.Count - 1].All(char.IsDigit))
        {
            words.RemoveAt(words.Count - 1);
        }

        return string.Join(" ", words.Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
    }
    #endregion
}
