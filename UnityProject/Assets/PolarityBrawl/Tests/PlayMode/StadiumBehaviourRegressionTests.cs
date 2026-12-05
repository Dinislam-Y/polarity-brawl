#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.TestTools;
namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        private void WriteStadiumRows(string name, List<string> rows)
        {
            if (string.IsNullOrEmpty(QaDir)) return;
            Directory.CreateDirectory(QaDir); File.WriteAllLines(Path.Combine(QaDir, name), rows);
        }
        [UnityTest, Timeout(90000)]
        [Category("StadiumGround")]
        public IEnumerator StadiumPermanentPitchPersistsAcrossSizesAndRestart()
        {
            var ground = GameObject.Find("Stadium_Pitch_Ground");
            Assert.That(ground, Is.Not.Null);
            var renderer = ground.GetComponent<MeshRenderer>();
            var mesh = ground.GetComponent<MeshFilter>().sharedMesh;
            var originalVertices = mesh.vertices; var pose = ground.transform.localToWorldMatrix;
            var material = renderer.sharedMaterial; var terrainRewards = 0;
            var rows = new List<string> { "level,phase,active,vertexCount,terrainRewards" };
            Action<RuntimeCollectibleBody,int> onScore = (b,v) =>
            {
                if (b.transform.IsChildOf(ground.transform) || b.StableInstanceId == QaPrefix+"07" || b.StableInstanceId == QaPrefix+"11") terrainRewards++;
            };
            session.ScoreCommitted += onScore;
            try
            {
                foreach (var level in new[] { 1, 9, 10, 12 })
                {
                    session.RestartSession(); session.SetMoveIntentOverride(Vector2.zero); QaSize(level);
                    foreach (var phase in new[] { "under", "away", "reset" })
                    {
                        if (phase == "reset") session.RestartSession();
                        else
                        {
                            var c = renderer.bounds.center;
                            session.SetAperturePositionForValidation(new Vector2(c.x + (phase == "away" ? 50 : 0), c.z));
                        }
                        for (var frame = 0; frame < 30; frame++) yield return Fixed;
                        Assert.That(ground.activeInHierarchy && renderer.enabled, Is.True);
                        Assert.That(ground.transform.localToWorldMatrix, Is.EqualTo(pose));
                        Assert.That(renderer.sharedMaterial, Is.SameAs(material));
                        Assert.That(material.GetColor("_BaseColor").a, Is.EqualTo(1));
                        CollectionAssert.AreEqual(originalVertices, mesh.vertices);
                        Assert.That(ground.GetComponentsInChildren<Collider>(), Is.Empty);
                        Assert.That(ground.GetComponentsInChildren<RuntimeCollectibleBody>(), Is.Empty);
                        Assert.That(terrainRewards, Is.Zero);
                        rows.Add($"{level},{phase},{ground.activeInHierarchy},{mesh.vertexCount},{terrainRewards}");
                        if (phase == "under") QaFrame("permanent-pitch-level-"+level, renderer.bounds);
                    }
                }
            }
            finally
            {
                session.ScoreCommitted -= onScore;
                WriteStadiumRows("permanent-pitch-regression.csv", rows);
            }
        }
        [UnityTest, Timeout(240000)]
        public IEnumerator StadiumPartialRetreatOnlyReanchorsOnGround()
        {
            var rows = new List<string> { "section,control,phase,t,state,minY,displacement,constraints,rewards" };
            var exercised = 0;
            try
            {
                foreach (var ordinal in new[] { 5, 7, 13 }) foreach (var exactControl in new[] { false, true })
                {
                    session.RestartSession(); session.SetMoveIntentOverride(Vector2.zero); QaSize(10);
                    var target = QaPart(ordinal); var bounds = target.VisibleWorldBounds;
                    var side = ordinal == 7 ? Vector2.down : Vector2.right;
                    var center = new Vector2(bounds.center.x, bounds.center.z);
                    session.SetAperturePositionForValidation(center + side * 20);
                    var events = 0;
                    Action<RuntimeCollectibleBody, int> count = (b, v) => { if (b == target) events++; };
                    session.ScoreCommitted += count;
                    try
                    {
                        var start = Time.fixedTime;
                        while (Time.fixedTime - start < 8 && target.State != CaptureLifecycleState.Pooled)
                        {
                            var c = target.VisibleWorldBounds.center;
                            session.SetMoveIntentOverride(Vector2.ClampMagnitude(new Vector2(c.x-session.AperturePosition.x,c.z-session.AperturePosition.z)*.65f,1));
                            yield return Fixed;
                            if (Vector3.Distance(target.transform.position, target.SpawnPosition) > .05f) break;
                        }
                        Assert.That(target.State, Is.Not.EqualTo(CaptureLifecycleState.Grounded), "Partial entry was not exercised.");
                        Assert.That(target.State, Is.Not.EqualTo(CaptureLifecycleState.Pooled), "Retreat must start before pooling.");
                        exercised++;
                        if (exactControl)
                        {
                            var c = target.VisibleWorldBounds.center;
                            session.SetAperturePositionForValidation(new Vector2(c.x, c.z));
                        }
                        foreach (var phase in new[] { "retreat", "settle" })
                        {
                            start = Time.fixedTime;
                            session.SetMoveIntentOverride(phase == "retreat" ? side : Vector2.zero);
                            while (Time.fixedTime - start < (phase == "retreat" ? 8 : 3))
                            {
                                yield return Fixed;
                                var moved = Vector3.Distance(target.transform.position, target.SpawnPosition);
                                rows.Add($"{ordinal+1},{exactControl},{phase},{F(Time.fixedTime-start)},{target.State},{F(target.VisibleWorldBounds.min.y)},{F(moved)},{(int)target.Body.constraints},{events}");
                                if (target.State == CaptureLifecycleState.Pooled) continue;
                                Assert.That(target.Body.isKinematic, Is.False);
                                if (target.State == CaptureLifecycleState.Grounded)
                                {
                                    Assert.That(target.VisibleWorldBounds.min.y, Is.LessThan(.18f), "Airborne Grounded state.");
                                    var floor = UnityEngine.Object.FindFirstObjectByType<ArenaSceneBindings>().supportCollider;
                                    var restBounds = target.VisibleWorldBounds;
                                    var origin = new Vector3(restBounds.center.x, restBounds.min.y + .1f, restBounds.center.z);
                                    Assert.That(floor.Raycast(new Ray(origin, Vector3.down), out _, .2f), Is.True, "Missing physical floor.");
                                }
                                else Assert.That(target.Body.constraints & RigidbodyConstraints.FreezePosition,
                                    Is.EqualTo(RigidbodyConstraints.None), "Airborne section was reanchored.");
                            }
                        }
                        Assert.That(events, Is.LessThanOrEqualTo(1));
                        QaFrame($"fixed-retreat-s{ordinal+1:00}-control-{exactControl}", bounds, true);
                    }
                    finally { session.ScoreCommitted -= count; session.SetMoveIntentOverride(Vector2.zero); }
                }
                Assert.That(exercised, Is.EqualTo(6));
            }
            finally { WriteStadiumRows("retreat-regression.csv", rows); }
        }
        [UnityTest, Timeout(120000)]
        [Category("StadiumGround")]
        public IEnumerator StadiumSection06RepeatedMotorCaptures()
        {
            var rows = new List<string> { "trial,elapsed,state,rewards,maxRewardTop" };
            try
            {
                for (var trial = 0; trial < 3; trial++)
                {
                    session.RestartSession(); session.SetMoveIntentOverride(Vector2.zero); QaSize(10);
                    var target = QaPart(5); var c = target.VisibleWorldBounds.center;
                    session.SetAperturePositionForValidation(new Vector2(c.x + target.VisibleWorldBounds.extents.x + 12, c.z));
                    var events = 0; var top = float.NegativeInfinity;
                    Action<RuntimeCollectibleBody, int> count = (b, v) => { if (b == target) { events++; top = b.VisibleWorldBounds.max.y; } };
                    session.ScoreCommitted += count; var start = Time.fixedTime;
                    try
                    {
                        while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime-start < 12)
                        {
                            c = target.VisibleWorldBounds.center;
                            session.SetMoveIntentOverride(Vector2.ClampMagnitude(new Vector2(c.x-session.AperturePosition.x,c.z-session.AperturePosition.z)*.65f,1));
                            yield return Fixed;
                        }
                        rows.Add($"{trial},{F(Time.fixedTime-start)},{target.State},{events},{F(top)}");
                        Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled));
                        Assert.That(events, Is.EqualTo(1)); Assert.That(top, Is.LessThan(.12f));
                    }
                    finally { session.ScoreCommitted -= count; session.SetMoveIntentOverride(Vector2.zero); }
                }
            }
            finally { WriteStadiumRows("section06-repeats.csv", rows); }
        }
        [UnityTest, Timeout(120000)]
        public IEnumerator StadiumTwoGenerationsScoreOnceEachThroughMotorCapture()
        {
            QaSize(10); var target = QaPart(0); var generations = new HashSet<int>();
            var rows = new List<string> { "generation,state,rewardTop" };
            Action<RuntimeCollectibleBody, int> count = (b, v) =>
            {
                if (b != target) return;
                Assert.That(generations.Add(b.Generation), Is.True, "Duplicate reward generation.");
                Assert.That(b.VisibleWorldBounds.max.y, Is.LessThan(.12f));
                rows.Add($"{b.Generation},{b.State},{F(b.VisibleWorldBounds.max.y)}");
            };
            session.ScoreCommitted += count;
            try
            {
                for (var generation = 0; generation < 2; generation++)
                {
                    Assert.That(target.Generation, Is.EqualTo(generation));
                    session.GameplayCamera.GetComponent<ArenaFollowCamera>().enabled = true;
                    var c = target.VisibleWorldBounds.center;
                    session.SetAperturePositionForValidation(new Vector2(c.x + 20, c.z));
                    var start = Time.fixedTime;
                    while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime-start < 12)
                    {
                        c = target.VisibleWorldBounds.center;
                        session.SetMoveIntentOverride(Vector2.ClampMagnitude(new Vector2(c.x-session.AperturePosition.x,c.z-session.AperturePosition.z)*.65f,1));
                        yield return Fixed;
                    }
                    session.SetMoveIntentOverride(Vector2.zero);
                    Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled));
                    Assert.That(generations.Count, Is.EqualTo(generation+1));
                    if (generation == 1) break;
                    MoveObserverAndHoleAway(); start = Time.fixedTime;
                    while (target.Generation == generation && Time.fixedTime-start < 12) yield return Fixed;
                    Assert.That(target.Generation, Is.EqualTo(generation+1));
                    Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                    Assert.That(target.Body.constraints, Is.EqualTo(RigidbodyConstraints.FreezeAll));
                    Assert.That(target.ScoreCommitted, Is.False);
                }
            }
            finally
            {
                session.ScoreCommitted -= count; session.SetMoveIntentOverride(Vector2.zero);
                WriteStadiumRows("generation-regression.csv", rows);
            }
        }
        [UnityTest, Timeout(60000)]
        public IEnumerator StadiumNeighbourIsNotReleasedByLampFootSlice()
        {
            session.RestartSession(); session.SetMoveIntentOverride(Vector2.zero); QaSize(10);
            var parts = QaParts(); var target = parts[11]; var position = target.SpawnPosition;
            var c = parts[7].VisibleWorldBounds.center;
            session.SetAperturePositionForValidation(new Vector2(c.x, c.z));
            var full = target.IsFullyInsideAperture(session.AperturePosition, session.VisibleOpeningDiameter * .5f);
            var floor = UnityEngine.Object.FindFirstObjectByType<ArenaSceneBindings>().supportCollider;
            var slice = target.IsSurfaceSectionInsideAperture(session.AperturePosition, session.VisibleOpeningDiameter * .5f, floor.bounds.max.y);
            Assert.That(full, Is.False);
            for (var i = 0; i < 60; i++)
            {
                yield return Fixed;
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                Assert.That(target.Body.constraints, Is.EqualTo(RigidbodyConstraints.FreezeAll));
                Assert.That(Vector3.Distance(target.transform.position, position), Is.LessThan(.03f));
                Assert.That(target.ScoreCommitted, Is.False);
            }
            WriteStadiumRows("neighbour-detachment.csv", new List<string> {
                "id,surfaceSliceFits,fullVisibleFit,state", $"{target.StableInstanceId},{slice},{full},{target.State}" });
        }
    }
}
#endif
