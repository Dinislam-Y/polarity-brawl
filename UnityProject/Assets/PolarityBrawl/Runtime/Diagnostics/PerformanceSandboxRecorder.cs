#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Runtime.Diagnostics
{
    /// <summary>
    /// Optional local measurement sandbox for owner-run development builds.
    /// Activates only via the explicit CLI option --pb-perf-sandbox=&lt;dir&gt;;
    /// compiled out of release assemblies entirely. Every launch writes its own
    /// run directory with meta.json, frames.csv and a periodically refreshed
    /// summary.json plus a small FPS overlay. Buffers are bounded; recorder or
    /// IO failures degrade to flags instead of throwing into gameplay.
    /// Frame timing uses a monotonic realtime clock; recorder columns report the
    /// last completed frame, not the current in-flight one.
    /// </summary>
    public sealed class PerformanceSandboxRecorder : MonoBehaviour
    {
        private const string CliPrefix = "--pb-perf-sandbox=";
        private const int BinCount = 401; // 0.5 ms bins over 0..200 ms + overflow bin.
        private const float BinMs = 0.5f;
        private const float FlushSeconds = 2f;
        private const float SummarySeconds = 10f;
        private const float ContextSeconds = 5f;
        private const float OverlayRefreshSeconds = 0.25f;
        private const int OverlayWindow = 60;

        private static PerformanceSandboxRecorder instance;

        private ProfilerRecorder mainThread;
        private ProfilerRecorder gcAllocated;
        private ProfilerRecorder lifecycle;
        private ProfilerRecorder sourceAssign;
        private ProfilerRecorder support;
        private ProfilerRecorder geometryUpdate;
        private ProfilerRecorder renderCulling;
        private ProfilerRecorder cargo;
        private ProfilerRecorder foodSearch;
        private ProfilerRecorder physics;
        private string physicsMarkerName = "";
        private string physicsMarkerUnit = "";
        private PolarityArenaSession session;
        private FrontendFlowController flow;

        private StreamWriter writer;
        private readonly StringBuilder pending = new StringBuilder(1 << 16);
        private readonly int[] bins = new int[BinCount];
        private readonly float[] overlayRing = new float[OverlayWindow];
        private int overlayIndex;
        private int overlayCount;
        private long totalFrames;
        private double wallSumMs;
        private float maxMs;
        private int over33, over50, over100;
        private int fixedThisFrame;
        private bool ioFailed;
        private double lastRealtime = -1d;
        private string runDir;
        private string sceneName = "";
        private string routeText = "";
        private FrontendRoute lastRoute = (FrontendRoute)(-1);
        private ArenaPresentationState lastPres = (ArenaPresentationState)(-1);
        private string presText = "";
        private float apertureDiameter;
        private float flushAt, summaryAt, contextAt, overlayAt;
        private GUIStyle overlayStyle;
        private GUIStyle overlayStyle2;
        private string overlayLine1 = "", overlayLine2 = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateWhenRequested()
        {
            var dir = SandboxDirFromArgs();
            if (dir == null || instance != null) return;
            var host = new GameObject("PB Performance Sandbox");
            DontDestroyOnLoad(host);
            var recorder = host.AddComponent<PerformanceSandboxRecorder>();
            recorder.Begin(dir);
        }

        private static string SandboxDirFromArgs()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
                if (args[i] != null && args[i].StartsWith(CliPrefix, StringComparison.Ordinal))
                    return args[i].Substring(CliPrefix.Length);
            return null;
        }

        private void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
        }

        private void Begin(string root)
        {
            try
            {
                runDir = Path.Combine(root,
                    "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) +
                    "-" + Process.GetCurrentProcess().Id);
                Directory.CreateDirectory(runDir);
                writer = new StreamWriter(Path.Combine(runDir, "frames.csv"), false, Encoding.UTF8);
                writer.WriteLine("frame,wallMs,cpuMs,gcKB,lifecycleMs,sourceAssignMs,fixedSteps,focused,route,presentation,simActive,scene,apertureM,supportMs,supportN,geoUpdateMs,geoUpdateN,cullMs,cargoMs,foodSearchMs,physicsMs,physicsN");
                writer.Flush();
            }
            catch (Exception exception)
            {
                ioFailed = true;
                UnityEngine.Debug.LogWarning("PB sandbox IO disabled: " + exception.GetType().Name);
            }
            mainThread = StartRecorder(ProfilerCategory.Internal, "Main Thread");
            gcAllocated = StartRecorder(ProfilerCategory.Memory, "GC Allocated In Frame");
            lifecycle = StartRecorder(ProfilerCategory.Scripts, "PB.Capture.Lifecycle");
            sourceAssign = StartRecorder(ProfilerCategory.Scripts, "PB.Capture.SourceAssign");
            support = StartRecorder(ProfilerCategory.Scripts, "PB.Capture.Support");
            geometryUpdate = StartRecorder(ProfilerCategory.Scripts, "PB.Capture.GeometryUpdate");
            renderCulling = StartRecorder(ProfilerCategory.Scripts, "PB.Capture.RenderCulling");
            cargo = StartRecorder(ProfilerCategory.Scripts, "PB.Cargo.Fixed");
            foodSearch = StartRecorder(ProfilerCategory.Scripts, "PB.Bots.FoodSearch");
            physics = StartPhysicsRecorder();
            WriteMeta();
            UnityEngine.Debug.Log("PB_PERF_SANDBOX_RUN dir=" + runDir);
        }

        private void FixedUpdate() { fixedThisFrame++; }

        private void Update()
        {
            // Monotonic inter-frame wall time; the first sample is invalid (-1)
            // because no previous frame edge exists.
            var now = Time.realtimeSinceStartupAsDouble;
            var ms = lastRealtime < 0d ? -1f : (float)((now - lastRealtime) * 1000d);
            lastRealtime = now;

            totalFrames++;
            if (ms >= 0f)
            {
                wallSumMs += ms;
                if (ms > maxMs) maxMs = ms;
                if (ms > 100f) over100++;
                if (ms > 50f) over50++;
                if (ms > 33.33f) over33++;
                var bin = ms >= BinMs * (BinCount - 1) ? BinCount - 1 : (int)(ms / BinMs);
                bins[bin]++;
                overlayRing[overlayIndex] = ms;
                overlayIndex = (overlayIndex + 1) % OverlayWindow;
                if (overlayCount < OverlayWindow) overlayCount++;
            }

            // Cheap state reads every frame; strings refresh only on transition.
            // Expensive finds live in the rare context block below.
            if (flow == null) flow = FrontendFlowController.Active;
            var route = flow != null ? flow.Route : (FrontendRoute)(-1);
            if (route != lastRoute)
            {
                lastRoute = route;
                routeText = flow != null ? RouteText(route) : "none";
            }
            var pres = session != null ? session.PresentationState : ArenaPresentationState.Playing;
            if (pres != lastPres)
            {
                lastPres = pres;
                presText = pres.ToString();
            }

            // Expensive context stays rare.
            if (Time.unscaledTime >= contextAt)
            {
                contextAt = Time.unscaledTime + ContextSeconds;
                sceneName = SceneManager.GetActiveScene().name;
                if (session == null) session = FindFirstObjectByType<PolarityArenaSession>();
                if (session != null) apertureDiameter = session.VisibleOpeningDiameter;
            }

            if (!ioFailed)
            {
                // Value and occurrence count come from the same buffered
                // sample (SumAllSamplesInFrame: Value = ns summed over the
                // frame, Count = marker occurrences that frame).
                var supMs = RecorderMsAndCount(support, out var supN);
                var geoMs = RecorderMsAndCount(geometryUpdate, out var geoN);
                var phyMs = RecorderMsAndCount(physics, out var phyN);
                pending.Append(Time.frameCount).Append(',')
                    .Append(ms.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                    .Append(RecorderMs(mainThread)).Append(',')
                    .Append(RecorderKb(gcAllocated)).Append(',')
                    .Append(RecorderMs(lifecycle)).Append(',')
                    .Append(RecorderMs(sourceAssign)).Append(',')
                    .Append(fixedThisFrame).Append(',')
                    .Append(Application.isFocused ? '1' : '0').Append(',')
                    .Append(routeText).Append(',')
                    .Append(presText).Append(',')
                    .Append(session != null && session.GameplaySimulationActive ? '1' : '0').Append(',')
                    .Append(sceneName).Append(',')
                    .Append(apertureDiameter.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                    .Append(supMs).Append(',')
                    .Append(supN).Append(',')
                    .Append(geoMs).Append(',')
                    .Append(geoN).Append(',')
                    .Append(RecorderMs(renderCulling)).Append(',')
                    .Append(RecorderMs(cargo)).Append(',')
                    .Append(RecorderMs(foodSearch)).Append(',')
                    .Append(phyMs).Append(',')
                    .Append(phyN).Append('\n');
            }
            fixedThisFrame = 0;

            // Hard bound on buffered output regardless of cadence.
            if (pending.Length > 262144) FlushPending();

            if (Time.unscaledTime >= flushAt)
            {
                flushAt = Time.unscaledTime + FlushSeconds;
                FlushPending();
            }
            if (Time.unscaledTime >= summaryAt)
            {
                summaryAt = Time.unscaledTime + SummarySeconds;
                WriteSummary();
            }
            if (Time.unscaledTime >= overlayAt)
            {
                overlayAt = Time.unscaledTime + OverlayRefreshSeconds;
                RefreshOverlay();
            }
        }

        private static string RouteText(FrontendRoute route)
        {
            switch (route)
            {
                case FrontendRoute.Match: return "Match";
                case FrontendRoute.Home: return "Home";
                case FrontendRoute.PreparingMatch: return "Preparing";
                case FrontendRoute.ExitConfirmation: return "ExitConfirm";
                case FrontendRoute.PausedMatch: return "PausedMatch";
                default: return route.ToString();
            }
        }

        private void RefreshOverlay()
        {
            var windowMs = 0f;
            for (var i = 0; i < overlayCount; i++) windowMs += overlayRing[i];
            var avgMs = overlayCount > 0 ? windowMs / overlayCount : 0f;
            overlayLine1 = (avgMs > 0f ? 1000f / avgMs : 0f).ToString("F1", CultureInfo.InvariantCulture) +
                           " FPS  " + avgMs.ToString("F1", CultureInfo.InvariantCulture) + " ms";
            overlayLine2 = "p95~ " + Percentile(0.95f).ToString("F1", CultureInfo.InvariantCulture) +
                           "  >50ms " + over50 + "  f" + totalFrames;
        }

        // Histogram percentile: resolution 0.5 ms, capped at 200 ms; frames above
        // 200 ms land in the overflow bin and report as >=200.
        private float Percentile(float p)
        {
            if (totalFrames <= 1) return 0f;
            var target = (long)Math.Ceiling((totalFrames - 1) * p);
            long cumulative = 0;
            for (var i = 0; i < BinCount; i++)
            {
                cumulative += bins[i];
                if (cumulative >= target)
                    return i == BinCount - 1 ? BinMs * (BinCount - 1) : (i + 0.5f) * BinMs;
            }
            return BinMs * (BinCount - 1);
        }

        private void OnGUI()
        {
            if (overlayStyle == null)
            {
                overlayStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 24,
                    normal = { textColor = Color.white }
                };
                overlayStyle2 = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 13,
                    normal = { textColor = Color.white }
                };
            }
            // Left side below the mode badge/timer (which occupy y<=130);
            // clamped for very small windows.
            var panelY = Mathf.Min(160f, Mathf.Max(0f, Screen.height - 88f));
            GUI.Box(new Rect(8f, panelY, 220f, 80f), GUIContent.none);
            GUI.Label(new Rect(14f, panelY + 4f, 210f, 34f), overlayLine1, overlayStyle);
            GUI.Label(new Rect(14f, panelY + 40f, 210f, 24f), overlayLine2, overlayStyle2);
        }

        private void WriteMeta()
        {
            if (ioFailed) return;
            try
            {
                var meta =
                    "{\n  \"schema\":\"pb-perf-sandbox-v3\",\n  \"runDir\":\"" + Json(runDir) + "\",\n" +
                    "  \"columnsExtra\":\"appended after apertureM: supportMs,supportN,geoUpdateMs,geoUpdateN,cullMs,cargoMs,foodSearchMs,physicsMs,physicsN; -1 = marker unavailable/no sample; N = marker occurrences in the sampled frame\",\n" +
                    "  \"physicsMarker\":\"" + Json(physicsMarkerName) + "\",\n" +
                    "  \"physicsMarkerUnit\":\"" + Json(physicsMarkerUnit) + "\",\n" +
                    "  \"utc\":\"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",\n" +
                    "  \"unity\":\"" + Application.unityVersion + "\",\n" +
                    "  \"buildGuid\":\"" + Application.buildGUID + "\",\n" +
                    "  \"platform\":\"" + Application.platform + "\",\n" +
                    "  \"device\":\"" + Json(SystemInfo.deviceModel) + "\",\n" +
                    "  \"cpu\":\"" + Json(SystemInfo.processorType) + "\",\n" +
                    "  \"memoryMb\":" + SystemInfo.systemMemorySize + ",\n" +
                    "  \"resolution\":\"" + Screen.width + "x" + Screen.height + "\",\n" +
                    "  \"targetFrameRate\":" + Application.targetFrameRate + ",\n" +
                    "  \"vSync\":" + QualitySettings.vSyncCount + ",\n" +
                    "  \"development\":" + (UnityEngine.Debug.isDebugBuild ? "true" : "false") + ",\n" +
                    "  \"wallMsClock\":\"Time.realtimeSinceStartupAsDouble delta; first row -1\",\n" +
                    "  \"recorderAlignment\":\"recorder columns = last completed buffered sample, may lag the current row by one frame; ms+N pairs come from one GetSample call\",\n" +
                    "  \"percentileBins\":\"0.5ms resolution, 0..200ms, overflow bin reported as 200\"\n}\n";
                File.WriteAllText(Path.Combine(runDir, "meta.json"), meta);
            }
            catch (Exception exception)
            {
                ioFailed = true;
                UnityEngine.Debug.LogWarning("PB sandbox meta failed: " + exception.GetType().Name);
            }
        }

        private void WriteSummary()
        {
            if (ioFailed) return;
            try
            {
                var json =
                    "{\n  \"frames\":" + totalFrames + ",\n  \"validTimedFrames\":" + (totalFrames - 1) + ",\n" +
                    "  \"meanMs\":" + F(totalFrames > 1 ? wallSumMs / (totalFrames - 1) : 0d) + ",\n" +
                    "  \"p50MsApprox\":" + F(Percentile(0.50f)) + ",\n" +
                    "  \"p95MsApprox\":" + F(Percentile(0.95f)) + ",\n" +
                    "  \"p99MsApprox\":" + F(Percentile(0.99f)) + ",\n" +
                    "  \"percentileNote\":\"0.5ms bins, 200ms cap\",\n" +
                    "  \"maxMs\":" + F(maxMs) + ",\n" +
                    "  \"over33ms\":" + over33 + ",\n  \"over50ms\":" + over50 + ",\n" +
                    "  \"over100ms\":" + over100 + ",\n" +
                    "  \"recorders\":{\"mainThread\":" + (mainThread.Valid ? "true" : "false") +
                    ",\"gcAllocated\":" + (gcAllocated.Valid ? "true" : "false") +
                    ",\"lifecycle\":" + (lifecycle.Valid ? "true" : "false") +
                    ",\"sourceAssign\":" + (sourceAssign.Valid ? "true" : "false") +
                    ",\"support\":" + (support.Valid ? "true" : "false") +
                    ",\"geometryUpdate\":" + (geometryUpdate.Valid ? "true" : "false") +
                    ",\"renderCulling\":" + (renderCulling.Valid ? "true" : "false") +
                    ",\"cargo\":" + (cargo.Valid ? "true" : "false") +
                    ",\"foodSearch\":" + (foodSearch.Valid ? "true" : "false") +
                    ",\"physics\":" + (physics.Valid ? "true" : "false") + "},\n" +
                    "  \"utc\":\"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\"\n}\n";
                File.WriteAllText(Path.Combine(runDir, "summary.json"), json);
            }
            catch (Exception exception)
            {
                ioFailed = true;
                UnityEngine.Debug.LogWarning("PB sandbox summary failed: " + exception.GetType().Name);
            }
        }

        private void FlushPending()
        {
            if (ioFailed || writer == null || pending.Length == 0) return;
            try
            {
                writer.Write(pending);
                pending.Clear();
                writer.Flush();
            }
            catch (Exception exception)
            {
                ioFailed = true;
                UnityEngine.Debug.LogWarning("PB sandbox write failed: " + exception.GetType().Name);
            }
        }

        private void OnApplicationPause(bool paused) { if (paused) FlushPending(); }

        private void OnApplicationQuit()
        {
            FlushPending();
            WriteSummary();
            try { writer?.Dispose(); } catch { }
        }

        private void OnDestroy()
        {
            mainThread.Dispose();
            gcAllocated.Dispose();
            lifecycle.Dispose();
            sourceAssign.Dispose();
            support.Dispose();
            geometryUpdate.Dispose();
            renderCulling.Dispose();
            cargo.Dispose();
            foodSearch.Dispose();
            physics.Dispose();
        }

        private static ProfilerRecorder StartRecorder(ProfilerCategory category, string name)
        {
            try
            {
                // Capacity 1 without WrapAroundWhenCapacityReached freezes at
                // the first buffered value; 60 keeps ~1 s of per-frame sums
                // rolling so LastValue tracks the newest completed frame.
                return ProfilerRecorder.StartNew(category, name, 60,
                    ProfilerRecorderOptions.StartImmediately |
                    ProfilerRecorderOptions.SumAllSamplesInFrame |
                    ProfilerRecorderOptions.WrapAroundWhenCapacityReached);
            }
            catch { return default; }
        }

        // The physics marker name differs across engine versions, so pick the
        // first available recorder handle in the Physics category rather than
        // guessing an unsupported name (which would read as a fake 0).
        private ProfilerRecorder StartPhysicsRecorder()
        {
            try
            {
                var handles = new List<Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle>(64);
                Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetAvailable(handles);
                foreach (var handle in handles)
                {
                    var desc = Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetDescription(handle);
                    if (desc.Category.Name != "Physics") continue;
                    var name = desc.Name;
                    if (name != "Physics.Simulate" && name != "Physics.Processing" &&
                        name != "Physics.FetchResults") continue;
                    var recorder = new ProfilerRecorder(handle, 60,
                        ProfilerRecorderOptions.StartImmediately |
                        ProfilerRecorderOptions.SumAllSamplesInFrame |
                        ProfilerRecorderOptions.WrapAroundWhenCapacityReached);
                    if (!recorder.Valid) { recorder.Dispose(); continue; }
                    if (!recorder.IsRunning) recorder.Start();
                    physicsMarkerName = name;
                    physicsMarkerUnit = desc.UnitType.ToString();
                    return recorder;
                }
            }
            catch { }
            return default;
        }

        private static string RecorderMs(ProfilerRecorder recorder)
        {
            return recorder.Valid && recorder.Count > 0
                ? (recorder.LastValue * 0.000001d).ToString("F3", CultureInfo.InvariantCulture)
                : "-1";
        }

        // ms and occurrence count from the SAME most recent buffered sample so
        // the two columns can never desynchronize on a frame boundary.
        private static string RecorderMsAndCount(ProfilerRecorder recorder, out string occurrences)
        {
            if (recorder.Valid && recorder.Count > 0)
            {
                var sample = recorder.GetSample(recorder.Count - 1);
                occurrences = sample.Count.ToString(CultureInfo.InvariantCulture);
                return (sample.Value * 0.000001d).ToString("F3", CultureInfo.InvariantCulture);
            }
            occurrences = "-1";
            return "-1";
        }

        private static string RecorderKb(ProfilerRecorder recorder)
        {
            return recorder.Valid && recorder.Count > 0
                ? (recorder.LastValue / 1024d).ToString("F1", CultureInfo.InvariantCulture)
                : "-1";
        }

        private static string F(double value) => value.ToString("F3", CultureInfo.InvariantCulture);

        private static string Json(string value)
        {
            return value == null ? "" : value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
#endif
