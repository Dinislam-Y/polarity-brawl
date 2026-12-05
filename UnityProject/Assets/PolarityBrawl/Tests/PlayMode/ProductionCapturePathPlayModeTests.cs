using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>
    /// Exercises the player-facing capture path. This fixture deliberately drives only the gameplay motor;
    /// a paired EditMode source guard prevents fixture authority from being added here later.
    /// </summary>
    public sealed class ProductionCapturePathPlayModeTests
    {
        private PlayerProfile profileBefore;

        [SetUp]
        public void PrepareCompletedTutorial()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var tutorialDone = PlayerProfileModel.Copy(profileBefore);
            tutorialDone.tutorialCompleted = true;
            PlayerProfileService.ReplaceForTests(tutorialDone);
        }

        [TearDown]
        public void RestoreTutorialPreference()
        {
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator SleepingAuthoredStarterRockFallsAndScoresThroughGameplayMotor()
        {
            yield return LoadReleaseCandidate();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var group = session.MicroScenes.Single(item => item.ClusterId == "item-arena-01");
            var target = group.Bodies.Single(item => item.StableInstanceId == "item-starter-rock-01");
            Assert.That(session.ActiveBodyCount, Is.EqualTo(session.CollectibleBodies.Count),
                "The production-path proof must begin with every saved body active.");
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(target.Body.IsSleeping(), Is.True,
                "The fixture must reproduce the naturally settled/sleeping production body.");
            Assert.That(target.IsCaptureEligible(session.CaptureDiameter), Is.True);
            Assert.That(session.BoostActive, Is.False);
            Assert.That(session.CurrentSpeedMultiplier, Is.EqualTo(1f));
            Assert.That(session.BaseSpeedMetresPerSecond,
                Is.EqualTo(PolarityArenaSession.ProductionBaseSpeedMetresPerSecond));
            var ordinarySpeedBeforeCapture = session.CurrentSpeedMetresPerSecond;

            var metrics = new CaptureMetrics(target);
            var targetXZ = new Vector2(target.SpawnPosition.x, target.SpawnPosition.z);
            var route = new[]
            {
                new Vector2(-20f, 0f),
                new Vector2(-20f, -7.5f),
                targetXZ
            };
            foreach (var waypoint in route)
                yield return DriveThroughGameplayMotor(session, target, waypoint, metrics, 12f);

            var captureDeadline = Time.fixedTime + 6f;
            while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime < captureDeadline)
            {
                var current = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                session.SetMoveIntentOverride((targetXZ - current) * 1.5f);
                yield return new WaitForFixedUpdate();
                metrics.Observe(target);
            }
            session.ClearMoveIntentOverride();

            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled),
                $"Sleeping authored body never completed the production capture path. states={string.Join(">", metrics.States)}; " +
                $"minimumBoundsY={metrics.MinimumBoundsY:F3}; aperture={session.AperturePosition}; target={targetXZ}");
            CollectionAssert.AreEqual(
                new[]
                {
                    CaptureLifecycleState.Grounded,
                    CaptureLifecycleState.RimContact,
                    CaptureLifecycleState.Falling,
                    CaptureLifecycleState.CaptureCommitted,
                    CaptureLifecycleState.Pooled
                },
                metrics.States);
            Assert.That(metrics.States, Does.Contain(CaptureLifecycleState.RimContact));
            Assert.That(metrics.States, Does.Contain(CaptureLifecycleState.Falling));
            Assert.That(metrics.States, Does.Contain(CaptureLifecycleState.CaptureCommitted));
            Assert.That(metrics.MinimumBoundsY, Is.LessThan(metrics.InitialBoundsY - 0.30f),
                "The saved item did not visibly descend by at least 0.30m before pooling.");
            Assert.That(metrics.FallingFixedFrames, Is.GreaterThanOrEqualTo(3),
                "The starter rock must remain visibly Falling across several production fixed frames.");
            Assert.That(session.ScoreEventCount, Is.EqualTo(1),
                "Exactly one ordinary physical capture must produce exactly one score event.");
            Assert.That(session.SuccessfulScoreCommitCount, Is.EqualTo(1));
            Assert.That(session.BoostActive, Is.False,
                "Eating an item must not activate turbo.");
            Assert.That(session.CurrentSpeedMetresPerSecond, Is.EqualTo(ordinarySpeedBeforeCapture).Within(0.0001f),
                "Score and growth must not alter ordinary movement speed; only an explicit turbo input may do so.");
            Assert.That(session.ActiveBodyCount, Is.EqualTo(session.CollectibleBodies.Count - 1),
                "No neighbour may be disabled by this single-item production-path proof.");
            Debug.Log($"PB PRODUCTION STARTER ROCK CAPTURE PASS: states={string.Join(">", metrics.States)}; " +
                      $"fallingFixedFrames={metrics.FallingFixedFrames}; descent={metrics.InitialBoundsY - metrics.MinimumBoundsY:F3}m; " +
                      $"scoreEvents={session.ScoreEventCount}; successfulCommits={session.SuccessfulScoreCommitCount}");
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator SleepingAuthoredLogRotatesFallsAndScoresThroughGameplayMotor()
        {
            yield return LoadReleaseCandidate();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var target = session.CollectibleBodies.Single(item =>
                item.StableInstanceId == "item-logs-element-01");
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(target.Body.IsSleeping(), Is.True,
                "The production proof must approach the naturally settled authored log.");
            var initialBoundsMinY = target.WorldBounds.min.y;
            var minimumBoundsMinY = initialBoundsMinY;
            var targetScoreEvents = 0;
            System.Action<RuntimeCollectibleBody, int> scoreHandler = (body, _) =>
            {
                if (body == target) targetScoreEvents++;
            };
            session.ScoreCommitted += scoreHandler;

            var metrics = new CaptureMetrics(target);
            var targetXZ = new Vector2(target.SpawnPosition.x, target.SpawnPosition.z);
            var route = new[]
            {
                new Vector2(30f, 0f),
                new Vector2(30f, -6f),
                targetXZ
            };
            foreach (var waypoint in route)
                yield return DriveThroughGameplayMotor(session, target, waypoint, metrics, 14f);

            var observationDeadline = Time.fixedTime + 2.5f;
            while (Time.fixedTime < observationDeadline)
            {
                var current = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                session.SetMoveIntentOverride((targetXZ - current) * 1.5f);
                yield return new WaitForFixedUpdate();
                metrics.Observe(target);
                minimumBoundsMinY = Mathf.Min(minimumBoundsMinY, target.WorldBounds.min.y);
            }
            session.ClearMoveIntentOverride();
            session.ScoreCommitted -= scoreHandler;

            Assert.That(minimumBoundsMinY, Is.LessThanOrEqualTo(initialBoundsMinY - 0.30f),
                "The authored log did not physically descend by at least 0.30 m.");
            CollectionAssert.AreEqual(new[]
            {
                CaptureLifecycleState.Grounded,
                CaptureLifecycleState.RimContact,
                CaptureLifecycleState.Falling,
                CaptureLifecycleState.CaptureCommitted,
                CaptureLifecycleState.Pooled
            }, metrics.States);
            Assert.That(metrics.FallingFixedFrames, Is.GreaterThanOrEqualTo(3));
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            Assert.That(target.ScoreCommitted, Is.True);
            Assert.That(target.gameObject.activeSelf, Is.False);
            Assert.That(float.IsFinite(target.Body.position.x) && float.IsFinite(target.Body.position.y) &&
                        float.IsFinite(target.Body.position.z), Is.True,
                "The bridging log produced a non-finite position.");
            Assert.That(targetScoreEvents, Is.EqualTo(1));
            Debug.Log($"PB PRODUCTION LOG CAPTURE PASS: descent={initialBoundsMinY - minimumBoundsMinY:F3}m; " +
                      $"state={target.State}; visibleOpening={session.VisibleOpeningDiameter:F3}m; scoreEvents={targetScoreEvents}");
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator SleepingAuthoredCutPineRotatesFallsAndScoresThroughGameplayMotor()
        {
            yield return LoadReleaseCandidate();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var target = session.CollectibleBodies.Single(item =>
                item.StableInstanceId == "item-cut-pine-element-06");
            var naturalSleepDeadline = Time.time + 3f;
            while (!target.Body.IsSleeping() && Time.time < naturalSleepDeadline)
                yield return new WaitForFixedUpdate();
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(target.Body.IsSleeping(), Is.True,
                "The production proof must approach the naturally settled authored cut-pine element.");
            var metrics = new CaptureMetrics(target);
            var targetScoreEvents = 0;
            void RecordTargetScore(RuntimeCollectibleBody body, int _)
            {
                if (body == target) targetScoreEvents++;
            }
            session.ScoreCommitted += RecordTargetScore;

            try
            {
                var targetXZ = new Vector2(target.SpawnPosition.x, target.SpawnPosition.z);
                var route = new[]
                {
                    new Vector2(-35f, 0f),
                    new Vector2(-35f, -23f),
                    targetXZ
                };
                foreach (var waypoint in route)
                    yield return DriveThroughGameplayMotor(session, target, waypoint, metrics, 16f);

                var observationDeadline = Time.fixedTime + 3f;
                while (Time.fixedTime < observationDeadline)
                {
                    var current = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                    session.SetMoveIntentOverride((targetXZ - current) * 1.5f);
                    yield return new WaitForFixedUpdate();
                    metrics.Observe(target);
                }
                session.ClearMoveIntentOverride();
                CaptureOptionalEvidence("CutPineBridge_RimContact");

                Assert.That(metrics.MinimumBoundsY, Is.LessThanOrEqualTo(metrics.InitialBoundsY - 0.30f),
                    "The authored cut-pine element did not physically descend by at least 0.30 m.");
                CollectionAssert.AreEqual(new[]
                {
                    CaptureLifecycleState.Grounded,
                    CaptureLifecycleState.RimContact,
                    CaptureLifecycleState.Falling,
                    CaptureLifecycleState.CaptureCommitted,
                    CaptureLifecycleState.Pooled
                }, metrics.States);
                Assert.That(metrics.FallingFixedFrames, Is.GreaterThanOrEqualTo(3));
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled));
                Assert.That(target.ScoreCommitted, Is.True);
                Assert.That(target.gameObject.activeSelf, Is.False);
                Assert.That(float.IsFinite(target.Body.position.x) && float.IsFinite(target.Body.position.y) &&
                            float.IsFinite(target.Body.position.z), Is.True,
                    "The bridging cut-pine element produced a non-finite position.");
                Assert.That(targetScoreEvents, Is.EqualTo(1));
                Debug.Log($"PB PRODUCTION CUT-PINE CAPTURE PASS: " +
                          $"descent={metrics.InitialBoundsY - metrics.MinimumBoundsY:F3}m; " +
                          $"state={target.State}; visibleOpening={session.VisibleOpeningDiameter:F3}m; " +
                          $"scoreEvents={targetScoreEvents}");
            }
            finally
            {
                session.ClearMoveIntentOverride();
                session.ScoreCommitted -= RecordTargetScore;
            }
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator DowntownStarterLoopGrowsThroughOrdinaryMotorAndResets()
        {
            Time.timeScale = 1f;
            var load = SceneManager.LoadSceneAsync("CityDowntown", LoadSceneMode.Single);
            while (!load.isDone) yield return null;
            yield return null;
            var bindings = Bindings(); bindings.ValidateOrThrow();
            while (FrontendFlowController.Active == null || FrontendFlowController.Active.Route != FrontendRoute.Home) yield return null;
            FrontendFlowController.Active.SetSelectedMode(FrontendMatchMode.Solo);
            FrontendFlowController.Active.BeginStartRequest();
            yield return null;
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var initialActiveBodyCount = session.ActiveBodyCount;
            var starts = session.CollectibleBodies.Where(b => b.StableInstanceId.StartsWith("dx-starter-", StringComparison.Ordinal)).ToArray();
            Assert.That(starts.Length, Is.EqualTo(16));
            var scored = new HashSet<string>();
            var duplicate = false;
            void ObserveScore(RuntimeCollectibleBody body, int value)
            {
                if (!scored.Add(body.StableInstanceId)) duplicate = true;
            }
            session.ScoreCommitted += ObserveScore;
            CaptureOptionalEvidence("Downtown_Start");
            try
            {
                foreach (var target in starts.OrderBy(b => Vector3.Distance(b.SpawnPosition, session.AperturePosition)))
                {
                    if (target.ScoreCommitted) continue;
                    var metrics = new CaptureMetrics(target);
                    var deadline = Time.fixedTime + 20f;
                    while (!target.ScoreCommitted && Time.fixedTime < deadline)
                    {
                        var visibleTarget = target.WorldBounds.center;
                        var delta = new Vector2(visibleTarget.x, visibleTarget.z) - new Vector2(session.AperturePosition.x,session.AperturePosition.z);
                        session.SetMoveIntentOverride(delta * 2f);
                        yield return new WaitForFixedUpdate(); metrics.Observe(target);
                    }
                    if (!target.ScoreCommitted)
                        Debug.Log($"PB DOWNTOWN START FAILED target={target.StableInstanceId}; hole={session.AperturePosition}; targetPosition={target.Body.position}; diameter={session.VisibleOpeningDiameter}; required={target.RequiredCaptureDiameter}; constraints={target.Body.constraints}");
                    Assert.That(target.ScoreCommitted, Is.True, target.StableInstanceId + " failed capture: " + string.Join(">",metrics.States));
                    Assert.That(metrics.FallingFixedFrames, Is.GreaterThanOrEqualTo(3));
                }
                session.ClearMoveIntentOverride();
                var starterScore = starts.Sum(body => body.ValueHalfUnits);
                Assert.That(session.ScoreHalfUnits, Is.EqualTo(starterScore));
                Assert.That(session.Snapshot.level,
                    Is.EqualTo(GrowthCurve.LevelFor(starterScore, session.GrowthProfile)));
                Assert.That(duplicate, Is.False);
                CaptureOptionalEvidence("Downtown_StarterComplete");
                Debug.Log($"PB DOWNTOWN HONEST START: count={scored.Count}; halfUnits={session.ScoreHalfUnits}; level={session.Snapshot.level}; diameter={session.VisibleOpeningDiameter}; active={session.ActiveBodyCount}");
                if(Environment.GetEnvironmentVariable("PB_DOWNTOWN_LONG_ROUTE")=="1")
                {
                    var courts=new[]{new Vector2(-30f,35f),new Vector2(0f,65f),new Vector2(-65f,0f),new Vector2(34f,-30f)};
                    for(var court=0;court<courts.Length;court++)
                    {
                        var local=session.CollectibleBodies.Where(b=>b.StableInstanceId.StartsWith("dx-market-crate-",StringComparison.Ordinal) && Vector2.Distance(new Vector2(b.SpawnPosition.x,b.SpawnPosition.z),courts[court])<10f).ToArray();
                        Assert.That(local.Length,Is.EqualTo(12));
                        foreach(var target in local.OrderBy(b=>Vector3.Distance(b.SpawnPosition,session.AperturePosition)))
                        {
                            if(target.ScoreCommitted) continue;
                            var metrics=new CaptureMetrics(target);
                            var traceCapture=Environment.GetEnvironmentVariable("PB_DOWNTOWN_CAPTURE_TRACE")=="1";
                            var traceProbe=traceCapture?(target.GetComponent<ReleaseCandidateCollisionProbe>()??target.gameObject.AddComponent<ReleaseCandidateCollisionProbe>()):null;
                            if(traceProbe!=null) traceProbe.TraceBody=target.Body;
                            var nextTrace=Time.fixedTime+5f;
                            var deadline=Time.fixedTime+45f;
                            var driver=new DowntownOrdinaryInputDriver();
                            while(!target.ScoreCommitted && Time.fixedTime<deadline)
                            {
                                // Traffic may have displaced loose cargo before arrival. Follow the actual
                                // visible target through the normal motor, never its obsolete reset position.
                                driver.Tick(session,target,traceProbe);
                                yield return new WaitForFixedUpdate(); metrics.Observe(target);
                                if(traceCapture && Time.fixedTime>=nextTrace)
                                {
                                    nextTrace=Time.fixedTime+1f;
                                    var b=target.WorldBounds;var hole=session.AperturePosition;var radius=session.VisibleOpeningDiameter*.5f;
                                    Debug.Log($"PB DOWNTOWN CAPTURE TRACE {target.StableInstanceId}; t={Time.fixedTime}; state={target.State}; root={target.Body.position}; rot={target.Body.rotation}; bounds={b}; hole={hole}; opening={radius*2f}; eligible={target.IsCaptureEligible(radius*2f)}; centeredFit={target.IsFullyInsideAperture(new Vector3(target.Body.position.x,hole.y,target.Body.position.z),radius)}; fullInside={target.IsFullyInsideAperture(hole,radius)}; velocity={target.Body.linearVelocity}; force={traceProbe.AccumulatedForce}; contactTime={traceProbe.ContactSnapshotTime}; contacts={traceProbe.ContactSnapshot}");
                                }
                            }
                            if(!target.ScoreCommitted)
                            {
                                CaptureOptionalEvidence("Downtown_MarketRoute_Failure");
                                Debug.Log($"PB DOWNTOWN ROUTE FAILED target={target.StableInstanceId}; hole={session.AperturePosition}; targetPosition={target.Body.position}; diameter={session.VisibleOpeningDiameter}; required={target.RequiredCaptureDiameter}; constraints={target.Body.constraints}; states={string.Join(">",metrics.States)}");
                            }
                            if(driver.RecoveryCount>0)
                                Debug.Log($"PB DOWNTOWN RECOVERY result target={target.StableInstanceId}; attempts={driver.RecoveryCount}; fallingRecoveries={driver.FallingRecoveryCount}; scored={target.ScoreCommitted}; fallingFrames={metrics.FallingFixedFrames}; states={string.Join(">",metrics.States)}");
                            Assert.That(target.ScoreCommitted,Is.True,target.StableInstanceId+" on ordinary market route");
                            Assert.That(metrics.FallingFixedFrames,Is.GreaterThanOrEqualTo(3));
                        }
                        CaptureOptionalEvidence("Downtown_MarketRoute_"+court);
                        Debug.Log($"PB DOWNTOWN HONEST COURT {court}: halfUnits={session.ScoreHalfUnits}; level={session.Snapshot.level}; position={session.AperturePosition}");
                    }
                    Assert.That(session.Snapshot.level,Is.GreaterThanOrEqualTo(3));
                    Assert.That(duplicate,Is.False);
                }
            }
            finally { session.ScoreCommitted -= ObserveScore; session.ClearMoveIntentOverride(); }
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            Assert.That(session.ScoreHalfUnits, Is.Zero);
            Assert.That(session.ActiveBodyCount, Is.EqualTo(initialActiveBodyCount));
            Assert.That(starts.All(b => !b.ScoreCommitted), Is.True);
        }

        // Shared test driver: fixture tests may arrange initial conditions elsewhere,
        // but this driver has only the same observation and normal-input authority
        // as the ordinary saved-city route above.
        internal sealed class DowntownOrdinaryInputDriver
        {
            private float stalledSeconds;
            private float lateralUntil=-1f;
            private Vector2 lateralDirection;
            private Vector2 recoveryBasis;
            private int recoveryCount;
            public int RecoveryCount=>recoveryCount;
            public int FallingRecoveryCount { get; private set; }

            public void Tick(PolarityArenaSession session,RuntimeCollectibleBody target,ReleaseCandidateCollisionProbe traceProbe)
            {
                var current=target.WorldBounds.center;
                var destination=new Vector2(current.x,current.z);
                var holeXZ=new Vector2(session.AperturePosition.x,session.AperturePosition.z);
                // A displaced crate may rest on a vehicle or wedge against another prop.
                // Holding the hole under its centre only presses it onto that support.
                // Use an ordinary lateral input before approaching again; keep the same
                // deadline, live traffic, collisions, fit and score requirements.
                if(lateralUntil>=0f && Time.fixedTime>=lateralUntil)
                {
                    Debug.Log($"PB DOWNTOWN RECOVERY reapproach target={target.StableInstanceId}; attempt={recoveryCount}; t={Time.fixedTime}; bounds={target.WorldBounds}; state={target.State}");
                    lateralUntil=-1f;
                }
                var stalled=(target.State==CaptureLifecycleState.RimContact || target.State==CaptureLifecycleState.Falling) &&
                    target.Body.linearVelocity.sqrMagnitude<.0225f &&
                    Vector2.Distance(destination,holeXZ)<session.VisibleOpeningDiameter*1.2f;
                stalledSeconds=stalled && lateralUntil<0f?stalledSeconds+Time.fixedDeltaTime:0f;
                if(stalledSeconds>=2f)
                {
                    var radial=(destination-holeXZ).normalized;
                    if(radial.sqrMagnitude<.5f) radial=Vector2.up;
                    if(recoveryCount==0) recoveryBasis=new Vector2(-radial.y,radial.x);
                    var angle=(recoveryCount%4)*Mathf.PI*.5f;
                    lateralDirection=new Vector2(
                        recoveryBasis.x*Mathf.Cos(angle)-recoveryBasis.y*Mathf.Sin(angle),
                        recoveryBasis.x*Mathf.Sin(angle)+recoveryBasis.y*Mathf.Cos(angle));
                    if(target.State==CaptureLifecycleState.Falling) FallingRecoveryCount++;
                    recoveryCount++;
                    lateralUntil=Time.fixedTime+2f;
                    stalledSeconds=0f;
                    Debug.Log($"PB DOWNTOWN RECOVERY lateral target={target.StableInstanceId}; state={target.State}; attempt={recoveryCount}; t={Time.fixedTime}; direction={lateralDirection}; bounds={target.WorldBounds}; velocity={target.Body.linearVelocity}; contactTime={traceProbe?.ContactSnapshotTime}; contacts={traceProbe?.ContactSnapshot}");
                }
                if(lateralUntil>=0f) destination+=lateralDirection*(session.VisibleOpeningDiameter*.65f);
                session.SetMoveIntentOverride((destination-holeXZ)*2f);
            }
        }

        private static IEnumerator DriveThroughGameplayMotor(
            PolarityArenaSession session,
            RuntimeCollectibleBody observedBody,
            Vector2 destination,
            CaptureMetrics metrics,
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
                metrics.Observe(observedBody);
            }

            var finalPosition = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
            Assert.That(Vector2.Distance(finalPosition, destination), Is.LessThanOrEqualTo(0.35f),
                $"Gameplay motor did not reach route waypoint {destination}; stopped at {finalPosition}.");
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
                name = "PB_TEST_ProductionCaptureEvidence",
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
                File.WriteAllBytes(Path.Combine(folder, $"PB_ProductionCapture_{phase}.png"), readback.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = originalTarget;
                RenderTexture.active = originalActive;
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        private sealed class CaptureMetrics
        {
            public CaptureMetrics(RuntimeCollectibleBody body)
            {
                InitialBoundsY = body.WorldBounds.min.y;
                MinimumBoundsY = InitialBoundsY;
                States.Add(body.State);
            }

            public List<CaptureLifecycleState> States { get; } = new List<CaptureLifecycleState>();
            public float InitialBoundsY { get; }
            public float MinimumBoundsY { get; private set; }
            public int FallingFixedFrames { get; private set; }

            public void Observe(RuntimeCollectibleBody body)
            {
                if (body.State == CaptureLifecycleState.Falling)
                {
                    FallingFixedFrames++;
                    if (FallingFixedFrames <= 3)
                        CaptureOptionalEvidence($"FallingFrame_{FallingFixedFrames:00}");
                }
                if (States[States.Count - 1] != body.State)
                {
                    States.Add(body.State);
                    CaptureOptionalEvidence($"{States.Count - 1:00}_{body.State}");
                }
                if (body.gameObject.activeInHierarchy)
                    MinimumBoundsY = Mathf.Min(MinimumBoundsY, body.WorldBounds.min.y);
            }
        }
    }
}
