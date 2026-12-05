using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class AbsorptionGeometryPlayModeTests
    {
        [UnityTest, Timeout(120000)]
        public IEnumerator VehicleLosesWheelSupportBeforeItsWholeProjectionFits()
        {
            yield return CheckPhysicalContactCase("van-wheelbase", "dapa-cars-006-789bb11b", 4.9f, 0f, true);
            yield return CheckPhysicalContactCase("van-tip", "dapa-cars-006-789bb11b", 3.2f, .7f, true);
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator OrangeConiferUsesTrunkThenCrownInsteadOfWrapperSupport()
        {
            yield return CheckPhysicalContactCase("orange-crown-stop", "dapa-palmov-165-43c91a3a", 1.6f, 0f, false);
            yield return CheckPhysicalContactCase("orange-clear", "dapa-palmov-165-43c91a3a", 1.9f, 0f, true);
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator CutTimberEntersCompatibleOpeningAndRetainsIncompatibleSupport()
        {
            yield return CheckPhysicalContactCase("timber-clear", "dx-split-45", 1.9f, 0f, true);
            yield return CheckPhysicalContactCase("timber-small", "dx-split-45", 1.3f, 0f, false, false);
        }

        private IEnumerator CheckPhysicalContactCase(string name, string id, float opening,
            float offset, bool complete, bool mustDescend = true)
        {
            session.RestartSession();
            session.SetMoveIntentOverride(Vector2.zero);
            session.SetAperturePositionForValidation(new Vector2(25f, 25f));
            var target = session.CollectibleBodies.First(body => body.StableInstanceId == id);
            foreach (var body in session.CollectibleBodies) if (body != target) body.gameObject.SetActive(false);
            PlaceOnFloor(target, new Vector3(0f, 1f, 2f));
            for (var i = 0; i < 60; i++) yield return Fixed;
            var initial = VisibleBounds(target);
            var centre = initial.center + Vector3.forward * offset;
            session.SetApertureDiameterForValidation(opening * session.SavedVisualDiameterForValidation / session.VisibleOpeningDiameter);
            session.SetAperturePositionForValidation(new Vector2(centre.x, centre.z));
            Assert.That(session.VisibleOpeningDiameter, Is.EqualTo(opening).Within(.001f));
            var score = 0;
            Action<RuntimeCollectibleBody, int> scored = (body, _) => { if (body == target) score++; };
            session.ScoreCommitted += scored;
            var descended = false;
            var penetration = 0f;
            var rows = new List<string> { "frame,state,minY,maxY,velocityY,angularSpeed,penetration,score" };
            try
            {
                for (var frame = 0; frame < 300 && target.State != CaptureLifecycleState.Pooled; frame++)
                {
                    yield return Fixed;
                    if (target.State == CaptureLifecycleState.Pooled) break;
                    var points = VisiblePoints(target);
                    var bounds = VisibleBounds(target);
                    descended |= bounds.min.y < initial.min.y - .15f;
                    var depth = 0f;
                    // Once fully below the surface, leaving the aperture must not
                    // reattach the object to the floor or invalidate its descent.
                    if (target.State != CaptureLifecycleState.CaptureCommitted && bounds.max.y > .12f)
                        foreach (var point in points)
                            depth = Mathf.Max(depth, Mathf.Min(.12f - point.y,
                                new Vector2(point.x - centre.x, point.z - centre.z).magnitude - opening * .5f));
                    penetration = Mathf.Max(penetration, depth);
                    rows.Add($"{frame},{target.State},{bounds.min.y},{bounds.max.y},{target.Body.linearVelocity.y},{target.Body.angularVelocity.magnitude},{depth},{score}");
                    if (frame % 15 == 0) Capture(name + "-" + frame.ToString("000"));
                }
            }
            finally
            {
                session.ScoreCommitted -= scored;
                if (!string.IsNullOrEmpty(Evidence)) File.WriteAllLines(Path.Combine(Evidence, name + ".csv"), rows);
            }
            Assert.That(penetration, Is.LessThan(.08f), name + " crossed solid ground beyond contact tolerance.");
            if (mustDescend) Assert.That(descended, Is.True, name + " hung above a visibly open base.");
            Assert.That(score, Is.EqualTo(complete ? 1 : 0), name);
            if (complete) Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), name);
            else Assert.That(VisibleBounds(target).max.y, Is.GreaterThan(.12f), name + " incompatible shape crossed the surface.");
        }
    }
}
