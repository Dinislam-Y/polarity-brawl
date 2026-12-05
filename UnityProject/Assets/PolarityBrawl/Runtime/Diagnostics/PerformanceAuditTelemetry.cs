using System;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Opt-in production-player telemetry for bounded release audits. The component is not created unless the
    /// exact pb_audit=performance URL query is present (or --pb-performance-audit is passed to a native player),
    /// so normal sessions pay only a few cheap null checks at each instrumented gameplay fixed update.
    /// </summary>
    public sealed class PerformanceAuditTelemetry : MonoBehaviour
    {
        private const string AuditQueryKey = "pb_audit";
        private const string AuditQueryValue = "performance";
        private const float WarmupSeconds = 5f;
        private const float MeasurementSeconds = 30f;
        private const float LongFrameMilliseconds = 33.333334f;
        private const float SevereFrameMilliseconds = 50f;
        private const int MaximumFrameSamples = 8192;

        private static PerformanceAuditTelemetry instance;
        private static readonly double TimestampToMilliseconds = 1000d / Stopwatch.Frequency;

        private readonly float[] frameMilliseconds = new float[MaximumFrameSamples];
        private PolarityArenaSession session;
        private ProfilerRecorder mainThreadRecorder;
        private ProfilerRecorder gcAllocatedRecorder;
        private ProfilerRecorder drawCallsRecorder;
        private ProfilerRecorder batchesRecorder;
        private ProfilerRecorder setPassRecorder;
        private ProfilerRecorder trianglesRecorder;
        private SampleAccumulator mainThreadMilliseconds;
        private SampleAccumulator gcAllocatedBytes;
        private SampleAccumulator drawCalls;
        private SampleAccumulator batches;
        private SampleAccumulator setPassCalls;
        private SampleAccumulator triangles;
        private SampleAccumulator fixedUpdateMilliseconds;
        private SampleAccumulator lifecycleMilliseconds;
        private SampleAccumulator lifecycleCandidates;
        private SampleAccumulator lifecycleBoundsQueries;
        private SampleAccumulator lifecycleFitQueries;
        private SampleAccumulator lifecycleOverlaps;
        private SampleAccumulator awakeBodies;
        private SampleAccumulator sleepingBodies;
        private float phaseElapsed;
        private float memorySampleElapsed;
        private float frameTotalMilliseconds;
        private float maximumFrameMilliseconds;
        private long peakMonoUsedBytes;
        private long peakMonoHeapBytes;
        private long peakTotalAllocatedBytes;
        private long peakTotalReservedBytes;
        private int frameSampleCount;
        private int longFrameCount;
        private int severeFrameCount;
        private int windowIndex;
        private bool measuring;
        private Snapshot startSnapshot;

        public static bool IsActive => instance != null && instance.measuring;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateWhenRequested()
        {
            if (instance != null || !AuditWasRequested()) return;
            var host = new GameObject("PB Performance Audit Telemetry");
            DontDestroyOnLoad(host);
            instance = host.AddComponent<PerformanceAuditTelemetry>();
        }

        internal static long Timestamp()
        {
            return IsActive ? Stopwatch.GetTimestamp() : 0L;
        }

        internal static void RecordFixedUpdate(
            long fixedUpdateStarted,
            long lifecycleStarted,
            long lifecycleFinished,
            int candidateCount,
            int boundsQueryCount,
            int fitQueryCount,
            int overlapCount)
        {
            if (!IsActive) return;
            var fixedUpdateFinished = Stopwatch.GetTimestamp();
            instance.fixedUpdateMilliseconds.Add(
                (fixedUpdateFinished - fixedUpdateStarted) * TimestampToMilliseconds);
            instance.lifecycleMilliseconds.Add(
                (lifecycleFinished - lifecycleStarted) * TimestampToMilliseconds);
            instance.lifecycleCandidates.Add(candidateCount);
            instance.lifecycleBoundsQueries.Add(boundsQueryCount);
            instance.lifecycleFitQueries.Add(fitQueryCount);
            instance.lifecycleOverlaps.Add(overlapCount);
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            mainThreadRecorder = StartRecorder(ProfilerCategory.Internal, "Main Thread", 1);
            gcAllocatedRecorder = StartRecorder(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
            drawCallsRecorder = StartRecorder(ProfilerCategory.Render, "Draw Calls Count", 1);
            batchesRecorder = StartRecorder(ProfilerCategory.Render, "Batches Count", 1);
            setPassRecorder = StartRecorder(ProfilerCategory.Render, "SetPass Calls Count", 1);
            trianglesRecorder = StartRecorder(ProfilerCategory.Render, "Triangles Count", 1);
            Debug.Log("PB_PERFORMANCE_AUDIT_ARMED " +
                      $"warmupSeconds={WarmupSeconds:R} measurementSeconds={MeasurementSeconds:R}");
        }

        private void Update()
        {
            if (session == null)
            {
                session = FindFirstObjectByType<PolarityArenaSession>();
                if (session == null) return;
            }

            phaseElapsed += Time.unscaledDeltaTime;
            if (!measuring)
            {
                if (phaseElapsed < WarmupSeconds) return;
                BeginMeasurementWindow();
                return;
            }

            RecordFrame();
            memorySampleElapsed += Time.unscaledDeltaTime;
            if (memorySampleElapsed >= 1f)
            {
                memorySampleElapsed -= 1f;
                RecordRuntimeState();
            }

            if (phaseElapsed >= MeasurementSeconds) CompleteMeasurementWindow();
        }

        private void BeginMeasurementWindow()
        {
            windowIndex++;
            measuring = true;
            phaseElapsed = 0f;
            memorySampleElapsed = 0f;
            frameTotalMilliseconds = 0f;
            maximumFrameMilliseconds = 0f;
            frameSampleCount = 0;
            longFrameCount = 0;
            severeFrameCount = 0;
            peakMonoUsedBytes = 0L;
            peakMonoHeapBytes = 0L;
            peakTotalAllocatedBytes = 0L;
            peakTotalReservedBytes = 0L;
            ResetAccumulators();
            startSnapshot = CaptureSnapshot();
            RecordMemoryPeaks(startSnapshot);
            Debug.Log($"PB_PERFORMANCE_AUDIT_BEGIN window={windowIndex}");
        }

        private void RecordFrame()
        {
            var frameMs = Time.unscaledDeltaTime * 1000f;
            if (frameSampleCount < frameMilliseconds.Length)
                frameMilliseconds[frameSampleCount] = frameMs;
            frameSampleCount++;
            frameTotalMilliseconds += frameMs;
            maximumFrameMilliseconds = Mathf.Max(maximumFrameMilliseconds, frameMs);
            if (frameMs > LongFrameMilliseconds) longFrameCount++;
            if (frameMs > SevereFrameMilliseconds) severeFrameCount++;

            AddRecorderSample(mainThreadRecorder, ref mainThreadMilliseconds, 0.000001d);
            AddRecorderSample(gcAllocatedRecorder, ref gcAllocatedBytes, 1d);
            AddRecorderSample(drawCallsRecorder, ref drawCalls, 1d);
            AddRecorderSample(batchesRecorder, ref batches, 1d);
            AddRecorderSample(setPassRecorder, ref setPassCalls, 1d);
            AddRecorderSample(trianglesRecorder, ref triangles, 1d);
        }

        private void RecordRuntimeState()
        {
            var snapshot = CaptureSnapshot(false);
            RecordMemoryPeaks(snapshot);
            awakeBodies.Add(snapshot.awakeBodies);
            sleepingBodies.Add(snapshot.sleepingBodies);
        }

        private void CompleteMeasurementWindow()
        {
            measuring = false;
            var endSnapshot = CaptureSnapshot();
            RecordMemoryPeaks(endSnapshot);
            var storedFrameCount = Mathf.Min(frameSampleCount, frameMilliseconds.Length);
            var orderedFrames = new float[storedFrameCount];
            Array.Copy(frameMilliseconds, orderedFrames, storedFrameCount);
            Array.Sort(orderedFrames);
            var receipt = new Receipt
            {
                schema = "pb-performance-audit-v1",
                window = windowIndex,
                unityVersion = Application.unityVersion,
                buildGuid = Application.buildGUID,
                platform = Application.platform.ToString(),
                graphicsDevice = SystemInfo.graphicsDeviceName,
                operatingSystem = SystemInfo.operatingSystem,
                processor = SystemInfo.processorType,
                systemMemoryMb = SystemInfo.systemMemorySize,
                screenWidth = Screen.width,
                screenHeight = Screen.height,
                targetFrameRate = Application.targetFrameRate,
                vSyncCount = QualitySettings.vSyncCount,
                qualityLevel = QualitySettings.GetQualityLevel(),
                fixedDeltaTimeMilliseconds = Time.fixedDeltaTime * 1000f,
                warmupSeconds = WarmupSeconds,
                measurementSeconds = phaseElapsed,
                frames = frameSampleCount,
                medianFrameMilliseconds = Percentile(orderedFrames, 0.50f),
                p95FrameMilliseconds = Percentile(orderedFrames, 0.95f),
                p99FrameMilliseconds = Percentile(orderedFrames, 0.99f),
                meanFrameMilliseconds = frameSampleCount > 0 ? frameTotalMilliseconds / frameSampleCount : 0f,
                maximumFrameMilliseconds = maximumFrameMilliseconds,
                longFramesOver33Ms = longFrameCount,
                severeFramesOver50Ms = severeFrameCount,
                mainThreadMilliseconds = Report(mainThreadRecorder, mainThreadMilliseconds),
                gcAllocatedBytesPerFrame = Report(gcAllocatedRecorder, gcAllocatedBytes),
                drawCalls = Report(drawCallsRecorder, drawCalls),
                batches = Report(batchesRecorder, batches),
                setPassCalls = Report(setPassRecorder, setPassCalls),
                triangles = Report(trianglesRecorder, triangles),
                fixedUpdateMilliseconds = Report(true, fixedUpdateMilliseconds),
                lifecycleMilliseconds = Report(true, lifecycleMilliseconds),
                lifecycleCandidates = Report(true, lifecycleCandidates),
                lifecycleBoundsQueries = Report(true, lifecycleBoundsQueries),
                lifecycleFitQueries = Report(true, lifecycleFitQueries),
                lifecycleOverlaps = Report(true, lifecycleOverlaps),
                awakeBodies = Report(true, awakeBodies),
                sleepingBodies = Report(true, sleepingBodies),
                materialOptimization = session.MaterialOptimization,
                start = startSnapshot,
                end = endSnapshot,
                peakMonoUsedBytes = peakMonoUsedBytes,
                peakMonoHeapBytes = peakMonoHeapBytes,
                peakTotalAllocatedBytes = peakTotalAllocatedBytes,
                peakTotalReservedBytes = peakTotalReservedBytes,
                monoUsedGrowthBytes = endSnapshot.monoUsedBytes - startSnapshot.monoUsedBytes,
                monoHeapGrowthBytes = endSnapshot.monoHeapBytes - startSnapshot.monoHeapBytes,
                totalAllocatedGrowthBytes = endSnapshot.totalAllocatedBytes - startSnapshot.totalAllocatedBytes,
                gameObjectGrowth = endSnapshot.gameObjects - startSnapshot.gameObjects,
                componentGrowth = endSnapshot.components - startSnapshot.components,
                audioSourceGrowth = endSnapshot.audioSources - startSnapshot.audioSources,
                generation0Collections = endSnapshot.generation0Collections - startSnapshot.generation0Collections,
                generation1Collections = endSnapshot.generation1Collections - startSnapshot.generation1Collections,
                generation2Collections = endSnapshot.generation2Collections - startSnapshot.generation2Collections,
                frameSamplesTruncated = frameSampleCount > frameMilliseconds.Length
            };
            Debug.Log("PB_PERFORMANCE_AUDIT " + JsonUtility.ToJson(receipt));
            phaseElapsed = 0f;
        }

        private Snapshot CaptureSnapshot(bool includeObjectInventory = true)
        {
            session.CapturePerformanceState(
                out var activeBodyCount,
                out var awakeBodyCount,
                out var sleepingBodyCount,
                out var kinematicBodyCount,
                out var groundedBodyCount,
                out var rimBodyCount,
                out var fallingBodyCount,
                out var committedBodyCount,
                out var pooledBodyCount,
                out var renderCulledBodyCount,
                out var groundedOptimizedPhysicsCount,
                out var activeHighFidelityPhysicsCount,
                out var unexpectedPhysicsPolicyCount);
            return new Snapshot
            {
                realtimeSeconds = Time.realtimeSinceStartup,
                monoUsedBytes = Profiler.GetMonoUsedSizeLong(),
                monoHeapBytes = Profiler.GetMonoHeapSizeLong(),
                totalAllocatedBytes = Profiler.GetTotalAllocatedMemoryLong(),
                totalReservedBytes = Profiler.GetTotalReservedMemoryLong(),
                managedTotalMemoryBytes = GC.GetTotalMemory(false),
                generation0Collections = GC.CollectionCount(0),
                generation1Collections = GC.CollectionCount(1),
                generation2Collections = GC.CollectionCount(2),
                gameObjects = includeObjectInventory
                    ? FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length
                    : -1,
                components = includeObjectInventory
                    ? FindObjectsByType<Component>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length
                    : -1,
                audioSources = includeObjectInventory
                    ? FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length
                    : -1,
                activeBodies = activeBodyCount,
                awakeBodies = awakeBodyCount,
                sleepingBodies = sleepingBodyCount,
                kinematicBodies = kinematicBodyCount,
                groundedBodies = groundedBodyCount,
                rimContactBodies = rimBodyCount,
                fallingBodies = fallingBodyCount,
                committedBodies = committedBodyCount,
                pooledBodies = pooledBodyCount,
                renderCulledBodies = renderCulledBodyCount,
                groundedOptimizedPhysicsBodies = groundedOptimizedPhysicsCount,
                activeHighFidelityPhysicsBodies = activeHighFidelityPhysicsCount,
                unexpectedPhysicsPolicyBodies = unexpectedPhysicsPolicyCount,
                snapshotSubscribers = session.SnapshotSubscriberCount,
                scoreSubscribers = session.ScoreSubscriberCount,
                scoreEvents = session.ScoreEventCount,
                scoreHalfUnits = session.Snapshot.scoreHalfUnits
            };
        }

        private void RecordMemoryPeaks(Snapshot snapshot)
        {
            peakMonoUsedBytes = Math.Max(peakMonoUsedBytes, snapshot.monoUsedBytes);
            peakMonoHeapBytes = Math.Max(peakMonoHeapBytes, snapshot.monoHeapBytes);
            peakTotalAllocatedBytes = Math.Max(peakTotalAllocatedBytes, snapshot.totalAllocatedBytes);
            peakTotalReservedBytes = Math.Max(peakTotalReservedBytes, snapshot.totalReservedBytes);
        }

        private void ResetAccumulators()
        {
            mainThreadMilliseconds = default;
            gcAllocatedBytes = default;
            drawCalls = default;
            batches = default;
            setPassCalls = default;
            triangles = default;
            fixedUpdateMilliseconds = default;
            lifecycleMilliseconds = default;
            lifecycleCandidates = default;
            lifecycleBoundsQueries = default;
            lifecycleFitQueries = default;
            lifecycleOverlaps = default;
            awakeBodies = default;
            sleepingBodies = default;
        }

        private void OnDestroy()
        {
            mainThreadRecorder.Dispose();
            gcAllocatedRecorder.Dispose();
            drawCallsRecorder.Dispose();
            batchesRecorder.Dispose();
            setPassRecorder.Dispose();
            trianglesRecorder.Dispose();
            if (instance == this) instance = null;
        }

        private static ProfilerRecorder StartRecorder(ProfilerCategory category, string name, int capacity)
        {
            try
            {
                return ProfilerRecorder.StartNew(category, name, capacity);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"PB performance counter unavailable: {name} ({exception.GetType().Name})");
                return default;
            }
        }

        private static void AddRecorderSample(
            ProfilerRecorder recorder,
            ref SampleAccumulator accumulator,
            double scale)
        {
            if (!recorder.Valid || recorder.Count == 0) return;
            accumulator.Add(recorder.LastValue * scale);
        }

        private static MetricReport Report(ProfilerRecorder recorder, SampleAccumulator accumulator)
        {
            return Report(recorder.Valid, accumulator);
        }

        private static MetricReport Report(bool available, SampleAccumulator accumulator)
        {
            return new MetricReport
            {
                available = available && accumulator.count > 0,
                samples = accumulator.count,
                mean = accumulator.count > 0 ? accumulator.sum / accumulator.count : 0d,
                maximum = accumulator.maximum
            };
        }

        private static float Percentile(float[] ordered, float percentile)
        {
            if (ordered.Length == 0) return 0f;
            var index = Mathf.Clamp(Mathf.CeilToInt(ordered.Length * percentile) - 1, 0, ordered.Length - 1);
            return ordered[index];
        }

        private static bool AuditWasRequested()
        {
            if (HasExactQuery(Application.absoluteURL, AuditQueryKey, AuditQueryValue)) return true;
            var arguments = Environment.GetCommandLineArgs();
            for (var i = 0; i < arguments.Length; i++)
                if (string.Equals(arguments[i], "--pb-performance-audit", StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool HasExactQuery(string url, string key, string value)
        {
            if (string.IsNullOrEmpty(url)) return false;
            var queryStart = url.IndexOf('?');
            if (queryStart < 0 || queryStart == url.Length - 1) return false;
            var fragmentStart = url.IndexOf('#', queryStart + 1);
            var queryEnd = fragmentStart >= 0 ? fragmentStart : url.Length;
            var cursor = queryStart + 1;
            while (cursor < queryEnd)
            {
                var separator = url.IndexOf('&', cursor);
                if (separator < 0 || separator > queryEnd) separator = queryEnd;
                var equals = url.IndexOf('=', cursor, separator - cursor);
                if (equals > cursor &&
                    string.Equals(Uri.UnescapeDataString(url.Substring(cursor, equals - cursor)), key,
                        StringComparison.Ordinal) &&
                    string.Equals(Uri.UnescapeDataString(url.Substring(equals + 1, separator - equals - 1)), value,
                        StringComparison.Ordinal))
                    return true;
                cursor = separator + 1;
            }
            return false;
        }

        private struct SampleAccumulator
        {
            public double sum;
            public double maximum;
            public int count;

            public void Add(double value)
            {
                sum += value;
                maximum = Math.Max(maximum, value);
                count++;
            }
        }

        [Serializable]
        private sealed class Receipt
        {
            public string schema;
            public int window;
            public string unityVersion;
            public string buildGuid;
            public string platform;
            public string graphicsDevice;
            public string operatingSystem;
            public string processor;
            public int systemMemoryMb;
            public int screenWidth;
            public int screenHeight;
            public int targetFrameRate;
            public int vSyncCount;
            public int qualityLevel;
            public float fixedDeltaTimeMilliseconds;
            public float warmupSeconds;
            public float measurementSeconds;
            public int frames;
            public float medianFrameMilliseconds;
            public float p95FrameMilliseconds;
            public float p99FrameMilliseconds;
            public float meanFrameMilliseconds;
            public float maximumFrameMilliseconds;
            public int longFramesOver33Ms;
            public int severeFramesOver50Ms;
            public MetricReport mainThreadMilliseconds;
            public MetricReport gcAllocatedBytesPerFrame;
            public MetricReport drawCalls;
            public MetricReport batches;
            public MetricReport setPassCalls;
            public MetricReport triangles;
            public MetricReport fixedUpdateMilliseconds;
            public MetricReport lifecycleMilliseconds;
            public MetricReport lifecycleCandidates;
            public MetricReport lifecycleBoundsQueries;
            public MetricReport lifecycleFitQueries;
            public MetricReport lifecycleOverlaps;
            public MetricReport awakeBodies;
            public MetricReport sleepingBodies;
            public RuntimeMaterialCanonicalizer.Result materialOptimization;
            public Snapshot start;
            public Snapshot end;
            public long peakMonoUsedBytes;
            public long peakMonoHeapBytes;
            public long peakTotalAllocatedBytes;
            public long peakTotalReservedBytes;
            public long monoUsedGrowthBytes;
            public long monoHeapGrowthBytes;
            public long totalAllocatedGrowthBytes;
            public int gameObjectGrowth;
            public int componentGrowth;
            public int audioSourceGrowth;
            public int generation0Collections;
            public int generation1Collections;
            public int generation2Collections;
            public bool frameSamplesTruncated;
        }

        [Serializable]
        private struct MetricReport
        {
            public bool available;
            public int samples;
            public double mean;
            public double maximum;
        }

        [Serializable]
        private struct Snapshot
        {
            public float realtimeSeconds;
            public long monoUsedBytes;
            public long monoHeapBytes;
            public long totalAllocatedBytes;
            public long totalReservedBytes;
            public long managedTotalMemoryBytes;
            public int generation0Collections;
            public int generation1Collections;
            public int generation2Collections;
            public int gameObjects;
            public int components;
            public int audioSources;
            public int activeBodies;
            public int awakeBodies;
            public int sleepingBodies;
            public int kinematicBodies;
            public int groundedBodies;
            public int rimContactBodies;
            public int fallingBodies;
            public int committedBodies;
            public int pooledBodies;
            public int renderCulledBodies;
            public int groundedOptimizedPhysicsBodies;
            public int activeHighFidelityPhysicsBodies;
            public int unexpectedPhysicsPolicyBodies;
            public int snapshotSubscribers;
            public int scoreSubscribers;
            public int scoreEvents;
            public int scoreHalfUnits;
        }
    }
}
