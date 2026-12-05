#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    // Saved-scene regression checks. Optional evidence output: PB_STADIUM_EXTENDED_EVIDENCE.
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        private Vector3 stadiumObserverPosition;
        private Quaternion stadiumObserverRotation;
        private const string StadiumPrefix = "gd-00b78b03851c-00-section-";
        private static string StadiumEvidence => Environment.GetEnvironmentVariable("PB_STADIUM_EXTENDED_EVIDENCE");
        private RuntimeCollectibleBody[] StadiumSections()
        {
            var result = session.CollectibleBodies.Where(b => b.StableInstanceId.StartsWith(StadiumPrefix, StringComparison.Ordinal))
                .OrderBy(b => b.StableInstanceId).ToArray();
            Assert.That(result.Length, Is.EqualTo(14));
            return result;
        }
        private void SetStadiumTestSize(int level, float diameter)
        {
            for (var attempt = 0; attempt < 32 && session.DebugSizeLevel != level; attempt++)
                session.AdjustDebugSize(Math.Sign(level - session.DebugSizeLevel));
            // Activate the persistent debug override even when the initial level is already one.
            if (level == 1) session.AdjustDebugSize(-1);
            Assert.That(session.DebugSizeLevel, Is.EqualTo(level));
            session.SetApertureDiameterForValidation(diameter);
        }
        private void FrameWholeStadium(RuntimeCollectibleBody[] sections)
        {
            var bounds = sections[0].VisibleWorldBounds;
            foreach (var section in sections) bounds.Encapsulate(section.VisibleWorldBounds);
            var camera = session.GameplayCamera;
            camera.GetComponent<ArenaFollowCamera>().enabled = false;
            camera.orthographic = true; camera.orthographicSize = 38f;
            camera.aspect = 1440f / 900f; camera.nearClipPlane = .1f; camera.farClipPlane = 400f;
            camera.transform.position = bounds.center + new Vector3(-48, 64, -55);
            camera.transform.LookAt(bounds.center);
            stadiumObserverPosition = camera.transform.position;
            stadiumObserverRotation = camera.transform.rotation;
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            foreach (var section in sections)
                Assert.That(GeometryUtility.TestPlanesAABB(planes, section.VisibleWorldBounds), Is.True, section.StableInstanceId);
        }
        private void PositionStadiumTestAperture(Vector2 point)
        {
            session.SetAperturePositionForValidation(point);
            // The validation setter invokes Snap even when the follow component is disabled.
            var camera = session.GameplayCamera;
            camera.transform.SetPositionAndRotation(stadiumObserverPosition, stadiumObserverRotation);
            camera.orthographicSize = 38f; camera.aspect = 1440f / 900f;
        }
        private void CaptureStadiumTestFrame(string filename)
        {
            if (string.IsNullOrWhiteSpace(StadiumEvidence)) return;
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("PolarityBrawl.Editor.CityMaps.CityMapEvidenceCapture"))
                .FirstOrDefault(t => t != null);
            Assert.That(type, Is.Not.Null, "Existing Editor capture helper must be loaded.");
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            type.GetMethod("Warm", flags).Invoke(null, new object[] { session.GameplayCamera });
            type.GetMethod("Capture", flags).Invoke(null, new object[] { session.GameplayCamera, 1440, 900, Path.Combine(StadiumEvidence, filename) });
        }
        [UnityTest, Timeout(240000)]
        [Category("StadiumGround")]
        public IEnumerator StadiumAllObjectsPhysicallyCaptureRecoverAndRestart()
        {
            var sections = StadiumSections();
            var events = sections.ToDictionary(b => b, b => 0);
            var rows = new List<string> { "phase,id,time,diameter,state,topY,generation,events,bodyX,bodyZ,holeX,holeZ,eligible,extentX,extentZ" };
            var rewards = 0; var maxRewardTop = float.NegativeInfinity;
            Action<RuntimeCollectibleBody, int> onScore = (body, _) =>
            {
                if (!events.ContainsKey(body)) return;
                events[body]++; rewards += body.ValueHalfUnits;
                maxRewardTop = Mathf.Max(maxRewardTop, body.VisibleWorldBounds.max.y);
                rows.Add(FormattableString.Invariant($"reward,{body.StableInstanceId},{Time.fixedTime:R},{session.VisualDiameter:R},{body.State},{body.VisibleWorldBounds.max.y:R},{body.Generation},{events[body]},{body.Body.position.x:R},{body.Body.position.z:R},{session.AperturePosition.x:R},{session.AperturePosition.z:R},{body.IsCaptureEligible(18)},{body.VisibleWorldBounds.size.x:R},{body.VisibleWorldBounds.size.z:R}"));
            };
            session.ScoreCommitted += onScore;
            try
            {
                FrameWholeStadium(sections);
                SetStadiumTestSize(10, 18);
                PositionStadiumTestAperture(new Vector2(-52, -52));
                for (var i = 0; i < 8; i++) yield return Fixed;
                CaptureStadiumTestFrame("play-all-intact.png");
                for (var i = 0; i < sections.Length; i++)
                {
                    var target = sections[i];
                    if (target.State != CaptureLifecycleState.Pooled)
                    {
                        var p = target.VisibleWorldBounds.center;
                        PositionStadiumTestAperture(new Vector2(p.x, p.z));
                        var start = Time.fixedTime;
                        while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime - start < 15)
                        {
                            var liveCenter = target.VisibleWorldBounds.center;
                            PositionStadiumTestAperture(new Vector2(liveCenter.x, liveCenter.z));
                            yield return Fixed;
                            Assert.That(session.VisualDiameter, Is.EqualTo(18).Within(.01f), "Unexpected fixture size drift.");
                            rows.Add(FormattableString.Invariant($"capture,{target.StableInstanceId},{Time.fixedTime:R},{session.VisualDiameter:R},{target.State},{target.VisibleWorldBounds.max.y:R},{target.Generation},{events[target]},{target.Body.position.x:R},{target.Body.position.z:R},{session.AperturePosition.x:R},{session.AperturePosition.z:R},{target.IsCaptureEligible(18)},{target.VisibleWorldBounds.size.x:R},{target.VisibleWorldBounds.size.z:R}"));
                        }
                    }
                    Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), $"{target.StableInstanceId}; eligible={target.IsCaptureEligible(18)}; bounds={target.VisibleWorldBounds}; body={target.Body.position}; hole={session.AperturePosition}; rotation={target.transform.eulerAngles}");
                    Assert.That(events[target], Is.EqualTo(1), target.StableInstanceId);
                    Assert.That(target.Generation, Is.Zero, "Visible stadium must not regenerate during capture.");
                    if (i == 0) CaptureStadiumTestFrame("play-one-section-removed.png");
                    if (i == 7) CaptureStadiumTestFrame("play-eight-sections-removed.png");
                }
                Assert.That(sections.All(b => b.State == CaptureLifecycleState.Pooled), Is.True);
                Assert.That(events.Values.All(n => n == 1), Is.True);
                Assert.That(rewards, Is.EqualTo(895));
                Assert.That(maxRewardTop, Is.LessThan(.12f), "A section scored before clearing the floor.");
                CaptureStadiumTestFrame("play-all-sections-removed.png");
                // A displaced neighbouring tree can legitimately occupy a restore slot.
                // Clear actual blocking props through the same physical capture path,
                // while the stadium stays observed and cannot regenerate underneath us.
                for (var round = 0; round < 3; round++)
                {
                    var blockers = DiagnoseStadiumRecovery(sections, $"clearance-round-{round}.txt");
                    if (blockers.Length == 0) break;
                    foreach (var blocker in blockers)
                    {
                        Assert.That(sections.Contains(blocker), Is.False);
                        var clearStart = Time.fixedTime;
                        while (blocker.State != CaptureLifecycleState.Pooled && Time.fixedTime - clearStart < 15)
                        {
                            var center = blocker.VisibleWorldBounds.center;
                            PositionStadiumTestAperture(new Vector2(center.x, center.z));
                            yield return Fixed;
                            Assert.That(session.VisualDiameter, Is.EqualTo(18).Within(.01f));
                            Assert.That(sections.All(b => b.Generation == 0 && b.State == CaptureLifecycleState.Pooled), Is.True,
                                "Observed stadium must stay pooled while clearing an occupied slot.");
                        }
                        Assert.That(blocker.State, Is.EqualTo(CaptureLifecycleState.Pooled), "Blocking prop failed physical capture: " + blocker.StableInstanceId);
                        Debug.Log("STADIUM_BLOCKER_PHYSICALLY_CLEARED " + blocker.StableInstanceId);
                    }
                }
                Assert.That(DiagnoseStadiumRecovery(sections, "clearance-before-restore.txt"), Is.Empty);
                Assert.That(events.Values.All(n => n == 1), Is.True);
                MoveObserverAndHoleAway();
                var restoreStart = Time.fixedTime;
                while (sections.Any(b => b.Generation == 0) && Time.fixedTime - restoreStart < 15) yield return Fixed;
                DiagnoseStadiumRecovery(sections);
                foreach (var part in sections)
                {
                    rows.Add(FormattableString.Invariant($"restored,{part.StableInstanceId},{Time.fixedTime:R},{session.VisualDiameter:R},{part.State},{part.VisibleWorldBounds.max.y:R},{part.Generation},{events[part]},{part.Body.position.x:R},{part.Body.position.z:R},{session.AperturePosition.x:R},{session.AperturePosition.z:R},{part.IsCaptureEligible(18)},{part.VisibleWorldBounds.size.x:R},{part.VisibleWorldBounds.size.z:R}"));
                    Assert.That(part.Generation, Is.EqualTo(1), part.StableInstanceId + " did not independently restore.");
                    Assert.That(part.State, Is.EqualTo(CaptureLifecycleState.Grounded), part.StableInstanceId);
                    Assert.That(part.ScoreCommitted, Is.False);
                    Assert.That(Vector3.Distance(part.transform.position, part.SpawnPosition), Is.LessThan(.03f));
                }
                Assert.That(events.Values.All(n => n == 1), Is.True, "Restoration must not award points.");
                FrameWholeStadium(sections);
                for (var i = 0; i < 8; i++) yield return Fixed;
                CaptureStadiumTestFrame("play-all-sections-restored.png");
                session.RestartSession();
                foreach (var part in sections)
                {
                    Assert.That(part.Generation, Is.Zero); Assert.That(part.ScoreCommitted, Is.False);
                    Assert.That(part.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                    Assert.That(part.gameObject.activeSelf, Is.True);
                    Assert.That(Vector3.Distance(part.transform.position, part.SpawnPosition), Is.LessThan(.03f));
                }
                Debug.Log("STADIUM_ALL_OBJECTS_PASS captures=14 rewardHalfUnits=895 restored=14 restart=14 diameter=18");
            }
            finally
            {
                session.ScoreCommitted -= onScore;
                if (!string.IsNullOrWhiteSpace(StadiumEvidence))
                { Directory.CreateDirectory(StadiumEvidence); File.WriteAllLines(Path.Combine(StadiumEvidence, "all-sections-physical.csv"), rows); }
            }
        }
        private RuntimeCollectibleBody[] DiagnoseStadiumRecovery(RuntimeCollectibleBody[] sections, string filename = "recovery-diagnostics.txt")
        {
            var blockers = new HashSet<RuntimeCollectibleBody>();
            var lines = new List<string>();
            var recovery = session.GetComponent<GrandDistrictsRecovery>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            foreach (var part in sections)
            {
                lines.Add($"SECTION {part.StableInstanceId} state={part.State} generation={part.Generation} position={part.transform.position} spawn={part.SpawnPosition} scale={part.transform.localScale}");
                if (part.Generation != 0) continue;
                var slot = recovery.Slots.Single(s => s.body == part);
                var group = slot.section; var type = group.GetType();
                lines.Add($"slotClear={group.IsIndependentSlotClear(part, session.AperturePosition, session.VisualDiameter * .5f)} observerAvailable={recovery.ObserverAuthorityAvailable} bounds={slot.authoredVisualBounds}");
                var oldScale = part.transform.localScale;
                try
                {
                    part.transform.localScale = part.AuthoredLocalScale;
                    foreach (var collider in part.GetComponentsInChildren<Collider>(true))
                    {
                        var count = (int)type.GetMethod("QueryExpandedCollider", flags).Invoke(group, new object[] { collider });
                        var buffer = (Collider[])type.GetField("overlapBuffer", flags).GetValue(group);
                        var overlaps = buffer.Take(Math.Min(count, buffer.Length)).ToArray();
                        var support = (Collider)type.GetField("supportCollider", flags).GetValue(group);
                        lines.Add($"overlapCount={count} capacity={buffer.Length}");
                        foreach (var other in overlaps)
                        {
                            if (other == null || other == support || other == collider || other.attachedRigidbody == part.Body) continue;
                            var denied = (bool)type.GetMethod("ExceedsPermittedPenetration", flags).Invoke(group, new object[] { part, collider, other });
                            var owner = other.GetComponentInParent<RuntimeCollectibleBody>();
                            if (denied)
                            {
                                Assert.That(owner, Is.Not.Null, "A static obstruction requires separate diagnosis: " + other.name);
                                blockers.Add(owner);
                            }
                            lines.Add($"other={other.name} type={other.GetType().Name} denied={denied} owner={(owner == null ? "none" : owner.StableInstanceId)} pose={(owner == null ? -1 : Vector3.Distance(owner.transform.position, owner.SpawnPosition))} bounds={other.bounds}");
                        }
                    }
                }
                finally { part.transform.localScale = oldScale; }
            }
            if (!string.IsNullOrWhiteSpace(StadiumEvidence))
                File.WriteAllLines(Path.Combine(StadiumEvidence, filename), lines);
            return blockers.OrderBy(b => b.StableInstanceId).ToArray();
        }
        [UnityTest, Timeout(90000)]
        [Category("StadiumGround")]
        public IEnumerator StadiumAllObjectsRejectUndersizedAperture()
        {
            var sections = StadiumSections(); var rewards = 0;
            var rows = new List<string> { "id,diameter,state,generation,displacement,rewardEvents" };
            Action<RuntimeCollectibleBody, int> onScore = (body, _) => { if (sections.Contains(body)) rewards++; };
            session.ScoreCommitted += onScore;
            try
            {
                FrameWholeStadium(sections); SetStadiumTestSize(1, 1.9f);
                foreach (var target in sections)
                {
                    Assert.That(target.IsCaptureEligible(1.9f), Is.False, target.StableInstanceId);
                    var p = target.VisibleWorldBounds.center;
                    PositionStadiumTestAperture(new Vector2(p.x, p.z));
                    var start = Time.fixedTime;
                    while (Time.fixedTime - start < 1f) yield return Fixed;
                    Assert.That(session.VisualDiameter, Is.EqualTo(1.9f).Within(.01f));
                    foreach (var part in sections)
                    {
                        Assert.That(part.State, Is.EqualTo(CaptureLifecycleState.Grounded), part.StableInstanceId);
                        Assert.That(part.ScoreCommitted, Is.False); Assert.That(part.Generation, Is.Zero);
                        Assert.That(part.gameObject.activeSelf, Is.True);
                        Assert.That(Vector3.Distance(part.transform.position, part.SpawnPosition), Is.LessThan(.03f));
                    }
                    rows.Add(FormattableString.Invariant($"{target.StableInstanceId},{session.VisualDiameter:R},{target.State},{target.Generation},{Vector3.Distance(target.transform.position, target.SpawnPosition):R},{rewards}"));
                }
                Assert.That(rewards, Is.Zero);
                Debug.Log("STADIUM_UNDERSIZED_PASS protectedSections=14 diameter=1.9 rewardEvents=0");
            }
            finally
            {
                session.ScoreCommitted -= onScore;
                if (!string.IsNullOrWhiteSpace(StadiumEvidence))
                { Directory.CreateDirectory(StadiumEvidence); File.WriteAllLines(Path.Combine(StadiumEvidence, "undersized-sections.csv"), rows); }
            }
        }
    }
}
#endif
