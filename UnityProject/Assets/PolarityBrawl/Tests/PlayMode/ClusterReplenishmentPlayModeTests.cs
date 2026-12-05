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
using UnityEngine.TestTools.Utils;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class ClusterReplenishmentPlayModeTests
    {
        [UnityTest, Timeout(60000)]
        public IEnumerator GroupFsmWaitsForExactEmptyThenRestoresSavedBodiesAndDirtyRestartCancelsReveal()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            session.SetAperturePositionForValidation(Vector2.zero);
            yield return new WaitForFixedUpdate();

            var group = session.MicroScenes.Single(item => item.ClusterId == "item-arena-01");
            Assert.That(group.MaximumAuthoredPairPenetration,
                Is.LessThanOrEqualTo(group.MaximumPermittedPenetration + 0.0001f),
                "The saved starter group must not require an authored penetration exception.");
            var authoredPositions = group.Bodies.ToDictionary(body => body, body => body.SpawnPosition);
            var authoredRotations = group.Bodies.ToDictionary(body => body, body => body.SpawnRotation);
            var authoredScales = group.Bodies.ToDictionary(body => body, body => body.AuthoredLocalScale);
            var authoredKinematic = group.Bodies.ToDictionary(body => body, body => body.AuthoredIsKinematic);
            var authoredGravity = group.Bodies.ToDictionary(body => body, body => body.AuthoredUseGravity);
            var authoredColliderFlags = group.Bodies.ToDictionary(
                body => body,
                body => body.GetComponentsInChildren<Collider>(true).Select(collider => collider.enabled).ToArray());

            for (var i = 0; i < group.Bodies.Count - 1; i++) PoolWithoutScore(group.Bodies[i]);
            yield return new WaitForFixedUpdate();
            Assert.That(group.ReplenishmentState, Is.EqualTo(ClusterReplenishmentState.Live));
            Assert.That(group.Generation, Is.Zero);
            Assert.That(group.Bodies.Count(body => body.State == CaptureLifecycleState.Pooled), Is.EqualTo(group.Bodies.Count - 1));

            group.TickReplenishmentFixed(Time.fixedTime + 10f, session.AperturePosition, session.CaptureDiameter * 0.5f);
            Assert.That(group.ReplenishmentState, Is.EqualTo(ClusterReplenishmentState.Live),
                "N-1 pooled bodies must not start or pre-age the empty cooldown.");
            PoolWithoutScore(group.Bodies[group.Bodies.Count - 1]);
            yield return new WaitForFixedUpdate();
            Assert.That(group.ReplenishmentState, Is.EqualTo(ClusterReplenishmentState.EmptyCooldown));
            var emptiedAt = group.ReplenishmentStateEnteredAt;

            while (Time.fixedTime - emptiedAt <
                   ArenaMicroScene.ProductionEmptyCooldownSeconds - Time.fixedDeltaTime * 2f)
                yield return new WaitForFixedUpdate();
            Assert.That(group.Bodies.All(body => !body.gameObject.activeSelf), Is.True);
            Assert.That(group.ReplenishmentState, Is.EqualTo(ClusterReplenishmentState.EmptyCooldown));
            CaptureOptionalEvidence("01_empty");
            while (group.ReplenishmentState == ClusterReplenishmentState.EmptyCooldown)
                yield return new WaitForFixedUpdate();
            Assert.That(Time.fixedTime - emptiedAt,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionEmptyCooldownSeconds - 0.001f));
            Assert.That(group.ReplenishmentState, Is.EqualTo(ClusterReplenishmentState.AwaitingClearance));

            while (!group.Bodies[0].IsRevealInProgress) yield return new WaitForFixedUpdate();
            var firstRevealAt = group.Bodies[0].RevealStartedAt;
            Assert.That(firstRevealAt - emptiedAt,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionEmptyCooldownSeconds +
                                        ArenaMicroScene.ProductionContinuousClearanceSeconds - 0.001f));
            Assert.That(group.Bodies[0].transform.localScale,
                Is.EqualTo(authoredScales[group.Bodies[0]] * RuntimeCollectibleBody.RevealInitialScaleRatio)
                    .Using(Vector3ComparerWithEqualsOperator.Instance));
            AssertRevealPhysicsIsolated(group.Bodies[0]);

            var midpoint = group.Bodies[0].RevealStartedAt +
                           Mathf.Min(group.Bodies[0].RevealDuration * 0.5f,
                               ArenaMicroScene.ProductionRevealCadenceSeconds * 0.5f);
            while (Time.time < midpoint) yield return null;
            var midActiveCount = group.Bodies.Count(body => body.gameObject.activeSelf);
            Assert.That(midActiveCount, Is.EqualTo(1), "Mid-reveal evidence must contain exactly the story-anchor body.");
            Assert.That(group.Bodies[0].transform.localScale.magnitude,
                Is.GreaterThan(authoredScales[group.Bodies[0]].magnitude * RuntimeCollectibleBody.RevealInitialScaleRatio));
            Assert.That(group.Bodies[0].transform.localScale.magnitude,
                Is.LessThan(authoredScales[group.Bodies[0]].magnitude));
            CaptureOptionalEvidence("02_mid_reveal");

            session.Pause();
            var pausedScale = group.Bodies[0].transform.localScale;
            var pausedFixedTime = Time.fixedTime;
            for (var frame = 0; frame < 8; frame++) yield return null;
            Assert.That(Time.fixedTime, Is.EqualTo(pausedFixedTime).Within(0.000001f));
            Assert.That(group.Bodies[0].transform.localScale,
                Is.EqualTo(pausedScale).Using(Vector3ComparerWithEqualsOperator.Instance));
            session.Resume();

            var revealStarts = Enumerable.Repeat(-1f, group.Bodies.Count).ToArray();
            var restorationDeadline = Time.fixedTime + 6f;
            while ((group.ReplenishmentState != ClusterReplenishmentState.Live || group.CompletedCycleCount < 1) &&
                   Time.fixedTime < restorationDeadline)
            {
                yield return new WaitForFixedUpdate();
                for (var i = 0; i < group.Bodies.Count; i++)
                {
                    if (revealStarts[i] < 0f && group.Bodies[i].IsRevealInProgress)
                        revealStarts[i] = group.Bodies[i].RevealStartedAt;
                }
            }

            Assert.That(group.CompletedCycleCount, Is.EqualTo(1));
            Assert.That(group.Generation, Is.EqualTo(1));
            Assert.That(revealStarts.All(value => value >= 0f), Is.True);
            for (var i = 1; i < revealStarts.Length; i++)
                Assert.That(revealStarts[i] - revealStarts[i - 1],
                    Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionRevealCadenceSeconds - 0.001f));
            foreach (var body in group.Bodies)
            {
                Assert.That(body.Generation, Is.EqualTo(1));
                Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                Assert.That(body.ScoreCommitted, Is.False);
                Assert.That(body.IsRevealInProgress, Is.False);
                Assert.That(body.gameObject.activeSelf, Is.True);
                Assert.That(Vector3.Distance(body.transform.position, authoredPositions[body]), Is.LessThanOrEqualTo(0.001f));
                Assert.That(Quaternion.Angle(body.transform.rotation, authoredRotations[body]), Is.LessThanOrEqualTo(0.1f));
                Assert.That(Vector3.Distance(body.transform.localScale, authoredScales[body]), Is.LessThanOrEqualTo(0.001f));
                Assert.That(body.Body.linearVelocity.magnitude, Is.LessThan(0.001f));
                Assert.That(body.Body.angularVelocity.magnitude, Is.LessThan(0.001f));
                Assert.That(body.Body.isKinematic, Is.EqualTo(authoredKinematic[body]));
                Assert.That(body.Body.useGravity, Is.EqualTo(authoredGravity[body]));
                CollectionAssert.AreEqual(authoredColliderFlags[body],
                    body.GetComponentsInChildren<Collider>(true).Select(collider => collider.enabled).ToArray());
            }
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            var restoredPenetration = MaximumPenetrationDepth(group.Bodies, out var restoredPenetrationPair);
            Assert.That(restoredPenetration,
                Is.LessThanOrEqualTo(Mathf.Max(
                    group.MaximumPermittedPenetration,
                    group.MaximumAuthoredPairPenetration) + 0.0001f),
                $"Restored bodies worsened the saved authored penetration allowance after two physics steps: {restoredPenetrationPair}.");
            CaptureOptionalEvidence("03_full");
            Debug.Log($"PB CLUSTER VISUAL EVIDENCE PASS: empty=0, mid={midActiveCount}, full={group.Bodies.Count}");

            foreach (var body in group.Bodies) PoolWithoutScore(body);
            while (!group.Bodies[0].IsRevealInProgress) yield return new WaitForFixedUpdate();
            Assert.That(group.Generation, Is.EqualTo(2));
            session.RestartSession();
            Physics.SyncTransforms();
            Assert.That(session.Snapshot.scoreHalfUnits, Is.Zero);
            Assert.That(session.PooledBodyCount, Is.Zero);
            Assert.That(session.CollectibleBodies.All(body => body.Generation == 0 &&
                                                          body.State == CaptureLifecycleState.Grounded &&
                                                          !body.IsRevealInProgress &&
                                                          !body.ScoreCommitted), Is.True);
            Assert.That(session.MicroScenes.All(item => item.Generation == 0 &&
                                                      item.CompletedCycleCount == 0 &&
                                                      item.ReplenishmentState == ClusterReplenishmentState.Live), Is.True);
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator ApertureAndActiveCollectibleBlockSlotsUntilPointThreeFiveSecondsContinuouslyClear()
        {
            yield return LoadRc();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var group = session.MicroScenes.Single(item => item.ClusterId == "item-arena-04");
            var first = group.Bodies[0];
            var second = group.Bodies[1];
            foreach (var body in group.Bodies) PoolWithoutScore(body);

            session.SetAperturePositionForValidation(new Vector2(first.SpawnPosition.x, first.SpawnPosition.z));
            var blockedDeadline = Time.fixedTime + 2.75f;
            while (Time.fixedTime < blockedDeadline) yield return new WaitForFixedUpdate();
            Assert.That(group.ReplenishmentState, Is.EqualTo(ClusterReplenishmentState.AwaitingClearance));
            Assert.That(group.Bodies.All(body => !body.gameObject.activeSelf), Is.True);

            session.SetAperturePositionForValidation(Vector2.zero);
            var apertureClearedAt = Time.fixedTime;
            while (Time.fixedTime - apertureClearedAt <
                   ArenaMicroScene.ProductionContinuousClearanceSeconds - Time.fixedDeltaTime * 2f)
                yield return new WaitForFixedUpdate();
            Assert.That(first.IsRevealInProgress, Is.False);
            while (!first.IsRevealInProgress) yield return new WaitForFixedUpdate();
            Assert.That(first.RevealStartedAt - apertureClearedAt,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionContinuousClearanceSeconds - 0.001f));

            var blocker = session.CollectibleBodies.First(body => !group.Bodies.Contains(body));
            var blockerPosition = blocker.SpawnPosition;
            var blockerRotation = blocker.SpawnRotation;
            var blockerKinematic = blocker.Body.isKinematic;
            var blockerGravity = blocker.Body.useGravity;
            blocker.Body.linearVelocity = Vector3.zero;
            blocker.Body.angularVelocity = Vector3.zero;
            blocker.Body.isKinematic = true;
            blocker.Body.useGravity = false;
            blocker.transform.SetPositionAndRotation(second.SpawnPosition, second.SpawnRotation);
            blocker.Body.position = second.SpawnPosition;
            blocker.Body.rotation = second.SpawnRotation;
            Physics.SyncTransforms();
            Assert.That(group.MaximumBoxPenetrationForValidation(second, blocker),
                Is.GreaterThan(group.MaximumPermittedPenetration),
                "The active-body blocker fixture must prove a real overlap deeper than the saved 0.02m gate.");

            var bodyBlockedAt = Time.fixedTime;
            while (Time.fixedTime - bodyBlockedAt < 0.60f) yield return new WaitForFixedUpdate();
            Assert.That(second.gameObject.activeSelf, Is.False, "An occupied slot popped into the blocker.");
            Assert.That(second.State, Is.EqualTo(CaptureLifecycleState.Pooled));

            blocker.transform.SetPositionAndRotation(blockerPosition, blockerRotation);
            blocker.Body.position = blockerPosition;
            blocker.Body.rotation = blockerRotation;
            blocker.Body.isKinematic = blockerKinematic;
            blocker.Body.useGravity = blockerGravity;
            blocker.Body.linearVelocity = Vector3.zero;
            blocker.Body.angularVelocity = Vector3.zero;
            blocker.Body.Sleep();
            Physics.SyncTransforms();
            var blockerClearedAt = Time.fixedTime;
            while (Time.fixedTime - blockerClearedAt <
                   ArenaMicroScene.ProductionContinuousClearanceSeconds - Time.fixedDeltaTime * 2f)
                yield return new WaitForFixedUpdate();
            Assert.That(second.gameObject.activeSelf, Is.False);
            while (!second.IsRevealInProgress) yield return new WaitForFixedUpdate();
            Assert.That(second.RevealStartedAt - blockerClearedAt,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionContinuousClearanceSeconds - 0.001f));
            AssertRevealPhysicsIsolated(second);

            var third = group.Bodies[2];
            var visibleRevealDeadline = Time.fixedTime + second.RevealDuration;
            while (second.CurrentRevealScaleRatio < 0.30f && Time.fixedTime < visibleRevealDeadline)
                yield return new WaitForFixedUpdate();
            Assert.That(second.IsRevealInProgress, Is.True);
            Assert.That(second.CurrentRevealScaleRatio, Is.GreaterThanOrEqualTo(0.30f),
                "The late-block fixture must interrupt a materially visible reveal.");
            var secondGeneration = second.Generation;
            var nextIndexBeforeLateAperture = group.NextRevealIndex;
            var preBlockRatio = second.CurrentRevealScaleRatio;
            CaptureOptionalEvidence("late_block_01_before");
            session.SetAperturePositionForValidation(new Vector2(second.SpawnPosition.x, second.SpawnPosition.z));
            yield return new WaitForFixedUpdate();
            AssertRevealReverseTransition(second);
            Assert.That(second.CurrentRevealScaleRatio, Is.LessThan(second.RevealSuspendStartScaleRatio - 0.001f),
                "The first blocked physics step must begin a visible reverse instead of holding a ghost.");
            var reverseRatios = new List<float> { second.CurrentRevealScaleRatio };
            CaptureOptionalEvidence("late_block_02_reverse_01");
            Assert.That(second.Generation, Is.EqualTo(secondGeneration));
            Assert.That(group.NextRevealIndex, Is.EqualTo(nextIndexBeforeLateAperture));
            var reverseDeadline = Time.fixedTime + RuntimeCollectibleBody.RevealSuspendTransitionSeconds + 0.20f;
            var visibleReverseSteps = 1;
            while (!second.IsRevealFullySuspended && Time.fixedTime < reverseDeadline)
            {
                var previousRatio = reverseRatios[reverseRatios.Count - 1];
                yield return new WaitForFixedUpdate();
                var currentRatio = second.CurrentRevealScaleRatio;
                Assert.That(currentRatio, Is.LessThanOrEqualTo(previousRatio + 0.0001f),
                    "Late-block reverse scale must be monotonic.");
                reverseRatios.Add(currentRatio);
                AssertRevealPhysicsIsolatedRegardlessOfVisibility(second);
                if (second.gameObject.activeSelf)
                {
                    visibleReverseSteps++;
                    CaptureOptionalEvidence($"late_block_02_reverse_{visibleReverseSteps:00}");
                }
            }
            Assert.That(visibleReverseSteps, Is.GreaterThanOrEqualTo(3),
                "The reverse must remain visible for multiple fixed frames rather than pop inactive.");
            AssertFullySuspendedReveal(second);
            var lateApertureHeldUntil = Time.fixedTime + second.RevealDuration + 0.20f;
            while (Time.fixedTime < lateApertureHeldUntil) yield return new WaitForFixedUpdate();
            AssertFullySuspendedReveal(second);
            Assert.That(group.NextRevealIndex, Is.EqualTo(nextIndexBeforeLateAperture),
                "A later reveal start advanced past the aperture-suspended slot.");
            Assert.That(third.gameObject.activeSelf, Is.False);
            CaptureOptionalEvidence("late_block_03_zero_suspended");

            session.SetAperturePositionForValidation(Vector2.zero);
            var lateApertureClearedAt = Time.fixedTime;
            while (Time.fixedTime - lateApertureClearedAt <
                   ArenaMicroScene.ProductionContinuousClearanceSeconds - Time.fixedDeltaTime * 2f)
                yield return new WaitForFixedUpdate();
            AssertFullySuspendedReveal(second);
            while (second.IsRevealSuspended) yield return new WaitForFixedUpdate();
            Assert.That(second.RevealStartedAt - lateApertureClearedAt,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionContinuousClearanceSeconds - 0.001f));
            Assert.That(second.Generation, Is.EqualTo(secondGeneration), "Retry must not consume another generation.");
            Assert.That(second.IsRevealRetryTransitionInProgress, Is.True);
            var retryRatios = new List<float> { second.CurrentRevealScaleRatio };
            Assert.That(retryRatios[0], Is.LessThanOrEqualTo(0.001f),
                "Retry must resume continuously from the fully suspended zero-scale state.");
            CaptureOptionalEvidence("late_block_04_retry_00");
            var visibleRetrySteps = 0;
            var retryTransitionDeadline = Time.fixedTime + RuntimeCollectibleBody.RevealRetryTransitionSeconds + 0.20f;
            while (second.IsRevealRetryTransitionInProgress && Time.fixedTime < retryTransitionDeadline)
            {
                var previousRatio = retryRatios[retryRatios.Count - 1];
                yield return new WaitForFixedUpdate();
                var currentRatio = second.CurrentRevealScaleRatio;
                Assert.That(currentRatio, Is.GreaterThanOrEqualTo(previousRatio - 0.0001f),
                    "Retry scale must be monotonic from zero to the authored 0.12 reveal start.");
                Assert.That(currentRatio, Is.LessThanOrEqualTo(RuntimeCollectibleBody.RevealInitialScaleRatio + 0.0001f));
                retryRatios.Add(currentRatio);
                AssertRevealPhysicsIsolated(second);
                Assert.That(group.NextRevealIndex, Is.EqualTo(nextIndexBeforeLateAperture),
                    "A later reveal start advanced during the suspended item's retry transition.");
                visibleRetrySteps++;
                CaptureOptionalEvidence($"late_block_04_retry_{visibleRetrySteps:00}");
            }
            Assert.That(visibleRetrySteps, Is.GreaterThanOrEqualTo(3),
                "Retry must be observable across multiple fixed frames rather than pop to 0.12.");
            Assert.That(second.IsRevealRetryTransitionInProgress, Is.False);
            Assert.That(second.transform.localScale,
                Is.EqualTo(second.AuthoredLocalScale * RuntimeCollectibleBody.RevealInitialScaleRatio)
                    .Using(Vector3ComparerWithEqualsOperator.Instance));
            AssertRevealPhysicsIsolated(second);
            CaptureOptionalEvidence("late_block_05_main_reveal");
            Debug.Log(
                $"PB LATE-BLOCK TRANSITION EVIDENCE: preBlock={preBlockRatio:F6}; " +
                $"reverse=[{string.Join(",", reverseRatios.Select(value => value.ToString("F6")))}]; " +
                $"retry=[{string.Join(",", retryRatios.Select(value => value.ToString("F6")))}]; " +
                $"reverseVisibleFixedSteps={visibleReverseSteps}; retryVisibleFixedSteps={visibleRetrySteps}");

            while (!third.IsRevealInProgress) yield return new WaitForFixedUpdate();
            var thirdVisibleDeadline = Time.fixedTime + third.RevealDuration;
            while (third.CurrentRevealScaleRatio < 0.30f && Time.fixedTime < thirdVisibleDeadline)
                yield return new WaitForFixedUpdate();
            Assert.That(third.CurrentRevealScaleRatio, Is.GreaterThanOrEqualTo(0.30f));
            var thirdGeneration = third.Generation;
            var nextIndexBeforeLateBody = group.NextRevealIndex;
            blocker.Body.isKinematic = true;
            blocker.Body.useGravity = false;
            blocker.transform.SetPositionAndRotation(third.SpawnPosition, third.SpawnRotation);
            blocker.Body.position = third.SpawnPosition;
            blocker.Body.rotation = third.SpawnRotation;
            Physics.SyncTransforms();
            Assert.That(group.MaximumBoxPenetrationForValidation(third, blocker),
                Is.GreaterThan(group.MaximumPermittedPenetration));
            var thirdReverseRatios = new List<float> { third.CurrentRevealScaleRatio };
            yield return new WaitForFixedUpdate();
            AssertRevealReverseTransition(third);
            Assert.That(third.CurrentRevealScaleRatio, Is.LessThan(third.RevealSuspendStartScaleRatio - 0.001f),
                "The active-body blocker must begin reverse immediately when detected, even if normal reveal advanced before that physics step.");
            thirdReverseRatios.Add(third.CurrentRevealScaleRatio);
            Assert.That(third.Generation, Is.EqualTo(thirdGeneration));
            Assert.That(group.NextRevealIndex, Is.EqualTo(nextIndexBeforeLateBody));
            var thirdReverseVisibleSteps = 1;
            var thirdReverseDeadline = Time.fixedTime + RuntimeCollectibleBody.RevealSuspendTransitionSeconds + 0.20f;
            while (!third.IsRevealFullySuspended && Time.fixedTime < thirdReverseDeadline)
            {
                var previousRatio = thirdReverseRatios[thirdReverseRatios.Count - 1];
                yield return new WaitForFixedUpdate();
                var currentRatio = third.CurrentRevealScaleRatio;
                Assert.That(currentRatio, Is.LessThanOrEqualTo(previousRatio + 0.0001f));
                thirdReverseRatios.Add(currentRatio);
                AssertRevealPhysicsIsolatedRegardlessOfVisibility(third);
                if (third.gameObject.activeSelf) thirdReverseVisibleSteps++;
            }
            Assert.That(thirdReverseVisibleSteps, Is.GreaterThanOrEqualTo(3));
            AssertFullySuspendedReveal(third);
            var lateBodyHeldUntil = Time.fixedTime + third.RevealDuration + 0.20f;
            while (Time.fixedTime < lateBodyHeldUntil) yield return new WaitForFixedUpdate();
            AssertFullySuspendedReveal(third);
            Assert.That(group.NextRevealIndex, Is.EqualTo(nextIndexBeforeLateBody),
                "A later reveal start advanced past the active-body-suspended slot.");
            if (group.Bodies.Count > nextIndexBeforeLateBody)
                Assert.That(group.Bodies[nextIndexBeforeLateBody].gameObject.activeSelf, Is.False);

            blocker.transform.SetPositionAndRotation(blockerPosition, blockerRotation);
            blocker.Body.position = blockerPosition;
            blocker.Body.rotation = blockerRotation;
            blocker.Body.isKinematic = blockerKinematic;
            blocker.Body.useGravity = blockerGravity;
            blocker.Body.linearVelocity = Vector3.zero;
            blocker.Body.angularVelocity = Vector3.zero;
            blocker.Body.Sleep();
            Physics.SyncTransforms();
            var lateBodyClearedAt = Time.fixedTime;
            while (Time.fixedTime - lateBodyClearedAt <
                   ArenaMicroScene.ProductionContinuousClearanceSeconds - Time.fixedDeltaTime * 2f)
                yield return new WaitForFixedUpdate();
            AssertFullySuspendedReveal(third);
            while (third.IsRevealSuspended) yield return new WaitForFixedUpdate();
            Assert.That(third.RevealStartedAt - lateBodyClearedAt,
                Is.GreaterThanOrEqualTo(ArenaMicroScene.ProductionContinuousClearanceSeconds - 0.001f));
            Assert.That(third.Generation, Is.EqualTo(thirdGeneration));
            Assert.That(third.IsRevealRetryTransitionInProgress, Is.True);
            var thirdRetryRatios = new List<float> { third.CurrentRevealScaleRatio };
            while (third.IsRevealRetryTransitionInProgress)
            {
                var previousRatio = thirdRetryRatios[thirdRetryRatios.Count - 1];
                yield return new WaitForFixedUpdate();
                var currentRatio = third.CurrentRevealScaleRatio;
                Assert.That(currentRatio, Is.GreaterThanOrEqualTo(previousRatio - 0.0001f));
                Assert.That(currentRatio, Is.LessThanOrEqualTo(RuntimeCollectibleBody.RevealInitialScaleRatio + 0.0001f));
                thirdRetryRatios.Add(currentRatio);
                AssertRevealPhysicsIsolated(third);
                Assert.That(group.NextRevealIndex, Is.EqualTo(nextIndexBeforeLateBody));
            }
            Assert.That(thirdRetryRatios.Count, Is.GreaterThanOrEqualTo(4));
            Assert.That(third.transform.localScale,
                Is.EqualTo(third.AuthoredLocalScale * RuntimeCollectibleBody.RevealInitialScaleRatio)
                    .Using(Vector3ComparerWithEqualsOperator.Instance));
            AssertRevealPhysicsIsolated(third);

            var fullDeadline = Time.fixedTime +
                               group.Bodies.Count * ArenaMicroScene.ProductionRevealCadenceSeconds + 2f;
            while (group.ReplenishmentState != ClusterReplenishmentState.Live && Time.fixedTime < fullDeadline)
                yield return new WaitForFixedUpdate();
            Assert.That(group.ReplenishmentState, Is.EqualTo(ClusterReplenishmentState.Live));
            Assert.That(group.Bodies.All(body => body.State == CaptureLifecycleState.Grounded &&
                                                       body.gameObject.activeSelf &&
                                                       !body.IsRevealInProgress &&
                                                       !body.IsRevealSuspended), Is.True);
            CaptureOptionalEvidence("late_block_06_full");
            session.RestartSession();
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator AllSixGroupsReuseAllSavedInstancesForThreeGenerationsWithoutGrowth()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            session.SetAperturePositionForValidation(Vector2.zero);
            yield return new WaitForFixedUpdate();

            var scene = SceneManager.GetActiveScene();
            var baselineInstanceIds = session.CollectibleBodies.Select(body => body.GetInstanceID()).ToArray();
            var baselineObjects = SceneObjectCount(scene);
            var baselineComponents = SceneComponentCount(scene);
            var baselineMaterials = SavedRendererMaterialIds(scene);
            var baselineSnapshotSubscribers = session.SnapshotSubscriberCount;
            var baselineScoreSubscribers = session.ScoreSubscriberCount;
            var baselineContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;

            for (var cycle = 1; cycle <= 3; cycle++)
            {
                foreach (var body in session.CollectibleBodies) PoolWithoutScore(body);
                var deadline = Time.fixedTime +
                               session.MicroScenes.Max(group => group.Bodies.Count) *
                               ArenaMicroScene.ProductionRevealCadenceSeconds + 2f;
                while (session.MicroScenes.Any(group => group.CompletedCycleCount < cycle) && Time.fixedTime < deadline)
                    yield return new WaitForFixedUpdate();

                Assert.That(session.MicroScenes.All(group => group.CompletedCycleCount == cycle &&
                                                            group.Generation == cycle &&
                                                            group.ReplenishmentState == ClusterReplenishmentState.Live), Is.True,
                    $"Not every authored group completed generation {cycle}.");
                Assert.That(session.CollectibleBodies.All(body => body.Generation == cycle &&
                                                                body.State == CaptureLifecycleState.Grounded &&
                                                                body.gameObject.activeSelf), Is.True);
                Assert.That(session.ActiveBodyCount, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
                Assert.That(session.PooledBodyCount, Is.Zero);
                Assert.That(session.ActiveSessionCoroutineCount, Is.Zero);
                Assert.That(SceneObjectCount(scene), Is.EqualTo(baselineObjects));
                Assert.That(SceneComponentCount(scene), Is.EqualTo(baselineComponents));
                CollectionAssert.AreEqual(baselineInstanceIds,
                    session.CollectibleBodies.Select(body => body.GetInstanceID()).ToArray());
                CollectionAssert.AreEqual(baselineMaterials, SavedRendererMaterialIds(scene));
                Assert.That(session.SnapshotSubscriberCount, Is.EqualTo(baselineSnapshotSubscribers));
                Assert.That(session.ScoreSubscriberCount, Is.EqualTo(baselineScoreSubscribers));
                Assert.That(bindings.contactModifier.ActiveSubscriptionCount, Is.EqualTo(baselineContactSubscriptions));
            }
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator SameSavedBodyScoresAgainAfterItsClusterRestoresButNeverTwiceWithinOneGeneration()
        {
            yield return LoadRc();
            var session = Bindings().session;
            session.RestartSession();
            session.SetAperturePositionForValidation(Vector2.zero);
            yield return new WaitForFixedUpdate();
            var group = session.MicroScenes.Single(item => item.ClusterId == "item-arena-05");
            var scoreBody = group.Bodies[1];
            var value = scoreBody.ValueHalfUnits;

            for (var generation = 0; generation < 2; generation++)
            {
                foreach (var body in group.Bodies)
                {
                    if (body != scoreBody) PoolWithoutScore(body);
                }
                yield return CaptureSmallBodyPhysically(session, scoreBody);
                Assert.That(scoreBody.State, Is.EqualTo(CaptureLifecycleState.Pooled));
                Assert.That(session.ScoreEventCount, Is.EqualTo(generation + 1));
                Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(value * (generation + 1)));
                for (var step = 0; step < 5; step++) yield return new WaitForFixedUpdate();
                Assert.That(session.ScoreEventCount, Is.EqualTo(generation + 1));

                session.SetAperturePositionForValidation(Vector2.zero);
                var deadline = Time.fixedTime + 7f;
                while (group.CompletedCycleCount < generation + 1 && Time.fixedTime < deadline)
                    yield return new WaitForFixedUpdate();
                Assert.That(group.CompletedCycleCount, Is.EqualTo(generation + 1));
                Assert.That(scoreBody.Generation, Is.EqualTo(generation + 1));
                Assert.That(scoreBody.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            }
        }

        private static IEnumerator LoadRc()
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

        private static void PoolWithoutScore(RuntimeCollectibleBody body)
        {
            var now = Time.fixedTime;
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded), body.StableInstanceId);
            body.TransitionTo(CaptureLifecycleState.RimContact, now);
            body.TransitionTo(CaptureLifecycleState.Falling, now);
            body.TransitionTo(CaptureLifecycleState.CaptureCommitted, now);
            body.Pool(now);
        }

        private static void AssertRevealPhysicsIsolated(RuntimeCollectibleBody body)
        {
            Assert.That(body.gameObject.activeSelf, Is.True);
            Assert.That(body.IsRevealInProgress, Is.True);
            Assert.That(body.Body.isKinematic, Is.True);
            Assert.That(body.Body.useGravity, Is.False);
            Assert.That(body.Body.linearVelocity, Is.EqualTo(Vector3.zero).Using(Vector3ComparerWithEqualsOperator.Instance));
            Assert.That(body.Body.angularVelocity, Is.EqualTo(Vector3.zero).Using(Vector3ComparerWithEqualsOperator.Instance));
            Assert.That(body.GetComponentsInChildren<Collider>(true).All(collider => !collider.enabled), Is.True);
        }

        private static void AssertRevealReverseTransition(RuntimeCollectibleBody body)
        {
            Assert.That(body.gameObject.activeSelf, Is.True,
                "A late-blocked reveal must reverse visibly before it becomes inactive.");
            Assert.That(body.IsRevealInProgress, Is.True);
            Assert.That(body.IsRevealSuspended, Is.True);
            Assert.That(body.IsRevealSuspendTransitionInProgress, Is.True);
            Assert.That(body.IsRevealFullySuspended, Is.False);
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            AssertRevealPhysicsIsolatedRegardlessOfVisibility(body);
        }

        private static void AssertFullySuspendedReveal(RuntimeCollectibleBody body)
        {
            Assert.That(body.gameObject.activeSelf, Is.False,
                "A late-blocked reveal may deactivate only after reaching exact zero scale.");
            Assert.That(body.IsRevealInProgress, Is.True);
            Assert.That(body.IsRevealSuspended, Is.True);
            Assert.That(body.IsRevealSuspendTransitionInProgress, Is.False);
            Assert.That(body.IsRevealFullySuspended, Is.True);
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            Assert.That(body.transform.localScale, Is.EqualTo(Vector3.zero).Using(Vector3ComparerWithEqualsOperator.Instance));
            AssertRevealPhysicsIsolatedRegardlessOfVisibility(body);
        }

        private static void AssertRevealPhysicsIsolatedRegardlessOfVisibility(RuntimeCollectibleBody body)
        {
            Assert.That(body.Body.isKinematic, Is.True);
            Assert.That(body.Body.useGravity, Is.False);
            Assert.That(body.Body.linearVelocity, Is.EqualTo(Vector3.zero).Using(Vector3ComparerWithEqualsOperator.Instance));
            Assert.That(body.Body.angularVelocity, Is.EqualTo(Vector3.zero).Using(Vector3ComparerWithEqualsOperator.Instance));
            Assert.That(body.GetComponentsInChildren<Collider>(true).All(collider => !collider.enabled), Is.True);
        }

        private static IEnumerator CaptureSmallBodyPhysically(PolarityArenaSession session, RuntimeCollectibleBody body)
        {
            var spawn = body.SpawnPosition;
            session.SetApertureDiameterForValidation(GrowthCurve.BaseDiameter);
            session.SetAperturePositionForValidation(new Vector2(spawn.x - 1.6f, spawn.z));
            for (var step = 0; step < 4; step++) yield return new WaitForFixedUpdate();
            for (var step = 1; step <= 20 && !body.ScoreCommitted; step++)
            {
                var offset = Mathf.Lerp(-1.6f, 0f, step / 20f);
                session.SetAperturePositionForValidation(new Vector2(spawn.x + offset, spawn.z));
                body.Body.WakeUp();
                yield return new WaitForFixedUpdate();
            }
            var deadline = Time.fixedTime + 5f;
            while (body.State != CaptureLifecycleState.Pooled && Time.fixedTime < deadline)
            {
                body.Body.WakeUp();
                yield return new WaitForFixedUpdate();
            }
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Pooled),
                $"{body.StableInstanceId} did not physically fall through the saved aperture.");
        }

        private static int SceneObjectCount(Scene scene)
        {
            return scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Transform>(true).Length);
        }

        private static int SceneComponentCount(Scene scene)
        {
            return scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Component>(true).Length);
        }

        private static int[] SavedRendererMaterialIds(Scene scene)
        {
            return scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null)
                .Select(material => material.GetInstanceID())
                .OrderBy(instanceId => instanceId)
                .ToArray();
        }

        private static void CaptureOptionalEvidence(string phase)
        {
            var folder = Environment.GetEnvironmentVariable("PB_CLUSTER_EVIDENCE_DIR");
            if (string.IsNullOrWhiteSpace(folder)) return;
            Directory.CreateDirectory(folder);
            const int width = 1280;
            const int height = 720;
            var camera = Bindings().gameplayCamera;
            var originalTarget = camera.targetTexture;
            var originalActive = RenderTexture.active;
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "PB_TEST_ClusterEvidence",
                antiAliasing = 1
            };
            var readback = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                renderTexture.Create();
                camera.targetTexture = renderTexture;
                // The first off-screen render warms the render pipeline/shaders;
                // discard it so the empty-state evidence cannot capture the
                // cyan first-render artifact seen in batch graphics mode.
                camera.Render();
                camera.Render();
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                readback.Apply(false, false);
                File.WriteAllBytes(Path.Combine(folder, $"PB_Cluster_{phase}.png"), readback.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = originalTarget;
                RenderTexture.active = originalActive;
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        private static float MaximumPenetrationDepth(RuntimeCollectibleBody candidate, RuntimeCollectibleBody blocker)
        {
            var maximum = 0f;
            var candidateColliders = candidate.GetComponentsInChildren<Collider>(true);
            var blockerColliders = blocker.GetComponentsInChildren<Collider>(true);
            foreach (var candidateCollider in candidateColliders)
            foreach (var blockerCollider in blockerColliders)
            {
                if (!blockerCollider.enabled) continue;
                if (!Physics.ComputePenetration(
                        candidateCollider,
                        candidateCollider.transform.position,
                        candidateCollider.transform.rotation,
                        blockerCollider,
                        blockerCollider.transform.position,
                        blockerCollider.transform.rotation,
                        out _,
                        out var depth)) continue;
                maximum = Mathf.Max(maximum, depth);
            }
            return maximum;
        }

        private static float MaximumPenetrationDepth(
            IReadOnlyList<RuntimeCollectibleBody> bodies,
            out string maximumPair)
        {
            var maximum = 0f;
            maximumPair = "none";
            for (var leftIndex = 0; leftIndex < bodies.Count; leftIndex++)
            for (var rightIndex = leftIndex + 1; rightIndex < bodies.Count; rightIndex++)
            {
                var left = bodies[leftIndex];
                var right = bodies[rightIndex];
                if (!left.gameObject.activeInHierarchy || !right.gameObject.activeInHierarchy) continue;
                var depth = MaximumPenetrationDepth(left, right);
                if (depth <= maximum) continue;
                maximum = depth;
                maximumPair = $"{left.StableInstanceId}/{right.StableInstanceId}";
            }
            return maximum;
        }
    }
}
