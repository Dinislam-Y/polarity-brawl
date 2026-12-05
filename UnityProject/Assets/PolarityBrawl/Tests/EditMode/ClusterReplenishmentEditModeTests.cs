using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Editor.Validation;
using PolarityBrawl.Runtime;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class ClusterReplenishmentEditModeTests
    {
        // Six named curated hubs inside the 26-receipt production roster; each hub
        // must keep its exact membership and restore rings before its large centre.
        private static readonly Dictionary<string, (int Members, string CentreId)> ExpectedHubs =
            new Dictionary<string, (int Members, string CentreId)>(StringComparer.Ordinal)
            {
                ["hub-food-pavilion"] = (10, "hub-food-pavilion-centre"),
                ["hub-beach-umbrella"] = (10, "hub-beach-umbrella-centre"),
                ["hub-playground-slide"] = (10, "hub-play-slide-centre"),
                ["hub-outcrop-mountain"] = (9, "hub-outcrop-mountain-centre"),
                ["hub-harbour-port"] = (9, "hub-harbour-port-centre"),
                ["hub-ferris-plaza"] = (10, "hub-ferris-wheel-centre")
            };

        [Test]
        public void SavedSceneOwnsNamedHubsInsideAtomicReceiptRosterAndDefinitionOwnedCaptureRequirements()
        {
            var scene = EditorSceneManager.OpenScene(ReleaseCandidateValidationRunner.ScenePath);
            var roots = scene.GetRootGameObjects();
            var groups = roots.SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
            var bodies = roots.SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true)).ToArray();

            Assert.That(groups.Length, Is.GreaterThanOrEqualTo(ExpectedHubs.Count),
                "The production arena must keep at least the six curated named hubs.");
            Assert.That(bodies.Length, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(groups.SelectMany(group => group.Bodies).Distinct().Count(), Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(groups.SelectMany(group => group.Bodies).Select(body => body.StableInstanceId)
                .Distinct(StringComparer.Ordinal).Count(), Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(groups.SelectMany(group => group.Bodies).Count(),
                Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount),
                "Every saved body must be owned by exactly one atomic replenishment receipt.");
            Assert.That(ExpectedHubs.Keys.All(id => groups.Any(group => group.ClusterId == id)),
                Is.True, "A named curated hub receipt is missing from the saved scene.");

            foreach (var group in groups)
            {
                Assert.That(group.ReplenishmentEnabled, Is.True, group.ClusterId);
                Assert.That(group.EmptyCooldownSeconds,
                    Is.EqualTo(ArenaMicroScene.ProductionEmptyCooldownSeconds).Within(0.0001f), group.ClusterId);
                Assert.That(group.ContinuousClearanceSeconds,
                    Is.EqualTo(ArenaMicroScene.ProductionContinuousClearanceSeconds).Within(0.0001f), group.ClusterId);
                Assert.That(group.RevealCadenceSeconds,
                    Is.EqualTo(ArenaMicroScene.ProductionRevealCadenceSeconds).Within(0.0001f), group.ClusterId);
                Assert.That(group.ApertureClearanceMargin,
                    Is.EqualTo(ArenaMicroScene.ProductionApertureClearanceMargin).Within(0.0001f), group.ClusterId);
                Assert.That(group.CollisionSafetyMargin,
                    Is.EqualTo(ArenaMicroScene.ProductionCollisionSafetyMargin).Within(0.0001f), group.ClusterId);
                Assert.That(group.MaximumPermittedPenetration,
                    Is.EqualTo(ArenaMicroScene.ProductionMaximumPermittedPenetration).Within(0.0001f), group.ClusterId);
                Assert.That(group.Bodies.Count, Is.GreaterThan(0), group.ClusterId);
                if (!ExpectedHubs.TryGetValue(group.ClusterId, out var hub))
                    continue;
                Assert.That(group.Bodies.Count, Is.EqualTo(hub.Members), group.ClusterId);
                Assert.That(group.Bodies[group.Bodies.Count - 1].StableInstanceId,
                    Is.EqualTo(hub.CentreId),
                    group.ClusterId + " must restore its surrounding rings before the large centre.");
            }

            var overrides = bodies.Where(body => body.RequiredCaptureDiameterOverride > 0f).ToArray();
            Assert.That(overrides, Is.Empty,
                "Production capture requirements must be definition-owned after the scale audit.");
            Assert.That(bodies.All(body =>
                    WorkshopAuthoringValues.CaptureDiameter(body.Collectible) > 0f &&
                    Mathf.Approximately(body.RequiredCaptureDiameter,
                        WorkshopAuthoringValues.CaptureDiameter(body.Collectible))), Is.True,
                "Every saved body must resolve its capture diameter from its collectible definition.");
            Assert.DoesNotThrow(() => ReferenceAtlasValidationRunner.ValidateSavedProductionArena());
        }

        [Test]
        public void ScoreLedgerCommitsOncePerStableIdAndGenerationWithoutChangingLegacyContract()
        {
            var ledger = new ScoreLedger();
            Assert.That(ledger.TryCommit("saved-body", 5), Is.True);
            Assert.That(ledger.TryCommit("saved-body", 5), Is.False);
            Assert.That(ledger.TryCommit("regenerating-body", 0, 7), Is.True);
            Assert.That(ledger.TryCommit("regenerating-body", 0, 7), Is.False);
            Assert.That(ledger.TryCommit("regenerating-body", 1, 7), Is.True);
            Assert.That(ledger.TryCommit("regenerating-body", 1, 7), Is.False);
            Assert.That(ledger.ScoreHalfUnits, Is.EqualTo(19));
            Assert.That(ledger.UniqueCommitCount, Is.EqualTo(3));
            Assert.That(ledger.RetainedIdentityCount, Is.EqualTo(2));
            Assert.That(ledger.TryCommit("regenerating-body", 0, 7), Is.False,
                "A generation older than the last committed generation must remain rejected.");

            ledger.Restart();
            Assert.That(ledger.ScoreHalfUnits, Is.Zero);
            Assert.That(ledger.UniqueCommitCount, Is.Zero);
            Assert.That(ledger.RetainedIdentityCount, Is.Zero);
            Assert.That(ledger.TryCommit("regenerating-body", 0, 7), Is.True);
        }

        [Test]
        public void ScoreLedgerRetainsAtMostOneGenerationPerStableIdAcrossThousandsOfGenerations()
        {
            var ledger = new ScoreLedger();
            const int generationCount = 4096;
            const int stableIdCount = 48;
            const int expectedSuccessfulCommits = generationCount * stableIdCount;
            var stableIds = Enumerable.Range(0, stableIdCount).Select(index => $"body-{index:00}").ToArray();

            for (var generation = 0; generation < generationCount; generation++)
            {
                for (var stableId = 0; stableId < stableIds.Length; stableId++)
                {
                    if (!ledger.TryCommit(stableIds[stableId], generation, 1))
                        Assert.Fail($"Cartesian commit failed for {stableIds[stableId]} generation {generation}.");
                }
                Assert.That(ledger.TryCommit(stableIds[0], generation, 1), Is.False, $"duplicate {generation}");
                if (generation > 0)
                    Assert.That(ledger.TryCommit(stableIds[stableIds.Length - 1], generation - 1, 1), Is.False,
                        $"out-of-order generation {generation - 1}");
            }

            Assert.That(ledger.RetainedIdentityCount, Is.EqualTo(stableIdCount));
            Assert.That(ledger.UniqueCommitCount, Is.EqualTo(expectedSuccessfulCommits));
            Assert.That(ledger.ScoreHalfUnits, Is.EqualTo(expectedSuccessfulCommits));
            Assert.That(ledger.TryCommit(stableIds[0], generationCount - 1, 1), Is.False);
            Assert.That(ledger.TryCommit(stableIds[0], 0, 1), Is.False);

            ledger.Restart();
            Assert.That(ledger.RetainedIdentityCount, Is.Zero);
            Assert.That(ledger.UniqueCommitCount, Is.Zero);
            Assert.That(ledger.ScoreHalfUnits, Is.Zero);
        }
    }
}
