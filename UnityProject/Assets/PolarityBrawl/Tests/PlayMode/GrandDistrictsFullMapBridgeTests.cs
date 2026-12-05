#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest, Timeout(180000)]
        public IEnumerator EveryRiverCrossingRetainsSupportAfterIndependentRailingsFall()
        {
            var railings = session.CollectibleBodies.Where(x => x.StableInstanceId.StartsWith("gd-bridge-", StringComparison.Ordinal)).ToArray();
            Assert.That(railings.Length, Is.EqualTo(64));
            var crossings = railings.GroupBy(x => string.Join("-", x.StableInstanceId.Split('-').Take(4))).ToArray();
            Assert.That(crossings.Length, Is.EqualTo(8));
            var floor = Object.FindFirstObjectByType<ArenaSceneBindings>().supportCollider;
            foreach (var crossing in crossings)
            {
                session.RestartSession();
                session.SetMoveIntentOverride(Vector2.zero);
                var targets = crossing.ToArray();
                Assert.That(targets.Length, Is.EqualTo(8));
                var bounds = targets[0].VisibleWorldBounds;
                foreach (var target in targets.Skip(1)) bounds.Encapsulate(target.VisibleWorldBounds);
                var rewards = targets.ToDictionary(x => x, _ => 0);
                Action<RuntimeCollectibleBody, int> count = (body, _) =>
                {
                    if (!rewards.ContainsKey(body)) return;
                    rewards[body]++;
                    Assert.That(body.VisibleWorldBounds.max.y, Is.LessThan(.12f), body.StableInstanceId);
                };
                session.ScoreCommitted += count;
                session.SetApertureDiameterForValidation(new Vector2(bounds.size.x, bounds.size.z).magnitude * 1.2f);
                session.SetAperturePositionForValidation(new Vector2(bounds.center.x, bounds.center.z));
                var start = Time.fixedTime;
                while (targets.Any(x => x.State != CaptureLifecycleState.Pooled) && Time.fixedTime - start < 12) yield return Fixed;
                session.ScoreCommitted -= count;
                Assert.That(targets.All(x => x.State == CaptureLifecycleState.Pooled), Is.True, crossing.Key);
                Assert.That(rewards.Values, Is.All.EqualTo(1), crossing.Key);
                Assert.That(floor.enabled && floor.gameObject.activeInHierarchy, Is.True);
                Assert.That(floor.bounds.Contains(new Vector3(bounds.center.x, .1f, bounds.center.z)), Is.True);
            }
        }
    }
}
#endif
