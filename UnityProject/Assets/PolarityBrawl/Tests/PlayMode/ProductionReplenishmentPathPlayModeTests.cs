using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>Proves that a physically emptied saved group restores and its sleeping bodies remain recapturable.</summary>
    public sealed class ProductionReplenishmentPathPlayModeTests
    {
        [UnityTest, Timeout(180000)]
        public IEnumerator NaturallyGrownAperturePhysicallyCapturesTierSevenMountain()
        {
            yield return LoadReleaseCandidate();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var target = session.CollectibleBodies.Single(item =>
                item.StableInstanceId == "item-mountain-1-element-01");
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(target.Body.IsSleeping(), Is.True,
                "The authored mountain must begin as an ordinary sleeping production body.");
            Assert.That(target.IsCaptureEligible(session.CaptureDiameter), Is.False);
            var ordinarySpeed = session.CurrentSpeedMetresPerSecond;
            var targetScoreCommits = 0;
            void RecordTargetScore(RuntimeCollectibleBody body, int _)
            {
                if (body == target) targetScoreCommits++;
            }
            session.ScoreCommitted += RecordTargetScore;

            try
            {
                var observers = new Dictionary<RuntimeCollectibleBody, CaptureMetrics>
                {
                    [target] = new CaptureMetrics(target)
                };
                var progressionCaptures = 0;
                while (session.Snapshot.level < 7)
                {
                    var aperture = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                    var eligible = session.CollectibleBodies
                        .Where(item => item != target && item.gameObject.activeSelf &&
                                       item.State == CaptureLifecycleState.Grounded &&
                                       item.IsCaptureEligible(session.CaptureDiameter))
                        .OrderBy(item => Vector2.Distance(aperture,
                            new Vector2(item.Body.position.x, item.Body.position.z)))
                        .ToArray();
                    Assert.That(eligible, Is.Not.Empty,
                        $"Natural progression stalled before L7 at score={session.Snapshot.scoreHalfUnits}, " +
                        $"diameter={session.CaptureDiameter:F3}.");
                    var scoreBefore = session.ScoreEventCount;
                    yield return DriveAndCapture(session, eligible[0], observers, 20f);
                    Assert.That(session.ScoreEventCount, Is.GreaterThan(scoreBefore), eligible[0].StableInstanceId);
                    Assert.That(++progressionCaptures, Is.LessThanOrEqualTo(session.CollectibleBodies.Count),
                        "L7 required more than one first-fill pass through the authored body set.");
                }

                var growthDeadline = Time.fixedTime + GrowthCurve.TweenDuration + 1f;
                while (!target.IsCaptureEligible(session.CaptureDiameter) && Time.fixedTime < growthDeadline)
                {
                    yield return new WaitForFixedUpdate();
                    Observe(observers);
                }
                Assert.That(target.IsCaptureEligible(session.CaptureDiameter), Is.True,
                    "Natural L7 growth never made the authored mountain eligible.");

                observers[target] = new CaptureMetrics(target);
                yield return DriveAndCapture(session, target, observers, 24f);
                var metrics = observers[target];
                CollectionAssert.AreEqual(new[]
                {
                    CaptureLifecycleState.Grounded,
                    CaptureLifecycleState.RimContact,
                    CaptureLifecycleState.Falling,
                    CaptureLifecycleState.CaptureCommitted,
                    CaptureLifecycleState.Pooled
                }, metrics.States);
                Assert.That(metrics.MinimumBoundsY, Is.LessThan(metrics.InitialBoundsY - 0.30f));
                Assert.That(metrics.FallingFixedFrames, Is.GreaterThanOrEqualTo(3));
                Assert.That(targetScoreCommits, Is.EqualTo(1));
                Assert.That(session.CurrentSpeedMetresPerSecond, Is.EqualTo(ordinarySpeed).Within(0.0001f));
                Debug.Log($"PB PRODUCTION TIER-SEVEN MOUNTAIN CAPTURE PASS: progressionCaptures={progressionCaptures}; " +
                          $"scoreHalfUnits={session.Snapshot.scoreHalfUnits}; level={session.Snapshot.level}; " +
                          $"states={string.Join(">", metrics.States)}; fallingFixedFrames={metrics.FallingFixedFrames}; " +
                          $"descent={metrics.InitialBoundsY - metrics.MinimumBoundsY:F3}m; targetScoreCommits={targetScoreCommits}");
            }
            finally
            {
                session.ClearMoveIntentOverride();
                session.ScoreCommitted -= RecordTargetScore;
            }
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator NaturallyGrownL4AperturePhysicallyCapturesFishingHut()
        {
            yield return LoadReleaseCandidate();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var target = session.CollectibleBodies.Single(item =>
                item.StableInstanceId == "item-whole-fishing-hut-01");
            var naturalSleepDeadline = Time.time + 3f;
            while (!target.Body.IsSleeping() && Time.time < naturalSleepDeadline)
                yield return new WaitForFixedUpdate();
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(target.Body.IsSleeping(), Is.True,
                "The authored fishing hut must begin as an ordinary sleeping production body.");
            Assert.That(target.IsCaptureEligible(session.CaptureDiameter), Is.False);
            var ordinarySpeed = session.CurrentSpeedMetresPerSecond;
            var targetScoreCommits = 0;
            void RecordTargetScore(RuntimeCollectibleBody body, int _)
            {
                if (body == target) targetScoreCommits++;
            }
            session.ScoreCommitted += RecordTargetScore;

            try
            {
                var observers = new Dictionary<RuntimeCollectibleBody, CaptureMetrics>
                {
                    [target] = new CaptureMetrics(target)
                };
                var progressionCaptures = 0;
                while (session.Snapshot.level < 4)
                {
                    var aperture = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                    var eligible = session.CollectibleBodies
                        .Where(item => item != target && item.gameObject.activeSelf &&
                                       item.State == CaptureLifecycleState.Grounded &&
                                       item.IsCaptureEligible(session.CaptureDiameter) &&
                                       RouteAvoidsBodies(aperture,
                                           new Vector2(item.Body.position.x, item.Body.position.z),
                                           new[] { target }, session.CaptureDiameter))
                        .OrderBy(item => Vector2.Distance(aperture,
                            new Vector2(item.Body.position.x, item.Body.position.z)))
                        .ToArray();
                    Assert.That(eligible, Is.Not.Empty,
                        $"Natural progression stalled before the fishing-hut proof at " +
                        $"score={session.Snapshot.scoreHalfUnits}, diameter={session.CaptureDiameter:F3}.");
                    var scoreBefore = session.ScoreEventCount;
                    yield return DriveAndCapture(session, eligible[0], observers, 22f);
                    Assert.That(session.ScoreEventCount, Is.GreaterThan(scoreBefore), eligible[0].StableInstanceId);
                    Assert.That(++progressionCaptures, Is.LessThanOrEqualTo(session.CollectibleBodies.Count));
                }

                var growthDeadline = Time.fixedTime + GrowthCurve.TweenDuration + 1f;
                while (!target.IsCaptureEligible(session.CaptureDiameter) && Time.fixedTime < growthDeadline)
                {
                    yield return new WaitForFixedUpdate();
                    Observe(observers);
                }
                Assert.That(target.IsCaptureEligible(session.CaptureDiameter), Is.True,
                    "Natural L4 growth never made the authored fishing hut eligible.");
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                Assert.That(target.Body.IsSleeping(), Is.True,
                    "The protected fishing hut was disturbed before the ordinary player approach.");

                observers[target] = new CaptureMetrics(target, true);
                yield return DriveAndCapture(session, target, observers, 24f);
                var metrics = observers[target];
                CollectionAssert.AreEqual(new[]
                {
                    CaptureLifecycleState.Grounded,
                    CaptureLifecycleState.RimContact,
                    CaptureLifecycleState.Falling,
                    CaptureLifecycleState.CaptureCommitted,
                    CaptureLifecycleState.Pooled
                }, metrics.States);
                Assert.That(metrics.MinimumBoundsY, Is.LessThan(metrics.InitialBoundsY - 0.30f));
                Assert.That(metrics.FallingFixedFrames, Is.GreaterThanOrEqualTo(3));
                Assert.That(targetScoreCommits, Is.EqualTo(1));
                Assert.That(session.CurrentSpeedMetresPerSecond, Is.EqualTo(ordinarySpeed).Within(0.0001f));
                Debug.Log($"PB PRODUCTION FISHING-HUT CAPTURE PASS: " +
                          $"progressionCaptures={progressionCaptures}; level={session.Snapshot.level}; " +
                          $"states={string.Join(">", metrics.States)}; " +
                          $"fallingFixedFrames={metrics.FallingFixedFrames}; " +
                          $"descent={metrics.InitialBoundsY - metrics.MinimumBoundsY:F3}m; " +
                          $"targetScoreCommits={targetScoreCommits}");
            }
            finally
            {
                session.ClearMoveIntentOverride();
                session.ScoreCommitted -= RecordTargetScore;
            }
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator NaturallyGrownL7AperturePhysicallyCapturesMaximumSizeMountain()
        {
            yield return LoadReleaseCandidate();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var target = session.CollectibleBodies.Single(item =>
                item.StableInstanceId == "item-mountain-2-element-02");
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            var naturalSleepDeadline = Time.time + 3f;
            while (!target.Body.IsSleeping() && Time.time < naturalSleepDeadline)
                yield return new WaitForFixedUpdate();
            Assert.That(target.Body.IsSleeping(), Is.True,
                "The authored mountain must begin as an ordinary sleeping production body.");
            Assert.That(target.IsCaptureEligible(session.CaptureDiameter), Is.False);
            var ordinarySpeed = session.CurrentSpeedMetresPerSecond;
            var targetScoreCommits = 0;
            void RecordTargetScore(RuntimeCollectibleBody body, int _)
            {
                if (body == target) targetScoreCommits++;
            }
            session.ScoreCommitted += RecordTargetScore;

            try
            {
                var observers = new Dictionary<RuntimeCollectibleBody, CaptureMetrics>
                {
                    [target] = new CaptureMetrics(target)
                };
                var progressionCaptures = 0;
                while (session.Snapshot.level < 7)
                {
                    var aperture = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                    var eligible = session.CollectibleBodies
                        .Where(item => item != target && item.gameObject.activeSelf &&
                                       item.State == CaptureLifecycleState.Grounded &&
                                       item.IsCaptureEligible(session.CaptureDiameter) &&
                                       RouteAvoidsBodies(aperture,
                                           new Vector2(item.Body.position.x, item.Body.position.z),
                                           new[] { target }, session.CaptureDiameter))
                        .OrderBy(item => Vector2.Distance(aperture,
                            new Vector2(item.Body.position.x, item.Body.position.z)))
                        .ToArray();
                    Assert.That(eligible, Is.Not.Empty,
                        $"Natural progression stalled before the oversized-mountain proof at " +
                        $"score={session.Snapshot.scoreHalfUnits}, diameter={session.CaptureDiameter:F3}.");
                    var scoreBefore = session.ScoreEventCount;
                    yield return DriveAndCapture(session, eligible[0], observers, 22f);
                    Assert.That(session.ScoreEventCount, Is.GreaterThan(scoreBefore), eligible[0].StableInstanceId);
                    Assert.That(++progressionCaptures, Is.LessThanOrEqualTo(session.CollectibleBodies.Count),
                        "L7 required more than one first-fill pass through the authored body set.");
                }

                var growthDeadline = Time.fixedTime + GrowthCurve.TweenDuration + 1f;
                while (!target.IsCaptureEligible(session.CaptureDiameter) && Time.fixedTime < growthDeadline)
                {
                    yield return new WaitForFixedUpdate();
                    Observe(observers);
                }
                Assert.That(target.IsCaptureEligible(session.CaptureDiameter), Is.True,
                    "The scalar L7 progression contract must make the maximum-size mountain eligible.");
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                Assert.That(target.Body.IsSleeping(), Is.True,
                    "The protected mountain was disturbed before the ordinary player approach.");

                observers[target] = new CaptureMetrics(target);
                yield return DriveAndCapture(session, target, observers, 30f);
                var metrics = observers[target];
                CaptureOptionalEvidence("MaximumSizeMountain_Captured");

                CollectionAssert.AreEqual(new[]
                {
                    CaptureLifecycleState.Grounded,
                    CaptureLifecycleState.RimContact,
                    CaptureLifecycleState.Falling,
                    CaptureLifecycleState.CaptureCommitted,
                    CaptureLifecycleState.Pooled
                }, metrics.States);
                Assert.That(metrics.MinimumBoundsY, Is.LessThanOrEqualTo(metrics.InitialBoundsY - 0.30f),
                    "The maximum-size mountain did not physically descend through the opening by at least 0.30 m.");
                Assert.That(metrics.FallingFixedFrames, Is.GreaterThanOrEqualTo(3));
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled));
                Assert.That(target.ScoreCommitted, Is.True);
                Assert.That(target.gameObject.activeSelf, Is.False);
                Assert.That(targetScoreCommits, Is.EqualTo(1));
                Assert.That(session.CurrentSpeedMetresPerSecond, Is.EqualTo(ordinarySpeed).Within(0.0001f));
                Debug.Log($"PB PRODUCTION MAXIMUM-SIZE MOUNTAIN CAPTURE PASS: progressionCaptures={progressionCaptures}; " +
                          $"scoreHalfUnits={session.Snapshot.scoreHalfUnits}; level={session.Snapshot.level}; " +
                          $"descent={metrics.InitialBoundsY - metrics.MinimumBoundsY:F3}m; " +
                          $"state={target.State}; visibleOpening={session.VisibleOpeningDiameter:F3}m; targetScoreCommits={targetScoreCommits}");
            }
            finally
            {
                session.ClearMoveIntentOverride();
                session.ScoreCommitted -= RecordTargetScore;
            }
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator NaturallyGrownAperturePhysicallyCapturesCuratedDock()
        {
            const string sourcePath =
                "Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/Models/Dock_FirstAge.fbx";
            yield return LoadReleaseCandidate();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var target = session.CollectibleBodies.Single(item =>
                item.GetComponentsInChildren<CuratedSourceReceipt>(true)
                    .Any(receipt => string.Equals(receipt.SourceAssetPath, sourcePath, StringComparison.Ordinal)));
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(target.Body.IsSleeping(), Is.True,
                "The curated dock must begin as an ordinary sleeping production body.");
            Assert.That(target.IsCaptureEligible(session.CaptureDiameter), Is.False,
                "The dock must require natural score growth before it can be captured.");
            var ordinarySpeed = session.CurrentSpeedMetresPerSecond;
            var targetScoreCommits = 0;
            void RecordTargetScore(RuntimeCollectibleBody body, int _)
            {
                if (body == target) targetScoreCommits++;
            }
            session.ScoreCommitted += RecordTargetScore;

            try
            {
                var observers = new Dictionary<RuntimeCollectibleBody, CaptureMetrics>
                {
                    [target] = new CaptureMetrics(target)
                };
                var progressionCaptures = 0;
                while (!target.IsCaptureEligible(session.CaptureDiameter))
                {
                    var aperture = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                    var eligible = session.CollectibleBodies
                        .Where(item => item != target && item.gameObject.activeSelf &&
                                       item.State == CaptureLifecycleState.Grounded &&
                                       item.IsCaptureEligible(session.CaptureDiameter))
                        .OrderBy(item => Vector2.Distance(aperture,
                            new Vector2(item.Body.position.x, item.Body.position.z)))
                        .ToArray();
                    Assert.That(eligible, Is.Not.Empty,
                        $"Natural progression stalled before the curated dock became eligible at " +
                        $"score={session.Snapshot.scoreHalfUnits}, diameter={session.CaptureDiameter:F3}.");
                    var scoreBefore = session.ScoreEventCount;
                    yield return DriveAndCapture(session, eligible[0], observers, 22f);
                    Assert.That(session.ScoreEventCount, Is.GreaterThan(scoreBefore), eligible[0].StableInstanceId);
                    Assert.That(++progressionCaptures, Is.LessThanOrEqualTo(session.CollectibleBodies.Count),
                        "The curated dock required more than one first-fill pass through the authored body set.");
                }

                observers[target] = new CaptureMetrics(target, true);
                yield return DriveAndCapture(session, target, observers, 24f);
                var metrics = observers[target];
                CollectionAssert.AreEqual(new[]
                {
                    CaptureLifecycleState.Grounded,
                    CaptureLifecycleState.RimContact,
                    CaptureLifecycleState.Falling,
                    CaptureLifecycleState.CaptureCommitted,
                    CaptureLifecycleState.Pooled
                }, metrics.States);
                Assert.That(metrics.MinimumBoundsY, Is.LessThan(metrics.InitialBoundsY - 0.30f));
                Assert.That(metrics.FallingFixedFrames, Is.GreaterThanOrEqualTo(3));
                Assert.That(targetScoreCommits, Is.EqualTo(1));
                Assert.That(session.CurrentSpeedMetresPerSecond, Is.EqualTo(ordinarySpeed).Within(0.0001f));
                Debug.Log($"PB PRODUCTION CURATED DOCK CAPTURE PASS: source={sourcePath}; " +
                          $"progressionCaptures={progressionCaptures}; scoreHalfUnits={session.Snapshot.scoreHalfUnits}; " +
                          $"level={session.Snapshot.level}; states={string.Join(">", metrics.States)}; " +
                          $"fallingFixedFrames={metrics.FallingFixedFrames}; " +
                          $"descent={metrics.InitialBoundsY - metrics.MinimumBoundsY:F3}m; " +
                          $"targetScoreCommits={targetScoreCommits}");
            }
            finally
            {
                session.ClearMoveIntentOverride();
                session.ScoreCommitted -= RecordTargetScore;
            }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator EveryAuthoredSizeTierAndExactHierarchyAnchorCapturesThroughOrdinaryPlayerPath()
        {
            yield return LoadReleaseCandidate();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var contracts = new[]
            {
                new TargetContract("item-starter-rock-01", "reference-q-rock", 1, "starter rock"),
                new TargetContract("item-logs-element-01", "composite-logs-element-01", 3, "log element"),
                new TargetContract("item-whole-fishing-hut-01", "curated-q-port-firstage-level1", 4, "fishing hut"),
                new TargetContract("item-whole-dock-01", "curated-q-dock-firstage", 5, "dock"),
                new TargetContract("item-mountain-1-element-02", "composite-mountain-group-1-element-02", 6,
                    "tier-6 mountain element"),
                new TargetContract("item-mountain-1-element-01", "composite-mountain-group-1-element-01", 7,
                    "tier-7 mountain element")
            };
            var targets = contracts.Select(contract => session.CollectibleBodies.Single(body =>
                    body.StableInstanceId == contract.stableInstanceId)).ToArray();
            for (var index = 0; index < contracts.Length; index++)
            {
                var body = targets[index];
                Assert.That(body.Collectible.definition.stableId, Is.EqualTo(contracts[index].definitionId));
                Assert.That(body.Collectible.definition.tier, Is.EqualTo(contracts[index].tier));
                Assert.That(body.gameObject.activeSelf, Is.True);
                Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                Assert.That(body.Body.IsSleeping(), Is.True,
                    contracts[index].label + " must start as a naturally sleeping saved production body.");
            }
            var authoredTiers = session.CollectibleBodies.Select(body => body.Collectible.definition.tier)
                .Distinct().OrderBy(tier => tier).ToArray();
            Assert.That(contracts.Select(contract => contract.tier).Distinct().OrderBy(tier => tier),
                Is.EqualTo(authoredTiers), "The proof must cover every size tier present in the saved arena.");

            var targetSet = new HashSet<RuntimeCollectibleBody>(targets);
            var observers = targets.ToDictionary(body => body, body => new CaptureMetrics(body));
            var scoreCommitCounts = targets.ToDictionary(body => body, _ => 0);
            var scoreHalfUnits = targets.ToDictionary(body => body, _ => 0);
            var receipts = new List<PhysicsCaptureReceipt>();
            var ordinaryBaseSpeed = session.BaseSpeedMetresPerSecond;
            var ordinarySpeed = session.CurrentSpeedMetresPerSecond;
            var fillerCaptures = 0;
            void RecordTargetScore(RuntimeCollectibleBody body, int amount)
            {
                if (!targetSet.Contains(body)) return;
                scoreCommitCounts[body]++;
                scoreHalfUnits[body] += amount;
            }
            session.ScoreCommitted += RecordTargetScore;

            try
            {
                for (var index = 0; index < contracts.Length; index++)
                {
                    var contract = contracts[index];
                    var target = targets[index];
                    while (!target.IsCaptureEligible(session.CaptureDiameter))
                    {
                        var aperture = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                        var protectedTargets = targets.Skip(index).Where(body =>
                            body.gameObject.activeSelf && body.State == CaptureLifecycleState.Grounded).ToArray();
                        var eligible = session.CollectibleBodies
                            .Where(body => !targetSet.Contains(body) && body.gameObject.activeSelf &&
                                           body.State == CaptureLifecycleState.Grounded &&
                                           body.IsCaptureEligible(session.CaptureDiameter) &&
                                           body.RequiredCaptureDiameter <= session.VisibleOpeningDiameter * 0.95f &&
                                           RouteAvoidsBodies(aperture,
                                               new Vector2(body.Body.position.x, body.Body.position.z),
                                               protectedTargets, session.CaptureDiameter))
                            .OrderBy(body => Vector2.Distance(aperture,
                                new Vector2(body.Body.position.x, body.Body.position.z))).ToArray();
                        Assert.That(eligible, Is.Not.Empty,
                            $"Natural progression stalled before {contract.label}: " +
                            $"score={session.Snapshot.scoreHalfUnits}, level={session.Snapshot.level}, " +
                            $"diameter={session.CaptureDiameter:F3}.");
                        var scoreBefore = session.ScoreEventCount;
                        yield return DriveAndCapture(session, eligible[0], observers, 24f);
                        Assert.That(session.ScoreEventCount, Is.GreaterThan(scoreBefore),
                            eligible[0].StableInstanceId + " produced no ordinary score event.");
                        Assert.That(++fillerCaptures, Is.LessThanOrEqualTo(400),
                            "Progression exceeded the bounded production-body path.");
                    }

                    var growthDeadline = Time.fixedTime + GrowthCurve.TweenDuration + 1f;
                    while (!target.IsCaptureEligible(session.CaptureDiameter) && Time.fixedTime < growthDeadline)
                    {
                        yield return new WaitForFixedUpdate();
                        Observe(observers);
                    }
                    Assert.That(target.IsCaptureEligible(session.CaptureDiameter), Is.True, contract.label);
                    Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded), contract.label);
                    Assert.That(target.Body.IsSleeping(), Is.True,
                        contract.label + " was disturbed before its ordinary player-path capture.");
                    Assert.That(session.BoostActive, Is.False);
                    Assert.That(session.CurrentSpeedMultiplier, Is.EqualTo(1f));
                    var captureDiameter = session.CaptureDiameter;
                    observers[target] = new CaptureMetrics(target);
                    yield return DriveAndCapture(session, target, observers, 30f);
                    var metrics = observers[target];
                    CollectionAssert.AreEqual(new[]
                    {
                        CaptureLifecycleState.Grounded,
                        CaptureLifecycleState.RimContact,
                        CaptureLifecycleState.Falling,
                        CaptureLifecycleState.CaptureCommitted,
                        CaptureLifecycleState.Pooled
                    }, metrics.States, contract.label);
                    Assert.That(metrics.MinimumBoundsY, Is.LessThan(metrics.InitialBoundsY - 0.30f), contract.label);
                    Assert.That(metrics.FallingFixedFrames, Is.GreaterThanOrEqualTo(3), contract.label);
                    Assert.That(scoreCommitCounts[target], Is.EqualTo(1), contract.label);
                    Assert.That(scoreHalfUnits[target], Is.EqualTo(target.ValueHalfUnits), contract.label);
                    Assert.That(session.BaseSpeedMetresPerSecond, Is.EqualTo(ordinaryBaseSpeed).Within(0.0001f));
                    Assert.That(session.CurrentSpeedMetresPerSecond, Is.EqualTo(ordinarySpeed).Within(0.0001f));
                    Assert.That(session.BoostActive, Is.False,
                        "Only explicit turbo input may change speed during the production proof.");
                    receipts.Add(PhysicsCaptureReceipt.From(contract, target, metrics, captureDiameter));
                }

                WritePhysicsEvidence("PB_Production_Tier_And_Anchor_Physics_Receipt.json",
                    new PhysicsAcceptanceReport
                    {
                        schema = "pb-production-tier-anchor-physics-v1",
                        generatedUtc = DateTime.UtcNow.ToString("O"),
                        unityVersion = Application.unityVersion,
                        automatedPass = true,
                        ordinaryGameplayMotorOnly = true,
                        representativeCount = receipts.Count,
                        distinctTierCount = receipts.Select(receipt => receipt.tier).Distinct().Count(),
                        progressionFillerCaptureCount = fillerCaptures,
                        baseSpeedMetresPerSecond = ordinaryBaseSpeed,
                        turboWasInactive = true,
                        rows = receipts.ToArray()
                    });
                Debug.Log($"PB PRODUCTION ALL-TIER/ANCHOR PHYSICS PASS: targets={receipts.Count}; " +
                          $"tiers={string.Join(",", receipts.Select(receipt => receipt.tier).Distinct())}; " +
                          $"fillers={fillerCaptures}; score={session.Snapshot.scoreHalfUnits}; level={session.Snapshot.level}");
            }
            finally
            {
                session.ClearMoveIntentOverride();
                session.ScoreCommitted -= RecordTargetScore;
            }
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator NaturallyGrownApertureEmptiesRestoresAndRecapturesSavedGroup()
        {
            yield return LoadReleaseCandidate();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var group = session.MicroScenes.OrderBy(item => item.Bodies.Count).First();
            Assert.That(group.Bodies.Count, Is.GreaterThan(0),
                "The production replenishment proof needs a non-empty saved group.");
            Assert.That(group.Bodies.Count,
                Is.EqualTo(session.MicroScenes.Min(item => item.Bodies.Count)),
                "The proof should use the smallest saved group so every physical body can be exercised.");
            Assert.That(group.Bodies.All(item => item.gameObject.activeSelf &&
                                                      item.State == CaptureLifecycleState.Grounded &&
                                                      item.Body.IsSleeping()), Is.True);
            var groupBodies = new HashSet<RuntimeCollectibleBody>(group.Bodies);
            var metrics = group.Bodies.ToDictionary(item => item, item => new CaptureMetrics(item));
            var scoreEvents = new Dictionary<string, int>();
            void RecordScore(RuntimeCollectibleBody item, int _)
            {
                scoreEvents.TryGetValue(item.StableInstanceId, out var count);
                scoreEvents[item.StableInstanceId] = count + 1;
            }
            session.ScoreCommitted += RecordScore;

            try
            {
                var progressionCaptureCount = 0;
                while (!group.Bodies.All(item => item.IsCaptureEligible(session.CaptureDiameter)))
                {
                    var aperture = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                    var eligible = session.CollectibleBodies
                        .Where(item => !groupBodies.Contains(item) && item.gameObject.activeSelf &&
                                       item.State == CaptureLifecycleState.Grounded &&
                                       item.IsCaptureEligible(session.CaptureDiameter) &&
                                       RouteAvoidsGroup(
                                           aperture,
                                           new Vector2(item.Body.position.x, item.Body.position.z),
                                           group,
                                           session.CaptureDiameter))
                        .OrderBy(item => Vector2.Distance(aperture,
                            new Vector2(item.Body.position.x, item.Body.position.z))).ToArray();
                    Assert.That(eligible, Is.Not.Empty,
                        $"Natural progression stalled at score={session.Snapshot.scoreHalfUnits}, " +
                        $"level={session.Snapshot.level}, diameter={session.CaptureDiameter:F3}.");
                    var scoreBefore = session.ScoreEventCount;
                    yield return DriveAndCapture(session, eligible[0], metrics, 18f);
                    Assert.That(session.ScoreEventCount, Is.GreaterThan(scoreBefore),
                        $"Natural capture of {eligible[0].StableInstanceId} produced no score event.");
                    Assert.That(++progressionCaptureCount, Is.LessThanOrEqualTo(session.CollectibleBodies.Count));
                }

                var largestGroupRequirement = group.Bodies.Max(item => item.RequiredCaptureDiameter);
                var growthDeadline = Time.fixedTime + GrowthCurve.TweenDuration + 1f;
                while (!group.Bodies.All(item => item.IsCaptureEligible(session.CaptureDiameter)) &&
                       Time.fixedTime < growthDeadline)
                {
                    yield return new WaitForFixedUpdate();
                    Observe(metrics);
                }
                Assert.That(session.CaptureDiameter * 1.02f, Is.GreaterThanOrEqualTo(largestGroupRequirement),
                    "The ordinary score path did not grow the aperture enough for the selected authored group.");

                var accidentallyCaptured = group.Bodies
                    .Where(item => item.State == CaptureLifecycleState.Pooled)
                    .Select(item => item.StableInstanceId)
                    .ToArray();
                Assert.That(accidentallyCaptured, Is.Empty,
                    "The protected progression route crossed the group before its physical emptying phase: " +
                    string.Join(", ", accidentallyCaptured));

                var firstRevealSpawn = new Vector2(group.Bodies[0].SpawnPosition.x, group.Bodies[0].SpawnPosition.z);
                foreach (var body in group.Bodies.OrderByDescending(item =>
                             Vector2.Distance(firstRevealSpawn,
                                 new Vector2(item.SpawnPosition.x, item.SpawnPosition.z))))
                    if (body.State != CaptureLifecycleState.Pooled)
                        yield return DriveAndCapture(session, body, metrics, 18f);

                Assert.That(group.Bodies.All(item => item.State == CaptureLifecycleState.Pooled), Is.True,
                    "Every group member must be physically pooled before replenishment starts.");
                var apertureAtEmpty = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                var firstSlotBlockingDistance = session.CaptureDiameter * 0.5f +
                                                group.Bodies[0].RequiredCaptureDiameter * 0.5f +
                                                group.ApertureClearanceMargin;
                Assert.That(Vector2.Distance(apertureAtEmpty, firstRevealSpawn),
                    Is.LessThanOrEqualTo(firstSlotBlockingDistance + 0.10f),
                    "The final ordinary capture must leave the aperture physically blocking the first reveal slot.");
                foreach (var body in group.Bodies)
                {
                    Assert.That(metrics[body].States, Does.Contain(CaptureLifecycleState.RimContact), body.StableInstanceId);
                    Assert.That(metrics[body].States, Does.Contain(CaptureLifecycleState.Falling), body.StableInstanceId);
                    Assert.That(metrics[body].States, Does.Contain(CaptureLifecycleState.CaptureCommitted), body.StableInstanceId);
                    Assert.That(metrics[body].MinimumBoundsY, Is.LessThan(metrics[body].InitialBoundsY - 0.30f),
                        body.StableInstanceId);
                    Assert.That(metrics[body].FallingFixedFrames, Is.GreaterThanOrEqualTo(2),
                        body.StableInstanceId + " must remain visibly Falling across multiple fixed frames.");
                    Assert.That(scoreEvents.GetValueOrDefault(body.StableInstanceId), Is.EqualTo(1), body.StableInstanceId);
                }

                var safePosition = FindSafeReplenishmentPosition(group, session.CaptureDiameter);
                yield return DriveMotor(session, safePosition, metrics.Values, 12f);
                var clearAt = Time.fixedTime;
                var restorationDeadline = clearAt + 3.5f;
                while ((group.CompletedCycleCount < 1 || group.ReplenishmentState != ClusterReplenishmentState.Live) &&
                       Time.fixedTime < restorationDeadline)
                {
                    var current = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                    session.SetMoveIntentOverride((safePosition - current) * 1.5f);
                    yield return new WaitForFixedUpdate();
                    Observe(metrics);
                }

                Assert.That(group.CompletedCycleCount, Is.EqualTo(1));
                Assert.That(group.ReplenishmentState, Is.EqualTo(ClusterReplenishmentState.Live));
                Assert.That(Time.fixedTime - clearAt, Is.LessThanOrEqualTo(3.5f),
                    "A fully clear group did not restore promptly under the production timing contract.");
                var settlingDeadline = Time.fixedTime + 2f;
                while (!group.Bodies.All(IsSettledGenerationOneBody) && Time.fixedTime < settlingDeadline)
                {
                    var current = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                    session.SetMoveIntentOverride((safePosition - current) * 1.5f);
                    yield return new WaitForFixedUpdate();
                    Observe(metrics);
                }
                var unsettled = group.Bodies.Where(item => !IsSettledGenerationOneBody(item))
                    .Select(item => $"{item.StableInstanceId}:generation={item.Generation},active={item.gameObject.activeSelf}," +
                                    $"state={item.State},sleeping={item.Body.IsSleeping()}")
                    .ToArray();
                Assert.That(unsettled, Is.Empty,
                    "The physical group did not finish as active, settled generation-one bodies: " +
                    string.Join(" | ", unsettled));

                var restoredTarget = group.Bodies.OrderBy(item => item.StableInstanceId).First();
                var scoreBeforeRecapture = session.ScoreEventCount;
                metrics[restoredTarget] = new CaptureMetrics(restoredTarget);
                yield return DriveAndCapture(session, restoredTarget, metrics, 18f);

                Assert.That(restoredTarget.State, Is.EqualTo(CaptureLifecycleState.Pooled),
                    $"Restored sleeping body was not recaptured; states={string.Join(">", metrics[restoredTarget].States)}");
                CollectionAssert.AreEqual(new[]
                {
                    CaptureLifecycleState.Grounded,
                    CaptureLifecycleState.RimContact,
                    CaptureLifecycleState.Falling,
                    CaptureLifecycleState.CaptureCommitted,
                    CaptureLifecycleState.Pooled
                }, metrics[restoredTarget].States);
                Assert.That(metrics[restoredTarget].MinimumBoundsY,
                    Is.LessThan(metrics[restoredTarget].InitialBoundsY - 0.30f));
                Assert.That(metrics[restoredTarget].FallingFixedFrames, Is.GreaterThanOrEqualTo(3));
                Assert.That(session.ScoreEventCount, Is.GreaterThanOrEqualTo(scoreBeforeRecapture + 1),
                    "The restored target must add its own score event; ordinary route captures may add others.");
                Assert.That(scoreEvents.GetValueOrDefault(restoredTarget.StableInstanceId), Is.EqualTo(2),
                    "The same stable body must score once in each physical generation.");
                WritePhysicsEvidence("PB_Production_Replenishment_Physics_Receipt.json",
                    new ReplenishmentAcceptanceReport
                    {
                        schema = "pb-production-replenishment-physics-v1",
                        generatedUtc = DateTime.UtcNow.ToString("O"),
                        unityVersion = Application.unityVersion,
                        automatedPass = true,
                        ordinaryGameplayMotorOnly = true,
                        groupId = group.ClusterId,
                        bodyCount = group.Bodies.Count,
                        completedCycleCount = group.CompletedCycleCount,
                        recapturedStableInstanceId = restoredTarget.StableInstanceId,
                        recapturedGeneration = restoredTarget.Generation,
                        recapturedScoreCommitCount = scoreEvents[restoredTarget.StableInstanceId],
                        recapturedStates = metrics[restoredTarget].States.Select(state => state.ToString()).ToArray(),
                        recapturedFallDistance = metrics[restoredTarget].InitialBoundsY -
                                                metrics[restoredTarget].MinimumBoundsY
                    });
                Debug.Log($"PB PRODUCTION IMPORTED GROUP REPLENISHMENT PASS: group={group.ClusterId}; bodies={group.Bodies.Count}; " +
                          $"cycle={group.CompletedCycleCount}; generation={restoredTarget.Generation}; target={restoredTarget.StableInstanceId}; " +
                          $"recaptureStates={string.Join(">", metrics[restoredTarget].States)}; " +
                          $"fallingFixedFrames={metrics[restoredTarget].FallingFixedFrames}; targetScoreCommits={scoreEvents[restoredTarget.StableInstanceId]}");
            }
            finally
            {
                session.ClearMoveIntentOverride();
                session.ScoreCommitted -= RecordScore;
            }
        }

        private static Vector2 FindSafeReplenishmentPosition(ArenaMicroScene group, float apertureDiameter)
        {
            var firstSpawn = new Vector2(group.Bodies[0].SpawnPosition.x, group.Bodies[0].SpawnPosition.z);
            var candidates = new List<Vector2> { Vector2.zero };
            for (var radius = 8f; radius <= 32f; radius += 4f)
            {
                for (var angle = 0; angle < 360; angle += 15)
                {
                    var radians = angle * Mathf.Deg2Rad;
                    candidates.Add(firstSpawn + new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * radius);
                }
            }

            var safe = candidates
                .Where(IsInsideConservativeArena)
                .Select(position => new
                {
                    Position = position,
                    Clearance = group.Bodies.Min(body =>
                    {
                        var spawn = new Vector2(body.SpawnPosition.x, body.SpawnPosition.z);
                        var requiredDistance = apertureDiameter * 0.5f +
                                               body.RequiredCaptureDiameter * 0.5f +
                                               group.ApertureClearanceMargin;
                        return Vector2.Distance(position, spawn) - requiredDistance;
                    })
                })
                .Where(candidate => candidate.Clearance >= 0.75f)
                .OrderBy(candidate => Vector2.Distance(firstSpawn, candidate.Position))
                .ThenByDescending(candidate => candidate.Clearance)
                .FirstOrDefault();

            Assert.That(safe, Is.Not.Null,
                "No production-motor destination is clear of every saved group spawn.");
            return safe.Position;
        }

        private static bool RouteAvoidsGroup(
            Vector2 start,
            Vector2 end,
            ArenaMicroScene group,
            float apertureDiameter)
        {
            foreach (var body in group.Bodies)
            {
                var spawn = new Vector2(body.SpawnPosition.x, body.SpawnPosition.z);
                var requiredDistance = apertureDiameter * 0.5f +
                                       body.RequiredCaptureDiameter * 0.5f +
                                       group.ApertureClearanceMargin + 0.75f;
                if (DistanceToSegment(spawn, start, end) <= requiredDistance) return false;
            }
            return true;
        }

        private static bool RouteAvoidsBodies(
            Vector2 start,
            Vector2 end,
            IEnumerable<RuntimeCollectibleBody> protectedBodies,
            float apertureDiameter)
        {
            foreach (var body in protectedBodies)
            {
                var position = new Vector2(body.Body.position.x, body.Body.position.z);
                var requiredDistance = apertureDiameter * 0.5f +
                                       body.RequiredCaptureDiameter * 0.5f + 0.75f;
                if (DistanceToSegment(position, start, end) <= requiredDistance) return false;
            }
            return true;
        }

        private static float DistanceToSegment(Vector2 point, Vector2 start, Vector2 end)
        {
            var segment = end - start;
            var lengthSquared = segment.sqrMagnitude;
            if (lengthSquared <= 0.000001f) return Vector2.Distance(point, start);
            var t = Mathf.Clamp01(Vector2.Dot(point - start, segment) / lengthSquared);
            return Vector2.Distance(point, start + segment * t);
        }

        private static bool IsInsideConservativeArena(Vector2 position)
        {
            // The production octagon reaches +/-56m. This inner square leaves
            // clearance for the maximum production aperture at every candidate.
            return Mathf.Abs(position.x) <= 44f && Mathf.Abs(position.y) <= 44f;
        }

        private static IEnumerator DriveMotor(
            PolarityArenaSession session,
            Vector2 destination,
            IEnumerable<CaptureMetrics> metrics,
            float timeoutSeconds)
        {
            var deadline = Time.fixedTime + timeoutSeconds;
            while (Time.fixedTime < deadline)
            {
                var current = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                var delta = destination - current;
                if (delta.magnitude <= 0.18f) break;
                session.SetMoveIntentOverride(delta);
                yield return new WaitForFixedUpdate();
                foreach (var metric in metrics) metric.Observe();
            }
            var finalPosition = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
            Assert.That(Vector2.Distance(finalPosition, destination), Is.LessThanOrEqualTo(0.35f),
                $"Gameplay motor did not reach {destination}; stopped at {finalPosition}.");
        }

        private static IEnumerator DriveAndCapture(
            PolarityArenaSession session,
            RuntimeCollectibleBody target,
            IReadOnlyDictionary<RuntimeCollectibleBody, CaptureMetrics> metrics,
            float timeoutSeconds)
        {
            var deadline = Time.fixedTime + timeoutSeconds;
            while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime < deadline)
            {
                var targetPosition = target.gameObject.activeInHierarchy ? target.Body.position : target.SpawnPosition;
                var targetXZ = new Vector2(targetPosition.x, targetPosition.z);
                var current = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                session.SetMoveIntentOverride((targetXZ - current) * 1.5f);
                yield return new WaitForFixedUpdate();
                Observe(metrics);
            }

            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled),
                $"{target.StableInstanceId} did not complete the ordinary physical capture path; " +
                $"state={target.State}, aperture={session.AperturePosition}, target={target.Body.position}.");
        }

        private static void Observe(IReadOnlyDictionary<RuntimeCollectibleBody, CaptureMetrics> metrics)
        {
            foreach (var metric in metrics.Values) metric.Observe();
        }

        private static bool IsSettledGenerationOneBody(RuntimeCollectibleBody item)
        {
            return item.Generation == 1 && item.gameObject.activeSelf &&
                   item.State == CaptureLifecycleState.Grounded && item.Body.IsSleeping();
        }

        private static IEnumerator LoadReleaseCandidate()
        {
            Time.timeScale = 1f;
            var load = SceneManager.LoadSceneAsync("PolarityArena_RC", LoadSceneMode.Single);
            Assert.That(load, Is.Not.Null);
            while (!load.isDone) yield return null;
            yield return null;
            Bindings().ValidateOrThrow();
        }

        private static ArenaSceneBindings Bindings()
        {
            return SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
        }

        private static void CaptureOptionalEvidence(string phase)
        {
            var folder = Environment.GetEnvironmentVariable("PB_PRODUCTION_CAPTURE_EVIDENCE_DIR");
            if (string.IsNullOrWhiteSpace(folder)) return;
            Directory.CreateDirectory(folder);
            const int width = 1280;
            const int height = 720;
            var camera = Bindings().gameplayCamera;
            var originalTarget = camera.targetTexture;
            var originalActive = RenderTexture.active;
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "PB_TEST_CuratedHouseCaptureEvidence",
                antiAliasing = 1
            };
            var readback = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                renderTexture.Create();
                camera.targetTexture = renderTexture;
                camera.Render();
                camera.Render();
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                readback.Apply(false, false);
                File.WriteAllBytes(Path.Combine(folder, $"PB_CuratedHouseCapture_{phase}.png"),
                    readback.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = originalTarget;
                RenderTexture.active = originalActive;
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        private static void WritePhysicsEvidence(string fileName, object report)
        {
            var folder = Environment.GetEnvironmentVariable("PB_PRODUCTION_PHYSICS_EVIDENCE_DIR");
            if (string.IsNullOrWhiteSpace(folder)) return;
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, fileName), JsonUtility.ToJson(report, true));
        }

        private readonly struct TargetContract
        {
            internal readonly string stableInstanceId;
            internal readonly string definitionId;
            internal readonly int tier;
            internal readonly string label;

            internal TargetContract(string stableInstanceId, string definitionId, int tier, string label)
            {
                this.stableInstanceId = stableInstanceId;
                this.definitionId = definitionId;
                this.tier = tier;
                this.label = label;
            }
        }

        [Serializable]
        private sealed class PhysicsAcceptanceReport
        {
            public string schema;
            public string generatedUtc;
            public string unityVersion;
            public bool automatedPass;
            public bool ordinaryGameplayMotorOnly;
            public int representativeCount;
            public int distinctTierCount;
            public int progressionFillerCaptureCount;
            public float baseSpeedMetresPerSecond;
            public bool turboWasInactive;
            public PhysicsCaptureReceipt[] rows;
        }

        [Serializable]
        private sealed class PhysicsCaptureReceipt
        {
            public string stableInstanceId;
            public string definitionId;
            public string label;
            public int tier;
            public float effectiveSize;
            public float mass;
            public int valueHalfUnits;
            public float requiredCaptureDiameter;
            public float captureDiameterAtStart;
            public string[] states;
            public int fallingFixedFrames;
            public float fallDistance;
            public int scoreCommitCount;

            internal static PhysicsCaptureReceipt From(
                TargetContract contract,
                RuntimeCollectibleBody body,
                CaptureMetrics metrics,
                float captureDiameter)
            {
                return new PhysicsCaptureReceipt
                {
                    stableInstanceId = body.StableInstanceId,
                    definitionId = body.Collectible.definition.stableId,
                    label = contract.label,
                    tier = body.Collectible.definition.tier,
                    effectiveSize = body.Collectible.definition.effectiveSize,
                    mass = body.Body.mass,
                    valueHalfUnits = body.ValueHalfUnits,
                    requiredCaptureDiameter = body.RequiredCaptureDiameter,
                    captureDiameterAtStart = captureDiameter,
                    states = metrics.States.Select(state => state.ToString()).ToArray(),
                    fallingFixedFrames = metrics.FallingFixedFrames,
                    fallDistance = metrics.InitialBoundsY - metrics.MinimumBoundsY,
                    scoreCommitCount = 1
                };
            }
        }

        [Serializable]
        private sealed class ReplenishmentAcceptanceReport
        {
            public string schema;
            public string generatedUtc;
            public string unityVersion;
            public bool automatedPass;
            public bool ordinaryGameplayMotorOnly;
            public string groupId;
            public int bodyCount;
            public int completedCycleCount;
            public string recapturedStableInstanceId;
            public int recapturedGeneration;
            public int recapturedScoreCommitCount;
            public string[] recapturedStates;
            public float recapturedFallDistance;
        }

        private sealed class CaptureMetrics
        {
            private readonly RuntimeCollectibleBody body;
            private readonly bool captureEvidence;

            public CaptureMetrics(RuntimeCollectibleBody observedBody, bool shouldCaptureEvidence = false)
            {
                body = observedBody;
                captureEvidence = shouldCaptureEvidence;
                InitialBoundsY = body.WorldBounds.min.y;
                MinimumBoundsY = InitialBoundsY;
                States.Add(body.State);
            }

            public List<CaptureLifecycleState> States { get; } = new List<CaptureLifecycleState>();
            public float InitialBoundsY { get; }
            public float MinimumBoundsY { get; private set; }
            public int FallingFixedFrames { get; private set; }

            public void Observe()
            {
                if (body.State == CaptureLifecycleState.Falling)
                {
                    FallingFixedFrames++;
                    if (captureEvidence && FallingFixedFrames <= 3)
                        CaptureOptionalEvidence($"FallingFrame_{FallingFixedFrames:00}");
                }
                if (States[States.Count - 1] != body.State)
                {
                    States.Add(body.State);
                    if (captureEvidence)
                        CaptureOptionalEvidence($"{States.Count - 1:00}_{body.State}");
                }
                if (body.gameObject.activeInHierarchy)
                    MinimumBoundsY = Mathf.Min(MinimumBoundsY, body.WorldBounds.min.y);
            }
        }
    }
}
