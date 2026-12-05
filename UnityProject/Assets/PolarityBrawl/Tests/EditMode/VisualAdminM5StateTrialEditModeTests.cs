using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.VisualMapAdminM1.Editor;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class VisualAdminM5StateTrialEditModeTests
    {
        [SetUp]
        public void SetUp() => MapEditorAdminM5State.ClearAll();

        [TearDown]
        public void TearDown() => MapEditorAdminM5State.ClearAll();

        [Test]
        public void StateRoundTrip_PreservesPlanCatalogueAndTrialRequest()
        {
            var plan = new MapAdminM5Plan
            {
                sourceScenePath = "Assets/Maps/A.unity",
                sourceHash = "hash-a",
                targetId = "body-a",
                targetName = "House",
                active = true,
                tab = MapAdminM5Tab.Collider,
                selectedScenarios = new List<string> { "Центр · малое отверстие" },
                trialSeed = 77,
                trialLimit = 4.5f
            };
            var catalogue = new MapAdminM5SourceCatalogue
            {
                sourceScenePath = plan.sourceScenePath,
                sourceSceneHash = plan.sourceHash,
                objects = new List<MapAdminM5SourceSnapshot>
                {
                    new() { id = plan.targetId, displayName = plan.targetName }
                }
            };
            var request = new MapAdminM5TrialRequest
            {
                operationId = "trial-1",
                action = "RUN",
                targetId = plan.targetId,
                targetIds = new List<string> { plan.targetId },
                scenarios = new List<string>(plan.selectedScenarios),
                seed = plan.trialSeed,
                limit = plan.trialLimit
            };

            MapEditorAdminM5State.SavePlan(plan);
            MapEditorAdminM5State.SaveCatalogue(catalogue);
            MapEditorAdminM5State.SaveTrialRequest(request);

            Assert.AreEqual(MapAdminM5Tab.Collider, MapEditorAdminM5State.LoadPlan().tab);
            Assert.AreEqual("House", MapEditorAdminM5State.LoadCatalogue().Find("body-a").displayName);
            Assert.AreEqual(77, MapEditorAdminM5State.LoadTrialRequest().seed);
            Assert.AreEqual("Центр · малое отверстие", MapEditorAdminM5State.LoadTrialRequest().scenarios[0]);
        }

        [Test]
        public void ClearAll_RemovesEveryM5SessionOwner()
        {
            MapEditorAdminM5State.SavePlan(new MapAdminM5Plan { targetId = "x" });
            MapEditorAdminM5State.SavePending(new MapAdminM5Plan { targetId = "x" });
            MapEditorAdminM5State.SaveResult(new MapAdminM5SaveResult { status = "SAVED" });
            MapEditorAdminM5State.SaveCatalogue(new MapAdminM5SourceCatalogue());
            MapEditorAdminM5State.SaveTrialRequest(new MapAdminM5TrialRequest { action = "RUN" });
            MapEditorAdminM5State.TrialPresentation = true;
            MapEditorAdminM5State.VisualSceneOverride = "Assets/Test.unity";

            MapEditorAdminM5State.ClearAll();

            Assert.IsNull(MapEditorAdminM5State.LoadPlan());
            Assert.IsNull(MapEditorAdminM5State.LoadPending());
            Assert.IsNull(MapEditorAdminM5State.LoadResult());
            Assert.IsNull(MapEditorAdminM5State.LoadCatalogue());
            Assert.IsNull(MapEditorAdminM5State.LoadTrialRequest());
            Assert.IsFalse(MapEditorAdminM5State.TrialPresentation);
            Assert.IsEmpty(MapEditorAdminM5State.VisualSceneOverride);
        }

        [Test]
        public void SourceClipGuard_AllowsNonAnimatedObjectsAndRejectsIncompleteIdentity()
        {
            Assert.IsTrue(MapEditorAdminM5SaveBridge.SourceClipUnchanged(new MapAdminM5Plan
            {
                sourceClipPath = string.Empty,
                sourceClipHash = string.Empty
            }));
            Assert.IsFalse(MapEditorAdminM5SaveBridge.SourceClipUnchanged(new MapAdminM5Plan
            {
                sourceClipPath = string.Empty,
                sourceClipHash = "stale-hash"
            }));
            Assert.IsFalse(MapEditorAdminM5SaveBridge.SourceClipUnchanged(new MapAdminM5Plan
            {
                sourceClipPath = "Assets/Missing.anim",
                sourceClipHash = string.Empty
            }));
        }

        [Test]
        public void ReturnToAuthoringRequest_UsesExistingTypedM5BridgeContract()
        {
            var plan = new MapAdminM5Plan
            {
                sourceScenePath = "Assets/Maps/ChangedSinceTrial.unity",
                sourceHash = "stale-on-purpose",
                targetId = "house-a",
                targetName = "House"
            };

            var request = MapEditorAdminM5Controller.CreateReturnToAuthoringRequest(plan);

            Assert.AreEqual("RETURN", request.action);
            Assert.IsNotEmpty(request.operationId);
            Assert.AreEqual(plan.sourceScenePath, request.sourceScenePath);
            Assert.AreEqual(plan.sourceHash, request.sourceHash);
            Assert.AreEqual(plan.targetId, request.targetId);
            CollectionAssert.AreEqual(new[] { plan.targetId }, request.targetIds);
            Assert.DoesNotThrow(() => MapEditorAdminM5SaveBridge.ValidateTrialRequest(request),
                "Return must cross domain reload through the existing typed M5 request queue.");
        }

        [Test]
        public void ReturnToAuthoringRequest_RejectsMissingTarget()
        {
            Assert.Throws<InvalidOperationException>(() =>
                MapEditorAdminM5Controller.CreateReturnToAuthoringRequest(new MapAdminM5Plan()));

            Assert.Throws<InvalidOperationException>(() =>
                MapEditorAdminM5SaveBridge.ValidateTrialRequest(new MapAdminM5TrialRequest
                {
                    operationId = "return-1",
                    action = "RETURN"
                }));
        }

        [Test]
        public void BatchCaseReadinessGrace_AllowsRouteRestartBeforeBlocking()
        {
            var method = typeof(WorkshopTrials).GetMethod("CaseReadinessExpired",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(method);
            bool Expired(double started, double now) => (bool)method.Invoke(null, new object[] { started, now });
            Assert.IsFalse(Expired(100d, 100d));
            Assert.IsFalse(Expired(100d, 105d));
            Assert.IsTrue(Expired(100d, 105.001d));
        }

        [Test]
        public void TruthfulPass_RequiresScenarioSpecificEvidence()
        {
            var capture = Result("PASS", "CAPTURE_ONCE", 1, 1, .2f, 2f);
            var negative = Result("PASS", "NO_CAPTURE", 0, 11, 2f, 2f);
            var falseCapture = Result("PASS", "CAPTURE_ONCE", 0, 30, 2f, 2f);
            var shortNegative = Result("PASS", "NO_CAPTURE", 0, 5, .5f, 2f);

            Assert.IsTrue(WorkshopTrials.IsTruthfulPass(capture));
            Assert.IsTrue(WorkshopTrials.IsTruthfulPass(negative));
            Assert.IsFalse(WorkshopTrials.IsTruthfulPass(falseCapture));
            Assert.IsFalse(WorkshopTrials.IsTruthfulPass(shortNegative));
            Assert.AreEqual("INVALID_PASS", WorkshopTrials.EffectiveStatus(falseCapture));
        }

        [Test]
        public void NormalizeAndComparison_UseDataNotUiNames()
        {
            var first = Result("PASS", "CAPTURE_ONCE", 1, 20, 1.2f, 3f);
            first.scenario = "Спереди · большое отверстие";
            first.bodyId = "body-a";
            first.seed = 1729;
            first.isolated = true;
            first.openingDiameter = 4.25f;
            first.fixedDeltaTime = 1f / 60f;
            var same = UnityEngine.JsonUtility.FromJson<WorkshopTrialResult>(UnityEngine.JsonUtility.ToJson(first));

            Assert.IsTrue(WorkshopTrials.SameNormalizedInput(first, same));
            Assert.IsTrue(WorkshopTrials.SameNormalizedOutcome(first, same));
            var normalized = WorkshopTrials.Normalize(first, true);
            Assert.IsTrue(normalized.stale);
            Assert.IsTrue(normalized.truthfulPass);

            same.seed++;
            Assert.IsFalse(WorkshopTrials.SameNormalizedInput(first, same));
            same.seed = first.seed;
            same.status = "FAIL";
            Assert.IsTrue(WorkshopTrials.SameNormalizedInput(first, same));
            Assert.IsFalse(WorkshopTrials.SameNormalizedOutcome(first, same));
        }

        [Test]
        public void ReplayComparison_ReloadsPersistedPreviousResultAfterDomainReload()
        {
            string previousPath = Path.Combine(WorkshopPaths.EvidenceRoot, "previous-trials.json");
            byte[] backup = File.Exists(previousPath) ? File.ReadAllBytes(previousPath) : null;
            var field = typeof(WorkshopTrials).GetField("previousResults",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(field);
            var cache = (List<WorkshopTrialResult>)field.GetValue(null);

            try
            {
                Directory.CreateDirectory(WorkshopPaths.EvidenceRoot);
                cache.Clear();
                var previous = Result("FAIL", "NO_CAPTURE", 1, 27, .45f, 3f);
                previous.scenario = "Центр · малое отверстие";
                previous.bodyId = "body-replay";
                previous.seed = 20260920;
                previous.isolated = true;
                previous.openingDiameter = 5f;
                previous.fixedDeltaTime = 1f / 60f;
                File.WriteAllText(previousPath,
                    "{\"results\":[" + UnityEngine.JsonUtility.ToJson(previous) + "]}");
                var replay = UnityEngine.JsonUtility.FromJson<WorkshopTrialResult>(
                    UnityEngine.JsonUtility.ToJson(previous));

                Assert.IsTrue(WorkshopTrials.TryComparePrevious(replay, out var restored,
                    out bool sameInput, out bool sameOutcome));
                Assert.AreEqual(previous.status, restored.status);
                Assert.IsTrue(sameInput);
                Assert.IsTrue(sameOutcome);

                replay.seed++;
                Assert.IsTrue(WorkshopTrials.TryComparePrevious(replay, out _,
                    out sameInput, out sameOutcome));
                Assert.IsFalse(sameInput);
                Assert.IsFalse(sameOutcome);
            }
            finally
            {
                cache.Clear();
                if (backup == null)
                {
                    if (File.Exists(previousPath)) File.Delete(previousPath);
                }
                else File.WriteAllBytes(previousPath, backup);
            }
        }

        [Test]
        public void ProblemSummary_BlocksBackendFalsePass()
        {
            var falsePass = Result("PASS", "CAPTURE_ONCE", 0, 20, 1f, 1f);
            string summary = WorkshopTrials.ProblemSummary(falsePass);
            StringAssert.Contains("PASS без подтверждающего predicate", summary);
            Assert.AreEqual("INVALID_PASS", WorkshopTrials.EffectiveStatus(falsePass));
        }

        static WorkshopTrialResult Result(string status, string expected, int score, int ticks,
            float elapsed, float limit) => new()
        {
            status = status,
            expected = expected,
            scoreEvents = score,
            ticks = ticks,
            elapsed = elapsed,
            timeLimit = limit
        };
    }
}
