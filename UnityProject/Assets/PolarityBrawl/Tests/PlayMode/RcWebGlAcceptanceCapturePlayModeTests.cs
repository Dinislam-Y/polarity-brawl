using System.Collections;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Acceptance;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class RcWebGlAcceptanceCapturePlayModeTests
    {
        [UnityTest, Timeout(150000)]
        public IEnumerator SavedSceneHarnessReachesTerminalPassThroughStressProfilesAndShortSoak()
        {
            Time.timeScale = 1f;
            foreach (var existing in Resources.FindObjectsOfTypeAll<RcAcceptanceStatusPublisher>())
                if (existing != null) Object.Destroy(existing.gameObject);
            yield return null;

            var load = SceneManager.LoadSceneAsync("PolarityArena_RC", LoadSceneMode.Single);
            Assert.That(load, Is.Not.Null);
            while (!load.isDone) yield return null;
            yield return null;

            var bindings = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true))
                .Single();
            bindings.ValidateOrThrow();
            var publisher = RcAcceptanceBootstrap.TryStartForUrl(
                "http://127.0.0.1/index.html?pbRcAcceptance=1&pbRcSoakSeconds=4");
            Assert.That(publisher, Is.Not.Null);
            var harness = publisher.GetComponent<RcWebGlAcceptanceHarness>();
            Assert.That(harness, Is.Not.Null, "Enabled publisher did not attach the saved-scene capture harness.");

            var timeoutAt = Time.realtimeSinceStartup + 120f;
            while (!harness.IsComplete && Time.realtimeSinceStartup < timeoutAt) yield return null;

            Assert.That(harness.IsComplete, Is.True, "Acceptance harness exceeded its 120-second Editor timeout.");
            Assert.That(harness.Succeeded, Is.True,
                "Mechanics harness failures: " + string.Join(" | ", harness.Failures));
            Assert.That(publisher.CurrentStatus.status, Is.EqualTo("PASS"));
            Assert.That(publisher.CurrentStatus.phase, Is.EqualTo("complete"));
            Assert.That(publisher.CurrentStatus.failures, Is.Empty);

            var metrics = publisher.CurrentStatus.capture;
            Assert.That(metrics, Is.Not.Null);
            Assert.That(metrics.sceneName, Is.EqualTo("PolarityArena_RC"));
            Assert.That(metrics.baselineRegisteredBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(metrics.baselineActiveBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(metrics.movementFinite, Is.True);
            Assert.That(metrics.movementDisplacement, Is.GreaterThan(0.10f));
            Assert.That(metrics.observedSupportContacts, Is.GreaterThan(0));
            Assert.That(metrics.ignoredSupportContacts, Is.GreaterThan(0));
            CollectionAssert.AreEqual(
                new[] { "Grounded", "RimContact", "Falling", "CaptureCommitted", "Pooled" },
                metrics.lifecycleSequence);
            Assert.That(metrics.scoreEventsForBody, Is.EqualTo(1));
            Assert.That(metrics.totalScoreEvents, Is.EqualTo(1));
            Assert.That(metrics.scoreHalfUnits, Is.EqualTo(metrics.savedBodyValueHalfUnits));
            Assert.That(metrics.bodyPooled, Is.True);

            var growth = publisher.CurrentStatus.growth;
            Assert.That(growth, Is.Not.Null);
            Assert.That(growth.scoreBeforeAdditionalCommits, Is.EqualTo(metrics.savedBodyValueHalfUnits));
            Assert.That(growth.scoreBeforeAdditionalCommits,
                Is.InRange(1, GrowthCurve.ThresholdHalfUnits[1] - 1));
            Assert.That(growth.scoreAfterAdditionalCommits,
                Is.EqualTo(GrowthCurve.ThresholdHalfUnits[1]));
            Assert.That(growth.additionalPhysicalCommits, Is.GreaterThan(0));
            Assert.That(growth.uniqueCommittedBodyIds, Is.EqualTo(growth.additionalPhysicalCommits + 1));
            Assert.That(growth.duplicateScoreEvents, Is.Zero);
            Assert.That(growth.levelBefore, Is.EqualTo(1));
            Assert.That(growth.levelAfter, Is.EqualTo(2));
            Assert.That(growth.levelTransitionCount, Is.EqualTo(1));
            Assert.That(growth.tweenSeconds, Is.InRange(0.20f, 0.60f));
            Assert.That(growth.tweenCompleted, Is.True);
            Assert.That(growth.maximumDiameterDivergence01, Is.LessThanOrEqualTo(0.02f));
            Assert.That(growth.finalVisualDiameter, Is.EqualTo(growth.targetDiameter).Within(0.0005f));
            Assert.That(growth.finalContactDiameter, Is.EqualTo(growth.targetDiameter).Within(growth.targetDiameter * 0.02f));
            Assert.That(growth.finalCaptureDiameter, Is.EqualTo(growth.targetDiameter).Within(growth.targetDiameter * 0.02f));

            var presentation = publisher.CurrentStatus.presentation;
            Assert.That(presentation.pauseStateObserved, Is.True);
            Assert.That(presentation.pausedTimeScale, Is.Zero);
            Assert.That(presentation.pausedPanelActive, Is.True);
            Assert.That(presentation.resumeStateObserved, Is.True);
            Assert.That(presentation.resumedTimeScale, Is.EqualTo(1f));
            Assert.That(presentation.pausedPanelInactiveAfterResume, Is.True);
            Assert.That(presentation.pauseControlActiveAfterResume, Is.True);

            var restart = publisher.CurrentStatus.restart;
            Assert.That(restart.scoreHalfUnits, Is.Zero);
            Assert.That(restart.level, Is.EqualTo(1));
            Assert.That(restart.registeredBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(restart.activeBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(restart.groundedBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(restart.pooledBodies, Is.Zero);
            Assert.That(restart.observedSupportContacts, Is.Zero);
            Assert.That(restart.ignoredSupportContacts, Is.Zero);
            Assert.That(restart.retainedSupportContacts, Is.Zero);
            Assert.That(restart.currentContactSubscriptions, Is.EqualTo(restart.baselineContactSubscriptions));
            Assert.That(restart.currentHudBindOperations, Is.EqualTo(restart.baselineHudBindOperations));
            Assert.That(restart.currentHudListenerSlots, Is.EqualTo(restart.baselineHudListenerSlots));
            Assert.That(restart.currentSnapshotSubscribers, Is.EqualTo(restart.baselineSnapshotSubscribers));
            Assert.That(restart.currentScoreSubscribers, Is.EqualTo(restart.baselineScoreSubscribers));
            Assert.That(restart.currentSceneObjects, Is.EqualTo(restart.baselineSceneObjects));
            Assert.That(restart.currentSceneComponents, Is.EqualTo(restart.baselineSceneComponents));
            Assert.That(restart.bodyInstanceOrderStable, Is.True);

            var cluster = publisher.CurrentStatus.clusterReplenishment;
            Assert.That(cluster, Is.Not.Null);
            var savedCluster = bindings.session.MicroScenes.Single(item => item.ClusterId == cluster.clusterId);
            Assert.That(savedCluster.ReplenishmentEnabled, Is.True);
            Assert.That(savedCluster.Bodies.Any(body =>
                body.IsCaptureEligible(GrowthCurve.BaseDiameter)), Is.True);
            var expectedClusterMembers = savedCluster.Bodies.Count;
            Assert.That(cluster.memberCount, Is.EqualTo(expectedClusterMembers));
            Assert.That(cluster.setupAuthority, Does.Contain("legal lifecycle fixture transitions"));
            Assert.That(cluster.lifecycleFixturePools,
                Is.EqualTo((expectedClusterMembers - 1) * 3));
            Assert.That(cluster.physicalScoringCaptures, Is.EqualTo(3));
            Assert.That(cluster.targetGenerations, Is.EqualTo(3));
            Assert.That(cluster.completedGenerations, Is.EqualTo(3));
            Assert.That(cluster.nMinusOneStayedLive, Is.True);
            Assert.That(cluster.nMinusOneObservationSeconds, Is.GreaterThanOrEqualTo(10f - 0.001f));
            Assert.That(cluster.cooldownObservedSeconds,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionEmptyCooldownSeconds - 0.001f));
            Assert.That(cluster.firstClearanceObservedSeconds,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionContinuousClearanceSeconds - 0.001f));
            Assert.That(cluster.nothingRevealedBeforeCooldown, Is.True);
            Assert.That(cluster.lateBlockerSuspended, Is.True);
            Assert.That(cluster.lateBlockerHidden, Is.True);
            Assert.That(cluster.lateBlockerGatedLaterStarts, Is.True);
            Assert.That(cluster.lateBlockerReverseObserved, Is.True);
            Assert.That(cluster.lateBlockerReverseMonotonic, Is.True);
            Assert.That(cluster.lateBlockerReverseActiveFixedSteps, Is.GreaterThanOrEqualTo(3));
            Assert.That(cluster.lateBlockerDeactivatedAtZeroScale, Is.True);
            Assert.That(cluster.retryClearanceObservedSeconds,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionContinuousClearanceSeconds - 0.001f));
            Assert.That(cluster.retryGenerationPreserved, Is.True);
            Assert.That(cluster.retryRestartedAtInitialScale, Is.True);
            Assert.That(cluster.retryTransitionObserved, Is.True);
            Assert.That(cluster.retryTransitionMonotonic, Is.True);
            Assert.That(cluster.retryTransitionActiveFixedSteps, Is.GreaterThanOrEqualTo(3));
            CollectionAssert.AreEqual(
                savedCluster.Bodies.Select(body => body.StableInstanceId).ToArray(),
                cluster.firstGenerationRevealOrder);
            Assert.That(cluster.deterministicRevealOrder, Is.True);
            Assert.That(cluster.minimumRevealCadenceSeconds,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionRevealCadenceSeconds - 0.001f));
            Assert.That(cluster.repeatedScoreEvents, Is.EqualTo(3));
            Assert.That(cluster.repeatedScoreOncePerGeneration, Is.True);
            Assert.That(cluster.successfulScoreCommits, Is.EqualTo(3));
            Assert.That(cluster.retainedScoreIdentityEntries, Is.EqualTo(1));
            Assert.That(cluster.ledgerBounded, Is.True);
            Assert.That(cluster.currentSceneObjects, Is.EqualTo(cluster.baselineSceneObjects));
            Assert.That(cluster.currentSceneComponents, Is.EqualTo(cluster.baselineSceneComponents));
            Assert.That(cluster.currentMaterialIdentities, Is.EqualTo(cluster.baselineMaterialIdentities));
            Assert.That(cluster.currentSnapshotSubscribers, Is.EqualTo(cluster.baselineSnapshotSubscribers));
            Assert.That(cluster.currentScoreSubscribers, Is.EqualTo(cluster.baselineScoreSubscribers));
            Assert.That(cluster.currentContactSubscriptions, Is.EqualTo(cluster.baselineContactSubscriptions));
            Assert.That(cluster.savedBodyInstancesStable, Is.True);
            Assert.That(cluster.resourcesBounded, Is.True);
            Assert.That(cluster.restartBaselineRestored, Is.True);
            Assert.That(cluster.restartScoreHalfUnits, Is.Zero);
            Assert.That(cluster.restartRetainedScoreIdentityEntries, Is.Zero);
            Assert.That(cluster.restartSuccessfulScoreCommits, Is.Zero);
            Assert.That(cluster.restartActiveBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(cluster.restartGroundedBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));

            var stress = publisher.CurrentStatus.stress;
            Assert.That(stress, Is.Not.Null);
            Assert.That(stress.acceptanceClonesCreated, Is.EqualTo(80));
            Assert.That(stress.cloneCreationPasses, Is.EqualTo(1));
            Assert.That(stress.deterministicCloneResets, Is.EqualTo(12));
            Assert.That(stress.clonedFromSavedProjectOwnedTemplate, Is.True);
            Assert.That(stress.templateStableId, Is.Not.Empty);
            Assert.That(bindings.session.CollectibleBodies.Any(body =>
                body.Collectible.definition.stableId == stress.templateStableId &&
                body.GetComponentsInChildren<MeshRenderer>(true).Length == 1), Is.True);
            var normalExpectedBodies = PolarityArenaSession.ProductionCollectibleBodyCount + 16;
            var stressExpectedBodies = PolarityArenaSession.ProductionCollectibleBodyCount + 80;
            Assert.That(stress.normal64.activeSemanticBodies, Is.EqualTo(normalExpectedBodies));
            Assert.That(stress.normal64.activeDynamicBodies, Is.EqualTo(normalExpectedBodies));
            Assert.That(stress.normal64.finiteBodies, Is.EqualTo(normalExpectedBodies));
            Assert.That(stress.normal64.nanOrInfinityBodies, Is.Zero);
            Assert.That(stress.normal64.meshRenderers, Is.LessThanOrEqualTo(normalExpectedBodies + 32));
            Assert.That(stress.normal64.passed, Is.True);
            Assert.That(stress.stress128.activeSemanticBodies, Is.EqualTo(stressExpectedBodies));
            Assert.That(stress.stress128.activeDynamicBodies, Is.EqualTo(stressExpectedBodies));
            Assert.That(stress.stress128.finiteBodies, Is.EqualTo(stressExpectedBodies));
            Assert.That(stress.stress128.nanOrInfinityBodies, Is.Zero);
            Assert.That(stress.stress128.meshRenderers, Is.LessThanOrEqualTo(stressExpectedBodies + 32));
            Assert.That(stress.stress128.passed, Is.True);

            var soak = publisher.CurrentStatus.soak;
            Assert.That(soak, Is.Not.Null);
            Assert.That(soak.targetSeconds, Is.EqualTo(4f).Within(0.001f));
            Assert.That(soak.elapsedSeconds, Is.GreaterThanOrEqualTo(soak.targetSeconds));
            Assert.That(soak.scheduledRestartCount, Is.EqualTo(10));
            Assert.That(soak.completedRestartCount, Is.EqualTo(10));
            Assert.That(soak.dirtyStateApplications, Is.EqualTo(10));
            Assert.That(soak.restartInvariantFailures, Is.Zero);
            Assert.That(soak.exceptionCount, Is.Zero);
            Assert.That(soak.caughtStateMachineExceptionCount, Is.Zero);
            Assert.That(soak.errorCount, Is.Zero);
            Assert.That(soak.assertCount, Is.Zero);
            Assert.That(soak.nanOrInfinityCount, Is.Zero);
            Assert.That(soak.performanceSampleCapacityExceeded, Is.False);
            Assert.That(soak.renderedFrameSamples, Is.GreaterThan(0));
            Assert.That(soak.fixedBacklogP99, Is.LessThanOrEqualTo(2));
            Assert.That(soak.fixedBacklogAboveTwoRatio, Is.LessThanOrEqualTo(0.01f));
            Assert.That(soak.fixedBacklogPass, Is.True);
            Assert.That(soak.medianRenderedFps, Is.GreaterThanOrEqualTo(30f));
            Assert.That(soak.medianFpsPass, Is.True);
            Assert.That(soak.browserPerformanceAuthoritative, Is.False);
            Assert.That(soak.performanceVerdictAuthority, Is.EqualTo("editor-state-machine-only"));
            Assert.That(soak.currentSceneObjects, Is.EqualTo(soak.baselineSceneObjects));
            Assert.That(soak.currentSceneComponents, Is.EqualTo(soak.baselineSceneComponents));
            Assert.That(soak.peakSceneObjects, Is.GreaterThan(soak.baselineSceneObjects));
            Assert.That(soak.peakSceneComponents, Is.GreaterThan(soak.baselineSceneComponents));
            Assert.That(soak.currentContactSubscriptions, Is.EqualTo(soak.baselineContactSubscriptions));
            Assert.That(soak.currentHudBindOperations, Is.EqualTo(soak.baselineHudBindOperations));
            Assert.That(soak.currentHudListenerSlots, Is.EqualTo(soak.baselineHudListenerSlots));
            Assert.That(soak.currentSnapshotSubscribers, Is.EqualTo(soak.baselineSnapshotSubscribers));
            Assert.That(soak.currentScoreSubscribers, Is.EqualTo(soak.baselineScoreSubscribers));
            Assert.That(soak.currentSessionCoroutines, Is.EqualTo(soak.baselineSessionCoroutines));
            Assert.That(soak.currentGrowthTweens, Is.EqualTo(soak.baselineGrowthTweens));
            Assert.That(soak.currentScoreEvents, Is.EqualTo(soak.baselineScoreEvents));
            Assert.That(soak.logObserverRemovedAtTerminal, Is.True);
            Assert.That(soak.stressObjectsRemovedAtTerminal, Is.True);
            Assert.That(soak.savedBodyOrderStable, Is.True);
            Assert.That(soak.terminalSavedActiveBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(soak.terminalSavedGroundedBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));

            CollectionAssert.AreEqual(new[]
            {
                "BOOTSTRAP", "CAPTURE_RUNNING", "CAPTURE_PASS", "GROWTH_RUNNING", "MECHANICS_PASS",
                "CLUSTER_RUNNING", "CLUSTER_PASS",
                "NORMAL64_RUNNING", "NORMAL64_PASS", "STRESS128_RUNNING", "STRESS128_PASS", "SOAK_RUNNING", "PASS"
            }, publisher.CurrentStatus.phaseHistory);

            var roundTrip = JsonUtility.FromJson<RcAcceptanceStatus>(publisher.LastPublishedJson);
            Assert.That(roundTrip.status, Is.EqualTo("PASS"));
            Assert.That(roundTrip.capture.savedBodyId, Is.EqualTo(metrics.savedBodyId));
            Assert.That(roundTrip.capture.ignoredSupportContacts, Is.EqualTo(metrics.ignoredSupportContacts));
            Assert.That(roundTrip.capture.scoreEventsForBody, Is.EqualTo(1));
            Assert.That(roundTrip.growth.scoreAfterAdditionalCommits, Is.EqualTo(30));
            Assert.That(roundTrip.restart.activeBodies, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(roundTrip.clusterReplenishment.completedGenerations, Is.EqualTo(3));
            Assert.That(roundTrip.clusterReplenishment.retainedScoreIdentityEntries, Is.EqualTo(1));
            Assert.That(roundTrip.stress.normal64.activeSemanticBodies,
                Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount + 16));
            Assert.That(roundTrip.stress.stress128.activeSemanticBodies,
                Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount + 80));
            Assert.That(roundTrip.soak.completedRestartCount, Is.EqualTo(10));
            Debug.Log(
                $"PB RC STRESS SOAK TEST PASS: movement={metrics.movementDisplacement:F3}m/{metrics.movementSeconds:F3}s; " +
                $"body={metrics.savedBodyId}; contacts=({metrics.observedSupportContacts},{metrics.ignoredSupportContacts},{metrics.retainedSupportContacts}); " +
                $"lifecycle={string.Join(">", metrics.lifecycleSequence)}; physicalScore={growth.scoreBeforeAdditionalCommits}→{growth.scoreAfterAdditionalCommits}; " +
                $"commits={growth.additionalPhysicalCommits}; tween={growth.tweenSeconds:F3}s; divergence={growth.maximumDiameterDivergence01 * 100f:F3}%; " +
                $"cluster={cluster.completedGenerations}gen/{cluster.repeatedScoreEvents}scores/{cluster.retainedScoreIdentityEntries}retained; " +
                $"profiles=({stress.normal64.activeSemanticBodies}/{stress.normal64.meshRenderers}," +
                $"{stress.stress128.activeSemanticBodies}/{stress.stress128.meshRenderers}); " +
                $"soak={soak.elapsedSeconds:F3}/{soak.targetSeconds:F3}s/{soak.completedRestartCount}restarts; " +
                $"backlogP99={soak.fixedBacklogP99}; above2={soak.fixedBacklogAboveTwoRatio * 100f:F3}%; medianFps={soak.medianRenderedFps:F2}; " +
                $"objects={soak.baselineSceneObjects}→{soak.currentSceneObjects}/peak{soak.peakSceneObjects}; " +
                $"components={soak.baselineSceneComponents}→{soak.currentSceneComponents}/peak{soak.peakSceneComponents}");

            Object.Destroy(publisher.gameObject);
            yield return null;
            Time.timeScale = 1f;
        }
    }
}
