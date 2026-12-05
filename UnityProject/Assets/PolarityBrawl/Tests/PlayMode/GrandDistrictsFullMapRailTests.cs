#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest, Timeout(240000)]
        public IEnumerator StoppedTrainPartsCaptureIndependentlyThenRejoinMovingSlotsAcrossCrossingPhases()
        {
            var railway = Object.FindFirstObjectByType<GrandDistrictsRailway>();
            var consist = railway.Consists[0];
            var identities = railway.Consists.SelectMany(c => c.parts).Select(p => p.body.StableInstanceId).ToArray();
            foreach (var phase in new[] { -90f, -5f, 90f })
            foreach (var partIndex in new[] { 0, 1, 2 })
            {
                session.RestartSession();
                yield return Fixed;
                // Keep the other wagons from driving into the same stationary
                // hole while isolating one part. Rigidbody/contact/capture keep
                // running; the production rail drive resumes before recovery.
                railway.enabled = false;
                // Place the saved physical consist at a named crossing phase.
                // Capture and recovery below use the production fixed-step path.
                foreach (var p in consist.parts)
                {
                    var position = consist.trackOrigin + consist.direction * (phase - p.behindHead);
                    p.body.transform.SetPositionAndRotation(position, p.rotation);
                    p.body.Body.position = position;
                    p.body.Body.rotation = p.rotation;
                    p.body.Body.linearVelocity = Vector3.zero;
                    p.body.Body.angularVelocity = Vector3.zero;
                }
                consist.phase = phase;
                consist.nextStation = 2;
                Physics.SyncTransforms();
                var part = consist.parts[partIndex];
                var target = part.body;
                var label = $"phase={phase}, part={partIndex}, id={target.StableInstanceId}";
                var events = 0;
                Action<RuntimeCollectibleBody, int> count = (body, _) =>
                {
                    if (body != target) return;
                    events++;
                    Assert.That(body.VisibleWorldBounds.max.y, Is.LessThan(.12f), label);
                };
                session.ScoreCommitted += count;
                var diameter = target.RequiredCaptureDiameter * 1.35f;
                while (session.DebugSizeLevel > 1) session.AdjustDebugSize(-1);
                while (GrowthCurve.DiameterForLevel(session.DebugSizeLevel, GrowthProfileId.GrandDistricts) < diameter)
                    session.AdjustDebugSize(1);
                session.SetApertureDiameterForValidation(GrowthCurve.DiameterForLevel(session.DebugSizeLevel, GrowthProfileId.GrandDistricts));
                var start = Time.fixedTime;
                while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime - start < 12)
                {
                    var position = target.Body.position;
                    session.SetAperturePositionForValidation(new Vector2(position.x, position.z));
                    yield return Fixed;
                }
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), label + $", hole={session.VisualDiameter}, bounds={target.VisibleWorldBounds}");
                Assert.That(events, Is.EqualTo(1), label);
                Assert.That(consist.parts.Where((_, i) => i != partIndex).Any(p =>
                    p.body.State != CaptureLifecycleState.Pooled && !p.body.ScoreCommitted), Is.True,
                    label + " must leave an uncaptured survivor: " + string.Join(",", consist.parts.Select(p => p.body.State)));
                session.SetAperturePositionForValidation(new Vector2(285, 285));
                railway.enabled = true;
                start = Time.fixedTime;
                while (target.Generation == 0 && Time.fixedTime - start < 8) yield return Fixed;
                if (target.Generation == 0)
                {
                    var slot = new Bounds(consist.trackOrigin + consist.direction * (consist.phase - part.behindHead) + part.visualCenterOffset, part.visualSize);
                    var contacts = Physics.OverlapBox(slot.center, slot.extents + Vector3.one * .05f,
                        Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                    var supported = typeof(GrandDistrictsRailway).GetMethod("Supported", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var record = new[] { label, $"phase={consist.phase}, hole={session.AperturePosition}, slot={slot}, owner={railway.CrossingOwner}, nextStation={consist.nextStation}, dwell={consist.dwelling}" }
                        .Concat(consist.parts.Select(p => $"PART {p.body.StableInstanceId} {p.body.State} gen={p.body.Generation} position={p.body.Body.position} rotation={p.body.Body.rotation.eulerAngles} velocity={p.body.Body.linearVelocity} supported={supported.Invoke(railway, new object[] { p })} bounds={p.body.WorldBounds}"))
                        .Concat(contacts.Select(c => $"CONTACT {c.name} body={c.GetComponentInParent<RuntimeCollectibleBody>()?.StableInstanceId} bounds={c.bounds}"));
                    var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../artifacts/fourth-map/full-map/rail-slot-recovery-diagnostic.txt"));
                    System.IO.File.WriteAllLines(path, record);
                }
                Assert.That(target.Generation, Is.EqualTo(1), label + " recovery");
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded), label);
                var expected = consist.trackOrigin + consist.direction * (consist.phase - part.behindHead);
                Assert.That(Vector3.Distance(target.Body.position, expected), Is.LessThan(.6f), label + " own moving slot");
                Assert.That(target.ScoreCommitted, Is.False, label);
                Assert.That(events, Is.EqualTo(1), label + " recovery must not award points");
                Assert.That(railway.Consists.SelectMany(c => c.parts).Select(p => p.body.StableInstanceId), Is.EqualTo(identities));
                Assert.That(Object.FindObjectsByType<GrandDistrictsRailPart>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length, Is.EqualTo(12));
                session.ScoreCommitted -= count;
            }
        }
    }
}
#endif
