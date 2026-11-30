using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

namespace MiniFarm
{
    /// <summary>
    /// Optional on-device performance capture. It observes frames without changing game
    /// input, time, quality, physics, inventory or saves. Off until explicitly started.
    /// </summary>
    [DefaultExecutionOrder(1500)]
    [DisallowMultipleComponent]
    public sealed class MiniFarmPerformanceMonitor : MonoBehaviour
    {
        public const string RuntimeObjectName = "PerformanceMonitor";
        public const int MaximumSamples = 2000;
        public const double TargetActiveSeconds = 1800.0;
        private const float WarmupSeconds = 2f;
        private const float SlowFrameSeconds = 1f / 30f;
        private const double HistogramBinMilliseconds = .25;
        private const int HistogramNormalBins = 4000;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static MiniFarmPerformanceMonitor instance;
        private static bool quitting;

        private readonly List<Sample> samples = new List<Sample>(MaximumSamples);
        private readonly int[] histogram = new int[HistogramNormalBins + 1];
        private readonly StringBuilder readoutBuilder = new StringBuilder(320);
        private bool initialized, recording, showOverlay, focused, applicationPaused;
        private bool bucketMixedScene, memoryAvailable, memoryProbeFailed;
        private string sceneName = "", bucketScene = "", lastReport = "", status = "CHƯA GHI";
        private string cachedReadout = "";
        private GUIStyle overlayStyle;
        private DateTime startedUtc;
        private string startedLocal;
        private double startedRealtime, readyAfter, nextReadout;
        private double activeSeconds, bucketSeconds, worstBucketFps, maximumFrameMs;
        private double excludedMenu, excludedPause, excludedFocus, excludedWarmup;
        private int frames, bucketFrames, completeBuckets, slowFrames, invalidFrames;
        private int warnings, errors, exceptions, assertions;
        private long lastMemory, firstMemory, peakMemory;
        private float bucketWorstFrameMs;
        private Configuration initialConfiguration;

        [Serializable]
        private struct Sample
        {
            public double activeEndSeconds, bucketSeconds, meanFps;
            public int frames, width, height, vSyncCount, targetFrameRate, qualityLevel;
            public float worstFrameMilliseconds;
            public long unityAllocatedBytes;
            public bool unityMemoryAvailable, fullScreen, dayNight, rainEffects, environmentEffects, rainy, weatherPreview, partial;
            public string scene;
        }

        [Serializable]
        private sealed class Configuration
        {
            public string scene;
            public int width, height, vSyncCount, targetFrameRate, qualityLevel;
            public bool fullScreen, dayNight, rainEffects, environmentEffects, rainy, weatherPreview;
        }

        [Serializable]
        private sealed class Report
        {
            public string status = "MEASURED_REVIEW_REQUIRED";
            public string startedUtc, finishedUtc, startedLocal, stopReason;
            public string unityVersion, productName, appVersion, platform, operatingSystem;
            public string cpu, gpu, graphicsApi, executionContext;
            public int cpuLogicalCores, systemRamMegabytes, gpuMemoryMegabytes;
            public double wallSeconds, activeGameSeconds, targetActiveSeconds;
            public bool targetDurationReached;
            public int frames, samples, fullOneSecondBuckets, slowFrames, invalidFrames;
            public double meanFps, worstOneSecondAverageFps, maximumFrameMilliseconds;
            public bool worstOneSecondAverageAvailable;
            public double p95FrameMillisecondsUpperApprox, histogramBinMilliseconds;
            public bool p95AboveHistogramRange;
            public int histogramOverflowFrames;
            public int[] histogramCounts;
            public float slowFrameThresholdMilliseconds;
            public double excludedMenuSeconds, excludedPauseSeconds, excludedUnfocusedSeconds, excludedWarmupSeconds;
            public float warmupSecondsPerTransition;
            public int warningsDuringCapture, errorsDuringCapture, exceptionsDuringCapture, assertionsDuringCapture;
            public bool unityAllocatedMemoryAvailable;
            public long firstUnityAllocatedBytes, lastUnityAllocatedBytes, peakUnityAllocatedBytes;
            public string memoryMeaning = "Unity allocated memory, sampled about once per active second; not process RSS or total device RAM. Zero means unavailable.";
            public string samplingMeaning = "Only focused MainFarm/FarmHouse frames with timeScale>0 and no F11 pause. Excludes first 2 seconds after start, scene change and refocus. Buckets close after >=1 sampled second; a final partial bucket is excluded from worst-one-second FPS.";
            public string percentileMeaning = "P95 is an upper-bin estimate using 0.25ms bins through 1000ms. Value -1 with p95AboveHistogramRange=true means >1000ms; no data also returns -1.";
            public string decision = "No automatic PASS. Review gameplay, warnings/errors, frame-time distribution and device results; Editor and standalone results are separate.";
            public Configuration initialConfiguration, finalConfiguration;
        }

        public static bool IsRecording => instance != null && instance.recording;
        public static bool OverlayVisible => instance != null && instance.showOverlay;
        public static string ReportsDirectory => Path.Combine(Application.persistentDataPath, "Diagnostics");
        public static string LastReportDirectory => instance != null ? instance.lastReport : "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { instance = null; quitting = false; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            MiniFarmPerformanceMonitor existing = FindFirstObjectByType<MiniFarmPerformanceMonitor>();
            if (existing != null)
            {
                instance = existing;
                if (!existing.gameObject.activeSelf) existing.gameObject.SetActive(true);
                existing.enabled = true;
                existing.Initialize(true);
                return;
            }
            Ensure();
        }

        private static MiniFarmPerformanceMonitor Ensure()
        {
            if (!Application.isPlaying || quitting) return null;
            if (instance != null)
            {
                if (!instance.gameObject.activeSelf) instance.gameObject.SetActive(true);
                if (!instance.enabled) instance.enabled = true;
                return instance;
            }
            return new GameObject(RuntimeObjectName).AddComponent<MiniFarmPerformanceMonitor>();
        }

        private void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            DontDestroyOnLoad(gameObject);
            Initialize(true);
        }

        private void OnEnable()
        {
            if (instance != null && instance != this) return;
            if (Application.isPlaying && !initialized) Initialize(false);
        }

        private void Initialize(bool newSession)
        {
            if (newSession)
            {
                recording = showOverlay = false;
                ResetMeasurements();
                lastReport = ""; status = "CHƯA GHI"; cachedReadout = "";
            }
            Application.logMessageReceived -= OnLog;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            focused = Application.isFocused;
            applicationPaused = false;
            sceneName = SceneManager.GetActiveScene().name;
            readyAfter = Time.realtimeSinceStartupAsDouble + WarmupSeconds;
            nextReadout = 0;
            initialized = true;
        }

        public static void StartCapture()
        {
            MiniFarmPerformanceMonitor owner = Ensure();
            if (owner == null || owner.recording) return;
            owner.Begin();
        }

        public static void StopCapture() { if (instance != null) instance.Finish("manual_stop"); }
        public static void ToggleOverlay()
        {
            MiniFarmPerformanceMonitor owner = Ensure();
            if (owner == null) return;
            owner.showOverlay = !owner.showOverlay;
            owner.UpdateReadout();
        }

        private void ResetMeasurements()
        {
            samples.Clear(); Array.Clear(histogram, 0, histogram.Length);
            frames = bucketFrames = completeBuckets = slowFrames = invalidFrames = 0;
            warnings = errors = exceptions = assertions = 0;
            activeSeconds = bucketSeconds = maximumFrameMs = 0;
            excludedMenu = excludedPause = excludedFocus = excludedWarmup = 0;
            worstBucketFps = double.PositiveInfinity;
            lastMemory = firstMemory = peakMemory = 0;
            bucketWorstFrameMs = 0;
            bucketScene = ""; bucketMixedScene = false;
            memoryAvailable = memoryProbeFailed = false;
        }

        private void Begin()
        {
            ResetMeasurements();
            startedUtc = DateTime.UtcNow;
            startedLocal = DateTimeOffset.Now.ToString("o", Invariant);
            startedRealtime = Time.realtimeSinceStartupAsDouble;
            readyAfter = startedRealtime + WarmupSeconds;
            initialConfiguration = ReadConfiguration();
            status = "ĐANG GHI";
            recording = showOverlay = true;
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
            UpdateReadout();
        }

        private void Update()
        {
            if (instance != this) return;
            Keyboard keys = Keyboard.current;
            if (keys != null && keys.f12Key.wasPressedThisFrame)
            {
                if (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed)
                {
                    if (recording) Finish("keyboard_stop"); else Begin();
                }
                else ToggleOverlay();
            }
            // The inactive tool reads no scene/effect/memory/file data per frame.
            if (!recording)
            {
                if (showOverlay && Time.realtimeSinceStartupAsDouble >= nextReadout) UpdateReadout();
                return;
            }
            float delta = Time.unscaledDeltaTime;
            if (delta <= 0f || float.IsNaN(delta) || float.IsInfinity(delta)) { invalidFrames++; return; }
            double now = Time.realtimeSinceStartupAsDouble;
            if (!focused || applicationPaused) excludedFocus += delta;
            else if (sceneName != "MainFarm" && sceneName != "FarmHouse") excludedMenu += delta;
            else if (MiniFarmGameMenu.IsPaused || Time.timeScale <= 0f) excludedPause += delta;
            else if (now < readyAfter) excludedWarmup += delta;
            else RecordFrame(delta);
            if (recording && activeSeconds >= TargetActiveSeconds) Finish("active_30_minutes_reached");
            if (showOverlay && now >= nextReadout) UpdateReadout();
        }

        private void RecordFrame(float delta)
        {
            double milliseconds = (double)delta * 1000.0;
            frames++; bucketFrames++;
            activeSeconds += delta; bucketSeconds += delta;
            maximumFrameMs = Math.Max(maximumFrameMs, milliseconds);
            bucketWorstFrameMs = Mathf.Max(bucketWorstFrameMs, (float)milliseconds);
            if (delta > SlowFrameSeconds) slowFrames++;
            int bin = milliseconds > 1000.0 ? HistogramNormalBins :
                Math.Min(HistogramNormalBins - 1, (int)(milliseconds / HistogramBinMilliseconds));
            histogram[bin]++;
            if (bucketFrames == 1) bucketScene = sceneName;
            else if (bucketScene != sceneName) bucketMixedScene = true;
            if (bucketSeconds >= 1.0) CommitBucket(false);
        }

        private void CommitBucket(bool partial)
        {
            if (bucketFrames == 0 || bucketSeconds <= 0 || samples.Count >= MaximumSamples) return;
            if (!partial)
            {
                completeBuckets++;
                worstBucketFps = Math.Min(worstBucketFps, bucketFrames / bucketSeconds);
                if (!memoryProbeFailed)
                {
                    try { lastMemory = Math.Max(0L, Profiler.GetTotalAllocatedMemoryLong()); }
                    catch { lastMemory = 0; memoryProbeFailed = true; }
                }
                if (lastMemory > 0)
                {
                    if (!memoryAvailable) firstMemory = lastMemory;
                    memoryAvailable = true;
                    peakMemory = Math.Max(peakMemory, lastMemory);
                }
            }
            Configuration c = ReadConfiguration();
            samples.Add(new Sample {
                activeEndSeconds = activeSeconds, bucketSeconds = bucketSeconds,
                frames = bucketFrames, meanFps = bucketFrames / bucketSeconds,
                worstFrameMilliseconds = bucketWorstFrameMs,
                unityAllocatedBytes = lastMemory, unityMemoryAvailable = lastMemory > 0,
                scene = bucketMixedScene ? "MixedFarmScenes" : bucketScene,
                width = c.width, height = c.height, fullScreen = c.fullScreen,
                vSyncCount = c.vSyncCount, targetFrameRate = c.targetFrameRate, qualityLevel = c.qualityLevel,
                dayNight = c.dayNight, rainEffects = c.rainEffects, environmentEffects = c.environmentEffects,
                rainy = c.rainy, weatherPreview = c.weatherPreview, partial = partial
            });
            bucketSeconds = 0; bucketFrames = 0; bucketWorstFrameMs = 0;
            bucketScene = ""; bucketMixedScene = false;
        }

        private Configuration ReadConfiguration()
        {
            return new Configuration {
                scene = sceneName, width = Screen.width, height = Screen.height,
                fullScreen = Screen.fullScreen, vSyncCount = QualitySettings.vSyncCount,
                targetFrameRate = Application.targetFrameRate, qualityLevel = QualitySettings.GetQualityLevel(),
                dayNight = MiniFarmAtmosphere.DayNightEnabled,
                rainEffects = MiniFarmAtmosphere.RainEffectsEnabled,
                environmentEffects = MiniFarmEnvironmentEffects.EffectsEnabled,
                rainy = MiniFarmAtmosphere.IsRainy,
                weatherPreview = MiniFarmAtmosphere.IsPreviewActive
            };
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) { SceneChanged(); }
        private void OnActiveSceneChanged(Scene from, Scene to) { SceneChanged(); }
        private void SceneChanged()
        {
            sceneName = SceneManager.GetActiveScene().name;
            readyAfter = Time.realtimeSinceStartupAsDouble + WarmupSeconds;
        }
        private void OnApplicationFocus(bool hasFocus)
        {
            focused = hasFocus;
            if (hasFocus) readyAfter = Time.realtimeSinceStartupAsDouble + WarmupSeconds;
        }
        private void OnApplicationPause(bool paused)
        {
            applicationPaused = paused;
            if (!paused) readyAfter = Time.realtimeSinceStartupAsDouble + WarmupSeconds;
        }
        private void OnLog(string condition, string trace, LogType type)
        {
            if (!recording) return;
            // Count only; never retain unbounded messages or personal paths.
            if (type == LogType.Warning) warnings++;
            else if (type == LogType.Error) errors++;
            else if (type == LogType.Exception) exceptions++;
            else if (type == LogType.Assert) assertions++;
        }

        private double P95(out bool overflow)
        {
            overflow = false;
            if (frames == 0) return -1;
            long rank = (long)Math.Ceiling(frames * .95), count = 0;
            for (int i = 0; i < histogram.Length; i++)
            {
                count += histogram[i];
                if (count < rank) continue;
                overflow = i == HistogramNormalBins;
                return overflow ? -1 : (i + 1) * HistogramBinMilliseconds;
            }
            return -1;
        }

        private void Finish(string reason)
        {
            if (!recording) return;
            recording = false;
            Application.logMessageReceived -= OnLog;
            CommitBucket(true);
            bool overflow;
            double p95 = P95(out overflow);
            Report report = new Report {
                startedUtc = startedUtc.ToString("o", Invariant), finishedUtc = DateTime.UtcNow.ToString("o", Invariant),
                startedLocal = startedLocal, stopReason = reason,
                unityVersion = Application.unityVersion, productName = Application.productName,
                appVersion = Application.version, platform = Application.platform.ToString(),
                operatingSystem = SystemInfo.operatingSystem, cpu = SystemInfo.processorType,
                cpuLogicalCores = SystemInfo.processorCount, systemRamMegabytes = SystemInfo.systemMemorySize,
                gpu = SystemInfo.graphicsDeviceName, gpuMemoryMegabytes = SystemInfo.graphicsMemorySize,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                executionContext = Application.isEditor ? "UNITY_EDITOR" : "STANDALONE_PLAYER",
                wallSeconds = Math.Max(0, Time.realtimeSinceStartupAsDouble - startedRealtime),
                activeGameSeconds = activeSeconds, targetActiveSeconds = TargetActiveSeconds,
                targetDurationReached = activeSeconds >= TargetActiveSeconds,
                frames = frames, samples = samples.Count, fullOneSecondBuckets = completeBuckets,
                slowFrames = slowFrames, invalidFrames = invalidFrames,
                meanFps = activeSeconds > 0 ? frames / activeSeconds : 0,
                worstOneSecondAverageFps = completeBuckets > 0 ? worstBucketFps : 0,
                worstOneSecondAverageAvailable = completeBuckets > 0,
                maximumFrameMilliseconds = maximumFrameMs,
                p95FrameMillisecondsUpperApprox = p95, p95AboveHistogramRange = overflow,
                histogramBinMilliseconds = HistogramBinMilliseconds,
                histogramOverflowFrames = histogram[HistogramNormalBins], histogramCounts = (int[])histogram.Clone(),
                slowFrameThresholdMilliseconds = SlowFrameSeconds * 1000f,
                excludedMenuSeconds = excludedMenu, excludedPauseSeconds = excludedPause,
                excludedUnfocusedSeconds = excludedFocus, excludedWarmupSeconds = excludedWarmup,
                warmupSecondsPerTransition = WarmupSeconds,
                warningsDuringCapture = warnings, errorsDuringCapture = errors,
                exceptionsDuringCapture = exceptions, assertionsDuringCapture = assertions,
                unityAllocatedMemoryAvailable = memoryAvailable, firstUnityAllocatedBytes = firstMemory,
                lastUnityAllocatedBytes = lastMemory, peakUnityAllocatedBytes = peakMemory,
                initialConfiguration = initialConfiguration, finalConfiguration = ReadConfiguration()
            };
            try
            {
                string directory;
                do
                {
                    directory = Path.Combine(ReportsDirectory, DateTime.Now.ToString("yyyyMMdd_HHmmss", Invariant) + "_" + Guid.NewGuid().ToString("N").Substring(0, 10));
                } while (Directory.Exists(directory));
                Directory.CreateDirectory(directory);
                WriteNew(Path.Combine(directory, "report.json"), JsonUtility.ToJson(report, true));
                WriteNew(Path.Combine(directory, "samples.csv"), MakeCsv());
                WriteNew(Path.Combine(directory, "SUMMARY.txt"), MakeSummary(report));
                lastReport = directory; status = "ĐÃ XUẤT · CẦN ĐỐI CHIẾU";
                Debug.Log("Performance: đã ghi số đo tại " + directory + ". Chưa tự kết luận PASS.");
            }
            catch (Exception error)
            {
                status = "LỖI GHI BÁO CÁO";
                Debug.LogError("Không xuất được báo cáo hiệu năng: " + error.Message);
            }
            UpdateReadout();
        }

        private static void WriteNew(string path, string text)
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(text);
        }

        private string MakeCsv()
        {
            StringBuilder csv = new StringBuilder(samples.Count * 180 + 400);
            csv.AppendLine("active_end_seconds,bucket_seconds,frames,mean_fps,worst_frame_ms,unity_allocated_bytes,unity_memory_available,scene,width,height,fullscreen,vsync,target_fps,quality,day_night,rain_effects,environment_effects,rainy,weather_preview,partial_bucket");
            foreach (Sample s in samples)
            {
                csv.Append(s.activeEndSeconds.ToString("F6", Invariant)).Append(',').Append(s.bucketSeconds.ToString("F6", Invariant)).Append(',')
                    .Append(s.frames).Append(',').Append(s.meanFps.ToString("F3", Invariant)).Append(',')
                    .Append(s.worstFrameMilliseconds.ToString("F4", Invariant)).Append(',').Append(s.unityAllocatedBytes).Append(',')
                    .Append(s.unityMemoryAvailable ? 1 : 0).Append(',').Append(s.scene).Append(',').Append(s.width).Append(',').Append(s.height).Append(',')
                    .Append(s.fullScreen ? 1 : 0).Append(',').Append(s.vSyncCount).Append(',').Append(s.targetFrameRate).Append(',').Append(s.qualityLevel).Append(',')
                    .Append(s.dayNight ? 1 : 0).Append(',').Append(s.rainEffects ? 1 : 0).Append(',').Append(s.environmentEffects ? 1 : 0).Append(',')
                    .Append(s.rainy ? 1 : 0).Append(',').Append(s.weatherPreview ? 1 : 0).Append(',').Append(s.partial ? 1 : 0).AppendLine();
            }
            return csv.ToString();
        }

        private static string MakeSummary(Report r)
        {
            StringBuilder text = new StringBuilder(2400);
            text.AppendLine("MINIFARM — SỐ ĐO THỰC TẾ, CẦN NGƯỜI KIỂM TRA");
            text.AppendLine("Trạng thái: " + r.status + "; môi trường: " + r.executionContext);
            text.AppendLine("Bắt đầu (giờ máy): " + r.startedLocal + "; dừng: " + r.stopReason);
            text.AppendLine("Unity " + r.unityVersion + "; app " + r.appVersion + "; " + r.operatingSystem);
            text.AppendLine("CPU: " + r.cpu + "; GPU: " + r.gpu + "; API: " + r.graphicsApi);
            text.AppendLine("Thời gian game đã lấy mẫu: " + r.activeGameSeconds.ToString("F2", Invariant) + " giây / mục tiêu 1800 giây.");
            text.AppendLine("Thời gian thực: " + r.wallSeconds.ToString("F2", Invariant) + " giây; đạt thời lượng: " + r.targetDurationReached);
            text.AppendLine("FPS trung bình (tổng frame/tổng giây): " + r.meanFps.ToString("F2", Invariant));
            text.AppendLine("FPS trung bình của bucket khoảng 1 giây thấp nhất: " +
                (r.worstOneSecondAverageAvailable ? r.worstOneSecondAverageFps.ToString("F2", Invariant) : "chưa đủ dữ liệu") + " — không phải FPS tức thời nhỏ nhất.");
            text.AppendLine("P95 thời gian frame (ước lượng cận trên ô 0,25ms): " +
                (r.p95AboveHistogramRange ? ">1000ms" : r.frames == 0 ? "chưa có dữ liệu" : r.p95FrameMillisecondsUpperApprox.ToString("F2", Invariant) + "ms"));
            text.AppendLine("Frame chậm hơn ≈33,33ms: " + r.slowFrames + "/" + r.frames + "; trên 1000ms: " + r.histogramOverflowFrames);
            text.AppendLine("Unity allocated memory đỉnh (lấy khoảng 1 lần/giây): " +
                (r.unityAllocatedMemoryAvailable ? (r.peakUnityAllocatedBytes / 1048576.0).ToString("F1", Invariant) + "MiB" : "không có số đo") + ". Không phải tổng RAM hay RAM của tiến trình.");
            text.AppendLine("Warning / Error / Exception / Assert trong phiên ghi: " + r.warningsDuringCapture + " / " + r.errorsDuringCapture + " / " + r.exceptionsDuringCapture + " / " + r.assertionsDuringCapture);
            text.AppendLine("Chỉ lấy frame ở MainFarm/FarmHouse khi cửa sổ có focus, game không pause.");
            text.AppendLine("Bỏ 2 giây sau bắt đầu, chuyển Scene và lấy lại focus. Menu/F11/mất focus không cộng vào 30 phút game.");
            text.AppendLine("samples.csv chứa các bucket đóng khi đủ ≥1 giây game; bucket cuối có thể ngắn hơn. Có thể chứa nhiều cảnh nếu chuyển cảnh giữa bucket.");
            text.AppendLine("report.json chứa cấu hình, histogram và thời gian bị loại. Giá trị bộ nhớ 0 là không có dữ liệu.");
            text.AppendLine("Công cụ có chi phí đo riêng. Kết quả Editor không thay cho app. Không tự kết luận PASS từ FPS trung bình; cần xem stutter, lỗi và gameplay.");
            return text.ToString();
        }

        private void UpdateReadout()
        {
            nextReadout = Time.realtimeSinceStartupAsDouble + 1.0;
            readoutBuilder.Length = 0;
            readoutBuilder.Append("MiniFarm · ").Append(status).Append('\n');
            if (frames > 0)
            {
                readoutBuilder.Append("Game ").Append((int)(activeSeconds / 60)).Append(':').Append(((int)activeSeconds % 60).ToString("D2"))
                    .Append(" /30:00 · FPS TB ").Append((frames / activeSeconds).ToString("F1", Invariant)).Append('\n');
                readoutBuilder.Append("Unity mem: ").Append(lastMemory > 0 ? (lastMemory / 1048576.0).ToString("F1", Invariant) + "MiB" : "--")
                    .Append(" · Lỗi ").Append(errors + exceptions + assertions).Append('\n');
            }
            else readoutBuilder.Append(recording ? "Chờ frame game hợp lệ / hết khởi động\n" : "Chưa có số đo trong phiên này\n");
            readoutBuilder.Append("F12 ẩn/hiện · Shift+F12 ghi/dừng");
            cachedReadout = readoutBuilder.ToString();
        }

        private void OnGUI()
        {
            if (!showOverlay || instance != this) return;
            if (overlayStyle == null)
            {
                overlayStyle = new GUIStyle(GUI.skin.box) { fontSize = 12, alignment = TextAnchor.UpperLeft,
                    wordWrap = true, padding = new RectOffset(8, 8, 7, 7) };
                overlayStyle.normal.textColor = Color.white;
            }
            Matrix4x4 oldMatrix = GUI.matrix; Color oldColor = GUI.color; int oldDepth = GUI.depth;
            GUI.matrix = Matrix4x4.identity; GUI.color = Color.white; GUI.depth = -3900;
            float width = Mathf.Min(310f, Screen.width - 16f);
            GUI.Box(new Rect(Screen.width - width - 8f, Screen.height - 96f, width, 88f), cachedReadout, overlayStyle);
            GUI.matrix = oldMatrix; GUI.color = oldColor; GUI.depth = oldDepth;
        }

        private void OnApplicationQuit() { quitting = true; Finish("application_quit"); }
        private void OnDisable()
        {
            Finish("component_disabled");
            Application.logMessageReceived -= OnLog;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            initialized = false;
        }
        private void OnDestroy() { if (instance == this) instance = null; }
    }
}
