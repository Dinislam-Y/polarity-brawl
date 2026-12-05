#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Runtime.Acceptance
{
    [DefaultExecutionOrder(20000)]
    [DisallowMultipleComponent]
    public sealed class RcWebGlAcceptanceHarness : MonoBehaviour
    {
        private const int MovementFixedSteps = 30;
        private const int CaptureTimeoutFixedSteps = 300;
        private const int NormalCloneCount = 16;
        private const int StressCloneCount = 80;
        private const int NormalExpectedBodyCount =
            PolarityArenaSession.ProductionRuntimeCollectibleBodyCount + NormalCloneCount;
        private const int StressExpectedBodyCount =
            PolarityArenaSession.ProductionRuntimeCollectibleBodyCount + StressCloneCount;
        private const int ProfileRendererHeadroom = 32;
        private const int ProfileObservationFixedSteps = 30;
        private const int ScheduledSoakRestarts = 10;
        private const int ClusterGenerationCount = 3;
        private const float ClusterNMinusOneObservationSeconds = 10f;
        private const string AtomicFoodHubId = "hub-food-pavilion";
        private const int PerformanceSampleCapacity = 262144;
        private static readonly WaitForFixedUpdate FixedStep = new WaitForFixedUpdate();

        private readonly List<string> failures = new List<string>();
        private readonly List<string> lifecycleSequence = new List<string>();
        private readonly HashSet<string> committedBodyIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<RuntimeCollectibleBody> stressClones = new List<RuntimeCollectibleBody>(StressCloneCount);
        private readonly List<int> fixedBacklogSamples = new List<int>(PerformanceSampleCapacity);
        private readonly List<float> renderedFpsSamples = new List<float>(PerformanceSampleCapacity);
        private RcAcceptanceStatusPublisher publisher;
        private ArenaSceneBindings bindings;
        private PolarityArenaSession session;
        private RuntimeCollectibleBody captureBody;
        private Coroutine runningRoutine;
        private int duplicateScoreEvents;
        private int lastObservedLevel;
        private int levelTransitionCount;
        private bool captureMilestonePassed;
        private bool mechanicsMilestonePassed;
        private bool clusterMilestoneStarted;
        private bool clusterMilestonePassed;
        private int[] baselineBodyInstanceIds;
        private GameObject stressRoot;
        private GameObject retiredStressRoot;
        private bool performanceSampling;
        private int fixedStepsSinceRenderedFrame;
        private bool logObserverSubscribed;

        public RcCaptureMetrics Metrics { get; } = new RcCaptureMetrics();
        public RcGrowthMetrics GrowthMetrics { get; } = new RcGrowthMetrics();
        public RcPresentationMetrics PresentationMetrics { get; } = new RcPresentationMetrics();
        public RcRestartMetrics RestartMetrics { get; } = new RcRestartMetrics();
        public RcClusterReplenishmentMetrics ClusterMetrics { get; } = new RcClusterReplenishmentMetrics();
        public RcStressMetrics StressMetrics { get; } = new RcStressMetrics();
        public RcSoakMetrics SoakMetrics { get; } = new RcSoakMetrics();
        public bool IsComplete { get; private set; }
        public bool Succeeded { get; private set; }
        public IReadOnlyList<string> Failures => failures;

        public void Initialize(RcAcceptanceStatusPublisher statusPublisher, ArenaSceneBindings sceneBindings)
        {
            if (runningRoutine != null || IsComplete)
                throw new InvalidOperationException("RC capture harness may only be initialized once.");
            publisher = statusPublisher != null
                ? statusPublisher
                : throw new ArgumentNullException(nameof(statusPublisher));
            bindings = sceneBindings != null
                ? sceneBindings
                : throw new ArgumentNullException(nameof(sceneBindings));
            session = bindings.session;
            publisher.PublishCaptureStatus("CAPTURE_RUNNING", Metrics, Array.Empty<string>());
            runningRoutine = StartCoroutine(RunGuarded());
        }

        private void FixedUpdate()
        {
            if (performanceSampling) fixedStepsSinceRenderedFrame++;
        }

        private void Update()
        {
            if (!performanceSampling) return;
            if (fixedBacklogSamples.Count >= PerformanceSampleCapacity ||
                renderedFpsSamples.Count >= PerformanceSampleCapacity)
            {
                SoakMetrics.performanceSampleCapacityExceeded = true;
                fixedStepsSinceRenderedFrame = 0;
                return;
            }
            fixedBacklogSamples.Add(fixedStepsSinceRenderedFrame);
            if (fixedStepsSinceRenderedFrame > 2) SoakMetrics.framesWithFixedBacklogAboveTwo++;
            fixedStepsSinceRenderedFrame = 0;
            SoakMetrics.renderedFrameSamples = fixedBacklogSamples.Count;
            SoakMetrics.fixedBacklogAboveTwoRatio =
                SoakMetrics.framesWithFixedBacklogAboveTwo / (float)SoakMetrics.renderedFrameSamples;
            var delta = Time.unscaledDeltaTime;
            var fps = delta > 0f && float.IsFinite(delta) ? 1f / delta : float.NaN;
            if (float.IsFinite(fps)) renderedFpsSamples.Add(fps);
            else
                SoakMetrics.nanOrInfinityCount++;
        }

        private IEnumerator RunGuarded()
        {
            var mechanics = RunCaptureMechanics();
            while (true)
            {
                object yielded;
                try
                {
                    if (!mechanics.MoveNext()) break;
                    yielded = mechanics.Current;
                }
                catch (Exception exception)
                {
                    if (mechanicsMilestonePassed) SoakMetrics.caughtStateMachineExceptionCount++;
                    CompleteFailure(exception.GetType().Name + ": " + exception.Message);
                    yield break;
                }
                yield return yielded;
            }

            if (!IsComplete) CompleteFailure("Acceptance state machine ended without a terminal result.");
        }

        private IEnumerator RunCaptureMechanics()
        {
            bindings.ValidateOrThrow();
            Require(SceneManager.GetActiveScene().name == "PolarityArena_RC",
                "The acceptance harness is not running in the saved PolarityArena_RC scene.");
            Require(session != null, "Saved arena session binding is missing.");
            Require(bindings.contactModifier != null, "Saved contact modifier binding is missing.");

            session.RestartSession();
            yield return null;
            Metrics.sceneName = SceneManager.GetActiveScene().name;
            Metrics.baselineRegisteredBodies = session.CollectibleBodies.Count;
            Metrics.baselineActiveBodies = session.ActiveBodyCount;
            Metrics.baselineContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;
            baselineBodyInstanceIds = session.CollectibleBodies.Select(body => body.GetInstanceID()).ToArray();
            RestartMetrics.baselineContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;
            RestartMetrics.baselineHudBindOperations = bindings.hud.BindOperationCount;
            RestartMetrics.baselineHudListenerSlots = bindings.hud.ListenerSlotCount;
            RestartMetrics.baselineSnapshotSubscribers = session.SnapshotSubscriberCount;
            RestartMetrics.baselineScoreSubscribers = session.ScoreSubscriberCount;
            RestartMetrics.baselineSceneObjects = SceneObjectCount(SceneManager.GetActiveScene());
            RestartMetrics.baselineSceneComponents = SceneComponentCount(SceneManager.GetActiveScene());
            Require(Metrics.baselineRegisteredBodies == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount,
                $"Runtime session does not register exactly {PolarityArenaSession.ProductionRuntimeCollectibleBodyCount} bodies.");
            Require(Metrics.baselineActiveBodies == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount,
                $"Runtime session does not begin with exactly {PolarityArenaSession.ProductionRuntimeCollectibleBodyCount} active bodies.");
            Require(Metrics.baselineContactSubscriptions == 2, "Contact modifier does not own both discrete and CCD subscriptions.");

            session.SetAperturePositionForValidation(session.SpawnXZ);
            var movementStart = session.AperturePosition;
            var movementStartedAt = Time.fixedTime;
            Metrics.movementFinite = IsFinite(movementStart);
            session.SetMoveIntentOverride(Vector2.up);
            for (var step = 0; step < MovementFixedSteps; step++)
            {
                yield return FixedStep;
                Metrics.movementFinite &= IsFinite(session.AperturePosition);
            }
            session.ClearMoveIntentOverride();
            var movementEnd = session.AperturePosition;
            Metrics.movementSeconds = Time.fixedTime - movementStartedAt;
            Metrics.movementDisplacement = HorizontalDistance(movementStart, movementEnd);
            Require(Metrics.movementFinite, "Aperture movement produced a NaN or Infinity position.");
            Require(Metrics.movementDisplacement > 0.10f,
                $"Aperture movement displacement was only {Metrics.movementDisplacement:F4}m.");
            Require(session.ContainsAperturePosition(), "Aperture left the finite arena during movement evidence.");

            var growthFixtures = SelectExactGrowthFixtures(
                session.CollectibleBodies,
                session.CaptureDiameter,
                GrowthCurve.ThresholdHalfUnits[1]);
            Require(growthFixtures.Length >= 2,
                $"No saved L1-eligible physical body set reaches the exact L2 threshold " +
                $"of {GrowthCurve.ThresholdHalfUnits[1]} half-units.");
            captureBody = growthFixtures[0];
            var additionalBodies = growthFixtures.Skip(1).ToArray();
            Metrics.savedBodyId = captureBody.StableInstanceId;
            Metrics.savedBodyValueHalfUnits = captureBody.ValueHalfUnits;
            Metrics.savedBodyRequiredCaptureDiameter = captureBody.RequiredCaptureDiameter;

            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);
            var supportTopY = bindings.supportCollider.bounds.max.y;
            var fixturePosition = new Vector3(0f, supportTopY, -8.5f);
            var startOffset = -(session.CaptureDiameter * 0.5f +
                                captureBody.RequiredCaptureDiameter * 0.5f + 0.50f);
            session.SetAperturePositionForValidation(new Vector2(fixturePosition.x + startOffset, fixturePosition.z));
            PlaceSavedBodyForCapture(captureBody, fixturePosition);
            for (var settleStep = 0; settleStep < 8; settleStep++) yield return FixedStep;
            Require(captureBody.State == CaptureLifecycleState.Grounded,
                $"Saved capture body did not settle Grounded; state={captureBody.State}.");

            bindings.contactModifier.ResetDiagnostics();
            lifecycleSequence.Clear();
            ObserveLifecycle(captureBody.State);
            session.ScoreCommitted += OnScoreCommitted;
            lastObservedLevel = session.Snapshot.level;
            session.SnapshotChanged += OnSnapshotChanged;
            var captureStartedAt = Time.fixedTime;
            var committedAt = -1f;
            var pooledAt = -1f;
            var sweepSteps = Mathf.CeilToInt(-startOffset / 0.08f);
            for (var step = 1; step <= CaptureTimeoutFixedSteps && captureBody.State != CaptureLifecycleState.Pooled; step++)
            {
                var offset = step <= sweepSteps ? Mathf.Min(0f, startOffset + 0.08f * step) : 0f;
                session.SetAperturePositionForValidation(new Vector2(fixturePosition.x + offset, fixturePosition.z));
                captureBody.Body.WakeUp();
                yield return FixedStep;
                Require(IsFinite(captureBody.Body.position) && IsFinite(captureBody.Body.linearVelocity),
                    "Saved capture body produced a NaN or Infinity transform/velocity.");
                ObserveLifecycle(captureBody.State);
                if (committedAt < 0f && captureBody.ScoreCommitted) committedAt = Time.fixedTime;
                if (captureBody.State == CaptureLifecycleState.Pooled) pooledAt = Time.fixedTime;
            }
            Metrics.lifecycleSequence = lifecycleSequence.ToArray();
            Metrics.observedSupportContacts = bindings.contactModifier.ObservedSupportContactCount;
            Metrics.ignoredSupportContacts = bindings.contactModifier.IgnoredContactCount;
            Metrics.retainedSupportContacts = bindings.contactModifier.RetainedContactCount;
            Metrics.captureSeconds = committedAt < 0f ? -1f : committedAt - captureStartedAt;
            Metrics.poolSeconds = pooledAt < 0f ? -1f : pooledAt - captureStartedAt;
            Metrics.totalScoreEvents = session.ScoreEventCount;
            Metrics.scoreHalfUnits = session.Snapshot.scoreHalfUnits;
            Metrics.bodyPooled = captureBody.State == CaptureLifecycleState.Pooled && !captureBody.gameObject.activeSelf;

            Require(Metrics.observedSupportContacts > 0, "No saved-body support contacts reached ContactModifyEvent.");
            Require(Metrics.ignoredSupportContacts > 0, "ContactModifyEvent did not remove support below the aperture.");
            Require(ContainsOrderedLifecycle(),
                "Saved body did not traverse Grounded→RimContact→Falling→CaptureCommitted→Pooled.");
            Require(Metrics.scoreEventsForBody == 1,
                $"Saved body emitted {Metrics.scoreEventsForBody} score events instead of exactly one.");
            Require(Metrics.totalScoreEvents == 1,
                $"Session emitted {Metrics.totalScoreEvents} total score events instead of exactly one.");
            Require(Metrics.scoreHalfUnits == Metrics.savedBodyValueHalfUnits,
                $"Score {Metrics.scoreHalfUnits} does not equal captured value {Metrics.savedBodyValueHalfUnits}.");
            Require(Metrics.bodyPooled, "Saved body did not become inactive only after reaching Pooled.");

            PublishCaptureMilestone();

            GrowthMetrics.scoreBeforeAdditionalCommits = session.Snapshot.scoreHalfUnits;
            GrowthMetrics.levelBefore = session.Snapshot.level;
            var requiredAdditionalHalfUnits = GrowthCurve.ThresholdHalfUnits[1] - session.Snapshot.scoreHalfUnits;
            Require(requiredAdditionalHalfUnits > 0 &&
                    additionalBodies.Sum(body => body.ValueHalfUnits) == requiredAdditionalHalfUnits,
                $"Selected saved fixtures do not complete the exact L2 threshold; " +
                $"remaining={requiredAdditionalHalfUnits}, selected=" +
                $"{additionalBodies.Sum(body => body.ValueHalfUnits)}.");
            publisher.PublishMechanicsStatus("GROWTH_RUNNING", Metrics, GrowthMetrics,
                PresentationMetrics, RestartMetrics, Array.Empty<string>());

            RuntimeCollectibleBody finalGrowthBody = null;
            for (var bodyIndex = 0; bodyIndex < additionalBodies.Length; bodyIndex++)
            {
                var body = additionalBodies[bodyIndex];
                var bodyStartOffset = -(session.CaptureDiameter * 0.5f +
                                        body.RequiredCaptureDiameter * 0.5f + 0.50f);
                session.SetAperturePositionForValidation(
                    new Vector2(fixturePosition.x + bodyStartOffset, fixturePosition.z));
                PlaceSavedBodyForCapture(body, fixturePosition);
                for (var settleStep = 0; settleStep < 4; settleStep++) yield return FixedStep;
                Require(body.State == CaptureLifecycleState.Grounded,
                    $"Additional saved body {body.StableInstanceId} did not settle Grounded; state={body.State}.");

                var eventsBeforeBody = session.ScoreEventCount;
                var bodySweepSteps = Mathf.CeilToInt(-bodyStartOffset / 0.08f);
                for (var step = 1; step <= CaptureTimeoutFixedSteps && !body.ScoreCommitted; step++)
                {
                    var offset = step <= bodySweepSteps
                        ? Mathf.Min(0f, bodyStartOffset + 0.08f * step)
                        : 0f;
                    session.SetAperturePositionForValidation(new Vector2(fixturePosition.x + offset, fixturePosition.z));
                    body.Body.WakeUp();
                    yield return FixedStep;
                    Require(IsFinite(body.Body.position) && IsFinite(body.Body.linearVelocity),
                        $"Additional saved body {body.StableInstanceId} produced NaN or Infinity.");
                }
                Require(body.ScoreCommitted,
                    $"Additional saved body {body.StableInstanceId} did not physically commit before timeout.");
                Require(session.ScoreEventCount == eventsBeforeBody + 1,
                    $"Additional saved body {body.StableInstanceId} did not emit exactly one score event.");

                if (bodyIndex == additionalBodies.Length - 1)
                {
                    finalGrowthBody = body;
                    break;
                }

                for (var poolStep = 0;
                     poolStep < CaptureTimeoutFixedSteps && body.State != CaptureLifecycleState.Pooled;
                     poolStep++)
                    yield return FixedStep;
                Require(body.State == CaptureLifecycleState.Pooled && !body.gameObject.activeSelf,
                    $"Additional saved body {body.StableInstanceId} did not pool after its physical commit.");
            }

            Require(finalGrowthBody != null && finalGrowthBody.ScoreCommitted,
                "No final physical body was available to cross the L2 threshold.");
            var tweenStartedAt = Time.realtimeSinceStartup;
            var targetDiameter = GrowthCurve.DiameterForLevel(2);
            var maximumDiameterDivergence01 = SampleDiameterDivergence01();
            while ((session.Snapshot.level != 2 || session.ActiveGrowthTweenCount != 0) &&
                   Time.realtimeSinceStartup - tweenStartedAt < 0.75f)
            {
                yield return null;
                maximumDiameterDivergence01 = Mathf.Max(maximumDiameterDivergence01,
                    SampleDiameterDivergence01());
            }
            GrowthMetrics.tweenSeconds = Time.realtimeSinceStartup - tweenStartedAt;
            GrowthMetrics.tweenCompleted = session.ActiveGrowthTweenCount == 0;
            GrowthMetrics.maximumDiameterDivergence01 = Mathf.Max(maximumDiameterDivergence01,
                SampleDiameterDivergence01());
            GrowthMetrics.targetDiameter = targetDiameter;
            GrowthMetrics.finalVisualDiameter = session.SavedVisualDiameterForValidation;
            GrowthMetrics.finalContactDiameter = EquivalentAuthoredDiameter(
                bindings.contactModifier.ContactCircleRadius);
            GrowthMetrics.finalCaptureDiameter = session.CaptureDiameter;
            GrowthMetrics.scoreAfterAdditionalCommits = session.Snapshot.scoreHalfUnits;
            GrowthMetrics.additionalPhysicalCommits = session.ScoreEventCount - Metrics.totalScoreEvents;
            GrowthMetrics.uniqueCommittedBodyIds = committedBodyIds.Count;
            GrowthMetrics.duplicateScoreEvents = duplicateScoreEvents;
            GrowthMetrics.levelAfter = session.Snapshot.level;
            GrowthMetrics.levelTransitionCount = levelTransitionCount;
            GrowthMetrics.observedSupportContacts = bindings.contactModifier.ObservedSupportContactCount;
            GrowthMetrics.ignoredSupportContacts = bindings.contactModifier.IgnoredContactCount;

            Require(GrowthMetrics.scoreAfterAdditionalCommits == GrowthCurve.ThresholdHalfUnits[1],
                $"Physical growth sequence ended at {GrowthMetrics.scoreAfterAdditionalCommits}, expected exactly 30 half-units.");
            Require(GrowthMetrics.levelBefore == 1 && GrowthMetrics.levelAfter == 2,
                $"Expected L1→L2, observed L{GrowthMetrics.levelBefore}→L{GrowthMetrics.levelAfter}.");
            Require(GrowthMetrics.levelTransitionCount == 1,
                $"Expected one level transition, observed {GrowthMetrics.levelTransitionCount}.");
            Require(GrowthMetrics.additionalPhysicalCommits == additionalBodies.Length,
                $"Expected {additionalBodies.Length} additional commits, observed {GrowthMetrics.additionalPhysicalCommits}.");
            Require(GrowthMetrics.uniqueCommittedBodyIds == additionalBodies.Length + 1,
                $"Expected {additionalBodies.Length + 1} unique committed IDs, observed {GrowthMetrics.uniqueCommittedBodyIds}.");
            Require(GrowthMetrics.duplicateScoreEvents == 0,
                $"Observed {GrowthMetrics.duplicateScoreEvents} duplicate score events.");
            Require(GrowthMetrics.tweenSeconds >= 0.20f && GrowthMetrics.tweenSeconds <= 0.60f,
                $"L2 tween took {GrowthMetrics.tweenSeconds:F3}s, outside 0.20–0.60s.");
            Require(GrowthMetrics.tweenCompleted,
                "L2 growth tween did not reach its terminal state before timeout.");
            Require(GrowthMetrics.maximumDiameterDivergence01 <= 0.02f,
                $"Visual/contact/capture diameter divergence reached {GrowthMetrics.maximumDiameterDivergence01 * 100f:F3}%.");
            Require(Mathf.Abs(GrowthMetrics.finalVisualDiameter - targetDiameter) <= 0.0001f &&
                    Mathf.Abs(GrowthMetrics.finalContactDiameter - targetDiameter) <= targetDiameter * 0.02f &&
                    Mathf.Abs(GrowthMetrics.finalCaptureDiameter - targetDiameter) <= targetDiameter * 0.02f,
                "Final visual/contact/capture diameters did not converge on the authored L2 target.");

            for (var poolStep = 0;
                 poolStep < CaptureTimeoutFixedSteps && finalGrowthBody.State != CaptureLifecycleState.Pooled;
                 poolStep++)
                yield return FixedStep;
            Require(finalGrowthBody.State == CaptureLifecycleState.Pooled && !finalGrowthBody.gameObject.activeSelf,
                "Final L2-crossing body did not pool after commit.");

            session.Pause();
            PresentationMetrics.pauseStateObserved = session.PresentationState == ArenaPresentationState.Paused &&
                                                     bindings.hud.State == ArenaPresentationState.Paused;
            PresentationMetrics.pausedTimeScale = Time.timeScale;
            PresentationMetrics.pausedPanelActive = bindings.hud.PausedPanel.activeSelf;
            Require(PresentationMetrics.pauseStateObserved &&
                    Mathf.Abs(PresentationMetrics.pausedTimeScale) <= 0.0001f &&
                    PresentationMetrics.pausedPanelActive,
                "Pause did not synchronize session, HUD panel, and Time.timeScale=0.");
            yield return null;

            session.Resume();
            PresentationMetrics.resumeStateObserved = session.PresentationState == ArenaPresentationState.Playing &&
                                                      bindings.hud.State == ArenaPresentationState.Playing;
            PresentationMetrics.resumedTimeScale = Time.timeScale;
            PresentationMetrics.pausedPanelInactiveAfterResume = !bindings.hud.PausedPanel.activeSelf;
            PresentationMetrics.pauseControlActiveAfterResume = bindings.hud.PauseButton.gameObject.activeSelf;
            Require(PresentationMetrics.resumeStateObserved &&
                    Mathf.Abs(PresentationMetrics.resumedTimeScale - 1f) <= 0.0001f &&
                    PresentationMetrics.pausedPanelInactiveAfterResume &&
                    PresentationMetrics.pauseControlActiveAfterResume,
                "Resume did not restore Playing HUD and Time.timeScale=1.");
            yield return null;

            CleanupSubscription();
            session.RestartSession();
            Physics.SyncTransforms();
            PopulateRestartMetrics();
            ValidateRestartMetrics();
            PublishMechanicsMilestone();

            var clusterProof = RunClusterReplenishmentProof();
            while (clusterProof.MoveNext()) yield return clusterProof.Current;
            PublishClusterMilestone();

            InitializeSoakBaselines();
            StartScopedLogObserver();
            CreateStressClonesOnce();

            ConfigureStressCloneProfile(NormalCloneCount);
            CaptureProfileMetrics(StressMetrics.normal64, $"NORMAL{NormalExpectedBodyCount}",
                NormalExpectedBodyCount, NormalExpectedBodyCount + ProfileRendererHeadroom, 0);
            publisher.PublishAcceptanceStatus("NORMAL64_RUNNING", StressMetrics, SoakMetrics, Array.Empty<string>());
            var normalNanOrInfinity = 0;
            for (var step = 0; step < ProfileObservationFixedSteps; step++)
            {
                yield return FixedStep;
                normalNanOrInfinity += CountNonFiniteActiveSemanticBodies();
            }
            CaptureProfileMetrics(StressMetrics.normal64, $"NORMAL{NormalExpectedBodyCount}",
                NormalExpectedBodyCount, NormalExpectedBodyCount + ProfileRendererHeadroom,
                ProfileObservationFixedSteps);
            StressMetrics.normal64.nanOrInfinityBodies += normalNanOrInfinity;
            StressMetrics.normal64.passed = ProfilePasses(StressMetrics.normal64);
            Require(StressMetrics.normal64.passed, ProfileFailure(StressMetrics.normal64));
            publisher.PublishAcceptanceStatus("NORMAL64_PASS", StressMetrics, SoakMetrics, Array.Empty<string>());

            ConfigureStressCloneProfile(StressCloneCount);
            CaptureProfileMetrics(StressMetrics.stress128, $"STRESS{StressExpectedBodyCount}",
                StressExpectedBodyCount, StressExpectedBodyCount + ProfileRendererHeadroom, 0);
            publisher.PublishAcceptanceStatus("STRESS128_RUNNING", StressMetrics, SoakMetrics, Array.Empty<string>());
            var stressNanOrInfinity = 0;
            for (var step = 0; step < ProfileObservationFixedSteps; step++)
            {
                yield return FixedStep;
                stressNanOrInfinity += CountNonFiniteActiveSemanticBodies();
            }
            CaptureProfileMetrics(StressMetrics.stress128, $"STRESS{StressExpectedBodyCount}",
                StressExpectedBodyCount, StressExpectedBodyCount + ProfileRendererHeadroom,
                ProfileObservationFixedSteps);
            StressMetrics.stress128.nanOrInfinityBodies += stressNanOrInfinity;
            StressMetrics.stress128.passed = ProfilePasses(StressMetrics.stress128);
            Require(StressMetrics.stress128.passed, ProfileFailure(StressMetrics.stress128));
            publisher.PublishAcceptanceStatus("STRESS128_PASS", StressMetrics, SoakMetrics, Array.Empty<string>());

            SoakMetrics.targetSeconds = publisher.CurrentStatus.configuredSoakSeconds;
            Require(SoakMetrics.targetSeconds > 0f && float.IsFinite(SoakMetrics.targetSeconds),
                $"Invalid soak duration {SoakMetrics.targetSeconds}.");
            StartPerformanceSampling();
            PopulateSoakLiveMetrics();
            publisher.PublishAcceptanceStatus("SOAK_RUNNING", StressMetrics, SoakMetrics, Array.Empty<string>());
            var soakStartedAt = Time.realtimeSinceStartup;
            while (SoakMetrics.elapsedSeconds < SoakMetrics.targetSeconds ||
                   SoakMetrics.completedRestartCount < ScheduledSoakRestarts)
            {
                SoakMetrics.elapsedSeconds = Mathf.Max(0f, Time.realtimeSinceStartup - soakStartedAt);
                while (SoakMetrics.completedRestartCount < ScheduledSoakRestarts &&
                       SoakMetrics.elapsedSeconds >= SoakMetrics.targetSeconds *
                       (SoakMetrics.completedRestartCount + 1) / ScheduledSoakRestarts)
                {
                    var restartIndex = SoakMetrics.completedRestartCount;
                    ApplyDeterministicDirtyState(restartIndex);
                    SoakMetrics.dirtyStateApplications++;
                    session.RestartSession();
                    ResetAllStressClonesDeterministically();
                    try
                    {
                        ValidateSoakRestartInvariant(restartIndex);
                    }
                    catch
                    {
                        SoakMetrics.restartInvariantFailures++;
                        throw;
                    }
                    SoakMetrics.completedRestartCount++;
                    PopulateSoakLiveMetrics();
                    publisher.PublishAcceptanceStatus("SOAK_RUNNING", StressMetrics, SoakMetrics, Array.Empty<string>());
                }

                var nonFinite = CountNonFiniteActiveSemanticBodies();
                SoakMetrics.nanOrInfinityCount += nonFinite;
                if (nonFinite != 0)
                    throw new InvalidOperationException($"Soak observed {nonFinite} non-finite semantic bodies.");
                if (SoakMetrics.elapsedSeconds >= SoakMetrics.targetSeconds &&
                    SoakMetrics.completedRestartCount == ScheduledSoakRestarts)
                    break;
                yield return null;
            }

            StopPerformanceSamplingAndPopulateMetrics();
            Require(SoakMetrics.completedRestartCount == ScheduledSoakRestarts,
                $"Soak completed {SoakMetrics.completedRestartCount}/{ScheduledSoakRestarts} scheduled restarts.");
            Require(SoakMetrics.restartInvariantFailures == 0,
                $"Soak recorded {SoakMetrics.restartInvariantFailures} restart invariant failures.");
            Require(SoakMetrics.exceptionCount == 0 && SoakMetrics.caughtStateMachineExceptionCount == 0 &&
                    SoakMetrics.errorCount == 0 && SoakMetrics.assertCount == 0,
                $"Acceptance recorded log-exceptions/caught-exceptions/errors/asserts=" +
                $"{SoakMetrics.exceptionCount}/{SoakMetrics.caughtStateMachineExceptionCount}/" +
                $"{SoakMetrics.errorCount}/{SoakMetrics.assertCount}.");
            Require(SoakMetrics.nanOrInfinityCount == 0,
                $"Soak recorded {SoakMetrics.nanOrInfinityCount} NaN/Infinity observations.");
            Require(!SoakMetrics.performanceSampleCapacityExceeded,
                $"Soak exceeded the preallocated {PerformanceSampleCapacity}-frame performance sample capacity.");
            Require(SoakMetrics.fixedBacklogPass,
                $"FixedUpdate backlog failed: p99={SoakMetrics.fixedBacklogP99}, " +
                $">2 ratio={SoakMetrics.fixedBacklogAboveTwoRatio:P3}.");
            Require(SoakMetrics.medianFpsPass,
                $"Median rendered FPS {SoakMetrics.medianRenderedFps:F2} is below 30.");

            retiredStressRoot = stressRoot;
            if (stressRoot != null) Destroy(stressRoot);
            stressRoot = null;
            stressClones.Clear();
            yield return null;
            StopScopedLogObserver();
            PopulateSoakTerminalMetrics();
            ValidateSoakTerminalMetrics();
            CompleteAcceptanceSuccess();
        }

        private IEnumerator RunClusterReplenishmentProof()
        {
            clusterMilestoneStarted = true;
            publisher.PublishClusterStatus("CLUSTER_RUNNING", ClusterMetrics, Array.Empty<string>());
            session.RestartSession();
            session.SetMoveIntentOverride(Vector2.zero);
            Physics.SyncTransforms();
            yield return FixedStep;

            var group = session.MicroScenes.SingleOrDefault(item =>
                item != null && item.ClusterId == AtomicFoodHubId);
            Require(group != null && group.ReplenishmentEnabled && group.Bodies.Count == 10 &&
                    group.Bodies.All(body => body != null) &&
                    group.Bodies.Any(body => body.IsCaptureEligible(session.CaptureDiameter)),
                "The ten-member atomic food hub is missing or has no L1-eligible physical scorer.");
            var scoreBody = group.Bodies.First(body => body.IsCaptureEligible(session.CaptureDiameter));
            var expectedOrder = group.Bodies.Select(body => body.StableInstanceId).ToArray();
            var baselineInstanceIds = session.CollectibleBodies.Select(body => body.GetInstanceID()).ToArray();
            var baselineMaterials = SavedMaterialInstanceIds();
            ClusterMetrics.clusterId = group.ClusterId;
            ClusterMetrics.memberCount = group.Bodies.Count;
            ClusterMetrics.scoringBodyId = scoreBody.StableInstanceId;
            ClusterMetrics.setupAuthority =
                "N-1 saved bodies use legal lifecycle fixture transitions; the scoring body is physically captured each generation.";
            ClusterMetrics.targetGenerations = ClusterGenerationCount;
            ClusterMetrics.baselineSceneObjects = SceneObjectCount(SceneManager.GetActiveScene());
            ClusterMetrics.baselineSceneComponents = SceneComponentCount(SceneManager.GetActiveScene());
            ClusterMetrics.baselineMaterialIdentities = baselineMaterials.Length;
            ClusterMetrics.baselineSnapshotSubscribers = session.SnapshotSubscriberCount;
            ClusterMetrics.baselineScoreSubscribers = session.ScoreSubscriberCount;
            ClusterMetrics.baselineContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;
            ClusterMetrics.deterministicRevealOrder = true;
            ClusterMetrics.minimumRevealCadenceSeconds = 0f;

            for (var targetGeneration = 1; targetGeneration <= ClusterGenerationCount; targetGeneration++)
            {
                for (var bodyIndex = 0; bodyIndex < group.Bodies.Count; bodyIndex++)
                {
                    var body = group.Bodies[bodyIndex];
                    if (body == scoreBody) continue;
                    PoolClusterSetupBody(body);
                    ClusterMetrics.lifecycleFixturePools++;
                }
                yield return FixedStep;

                if (targetGeneration == 1)
                {
                    var nMinusOneStartedAt = Time.fixedTime;
                    while (Time.fixedTime - nMinusOneStartedAt + 0.000001f < ClusterNMinusOneObservationSeconds)
                    {
                        Require(group.ReplenishmentState == ClusterReplenishmentState.Live && group.Generation == 0,
                            "N-1 pooled bodies started or pre-aged cluster replenishment.");
                        yield return FixedStep;
                    }
                    ClusterMetrics.nMinusOneObservationSeconds = Time.fixedTime - nMinusOneStartedAt;
                    ClusterMetrics.nMinusOneStayedLive = group.ReplenishmentState == ClusterReplenishmentState.Live &&
                                                         group.Generation == 0;
                    Require(ClusterMetrics.nMinusOneStayedLive,
                        "N-1 pooled cluster did not remain Live for the complete observation window.");
                }

                var scoreEventsBefore = session.ScoreEventCount;
                var physicalCapture = CaptureClusterBodyPhysically(scoreBody);
                while (physicalCapture.MoveNext()) yield return physicalCapture.Current;
                ClusterMetrics.physicalScoringCaptures++;
                Require(session.ScoreEventCount == scoreEventsBefore + 1,
                    $"Generation {targetGeneration} did not score exactly once.");
                for (var duplicateGuardStep = 0; duplicateGuardStep < 5; duplicateGuardStep++) yield return FixedStep;
                Require(session.ScoreEventCount == scoreEventsBefore + 1,
                    $"Generation {targetGeneration} emitted a duplicate score after pooling.");

                var emptyDeadline = Time.fixedTime + 1f;
                while (group.ReplenishmentState == ClusterReplenishmentState.Live && Time.fixedTime < emptyDeadline)
                    yield return FixedStep;
                Require(group.ReplenishmentState == ClusterReplenishmentState.EmptyCooldown,
                    $"Generation {targetGeneration} final Pooled edge did not start EmptyCooldown.");
                var emptyEnteredAt = group.ReplenishmentStateEnteredAt;
                session.SetAperturePositionForValidation(Vector2.zero);

                if (targetGeneration == 1)
                {
                    while (Time.fixedTime - emptyEnteredAt <
                           group.EmptyCooldownSeconds - Time.fixedDeltaTime * 2f)
                        yield return FixedStep;
                    ClusterMetrics.nothingRevealedBeforeCooldown =
                        group.ReplenishmentState == ClusterReplenishmentState.EmptyCooldown &&
                        group.Bodies.All(body => !body.gameObject.activeSelf);
                    Require(ClusterMetrics.nothingRevealedBeforeCooldown,
                        $"A saved cluster body appeared before the {group.EmptyCooldownSeconds:F2}s empty cooldown elapsed.");
                }

                var awaitingDeadline = Time.fixedTime + group.EmptyCooldownSeconds + 1f;
                while (group.ReplenishmentState == ClusterReplenishmentState.EmptyCooldown &&
                       Time.fixedTime < awaitingDeadline)
                    yield return FixedStep;
                Require(group.ReplenishmentState == ClusterReplenishmentState.AwaitingClearance,
                    $"Generation {targetGeneration} did not enter AwaitingClearance.");
                var awaitingEnteredAt = group.ReplenishmentStateEnteredAt;
                if (targetGeneration == 1)
                    ClusterMetrics.cooldownObservedSeconds = awaitingEnteredAt - emptyEnteredAt;
                Require(awaitingEnteredAt - emptyEnteredAt >= group.EmptyCooldownSeconds - 0.001f,
                    $"Generation {targetGeneration} cooldown was shorter than {group.EmptyCooldownSeconds:F2}s.");

                var observedOrder = new List<string>(group.Bodies.Count);
                var observedStarts = new bool[group.Bodies.Count];
                var revealStartedAt = new float[group.Bodies.Count];
                var firstRevealDeadline = Time.fixedTime + 2f;
                while (!group.Bodies[0].IsRevealInProgress && Time.fixedTime < firstRevealDeadline)
                {
                    yield return FixedStep;
                    RecordGenerationStarts(group, targetGeneration, observedOrder, observedStarts, revealStartedAt);
                }
                Require(group.Bodies[0].IsRevealInProgress,
                    $"Generation {targetGeneration} first reveal did not start after clearance.");
                RecordGenerationStarts(group, targetGeneration, observedOrder, observedStarts, revealStartedAt);
                if (targetGeneration == 1)
                    ClusterMetrics.firstClearanceObservedSeconds =
                        group.Bodies[0].RevealStartedAt - awaitingEnteredAt;
                Require(group.Bodies[0].RevealStartedAt - awaitingEnteredAt >=
                        group.ContinuousClearanceSeconds - 0.001f,
                    $"Generation {targetGeneration} first reveal skipped continuous clearance.");

                if (targetGeneration == 1)
                {
                    var first = group.Bodies[0];
                    var visibleRevealDeadline = Time.fixedTime + first.RevealDuration;
                    while (first.CurrentRevealScaleRatio < 0.30f &&
                           first.IsRevealInProgress &&
                           Time.fixedTime < visibleRevealDeadline)
                        yield return FixedStep;
                    Require(first.IsRevealInProgress && first.CurrentRevealScaleRatio >= 0.30f,
                        "Late-block proof did not reach a materially visible reveal before interruption.");
                    var firstGeneration = first.Generation;
                    var gatedNextRevealIndex = group.NextRevealIndex;
                    session.SetAperturePositionForValidation(
                        new Vector2(first.SpawnPosition.x, first.SpawnPosition.z));
                    yield return FixedStep;
                    ClusterMetrics.lateBlockerSuspended = first.IsRevealSuspended;
                    ClusterMetrics.lateBlockerReverseObserved =
                        first.IsRevealSuspendTransitionInProgress &&
                        first.gameObject.activeSelf &&
                        first.CurrentRevealScaleRatio < first.RevealSuspendStartScaleRatio - 0.001f;
                    ClusterMetrics.lateBlockerReverseMonotonic = true;
                    ClusterMetrics.lateBlockerReverseActiveFixedSteps = first.gameObject.activeSelf ? 1 : 0;
                    Require(ClusterMetrics.lateBlockerSuspended && ClusterMetrics.lateBlockerReverseObserved,
                        "Late aperture blocker did not begin a visible reverse on its first physics step.");

                    var previousReverseRatio = first.CurrentRevealScaleRatio;
                    var reverseDeadline = Time.fixedTime +
                                          RuntimeCollectibleBody.RevealSuspendTransitionSeconds + 0.20f;
                    while (!first.IsRevealFullySuspended && Time.fixedTime < reverseDeadline)
                    {
                        yield return FixedStep;
                        var currentRatio = first.CurrentRevealScaleRatio;
                        ClusterMetrics.lateBlockerReverseMonotonic &= currentRatio <= previousReverseRatio + 0.0001f;
                        previousReverseRatio = currentRatio;
                        if (first.gameObject.activeSelf) ClusterMetrics.lateBlockerReverseActiveFixedSteps++;
                    }
                    ClusterMetrics.lateBlockerHidden = first.IsRevealFullySuspended && !first.gameObject.activeSelf;
                    ClusterMetrics.lateBlockerDeactivatedAtZeroScale =
                        ClusterMetrics.lateBlockerHidden && first.CurrentRevealScaleRatio <= 0.0001f;
                    Require(ClusterMetrics.lateBlockerReverseMonotonic &&
                            ClusterMetrics.lateBlockerReverseActiveFixedSteps >= 3 &&
                            ClusterMetrics.lateBlockerDeactivatedAtZeroScale,
                        "Late-block reverse was not monotonic across multiple fixed frames to exact zero before deactivation.");

                    var lateBlockHeldAt = Time.fixedTime;
                    while (Time.fixedTime - lateBlockHeldAt < 0.40f) yield return FixedStep;
                    ClusterMetrics.lateBlockerHeldSeconds = Time.fixedTime - lateBlockHeldAt;
                    ClusterMetrics.lateBlockerGatedLaterStarts =
                        group.NextRevealIndex == gatedNextRevealIndex &&
                        (group.Bodies.Count <= gatedNextRevealIndex ||
                         group.Bodies[gatedNextRevealIndex].Generation < targetGeneration);
                    Require(first.IsRevealFullySuspended && ClusterMetrics.lateBlockerGatedLaterStarts,
                        "A later reveal advanced while an earlier reveal was suspended.");

                    session.SetAperturePositionForValidation(Vector2.zero);
                    var retryClearStartedAt = Time.fixedTime;
                    var retryDeadline = retryClearStartedAt + 2f;
                    while (first.IsRevealSuspended && Time.fixedTime < retryDeadline) yield return FixedStep;
                    Require(!first.IsRevealSuspended && first.IsRevealInProgress &&
                            first.IsRevealRetryTransitionInProgress && first.gameObject.activeSelf,
                        "Suspended reveal did not retry after the slot became continuously clear.");
                    ClusterMetrics.retryClearanceObservedSeconds = first.RevealStartedAt - retryClearStartedAt;
                    ClusterMetrics.retryGenerationPreserved = first.Generation == firstGeneration;
                    ClusterMetrics.retryTransitionObserved = first.CurrentRevealScaleRatio <= 0.001f;
                    ClusterMetrics.retryTransitionMonotonic = true;
                    ClusterMetrics.retryTransitionActiveFixedSteps = 1;
                    var previousRetryRatio = first.CurrentRevealScaleRatio;
                    var retryTransitionDeadline = Time.fixedTime +
                                                  RuntimeCollectibleBody.RevealRetryTransitionSeconds + 0.20f;
                    while (first.IsRevealRetryTransitionInProgress && Time.fixedTime < retryTransitionDeadline)
                    {
                        yield return FixedStep;
                        var currentRatio = first.CurrentRevealScaleRatio;
                        ClusterMetrics.retryTransitionMonotonic &=
                            currentRatio >= previousRetryRatio - 0.0001f &&
                            currentRatio <= RuntimeCollectibleBody.RevealInitialScaleRatio + 0.0001f;
                        previousRetryRatio = currentRatio;
                        if (first.gameObject.activeSelf) ClusterMetrics.retryTransitionActiveFixedSteps++;
                    }
                    ClusterMetrics.retryRestartedAtInitialScale =
                        Vector3.Distance(first.transform.localScale,
                            first.AuthoredLocalScale * RuntimeCollectibleBody.RevealInitialScaleRatio) <= 0.001f;
                    Require(ClusterMetrics.retryClearanceObservedSeconds >=
                            group.ContinuousClearanceSeconds - 0.001f &&
                            ClusterMetrics.retryGenerationPreserved &&
                            ClusterMetrics.retryTransitionObserved &&
                            ClusterMetrics.retryTransitionMonotonic &&
                            ClusterMetrics.retryTransitionActiveFixedSteps >= 3 &&
                            ClusterMetrics.retryRestartedAtInitialScale,
                        "Late-block retry did not preserve generation, clearance, and a monotonic zero-to-0.12 transition.");
                    revealStartedAt[0] = first.RevealStartedAt;
                }

                var restorationDeadline = Time.fixedTime + 8f;
                while (group.ReplenishmentState != ClusterReplenishmentState.Live &&
                       Time.fixedTime < restorationDeadline)
                {
                    yield return FixedStep;
                    RecordGenerationStarts(group, targetGeneration, observedOrder, observedStarts, revealStartedAt);
                }
                RecordGenerationStarts(group, targetGeneration, observedOrder, observedStarts, revealStartedAt);
                Require(group.ReplenishmentState == ClusterReplenishmentState.Live &&
                        group.CompletedCycleCount == targetGeneration &&
                        group.Generation == targetGeneration,
                    $"Cluster did not finish generation {targetGeneration}.");
                Require(observedOrder.SequenceEqual(expectedOrder),
                    $"Generation {targetGeneration} reveal order differed from ArenaMicroScene.Bodies.");
                ClusterMetrics.deterministicRevealOrder &= observedOrder.SequenceEqual(expectedOrder);
                if (targetGeneration == 1)
                    ClusterMetrics.firstGenerationRevealOrder = observedOrder.ToArray();
                for (var index = 1; index < revealStartedAt.Length; index++)
                {
                    var cadence = revealStartedAt[index] - revealStartedAt[index - 1];
                    ClusterMetrics.minimumRevealCadenceSeconds =
                        ClusterMetrics.minimumRevealCadenceSeconds <= 0f
                            ? cadence
                            : Mathf.Min(ClusterMetrics.minimumRevealCadenceSeconds, cadence);
                    Require(cadence >= group.RevealCadenceSeconds - 0.001f,
                        $"Generation {targetGeneration} reveal cadence {cadence:F3}s was too short at index {index}.");
                }
                Require(group.Bodies.All(body => body.Generation == targetGeneration &&
                                                       body.State == CaptureLifecycleState.Grounded &&
                                                       body.gameObject.activeSelf &&
                                                       !body.IsRevealInProgress &&
                                                       !body.IsRevealSuspended),
                    $"Generation {targetGeneration} did not restore the full saved group exactly.");
                Require(session.ScoreEventCount == targetGeneration &&
                        session.SuccessfulScoreCommitCount == targetGeneration &&
                        session.RetainedScoreIdentityCount == 1 &&
                        session.Snapshot.scoreHalfUnits == targetGeneration * scoreBody.ValueHalfUnits,
                    $"Generation {targetGeneration} repeated-score/ledger metrics were not exact.");
                ClusterMetrics.completedGenerations = targetGeneration;
            }

            ClusterMetrics.repeatedScoreEvents = session.ScoreEventCount;
            ClusterMetrics.scoreHalfUnits = session.Snapshot.scoreHalfUnits;
            ClusterMetrics.repeatedScoreOncePerGeneration =
                session.ScoreEventCount == ClusterGenerationCount &&
                session.Snapshot.scoreHalfUnits == ClusterGenerationCount * scoreBody.ValueHalfUnits;
            ClusterMetrics.successfulScoreCommits = session.SuccessfulScoreCommitCount;
            ClusterMetrics.retainedScoreIdentityEntries = session.RetainedScoreIdentityCount;
            ClusterMetrics.ledgerBounded = session.RetainedScoreIdentityCount == 1 &&
                                           session.RetainedScoreIdentityCount <= session.CollectibleBodies.Count;
            ClusterMetrics.currentSceneObjects = SceneObjectCount(SceneManager.GetActiveScene());
            ClusterMetrics.currentSceneComponents = SceneComponentCount(SceneManager.GetActiveScene());
            var currentMaterials = SavedMaterialInstanceIds();
            ClusterMetrics.currentMaterialIdentities = currentMaterials.Length;
            ClusterMetrics.currentSnapshotSubscribers = session.SnapshotSubscriberCount;
            ClusterMetrics.currentScoreSubscribers = session.ScoreSubscriberCount;
            ClusterMetrics.currentContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;
            ClusterMetrics.savedBodyInstancesStable = baselineInstanceIds.SequenceEqual(
                session.CollectibleBodies.Select(body => body.GetInstanceID()));
            ClusterMetrics.resourcesBounded =
                ClusterMetrics.currentSceneObjects == ClusterMetrics.baselineSceneObjects &&
                ClusterMetrics.currentSceneComponents == ClusterMetrics.baselineSceneComponents &&
                currentMaterials.SequenceEqual(baselineMaterials) &&
                ClusterMetrics.currentSnapshotSubscribers == ClusterMetrics.baselineSnapshotSubscribers &&
                ClusterMetrics.currentScoreSubscribers == ClusterMetrics.baselineScoreSubscribers &&
                ClusterMetrics.currentContactSubscriptions == ClusterMetrics.baselineContactSubscriptions &&
                session.ActiveSessionCoroutineCount == 0;
            Require(ClusterMetrics.repeatedScoreOncePerGeneration && ClusterMetrics.ledgerBounded &&
                    ClusterMetrics.deterministicRevealOrder && ClusterMetrics.savedBodyInstancesStable &&
                    ClusterMetrics.resourcesBounded &&
                    ClusterMetrics.lifecycleFixturePools == (group.Bodies.Count - 1) * ClusterGenerationCount &&
                    ClusterMetrics.physicalScoringCaptures == ClusterGenerationCount,
                "Cluster generation reuse grew resources, identities, or violated deterministic score/order contracts.");

            session.RestartSession();
            session.SetMoveIntentOverride(Vector2.zero);
            Physics.SyncTransforms();
            yield return FixedStep;
            ClusterMetrics.restartScoreHalfUnits = session.Snapshot.scoreHalfUnits;
            ClusterMetrics.restartRetainedScoreIdentityEntries = session.RetainedScoreIdentityCount;
            ClusterMetrics.restartSuccessfulScoreCommits = session.SuccessfulScoreCommitCount;
            ClusterMetrics.restartActiveBodies = session.ActiveBodyCount;
            ClusterMetrics.restartGroundedBodies = session.CollectibleBodies.Count(body =>
                body.State == CaptureLifecycleState.Grounded && !body.ScoreCommitted &&
                !body.IsRevealInProgress && !body.IsRevealSuspended);
            ClusterMetrics.restartBaselineRestored =
                ClusterMetrics.restartScoreHalfUnits == 0 &&
                ClusterMetrics.restartRetainedScoreIdentityEntries == 0 &&
                ClusterMetrics.restartSuccessfulScoreCommits == 0 &&
                ClusterMetrics.restartActiveBodies == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount &&
                ClusterMetrics.restartGroundedBodies == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount &&
                session.MicroScenes.All(item => item.Generation == 0 && item.CompletedCycleCount == 0 &&
                                                item.ReplenishmentState == ClusterReplenishmentState.Live);
            Require(ClusterMetrics.restartBaselineRestored,
                "Restart did not cancel cluster generation state and clear the bounded score ledger.");
            session.ClearMoveIntentOverride();
        }

        private IEnumerator CaptureClusterBodyPhysically(RuntimeCollectibleBody body)
        {
            var spawn = body.SpawnPosition;
            var startOffset = -(session.CaptureDiameter * 0.5f +
                                body.RequiredCaptureDiameter * 0.5f + 0.35f);
            session.SetAperturePositionForValidation(new Vector2(spawn.x + startOffset, spawn.z));
            for (var settleStep = 0; settleStep < 4; settleStep++) yield return FixedStep;
            Require(body.State == CaptureLifecycleState.Grounded,
                $"Cluster score body {body.StableInstanceId} did not settle Grounded.");

            var sweepSteps = Mathf.Max(20, Mathf.CeilToInt(-startOffset / 0.08f));
            for (var step = 1; step <= sweepSteps && !body.ScoreCommitted; step++)
            {
                var offset = Mathf.Lerp(startOffset, 0f, step / (float)sweepSteps);
                session.SetAperturePositionForValidation(new Vector2(spawn.x + offset, spawn.z));
                body.Body.WakeUp();
                yield return FixedStep;
                Require(IsFinite(body.Body.position) && IsFinite(body.Body.linearVelocity),
                    $"Cluster score body {body.StableInstanceId} produced NaN or Infinity.");
            }
            for (var step = 0; step < CaptureTimeoutFixedSteps && !body.ScoreCommitted; step++)
            {
                session.SetAperturePositionForValidation(new Vector2(spawn.x, spawn.z));
                body.Body.WakeUp();
                yield return FixedStep;
            }
            Require(body.ScoreCommitted,
                $"Cluster score body {body.StableInstanceId} did not physically commit.");
            for (var step = 0; step < CaptureTimeoutFixedSteps && body.State != CaptureLifecycleState.Pooled; step++)
                yield return FixedStep;
            Require(body.State == CaptureLifecycleState.Pooled && !body.gameObject.activeSelf,
                $"Cluster score body {body.StableInstanceId} did not pool after physical commit.");
        }

        private static void PoolClusterSetupBody(RuntimeCollectibleBody body)
        {
            var now = Time.fixedTime;
            Require(body.State == CaptureLifecycleState.Grounded,
                $"Cluster setup body {body.StableInstanceId} was not Grounded.");
            body.TransitionTo(CaptureLifecycleState.RimContact, now);
            body.TransitionTo(CaptureLifecycleState.Falling, now);
            body.TransitionTo(CaptureLifecycleState.CaptureCommitted, now);
            body.Pool(now);
        }

        private static RuntimeCollectibleBody[] SelectExactGrowthFixtures(
            IEnumerable<RuntimeCollectibleBody> bodies,
            float captureDiameter,
            int targetHalfUnits)
        {
            var eligibleBodies = bodies
                .Where(body => body != null && body.ValueHalfUnits > 0 &&
                               body.ValueHalfUnits < targetHalfUnits &&
                               body.IsCaptureEligible(captureDiameter))
                .OrderBy(body => body.RequiredCaptureDiameter)
                .ThenBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .ToArray();

            var candidateCount = 0;
            while (candidateCount < eligibleBodies.Length)
            {
                var maximumRequiredDiameter = eligibleBodies[candidateCount].RequiredCaptureDiameter;
                while (candidateCount < eligibleBodies.Length &&
                       eligibleBodies[candidateCount].RequiredCaptureDiameter <= maximumRequiredDiameter + 0.000001f)
                    candidateCount++;

                var exactSet = SelectExactScoreBodies(
                    eligibleBodies.Take(candidateCount),
                    targetHalfUnits);
                if (exactSet == null || exactSet.Length < 2) continue;
                return exactSet
                    .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                    .ToArray();
            }

            return Array.Empty<RuntimeCollectibleBody>();
        }

        private static RuntimeCollectibleBody[] SelectExactScoreBodies(
            IEnumerable<RuntimeCollectibleBody> bodies,
            int targetHalfUnits)
        {
            if (targetHalfUnits <= 0) return Array.Empty<RuntimeCollectibleBody>();
            var bestByScore = new List<RuntimeCollectibleBody>[targetHalfUnits + 1];
            bestByScore[0] = new List<RuntimeCollectibleBody>();

            foreach (var body in bodies.OrderBy(item => item.StableInstanceId, StringComparer.Ordinal))
            {
                var value = body.ValueHalfUnits;
                if (value <= 0 || value > targetHalfUnits) continue;
                for (var score = targetHalfUnits - value; score >= 0; score--)
                {
                    var previous = bestByScore[score];
                    if (previous == null) continue;
                    var nextScore = score + value;
                    var candidate = new List<RuntimeCollectibleBody>(previous) { body };
                    if (bestByScore[nextScore] == null || candidate.Count < bestByScore[nextScore].Count)
                        bestByScore[nextScore] = candidate;
                }
            }

            return bestByScore[targetHalfUnits]?.ToArray();
        }

        private static void RecordGenerationStarts(
            ArenaMicroScene group,
            int targetGeneration,
            List<string> observedOrder,
            bool[] observedStarts,
            float[] revealStartedAt)
        {
            for (var index = 0; index < group.Bodies.Count; index++)
            {
                var body = group.Bodies[index];
                if (observedStarts[index] || body.Generation != targetGeneration) continue;
                Require(index == observedOrder.Count,
                    $"Reveal index {index} advanced before authored index {observedOrder.Count}.");
                observedStarts[index] = true;
                observedOrder.Add(body.StableInstanceId);
                revealStartedAt[index] = body.RevealStartedAt;
            }
        }

        private int[] SavedMaterialInstanceIds()
        {
            return session.CollectibleBodies
                .SelectMany(body => body.GetComponentsInChildren<Renderer>(true))
                .SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null)
                .Select(material => material.GetInstanceID())
                .Distinct()
                .OrderBy(instanceId => instanceId)
                .ToArray();
        }

        private void OnScoreCommitted(RuntimeCollectibleBody body, int valueHalfUnits)
        {
            if (body == captureBody) Metrics.scoreEventsForBody++;
            if (!committedBodyIds.Add(body.StableInstanceId)) duplicateScoreEvents++;
        }

        private void OnSnapshotChanged(GameplaySnapshot snapshot)
        {
            if (snapshot.level == lastObservedLevel) return;
            levelTransitionCount++;
            lastObservedLevel = snapshot.level;
        }

        private void ObserveLifecycle(CaptureLifecycleState state)
        {
            var value = state.ToString();
            if (lifecycleSequence.Count == 0 || lifecycleSequence[lifecycleSequence.Count - 1] != value)
                lifecycleSequence.Add(value);
        }

        private bool ContainsOrderedLifecycle()
        {
            var expected = new[]
            {
                CaptureLifecycleState.Grounded.ToString(),
                CaptureLifecycleState.RimContact.ToString(),
                CaptureLifecycleState.Falling.ToString(),
                CaptureLifecycleState.CaptureCommitted.ToString(),
                CaptureLifecycleState.Pooled.ToString()
            };
            var expectedIndex = 0;
            foreach (var observed in lifecycleSequence)
            {
                if (observed == expected[expectedIndex]) expectedIndex++;
                if (expectedIndex == expected.Length) return true;
            }
            return false;
        }

        private static void PlaceSavedBodyForCapture(RuntimeCollectibleBody body, Vector3 position)
        {
            if (!body.gameObject.activeSelf) body.gameObject.SetActive(true);
            body.transform.localScale = Vector3.one;
            body.transform.SetPositionAndRotation(position, Quaternion.identity);
            body.Body.position = position;
            body.Body.rotation = Quaternion.identity;
            body.Body.useGravity = true;
            body.Body.isKinematic = false;
            body.Body.constraints = RigidbodyConstraints.None;
            body.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.Body.linearVelocity = Vector3.zero;
            body.Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            body.Body.ResetCenterOfMass();
            body.Body.ResetInertiaTensor();
            body.Body.WakeUp();
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }

        private static float HorizontalDistance(Vector3 first, Vector3 second)
        {
            return Vector2.Distance(new Vector2(first.x, first.z), new Vector2(second.x, second.z));
        }

        private float SampleDiameterDivergence01()
        {
            var diameters = new[]
            {
                session.SavedVisualDiameterForValidation,
                EquivalentAuthoredDiameter(bindings.contactModifier.ContactCircleRadius),
                session.CaptureDiameter,
                session.CommitEligibilityDiameterForValidation
            };
            var maximum = diameters.Max();
            var minimum = diameters.Min();
            return maximum <= 0f ? 0f : (maximum - minimum) / maximum;
        }

        private static float EquivalentAuthoredDiameter(float physicalOpeningRadius)
        {
            return physicalOpeningRadius * GrowthCurve.BaseDiameter /
                   ApertureVisualContract.OuterRadius;
        }

        private void InitializeSoakBaselines()
        {
            SoakMetrics.scheduledRestartCount = ScheduledSoakRestarts;
            SoakMetrics.baselineSceneObjects = RestartMetrics.currentSceneObjects;
            SoakMetrics.currentSceneObjects = SoakMetrics.baselineSceneObjects;
            SoakMetrics.peakSceneObjects = SoakMetrics.baselineSceneObjects;
            SoakMetrics.baselineSceneComponents = RestartMetrics.currentSceneComponents;
            SoakMetrics.currentSceneComponents = SoakMetrics.baselineSceneComponents;
            SoakMetrics.peakSceneComponents = SoakMetrics.baselineSceneComponents;
            SoakMetrics.baselineContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;
            SoakMetrics.baselineHudBindOperations = bindings.hud.BindOperationCount;
            SoakMetrics.baselineHudListenerSlots = bindings.hud.ListenerSlotCount;
            SoakMetrics.baselineSnapshotSubscribers = session.SnapshotSubscriberCount;
            SoakMetrics.baselineScoreSubscribers = session.ScoreSubscriberCount;
            SoakMetrics.baselineSessionCoroutines = session.ActiveSessionCoroutineCount;
            SoakMetrics.baselineGrowthTweens = session.ActiveGrowthTweenCount;
            SoakMetrics.baselineScoreEvents = session.ScoreEventCount;
            SoakMetrics.browserPerformanceAuthoritative = Application.platform == RuntimePlatform.WebGLPlayer;
            SoakMetrics.performanceVerdictAuthority = SoakMetrics.browserPerformanceAuthoritative
                ? "browser-authoritative"
                : "editor-state-machine-only";
        }

        private void StartScopedLogObserver()
        {
            if (logObserverSubscribed) return;
            Application.logMessageReceived += OnScopedLogMessage;
            logObserverSubscribed = true;
        }

        private void StopScopedLogObserver()
        {
            if (!logObserverSubscribed) return;
            Application.logMessageReceived -= OnScopedLogMessage;
            logObserverSubscribed = false;
        }

        private void OnScopedLogMessage(string condition, string stackTrace, LogType type)
        {
            switch (type)
            {
                case LogType.Exception:
                    SoakMetrics.exceptionCount++;
                    break;
                case LogType.Error:
                    SoakMetrics.errorCount++;
                    break;
                case LogType.Assert:
                    SoakMetrics.assertCount++;
                    break;
            }
        }

        private void CreateStressClonesOnce()
        {
            Require(stressRoot == null && retiredStressRoot == null && stressClones.Count == 0,
                "Acceptance stress clones were already created.");
            var template = session.CollectibleBodies
                .Where(body => body != null && body.Body != null &&
                               body.GetComponentsInChildren<MeshRenderer>(true).Length == 1)
                .Where(body => SavedTemplateVertexCount(body) > 0)
                .OrderBy(SavedTemplateVertexCount)
                .ThenBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .FirstOrDefault();
            Require(template != null,
                "No saved project-owned body with one MeshRenderer is available as the acceptance stress template.");
            Require(template.GetComponentsInChildren<MeshRenderer>(true).Length == 1,
                "Saved acceptance clone template must contain exactly one MeshRenderer.");

            stressRoot = new GameObject("PB_RC_AcceptanceStressBodies");
            SceneManager.MoveGameObjectToScene(stressRoot, SceneManager.GetActiveScene());
            var supportTopY = bindings.supportCollider.bounds.max.y;
            for (var index = 0; index < StressCloneCount; index++)
            {
                var position = StressClonePosition(index, supportTopY);
                var rotation = Quaternion.Euler(0f, (index * 37) % 360, 0f);
                var cloneObject = Instantiate(template.gameObject, position, rotation, stressRoot.transform);
                cloneObject.name = $"PB_RC_StressBody_{index + 1:000}";
                cloneObject.transform.localScale = Vector3.one;
                var clone = cloneObject.GetComponent<RuntimeCollectibleBody>();
                Require(clone != null && clone.Body != null,
                    $"Acceptance stress clone {index + 1} lost its semantic body/Rigidbody.");
                clone.Configure($"acceptance-stress-{index + 1:000}", CapturePolicy.PhysicalAperture,
                    clone.Body, clone.Collectible);
                clone.Body.linearVelocity = Vector3.zero;
                clone.Body.angularVelocity = Vector3.zero;
                cloneObject.SetActive(false);
                stressClones.Add(clone);
            }
            StressMetrics.acceptanceClonesCreated = stressClones.Count;
            StressMetrics.cloneCreationPasses = 1;
            StressMetrics.clonedFromSavedProjectOwnedTemplate = true;
            StressMetrics.templateStableId = template.Collectible.definition.stableId;
            Physics.SyncTransforms();
            UpdateResourcePeaks();
        }

        private static int SavedTemplateVertexCount(RuntimeCollectibleBody body)
        {
            return body.GetComponentsInChildren<MeshFilter>(true)
                .Where(filter => filter.sharedMesh != null)
                .Sum(filter => filter.sharedMesh.vertexCount);
        }

        private void ConfigureStressCloneProfile(int activeCloneCount)
        {
            Require(stressClones.Count == StressCloneCount,
                $"Stress pool contains {stressClones.Count}, expected {StressCloneCount} reusable clones.");
            var supportTopY = bindings.supportCollider.bounds.max.y;
            for (var index = 0; index < stressClones.Count; index++)
            {
                var clone = stressClones[index];
                var active = index < activeCloneCount;
                if (!active)
                {
                    clone.Body.linearVelocity = Vector3.zero;
                    clone.Body.angularVelocity = Vector3.zero;
                    clone.gameObject.SetActive(false);
                    continue;
                }
                if (!clone.gameObject.activeSelf) clone.gameObject.SetActive(true);
                var position = StressClonePosition(index, supportTopY);
                var rotation = Quaternion.Euler(0f, (index * 37) % 360, 0f);
                clone.transform.SetPositionAndRotation(position, rotation);
                clone.Body.position = position;
                clone.Body.rotation = rotation;
                clone.Body.linearVelocity = Vector3.zero;
                clone.Body.angularVelocity = Vector3.zero;
                clone.Body.WakeUp();
            }
            StressMetrics.deterministicCloneResets++;
            Physics.SyncTransforms();
            UpdateResourcePeaks();
        }

        private void ResetAllStressClonesDeterministically()
        {
            ConfigureStressCloneProfile(StressCloneCount);
        }

        private static Vector3 StressClonePosition(int index, float supportTopY)
        {
            var column = index % 10;
            var row = index / 10;
            return new Vector3(-5.4f + column * 1.2f, supportTopY, -4.2f + row * 1.2f);
        }

        private void CaptureProfileMetrics(
            RcStressProfileMetrics metrics,
            string profile,
            int expectedSemanticBodies,
            int meshRendererLimit,
            int fixedStepsObserved)
        {
            metrics.profile = profile;
            metrics.expectedSemanticBodies = expectedSemanticBodies;
            metrics.activeSemanticBodies = 0;
            metrics.activeDynamicBodies = 0;
            metrics.finiteBodies = 0;
            metrics.nanOrInfinityBodies = 0;
            metrics.meshRenderers = 0;
            metrics.meshRendererLimit = meshRendererLimit;
            metrics.fixedStepsObserved = fixedStepsObserved;
            AccumulateProfileMetrics(session.CollectibleBodies, metrics);
            AccumulateProfileMetrics(stressClones, metrics);
        }

        private static void AccumulateProfileMetrics(
            IEnumerable<RuntimeCollectibleBody> bodies,
            RcStressProfileMetrics metrics)
        {
            foreach (var body in bodies)
            {
                if (body == null || !body.gameObject.activeInHierarchy) continue;
                metrics.activeSemanticBodies++;
                if (body.Body != null && !body.Body.isKinematic) metrics.activeDynamicBodies++;
                if (body.Body != null && IsFinite(body.Body.position) &&
                    IsFinite(body.Body.linearVelocity) && IsFinite(body.Body.angularVelocity))
                    metrics.finiteBodies++;
                else
                    metrics.nanOrInfinityBodies++;
                metrics.meshRenderers += body.GetComponentsInChildren<MeshRenderer>(false).Length;
            }
        }

        private static bool ProfilePasses(RcStressProfileMetrics metrics)
        {
            return metrics.activeSemanticBodies == metrics.expectedSemanticBodies &&
                   metrics.activeDynamicBodies == metrics.expectedSemanticBodies &&
                   metrics.finiteBodies == metrics.expectedSemanticBodies &&
                   metrics.nanOrInfinityBodies == 0 &&
                   metrics.meshRenderers <= metrics.meshRendererLimit;
        }

        private static string ProfileFailure(RcStressProfileMetrics metrics)
        {
            return $"{metrics.profile} failed: semantic={metrics.activeSemanticBodies}/{metrics.expectedSemanticBodies}, " +
                   $"dynamic={metrics.activeDynamicBodies}, finite={metrics.finiteBodies}, " +
                   $"nanInf={metrics.nanOrInfinityBodies}, renderers={metrics.meshRenderers}/{metrics.meshRendererLimit}.";
        }

        private int CountNonFiniteActiveSemanticBodies()
        {
            var count = 0;
            for (var index = 0; index < session.CollectibleBodies.Count; index++)
            {
                var body = session.CollectibleBodies[index];
                if (IsActiveBodyNonFinite(body)) count++;
            }
            for (var index = 0; index < stressClones.Count; index++)
            {
                if (IsActiveBodyNonFinite(stressClones[index])) count++;
            }
            return count;
        }

        private static bool IsActiveBodyNonFinite(RuntimeCollectibleBody body)
        {
            if (body == null || !body.gameObject.activeInHierarchy) return false;
            return body.Body == null || !IsFinite(body.Body.position) ||
                   !IsFinite(body.Body.linearVelocity) || !IsFinite(body.Body.angularVelocity);
        }

        private void ApplyDeterministicDirtyState(int restartIndex)
        {
            var tipped = session.CollectibleBodies[restartIndex % session.CollectibleBodies.Count];
            var disabled = session.CollectibleBodies[(restartIndex + 17) % session.CollectibleBodies.Count];
            var dirtyPosition = tipped.SpawnPosition + new Vector3(0.08f, 0.30f, -0.06f);
            var dirtyRotation = Quaternion.Euler(18f + restartIndex, (restartIndex * 29) % 360, 11f);
            tipped.gameObject.SetActive(true);
            tipped.transform.SetPositionAndRotation(dirtyPosition, dirtyRotation);
            tipped.Body.position = dirtyPosition;
            tipped.Body.rotation = dirtyRotation;
            tipped.Body.linearVelocity = new Vector3(0.35f, -0.20f, 0.15f);
            tipped.Body.angularVelocity = new Vector3(0.4f, 0.2f, -0.3f);
            tipped.Body.WakeUp();
            if (disabled != tipped) disabled.gameObject.SetActive(false);
            session.SetAperturePositionForValidation(new Vector2(-2f + restartIndex * 0.35f, -7.5f));
            session.SetApertureDiameterForValidation(GrowthCurve.DiameterForLevel(2));
            Physics.SyncTransforms();
        }

        private void ValidateSoakRestartInvariant(int restartIndex)
        {
            Require(session.Snapshot.scoreHalfUnits == 0 && session.Snapshot.level == 1,
                $"Soak restart {restartIndex + 1} did not restore 0/L1.");
            Require(session.CollectibleBodies.Count == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount &&
                    session.ActiveBodyCount == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount &&
                    session.CollectibleBodies.All(body => body.State == CaptureLifecycleState.Grounded && !body.ScoreCommitted),
                $"Soak restart {restartIndex + 1} did not restore {PolarityArenaSession.ProductionRuntimeCollectibleBodyCount} active Grounded runtime bodies.");
            Require(session.ScoreEventCount == 0 && session.ActiveGrowthTweenCount == 0 &&
                    Mathf.Abs(session.VisualDiameter - GrowthCurve.BaseDiameter) <= 0.0001f &&
                    Mathf.Abs(session.CaptureDiameter - GrowthCurve.BaseDiameter) <= 0.0001f,
                $"Soak restart {restartIndex + 1} retained score/growth state.");
            Require(bindings.contactModifier.ObservedSupportContactCount == 0 &&
                    bindings.contactModifier.IgnoredContactCount == 0 &&
                    bindings.contactModifier.RetainedContactCount == 0,
                $"Soak restart {restartIndex + 1} did not reset contact diagnostics.");
            Require(bindings.contactModifier.ActiveSubscriptionCount == SoakMetrics.baselineContactSubscriptions &&
                    bindings.hud.BindOperationCount == SoakMetrics.baselineHudBindOperations &&
                    bindings.hud.ListenerSlotCount == SoakMetrics.baselineHudListenerSlots &&
                    session.SnapshotSubscriberCount == SoakMetrics.baselineSnapshotSubscribers &&
                    session.ScoreSubscriberCount == SoakMetrics.baselineScoreSubscribers,
                $"Soak restart {restartIndex + 1} changed listener/subscription counts.");
            Require(baselineBodyInstanceIds.SequenceEqual(
                    session.CollectibleBodies.Select(body => body.GetInstanceID())),
                $"Soak restart {restartIndex + 1} changed saved body instance order.");
            Require(Mathf.Abs(Time.timeScale - 1f) <= 0.0001f,
                $"Soak restart {restartIndex + 1} left Time.timeScale={Time.timeScale:F3}.");
            var profile = new RcStressProfileMetrics();
            CaptureProfileMetrics(profile, $"SOAK{StressExpectedBodyCount}",
                StressExpectedBodyCount, StressExpectedBodyCount + ProfileRendererHeadroom, 0);
            Require(ProfilePasses(profile),
                $"Soak restart {restartIndex + 1}: {ProfileFailure(profile)}");
        }

        private void StartPerformanceSampling()
        {
            fixedBacklogSamples.Clear();
            renderedFpsSamples.Clear();
            fixedStepsSinceRenderedFrame = 0;
            performanceSampling = true;
        }

        private void StopPerformanceSamplingAndPopulateMetrics()
        {
            performanceSampling = false;
            SoakMetrics.renderedFrameSamples = fixedBacklogSamples.Count;
            if (fixedBacklogSamples.Count > 0)
            {
                var sortedBacklogs = fixedBacklogSamples.ToArray();
                Array.Sort(sortedBacklogs);
                var p99Index = Mathf.Clamp(Mathf.CeilToInt(sortedBacklogs.Length * 0.99f) - 1,
                    0, sortedBacklogs.Length - 1);
                SoakMetrics.fixedBacklogP99 = sortedBacklogs[p99Index];
                SoakMetrics.framesWithFixedBacklogAboveTwo = fixedBacklogSamples.Count(value => value > 2);
                SoakMetrics.fixedBacklogAboveTwoRatio =
                    SoakMetrics.framesWithFixedBacklogAboveTwo / (float)fixedBacklogSamples.Count;
            }
            if (renderedFpsSamples.Count > 0)
            {
                var sortedFps = renderedFpsSamples.ToArray();
                Array.Sort(sortedFps);
                var middle = sortedFps.Length / 2;
                SoakMetrics.medianRenderedFps = sortedFps.Length % 2 == 0
                    ? (sortedFps[middle - 1] + sortedFps[middle]) * 0.5f
                    : sortedFps[middle];
            }
            SoakMetrics.fixedBacklogPass = fixedBacklogSamples.Count > 0 &&
                                           SoakMetrics.fixedBacklogP99 <= 2 &&
                                           SoakMetrics.fixedBacklogAboveTwoRatio <= 0.01f;
            SoakMetrics.medianFpsPass = renderedFpsSamples.Count > 0 &&
                                        float.IsFinite(SoakMetrics.medianRenderedFps) &&
                                        SoakMetrics.medianRenderedFps >= 30f;
        }

        private void UpdateResourcePeaks()
        {
            var scene = SceneManager.GetActiveScene();
            var objects = SceneObjectCount(scene);
            var components = SceneComponentCount(scene);
            SoakMetrics.peakSceneObjects = Mathf.Max(SoakMetrics.peakSceneObjects, objects);
            SoakMetrics.peakSceneComponents = Mathf.Max(SoakMetrics.peakSceneComponents, components);
        }

        private void PopulateSoakLiveMetrics()
        {
            var scene = SceneManager.GetActiveScene();
            SoakMetrics.currentSceneObjects = SceneObjectCount(scene);
            SoakMetrics.currentSceneComponents = SceneComponentCount(scene);
            SoakMetrics.currentContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;
            SoakMetrics.currentHudBindOperations = bindings.hud.BindOperationCount;
            SoakMetrics.currentHudListenerSlots = bindings.hud.ListenerSlotCount;
            SoakMetrics.currentSnapshotSubscribers = session.SnapshotSubscriberCount;
            SoakMetrics.currentScoreSubscribers = session.ScoreSubscriberCount;
            SoakMetrics.currentSessionCoroutines = session.ActiveSessionCoroutineCount;
            SoakMetrics.currentGrowthTweens = session.ActiveGrowthTweenCount;
            SoakMetrics.currentScoreEvents = session.ScoreEventCount;
        }

        private void PopulateSoakTerminalMetrics()
        {
            var scene = SceneManager.GetActiveScene();
            SoakMetrics.currentSceneObjects = SceneObjectCount(scene);
            SoakMetrics.currentSceneComponents = SceneComponentCount(scene);
            SoakMetrics.currentContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;
            SoakMetrics.currentHudBindOperations = bindings.hud.BindOperationCount;
            SoakMetrics.currentHudListenerSlots = bindings.hud.ListenerSlotCount;
            SoakMetrics.currentSnapshotSubscribers = session.SnapshotSubscriberCount;
            SoakMetrics.currentScoreSubscribers = session.ScoreSubscriberCount;
            SoakMetrics.currentSessionCoroutines = session.ActiveSessionCoroutineCount;
            SoakMetrics.currentGrowthTweens = session.ActiveGrowthTweenCount;
            SoakMetrics.currentScoreEvents = session.ScoreEventCount;
            SoakMetrics.logObserverRemovedAtTerminal = !logObserverSubscribed;
            SoakMetrics.stressObjectsRemovedAtTerminal =
                stressRoot == null && retiredStressRoot == null && stressClones.Count == 0 &&
                SoakMetrics.currentSceneObjects == SoakMetrics.baselineSceneObjects &&
                SoakMetrics.currentSceneComponents == SoakMetrics.baselineSceneComponents;
            SoakMetrics.savedBodyOrderStable = baselineBodyInstanceIds.SequenceEqual(
                session.CollectibleBodies.Select(body => body.GetInstanceID()));
            SoakMetrics.terminalSavedActiveBodies = session.ActiveBodyCount;
            SoakMetrics.terminalSavedGroundedBodies = session.CollectibleBodies.Count(body =>
                body.State == CaptureLifecycleState.Grounded && !body.ScoreCommitted);
        }

        private void ValidateSoakTerminalMetrics()
        {
            Require(SoakMetrics.currentSceneObjects == SoakMetrics.baselineSceneObjects &&
                    SoakMetrics.currentSceneComponents == SoakMetrics.baselineSceneComponents,
                $"Transient stress cleanup leaked scene resources: objects " +
                $"{SoakMetrics.baselineSceneObjects}→{SoakMetrics.currentSceneObjects} " +
                $"(peak {SoakMetrics.peakSceneObjects}), components " +
                $"{SoakMetrics.baselineSceneComponents}→{SoakMetrics.currentSceneComponents} " +
                $"(peak {SoakMetrics.peakSceneComponents}).");
            Require(SoakMetrics.currentContactSubscriptions == SoakMetrics.baselineContactSubscriptions &&
                    SoakMetrics.currentHudBindOperations == SoakMetrics.baselineHudBindOperations &&
                    SoakMetrics.currentHudListenerSlots == SoakMetrics.baselineHudListenerSlots &&
                    SoakMetrics.currentSnapshotSubscribers == SoakMetrics.baselineSnapshotSubscribers &&
                    SoakMetrics.currentScoreSubscribers == SoakMetrics.baselineScoreSubscribers,
                "Terminal soak listener/subscription counts differ from baseline.");
            Require(SoakMetrics.currentSessionCoroutines == SoakMetrics.baselineSessionCoroutines &&
                    SoakMetrics.currentGrowthTweens == SoakMetrics.baselineGrowthTweens &&
                    SoakMetrics.currentScoreEvents == SoakMetrics.baselineScoreEvents,
                "Terminal soak coroutine/tween/event diagnostics differ from baseline.");
            Require(SoakMetrics.logObserverRemovedAtTerminal && SoakMetrics.stressObjectsRemovedAtTerminal,
                "Terminal soak cleanup left its log observer or transient stress objects alive.");
            Require(SoakMetrics.savedBodyOrderStable &&
                    SoakMetrics.terminalSavedActiveBodies == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount &&
                    SoakMetrics.terminalSavedGroundedBodies == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount,
                $"Terminal soak state did not preserve the runtime {PolarityArenaSession.ProductionRuntimeCollectibleBodyCount}-body baseline.");
            Require(session.Snapshot.scoreHalfUnits == 0 && session.Snapshot.level == 1 &&
                    Mathf.Abs(Time.timeScale - 1f) <= 0.0001f,
                "Terminal soak state did not preserve score0/L1/timeScale1.");
        }

        private void PopulateRestartMetrics()
        {
            var scene = SceneManager.GetActiveScene();
            RestartMetrics.scoreHalfUnits = session.Snapshot.scoreHalfUnits;
            RestartMetrics.level = session.Snapshot.level;
            RestartMetrics.registeredBodies = session.CollectibleBodies.Count;
            RestartMetrics.activeBodies = session.ActiveBodyCount;
            RestartMetrics.groundedBodies = session.CollectibleBodies.Count(body =>
                body.State == CaptureLifecycleState.Grounded && !body.ScoreCommitted);
            RestartMetrics.pooledBodies = session.PooledBodyCount;
            RestartMetrics.observedSupportContacts = bindings.contactModifier.ObservedSupportContactCount;
            RestartMetrics.ignoredSupportContacts = bindings.contactModifier.IgnoredContactCount;
            RestartMetrics.retainedSupportContacts = bindings.contactModifier.RetainedContactCount;
            RestartMetrics.currentContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;
            RestartMetrics.currentHudBindOperations = bindings.hud.BindOperationCount;
            RestartMetrics.currentHudListenerSlots = bindings.hud.ListenerSlotCount;
            RestartMetrics.currentSnapshotSubscribers = session.SnapshotSubscriberCount;
            RestartMetrics.currentScoreSubscribers = session.ScoreSubscriberCount;
            RestartMetrics.currentSceneObjects = SceneObjectCount(scene);
            RestartMetrics.currentSceneComponents = SceneComponentCount(scene);
            RestartMetrics.bodyInstanceOrderStable = baselineBodyInstanceIds != null &&
                                                     baselineBodyInstanceIds.SequenceEqual(
                                                         session.CollectibleBodies.Select(body => body.GetInstanceID()));
            RestartMetrics.maximumLinearSpeed = session.CollectibleBodies.Max(body => body.Body.linearVelocity.magnitude);
            RestartMetrics.maximumAngularSpeed = session.CollectibleBodies.Max(body => body.Body.angularVelocity.magnitude);
            RestartMetrics.contactCircleCenterError = Vector2.Distance(
                new Vector2(bindings.contactModifier.ContactCircleCenter.x,
                    bindings.contactModifier.ContactCircleCenter.z),
                session.SpawnXZ);
            RestartMetrics.contactCircleRadiusError = Mathf.Abs(
                bindings.contactModifier.ContactCircleRadius - ApertureVisualContract.OuterRadius);
            RestartMetrics.timeScale = Time.timeScale;
        }

        private void ValidateRestartMetrics()
        {
            Require(RestartMetrics.scoreHalfUnits == 0 && RestartMetrics.level == 1,
                $"Restart restored score/L{RestartMetrics.level} as {RestartMetrics.scoreHalfUnits} half-units instead of 0/L1.");
            Require(RestartMetrics.registeredBodies == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount &&
                    RestartMetrics.activeBodies == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount &&
                    RestartMetrics.groundedBodies == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount && RestartMetrics.pooledBodies == 0,
                $"Restart body state mismatch: registered={RestartMetrics.registeredBodies}, active={RestartMetrics.activeBodies}, " +
                $"grounded={RestartMetrics.groundedBodies}, pooled={RestartMetrics.pooledBodies}.");
            Require(RestartMetrics.observedSupportContacts == 0 &&
                    RestartMetrics.ignoredSupportContacts == 0 &&
                    RestartMetrics.retainedSupportContacts == 0,
                $"Restart did not reset contact diagnostics: ({RestartMetrics.observedSupportContacts}," +
                $"{RestartMetrics.ignoredSupportContacts},{RestartMetrics.retainedSupportContacts}).");
            Require(RestartMetrics.currentContactSubscriptions == RestartMetrics.baselineContactSubscriptions,
                "Restart changed ContactModify subscription count.");
            Require(RestartMetrics.currentHudBindOperations == RestartMetrics.baselineHudBindOperations &&
                    RestartMetrics.currentHudListenerSlots == RestartMetrics.baselineHudListenerSlots,
                "Restart changed HUD bind/listener counts.");
            Require(RestartMetrics.currentSnapshotSubscribers == RestartMetrics.baselineSnapshotSubscribers &&
                    RestartMetrics.currentScoreSubscribers == RestartMetrics.baselineScoreSubscribers,
                "Acceptance listeners were not removed before restart completion.");
            Require(RestartMetrics.currentSceneObjects == RestartMetrics.baselineSceneObjects &&
                    RestartMetrics.currentSceneComponents == RestartMetrics.baselineSceneComponents,
                $"Mechanics stage grew scene objects/components: objects {RestartMetrics.baselineSceneObjects}→{RestartMetrics.currentSceneObjects}, " +
                $"components {RestartMetrics.baselineSceneComponents}→{RestartMetrics.currentSceneComponents}.");
            Require(RestartMetrics.bodyInstanceOrderStable,
                $"Restart changed the runtime {PolarityArenaSession.ProductionRuntimeCollectibleBodyCount}-body instance order.");
            Require(RestartMetrics.maximumLinearSpeed < 0.001f && RestartMetrics.maximumAngularSpeed < 0.001f,
                $"Restart left body velocity: linear={RestartMetrics.maximumLinearSpeed:F6}, angular={RestartMetrics.maximumAngularSpeed:F6}.");
            Require(RestartMetrics.contactCircleCenterError <= 0.001f &&
                    RestartMetrics.contactCircleRadiusError <= 0.001f,
                $"Restart contact circle mismatch: center={RestartMetrics.contactCircleCenterError:F6}, " +
                $"radius={RestartMetrics.contactCircleRadiusError:F6}.");
            Require(Mathf.Abs(RestartMetrics.timeScale - 1f) <= 0.0001f,
                $"Restart left Time.timeScale={RestartMetrics.timeScale:F3}.");
            Require(session.ScoreEventCount == 0 && session.ActiveGrowthTweenCount == 0,
                "Restart did not clear score-event or growth-tween state.");
            Require(Mathf.Abs(session.VisualDiameter - GrowthCurve.BaseDiameter) <= 0.0001f &&
                    Mathf.Abs(session.CaptureDiameter - GrowthCurve.BaseDiameter) <= 0.0001f,
                "Restart did not restore L1 visual/capture diameters.");
            Require(session.PresentationState == ArenaPresentationState.Playing &&
                    bindings.hud.State == ArenaPresentationState.Playing,
                "Restart did not restore the Playing presentation state.");
            Require(bindings.contactModifier.SupportCollider.hasModifiableContacts,
                "Restart lost the support collider modifiable-contact flag.");
            Require(session.CollectibleBodies.All(body =>
                    IsFinite(body.Body.position) && IsFinite(body.Body.linearVelocity) && IsFinite(body.Body.angularVelocity)),
                "Restart produced a non-finite saved body transform or velocity.");
        }

        private static int SceneObjectCount(Scene scene)
        {
            return scene.GetRootGameObjects().Sum(root =>
                root.GetComponentsInChildren<Transform>(true).Length);
        }

        private static int SceneComponentCount(Scene scene)
        {
            return scene.GetRootGameObjects().Sum(root =>
                root.GetComponentsInChildren<Component>(true).Length);
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }

        private void PublishCaptureMilestone()
        {
            captureMilestonePassed = true;
            publisher.PublishCaptureStatus("CAPTURE_PASS", Metrics, Array.Empty<string>());
            Debug.Log(
                $"PB RC CAPTURE PASS: movement={Metrics.movementDisplacement:F3}m/{Metrics.movementSeconds:F3}s; " +
                $"body={Metrics.savedBodyId}; contacts=({Metrics.observedSupportContacts},{Metrics.ignoredSupportContacts},{Metrics.retainedSupportContacts}); " +
                $"lifecycle={string.Join(">", Metrics.lifecycleSequence)}; capture={Metrics.captureSeconds:F3}s; " +
                $"pool={Metrics.poolSeconds:F3}s; scoreEvents={Metrics.scoreEventsForBody}; scoreHalfUnits={Metrics.scoreHalfUnits}");
        }

        private void PublishMechanicsMilestone()
        {
            CleanupSubscription();
            mechanicsMilestonePassed = true;
            publisher.PublishMechanicsStatus("MECHANICS_PASS", Metrics, GrowthMetrics,
                PresentationMetrics, RestartMetrics, Array.Empty<string>());
            Debug.Log(
                $"PB RC MECHANICS PASS: physicalScore={GrowthMetrics.scoreBeforeAdditionalCommits}→{GrowthMetrics.scoreAfterAdditionalCommits}; " +
                $"additionalCommits={GrowthMetrics.additionalPhysicalCommits}; unique={GrowthMetrics.uniqueCommittedBodyIds}; " +
                $"transition=L{GrowthMetrics.levelBefore}→L{GrowthMetrics.levelAfter}/{GrowthMetrics.levelTransitionCount}; " +
                $"tween={GrowthMetrics.tweenSeconds:F3}s; diameterDivergence={GrowthMetrics.maximumDiameterDivergence01 * 100f:F3}%; " +
                $"pauseResume=pass; restart={RestartMetrics.scoreHalfUnits}/L{RestartMetrics.level}/" +
                $"{RestartMetrics.activeBodies}active; diagnostics=({RestartMetrics.observedSupportContacts}," +
                $"{RestartMetrics.ignoredSupportContacts},{RestartMetrics.retainedSupportContacts}); " +
                $"sceneObjects={RestartMetrics.baselineSceneObjects}→{RestartMetrics.currentSceneObjects}; " +
                $"sceneComponents={RestartMetrics.baselineSceneComponents}→{RestartMetrics.currentSceneComponents}");
        }

        private void PublishClusterMilestone()
        {
            clusterMilestonePassed = true;
            publisher.PublishClusterStatus("CLUSTER_PASS", ClusterMetrics, Array.Empty<string>());
            Debug.Log(
                $"PB RC CLUSTER PASS: group={ClusterMetrics.clusterId}/{ClusterMetrics.memberCount}; " +
                $"nMinusOne={ClusterMetrics.nMinusOneObservationSeconds:F3}s; " +
                $"cooldown={ClusterMetrics.cooldownObservedSeconds:F3}s; " +
                $"clearance={ClusterMetrics.firstClearanceObservedSeconds:F3}s; " +
                $"lateBlock={ClusterMetrics.lateBlockerHeldSeconds:F3}s/retry{ClusterMetrics.retryClearanceObservedSeconds:F3}s; " +
                $"generations={ClusterMetrics.completedGenerations}; scoreEvents={ClusterMetrics.repeatedScoreEvents}; " +
                $"ledger={ClusterMetrics.retainedScoreIdentityEntries}/{ClusterMetrics.successfulScoreCommits}; " +
                $"cadenceMin={ClusterMetrics.minimumRevealCadenceSeconds:F3}s; " +
                $"objects={ClusterMetrics.baselineSceneObjects}→{ClusterMetrics.currentSceneObjects}; " +
                $"components={ClusterMetrics.baselineSceneComponents}→{ClusterMetrics.currentSceneComponents}; " +
                $"restart={ClusterMetrics.restartActiveBodies}active/{ClusterMetrics.restartGroundedBodies}grounded");
        }

        private void CompleteAcceptanceSuccess()
        {
            CleanupSubscription();
            StopScopedLogObserver();
            performanceSampling = false;
            Succeeded = true;
            IsComplete = true;
            runningRoutine = null;
            publisher.PublishAcceptanceStatus("PASS", StressMetrics, SoakMetrics, Array.Empty<string>());
            Debug.Log(
                $"PB RC ACCEPTANCE PASS: normal={StressMetrics.normal64.activeSemanticBodies} bodies/" +
                $"{StressMetrics.normal64.meshRenderers} renderers; stress={StressMetrics.stress128.activeSemanticBodies} bodies/" +
                $"{StressMetrics.stress128.meshRenderers} renderers; soak={SoakMetrics.elapsedSeconds:F3}/" +
                $"{SoakMetrics.targetSeconds:F3}s; restarts={SoakMetrics.completedRestartCount}/{ScheduledSoakRestarts}; " +
                $"logs={SoakMetrics.exceptionCount}/{SoakMetrics.errorCount}/{SoakMetrics.assertCount}; " +
                $"caughtExceptions={SoakMetrics.caughtStateMachineExceptionCount}; " +
                $"nanInf={SoakMetrics.nanOrInfinityCount}; backlogP99={SoakMetrics.fixedBacklogP99}; " +
                $"backlogAbove2={SoakMetrics.fixedBacklogAboveTwoRatio * 100f:F3}%; medianFps={SoakMetrics.medianRenderedFps:F2}; " +
                $"objects={SoakMetrics.baselineSceneObjects}→{SoakMetrics.currentSceneObjects} (peak {SoakMetrics.peakSceneObjects}); " +
                $"components={SoakMetrics.baselineSceneComponents}→{SoakMetrics.currentSceneComponents} (peak {SoakMetrics.peakSceneComponents}); " +
                $"authority={SoakMetrics.performanceVerdictAuthority}");
        }

        private void CompleteFailure(string failure)
        {
            CleanupSubscription();
            performanceSampling = false;
            StopScopedLogObserver();
            if (stressRoot != null) Destroy(stressRoot);
            stressRoot = null;
            retiredStressRoot = null;
            stressClones.Clear();
            if (!string.IsNullOrWhiteSpace(failure)) failures.Add(failure);
            Metrics.lifecycleSequence = lifecycleSequence.ToArray();
            if (bindings != null && bindings.contactModifier != null)
            {
                Metrics.observedSupportContacts = bindings.contactModifier.ObservedSupportContactCount;
                Metrics.ignoredSupportContacts = bindings.contactModifier.IgnoredContactCount;
                Metrics.retainedSupportContacts = bindings.contactModifier.RetainedContactCount;
            }
            IsComplete = true;
            Succeeded = false;
            runningRoutine = null;
            if (clusterMilestoneStarted && !clusterMilestonePassed)
                publisher.PublishClusterStatus("CLUSTER_FAIL", ClusterMetrics, failures.ToArray());
            else if (mechanicsMilestonePassed)
                publisher.PublishAcceptanceStatus("FAIL", StressMetrics, SoakMetrics, failures.ToArray());
            else if (captureMilestonePassed)
                publisher.PublishMechanicsStatus("FAIL", Metrics, GrowthMetrics,
                    PresentationMetrics, RestartMetrics, failures.ToArray());
            else
                publisher.PublishCaptureStatus("FAIL", Metrics, failures.ToArray());
            Debug.LogError("PB RC MECHANICS FAIL: " + string.Join(" | ", failures));
        }

        private void CleanupSubscription()
        {
            if (session == null) return;
            session.ScoreCommitted -= OnScoreCommitted;
            session.SnapshotChanged -= OnSnapshotChanged;
        }

        private void OnDestroy()
        {
            CleanupSubscription();
            StopScopedLogObserver();
            performanceSampling = false;
            if (stressRoot != null) Destroy(stressRoot);
            if (retiredStressRoot != null) Destroy(retiredStressRoot);
        }
    }
}
#endif
