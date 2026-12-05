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
        [UnityTest, Timeout(90000)]
        [Category("StadiumGround")]
        public IEnumerator StadiumSectionPhysicallyCapturesAndRecoversIndependently()
        {
            var sections = session.CollectibleBodies.Where(b => b.StableInstanceId.StartsWith("gd-00b78b03851c-00-section-", StringComparison.Ordinal))
                .OrderBy(b => b.StableInstanceId).ToArray();
            Assert.That(sections.Length, Is.EqualTo(14));
            var target = sections[0]; var opposite = sections[sections.Length-1];
            var oppositePose = opposite.SpawnPosition;
            var events = 0; var firstTop = float.NaN;
            Action<RuntimeCollectibleBody, int> onScore = (body, _) => { if (body == target) { events++; firstTop = body.VisibleWorldBounds.max.y; } };
            session.ScoreCommitted += onScore;
            var rows = new List<string> { "time,state,topY,events,oppositeState" };
            try
            {
                while (GrowthCurve.DiameterForLevel(session.DebugSizeLevel, GrowthProfileId.GrandDistricts) < 18)
                    session.AdjustDebugSize(1);
                session.SetApertureDiameterForValidation(18);
                var p = target.SpawnPosition;
                session.SetAperturePositionForValidation(new Vector2(p.x, p.z));
                var start = Time.fixedTime;
                while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime - start < 15)
                {
                    yield return Fixed;
                    rows.Add(FormattableString.Invariant($"{Time.fixedTime:R},{target.State},{target.VisibleWorldBounds.max.y:R},{events},{opposite.State}"));
                }
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), "Real contact/falling must finish without forcing a capture transition.");
                Assert.That(events, Is.EqualTo(1));
                Assert.That(firstTop, Is.LessThan(.12f), "Reward must follow the section clearing the floor.");
                Assert.That(opposite.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                Assert.That(opposite.ScoreCommitted, Is.False);
                Assert.That(opposite.gameObject.activeSelf, Is.True);
                Assert.That(Vector3.Distance(opposite.transform.position, oppositePose), Is.LessThan(.03f));
                Assert.That(sections.Count(b => b.gameObject.activeSelf), Is.GreaterThan(0));
                MoveObserverAndHoleAway();
                start = Time.fixedTime;
                while (target.Generation == 0 && Time.fixedTime - start < 6) yield return Fixed;
                Assert.That(target.Generation, Is.EqualTo(1));
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
                Assert.That(target.ScoreCommitted, Is.False);
                Assert.That(Vector3.Distance(target.transform.position, p), Is.LessThan(.03f));
                Assert.That(opposite.Generation, Is.Zero, "Independent restore must not regenerate the entire stadium.");
                Assert.That(events, Is.EqualTo(1), "Recovery is not a capture reward.");
                Debug.Log("STADIUM_PLAYMODE_PASS physicalCapture=1 rewardEvents=1 independentRecovery=1 oppositeUntouched=true");
            }
            finally
            {
                session.ScoreCommitted -= onScore;
                var output = Environment.GetEnvironmentVariable("PB_STADIUM_TEST_EVIDENCE");
                if (!string.IsNullOrEmpty(output))
                { Directory.CreateDirectory(output); File.WriteAllLines(Path.Combine(output, "physical-capture.csv"), rows); }
            }
        }
    }
}
#endif
