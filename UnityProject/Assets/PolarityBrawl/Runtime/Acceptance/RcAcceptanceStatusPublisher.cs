using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace PolarityBrawl.Runtime.Acceptance
{
    [Serializable]
    public sealed class RcCaptureMetrics
    {
        public string sceneName;
        public int baselineRegisteredBodies;
        public int baselineActiveBodies;
        public int baselineContactSubscriptions;
        public string savedBodyId;
        public int savedBodyValueHalfUnits;
        public float savedBodyRequiredCaptureDiameter;
        public float movementSeconds;
        public float movementDisplacement;
        public bool movementFinite;
        public int observedSupportContacts;
        public int ignoredSupportContacts;
        public int retainedSupportContacts;
        public string[] lifecycleSequence = Array.Empty<string>();
        public float captureSeconds;
        public float poolSeconds;
        public int scoreEventsForBody;
        public int totalScoreEvents;
        public int scoreHalfUnits;
        public bool bodyPooled;
    }

    [Serializable]
    public sealed class RcGrowthMetrics
    {
        public int scoreBeforeAdditionalCommits;
        public int scoreAfterAdditionalCommits;
        public int additionalPhysicalCommits;
        public int uniqueCommittedBodyIds;
        public int duplicateScoreEvents;
        public int levelBefore;
        public int levelAfter;
        public int levelTransitionCount;
        public float tweenSeconds;
        public bool tweenCompleted;
        public float maximumDiameterDivergence01;
        public float targetDiameter;
        public float finalVisualDiameter;
        public float finalContactDiameter;
        public float finalCaptureDiameter;
        public int observedSupportContacts;
        public int ignoredSupportContacts;
    }

    [Serializable]
    public sealed class RcPresentationMetrics
    {
        public bool pauseStateObserved;
        public float pausedTimeScale;
        public bool pausedPanelActive;
        public bool resumeStateObserved;
        public float resumedTimeScale;
        public bool pausedPanelInactiveAfterResume;
        public bool pauseControlActiveAfterResume;
    }

    [Serializable]
    public sealed class RcRestartMetrics
    {
        public int scoreHalfUnits;
        public int level;
        public int registeredBodies;
        public int activeBodies;
        public int groundedBodies;
        public int pooledBodies;
        public int observedSupportContacts;
        public int ignoredSupportContacts;
        public int retainedSupportContacts;
        public int baselineContactSubscriptions;
        public int currentContactSubscriptions;
        public int baselineHudBindOperations;
        public int currentHudBindOperations;
        public int baselineHudListenerSlots;
        public int currentHudListenerSlots;
        public int baselineSnapshotSubscribers;
        public int currentSnapshotSubscribers;
        public int baselineScoreSubscribers;
        public int currentScoreSubscribers;
        public int baselineSceneObjects;
        public int currentSceneObjects;
        public int baselineSceneComponents;
        public int currentSceneComponents;
        public bool bodyInstanceOrderStable;
        public float maximumLinearSpeed;
        public float maximumAngularSpeed;
        public float contactCircleCenterError;
        public float contactCircleRadiusError;
        public float timeScale;
    }

    [Serializable]
    public sealed class RcClusterReplenishmentMetrics
    {
        public string clusterId;
        public int memberCount;
        public string scoringBodyId;
        public string setupAuthority;
        public int lifecycleFixturePools;
        public int physicalScoringCaptures;
        public int targetGenerations = 3;
        public int completedGenerations;
        public bool nMinusOneStayedLive;
        public float nMinusOneObservationSeconds;
        public float cooldownObservedSeconds;
        public float firstClearanceObservedSeconds;
        public bool nothingRevealedBeforeCooldown;
        public bool lateBlockerSuspended;
        public bool lateBlockerHidden;
        public bool lateBlockerGatedLaterStarts;
        public bool lateBlockerReverseObserved;
        public bool lateBlockerReverseMonotonic;
        public int lateBlockerReverseActiveFixedSteps;
        public bool lateBlockerDeactivatedAtZeroScale;
        public float lateBlockerHeldSeconds;
        public float retryClearanceObservedSeconds;
        public bool retryGenerationPreserved;
        public bool retryRestartedAtInitialScale;
        public bool retryTransitionObserved;
        public bool retryTransitionMonotonic;
        public int retryTransitionActiveFixedSteps;
        public string[] firstGenerationRevealOrder = Array.Empty<string>();
        public bool deterministicRevealOrder;
        public float minimumRevealCadenceSeconds;
        public int repeatedScoreEvents;
        public int scoreHalfUnits;
        public bool repeatedScoreOncePerGeneration;
        public int successfulScoreCommits;
        public int retainedScoreIdentityEntries;
        public bool ledgerBounded;
        public int baselineSceneObjects;
        public int currentSceneObjects;
        public int baselineSceneComponents;
        public int currentSceneComponents;
        public int baselineMaterialIdentities;
        public int currentMaterialIdentities;
        public int baselineSnapshotSubscribers;
        public int currentSnapshotSubscribers;
        public int baselineScoreSubscribers;
        public int currentScoreSubscribers;
        public int baselineContactSubscriptions;
        public int currentContactSubscriptions;
        public bool savedBodyInstancesStable;
        public bool resourcesBounded;
        public bool restartBaselineRestored;
        public int restartScoreHalfUnits;
        public int restartRetainedScoreIdentityEntries;
        public int restartSuccessfulScoreCommits;
        public int restartActiveBodies;
        public int restartGroundedBodies;
    }

    [Serializable]
    public sealed class RcStressProfileMetrics
    {
        public string profile;
        public int expectedSemanticBodies;
        public int activeSemanticBodies;
        public int activeDynamicBodies;
        public int finiteBodies;
        public int nanOrInfinityBodies;
        public string meshRendererScope = "active semantic body hierarchies";
        public int meshRenderers;
        public int meshRendererLimit;
        public int fixedStepsObserved;
        public bool passed;
    }

    [Serializable]
    public sealed class RcStressMetrics
    {
        public int acceptanceClonesCreated;
        public int cloneCreationPasses;
        public int deterministicCloneResets;
        public bool clonedFromSavedProjectOwnedTemplate;
        public string templateStableId;
        public RcStressProfileMetrics normal64 = new RcStressProfileMetrics();
        public RcStressProfileMetrics stress128 = new RcStressProfileMetrics();
    }

    [Serializable]
    public sealed class RcSoakMetrics
    {
        public float targetSeconds;
        public float elapsedSeconds;
        public int scheduledRestartCount = 10;
        public int completedRestartCount;
        public int dirtyStateApplications;
        public int restartInvariantFailures;
        public int exceptionCount;
        public int caughtStateMachineExceptionCount;
        public int errorCount;
        public int assertCount;
        public int nanOrInfinityCount;
        public bool performanceSampleCapacityExceeded;
        public int renderedFrameSamples;
        public int fixedBacklogP99;
        public int framesWithFixedBacklogAboveTwo;
        public float fixedBacklogAboveTwoRatio;
        public float medianRenderedFps;
        public bool fixedBacklogPass;
        public bool medianFpsPass;
        public string performanceVerdictAuthority;
        public bool browserPerformanceAuthoritative;
        public int baselineSceneObjects;
        public int currentSceneObjects;
        public int peakSceneObjects;
        public int baselineSceneComponents;
        public int currentSceneComponents;
        public int peakSceneComponents;
        public int baselineContactSubscriptions;
        public int currentContactSubscriptions;
        public int baselineHudBindOperations;
        public int currentHudBindOperations;
        public int baselineHudListenerSlots;
        public int currentHudListenerSlots;
        public int baselineSnapshotSubscribers;
        public int currentSnapshotSubscribers;
        public int baselineScoreSubscribers;
        public int currentScoreSubscribers;
        public int baselineSessionCoroutines;
        public int currentSessionCoroutines;
        public int baselineGrowthTweens;
        public int currentGrowthTweens;
        public int baselineScoreEvents;
        public int currentScoreEvents;
        public bool logObserverRemovedAtTerminal;
        public bool stressObjectsRemovedAtTerminal;
        public bool savedBodyOrderStable;
        public int terminalSavedActiveBodies;
        public int terminalSavedGroundedBodies;
    }

    [Serializable]
    public sealed class RcAcceptanceStatus
    {
        public string schema = RcAcceptanceStatusPublisher.Schema;
        public int schemaVersion = RcAcceptanceStatusPublisher.SchemaVersion;
        public string phase = "bootstrap";
        public string status = "BOOTSTRAP";
        public bool acceptanceEnabled = true;
        public float elapsedSeconds;
        public float configuredSoakSeconds;
        public string platform;
        public string device;
        public string userAgent;
        public string unityVersion;
        public string publishedUtc;
        public RcCaptureMetrics capture;
        public RcGrowthMetrics growth;
        public RcPresentationMetrics presentation;
        public RcRestartMetrics restart;
        public RcClusterReplenishmentMetrics clusterReplenishment;
        public RcStressMetrics stress;
        public RcSoakMetrics soak;
        public string[] phaseHistory = Array.Empty<string>();
        public string[] failures = Array.Empty<string>();
    }

    public readonly struct RcAcceptanceConfiguration
    {
        public const float DefaultSoakSeconds = 600f;

        public bool Enabled { get; }
        public float SoakSeconds { get; }

        public RcAcceptanceConfiguration(bool enabled, float soakSeconds)
        {
            Enabled = enabled;
            SoakSeconds = soakSeconds;
        }

        public static RcAcceptanceConfiguration Parse(string absoluteUrl)
        {
            var enabled = false;
            var soakSeconds = DefaultSoakSeconds;
            if (string.IsNullOrEmpty(absoluteUrl)) return new RcAcceptanceConfiguration(false, soakSeconds);
            var queryStart = absoluteUrl.IndexOf('?');
            if (queryStart < 0 || queryStart + 1 >= absoluteUrl.Length)
                return new RcAcceptanceConfiguration(false, soakSeconds);
            var queryEnd = absoluteUrl.IndexOf('#', queryStart + 1);
            var query = queryEnd < 0
                ? absoluteUrl.Substring(queryStart + 1)
                : absoluteUrl.Substring(queryStart + 1, queryEnd - queryStart - 1);
            foreach (var pair in query.Split('&'))
            {
                if (string.IsNullOrEmpty(pair)) continue;
                var separator = pair.IndexOf('=');
                var key = Decode(separator < 0 ? pair : pair.Substring(0, separator));
                var value = Decode(separator < 0 ? string.Empty : pair.Substring(separator + 1));
                if (string.Equals(key, "pbRcAcceptance", StringComparison.Ordinal))
                    enabled = string.Equals(value, "1", StringComparison.Ordinal);
                else if (string.Equals(key, "pbRcSoakSeconds", StringComparison.Ordinal) &&
                         float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
                         parsed > 0f && float.IsFinite(parsed))
                    soakSeconds = parsed;
            }
            return new RcAcceptanceConfiguration(enabled, soakSeconds);
        }

        private static string Decode(string value)
        {
            try
            {
                return Uri.UnescapeDataString(value.Replace("+", " "));
            }
            catch (UriFormatException)
            {
                return value;
            }
        }
    }

    public static class RcAcceptanceBootstrap
    {
        public const string RuntimeObjectName = "PB_RC_DevelopmentAcceptance";
        private static RcAcceptanceStatusPublisher activePublisher;

#if DEVELOPMENT_BUILD || UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartFromApplicationUrl()
        {
            TryStartForUrl(Application.absoluteURL);
        }
#endif

        public static RcAcceptanceStatusPublisher TryStartForUrl(string absoluteUrl)
        {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            var configuration = RcAcceptanceConfiguration.Parse(absoluteUrl);
            if (!configuration.Enabled) return null;
            if (activePublisher != null)
            {
                TryAttachCaptureHarness(activePublisher);
                return activePublisher;
            }
            var runtimeObject = new GameObject(RuntimeObjectName);
            activePublisher = runtimeObject.AddComponent<RcAcceptanceStatusPublisher>();
            activePublisher.Initialize(configuration);
            UnityEngine.Object.DontDestroyOnLoad(runtimeObject);
            TryAttachCaptureHarness(activePublisher);
            return activePublisher;
#else
            return null;
#endif
        }

#if DEVELOPMENT_BUILD || UNITY_EDITOR
        private static void TryAttachCaptureHarness(RcAcceptanceStatusPublisher publisher)
        {
            if (publisher == null || publisher.GetComponent<RcWebGlAcceptanceHarness>() != null) return;
            var bindings = UnityEngine.Object.FindFirstObjectByType<ArenaSceneBindings>();
            if (bindings == null) return;
            var harness = publisher.gameObject.AddComponent<RcWebGlAcceptanceHarness>();
            harness.Initialize(publisher, bindings);
        }
#endif
    }

    [DisallowMultipleComponent]
    public sealed class RcAcceptanceStatusPublisher : MonoBehaviour
    {
        public const string Schema = "polarity-brawl.rc-acceptance";
        public const int SchemaVersion = 2;

        private const float PublishIntervalSeconds = 1f;
        private float startedAt;
        private float nextPublishAt;
        private GUIStyle statusStyle;
        private readonly List<string> phaseHistory = new List<string>();

        public RcAcceptanceStatus CurrentStatus { get; private set; }
        public string LastPublishedJson { get; private set; }
        public string VisibleStatusText => CurrentStatus == null
            ? string.Empty
            : $"RC ACCEPTANCE · {CurrentStatus.status} · {CurrentStatus.elapsedSeconds:F1}s";

        public void Initialize(RcAcceptanceConfiguration configuration)
        {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if (!configuration.Enabled) throw new InvalidOperationException("Cannot initialize a disabled RC acceptance publisher.");
            startedAt = Time.realtimeSinceStartup;
            nextPublishAt = startedAt + PublishIntervalSeconds;
            CurrentStatus = new RcAcceptanceStatus
            {
                configuredSoakSeconds = configuration.SoakSeconds,
                platform = Application.platform.ToString(),
                device = string.IsNullOrWhiteSpace(SystemInfo.deviceModel) ? "unavailable-device" : SystemInfo.deviceModel,
                userAgent = RcAcceptanceWebGlBridge.GetUserAgent(),
                unityVersion = Application.unityVersion
            };
            RecordStatus(CurrentStatus.status);
            PublishNow();
#else
            enabled = false;
#endif
        }

#if DEVELOPMENT_BUILD || UNITY_EDITOR
        private void Update()
        {
            if (CurrentStatus == null || Time.realtimeSinceStartup < nextPublishAt) return;
            PublishNow();
            nextPublishAt = Time.realtimeSinceStartup + PublishIntervalSeconds;
        }

        public void PublishNow()
        {
            if (CurrentStatus == null) throw new InvalidOperationException("RC acceptance publisher has not been initialized.");
            CurrentStatus.elapsedSeconds = Mathf.Max(0f, Time.realtimeSinceStartup - startedAt);
            CurrentStatus.publishedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            EnsureFiniteNumbers(CurrentStatus, "status");
            LastPublishedJson = JsonUtility.ToJson(CurrentStatus);
            RcAcceptanceWebGlBridge.Publish(LastPublishedJson);
            Debug.Log("PB_RC_STATUS " + LastPublishedJson);
        }

        private static void EnsureFiniteNumbers(object value, string path)
        {
            if (value == null || value is string) return;
            if (value is float single)
            {
                if (!float.IsFinite(single))
                    throw new InvalidOperationException($"RC acceptance status contains a non-finite number at {path}: {single}.");
                return;
            }
            if (value is double doubleValue)
            {
                if (double.IsNaN(doubleValue) || double.IsInfinity(doubleValue))
                    throw new InvalidOperationException($"RC acceptance status contains a non-finite number at {path}: {doubleValue}.");
                return;
            }

            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum) return;
            if (value is Array array)
            {
                for (var index = 0; index < array.Length; index++)
                    EnsureFiniteNumbers(array.GetValue(index), $"{path}[{index}]");
                return;
            }

            var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
            for (var index = 0; index < fields.Length; index++)
            {
                var field = fields[index];
                EnsureFiniteNumbers(field.GetValue(value), path + "." + field.Name);
            }
        }

        public void PublishCaptureStatus(string status, RcCaptureMetrics metrics, string[] failures)
        {
            if (CurrentStatus == null) throw new InvalidOperationException("RC acceptance publisher has not been initialized.");
            CurrentStatus.phase = "capture";
            CurrentStatus.status = status;
            CurrentStatus.capture = metrics;
            CurrentStatus.failures = failures ?? Array.Empty<string>();
            RecordStatus(status);
            PublishNow();
        }

        public void PublishMechanicsStatus(
            string status,
            RcCaptureMetrics captureMetrics,
            RcGrowthMetrics growthMetrics,
            RcPresentationMetrics presentationMetrics,
            RcRestartMetrics restartMetrics,
            string[] failures)
        {
            if (CurrentStatus == null) throw new InvalidOperationException("RC acceptance publisher has not been initialized.");
            CurrentStatus.phase = "mechanics";
            CurrentStatus.status = status;
            CurrentStatus.capture = captureMetrics;
            CurrentStatus.growth = growthMetrics;
            CurrentStatus.presentation = presentationMetrics;
            CurrentStatus.restart = restartMetrics;
            CurrentStatus.failures = failures ?? Array.Empty<string>();
            RecordStatus(status);
            PublishNow();
        }

        public void PublishClusterStatus(
            string status,
            RcClusterReplenishmentMetrics clusterMetrics,
            string[] failures)
        {
            if (CurrentStatus == null) throw new InvalidOperationException("RC acceptance publisher has not been initialized.");
            CurrentStatus.phase = "clusterReplenishment";
            CurrentStatus.status = status;
            CurrentStatus.clusterReplenishment = clusterMetrics;
            CurrentStatus.failures = failures ?? Array.Empty<string>();
            RecordStatus(status);
            PublishNow();
        }

        public void PublishAcceptanceStatus(
            string status,
            RcStressMetrics stressMetrics,
            RcSoakMetrics soakMetrics,
            string[] failures)
        {
            if (CurrentStatus == null) throw new InvalidOperationException("RC acceptance publisher has not been initialized.");
            CurrentStatus.phase = PhaseForStatus(status);
            CurrentStatus.status = status;
            CurrentStatus.stress = stressMetrics;
            CurrentStatus.soak = soakMetrics;
            CurrentStatus.failures = failures ?? Array.Empty<string>();
            RecordStatus(status);
            PublishNow();
        }

        private void RecordStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return;
            if (phaseHistory.Count == 0 || phaseHistory[phaseHistory.Count - 1] != status)
                phaseHistory.Add(status);
            CurrentStatus.phaseHistory = phaseHistory.ToArray();
        }

        private static string PhaseForStatus(string status)
        {
            if (status.StartsWith("NORMAL64", StringComparison.Ordinal)) return "normal64";
            if (status.StartsWith("STRESS128", StringComparison.Ordinal)) return "stress128";
            if (status.StartsWith("SOAK", StringComparison.Ordinal)) return "soak";
            return status == "PASS" ? "complete" : "acceptance";
        }

        private void OnGUI()
        {
            if (CurrentStatus == null) return;
            if (statusStyle == null)
            {
                statusStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(1f, 0.972549f, 0.909804f, 1f) }
                };
            }
            var width = Mathf.Min(360f, Screen.width - 24f);
            GUI.Box(new Rect(12f, Screen.height - 42f, width, 30f), VisibleStatusText, statusStyle);
        }
#endif
    }

    public static class RcAcceptanceWebGlBridge
    {
        public static string LastPublishedJson { get; private set; }

        public static string GetUserAgent()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            var value = PB_RC_GetUserAgent();
            return string.IsNullOrWhiteSpace(value) ? "unavailable-webgl-user-agent" : value;
#else
            return "unavailable-outside-webgl";
#endif
        }

        public static void Publish(string json)
        {
            LastPublishedJson = json;
#if UNITY_WEBGL && !UNITY_EDITOR
            PB_RC_PublishStatus(json);
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void PB_RC_PublishStatus(string json);

        [DllImport("__Internal")]
        private static extern string PB_RC_GetUserAgent();
#endif
    }
}
