#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest, Timeout(90000)]
        public IEnumerator VegetableAndBoxLoadsAreFiniteAndEveryCapturedItemScoresOnce()
        {
            foreach (var id in new[] { "gd-636cb6277396-00", "gd-box-truck-0" })
            {
                session.RestartSession();
                session.SetMoveIntentOverride(Vector2.zero);
                session.GameplayCamera.GetComponent<ArenaFollowCamera>().enabled = true;
                var truck = Object.FindObjectsByType<CargoTruck>(FindObjectsSortMode.None).Single(x => x.Carrier.StableInstanceId == id);
                var capacity = id == "gd-box-truck-0" ? 32 : 64;
                Assert.That(truck.LoadCapacity, Is.EqualTo(capacity));
                Assert.That(truck.LoadedCargoCount, Is.EqualTo(capacity));
                Assert.That(truck.Cargo.Count(), Is.EqualTo(capacity), "Finite load must not hide refill clones.");
                var targets = truck.Cargo.Append(truck.Carrier.CollectibleBody).ToArray();
                var rewards = targets.ToDictionary(x => x, _ => 0);
                Action<RuntimeCollectibleBody, int> count = (body, _) =>
                {
                    if (!rewards.ContainsKey(body)) return;
                    rewards[body]++;
                    Assert.That(body.VisibleWorldBounds.max.y, Is.LessThan(.12f), body.StableInstanceId);
                };
                session.ScoreCommitted += count;
                while (GrowthCurve.DiameterForLevel(session.DebugSizeLevel, GrowthProfileId.GrandDistricts) < truck.Carrier.CollectibleBody.RequiredCaptureDiameter * 1.5f)
                    session.AdjustDebugSize(1);
                yield return CaptureTruck(truck);
                session.ScoreCommitted -= count;
                Assert.That(truck.LastBundledCargoCount, Is.EqualTo(capacity));
                Assert.That(rewards.Values, Is.All.EqualTo(1));
                Assert.That(targets.All(x => x.State == CaptureLifecycleState.Pooled), Is.True);
                Assert.That(truck.Cargo.All(x => x.CapturedWithCarrier), Is.True);
            }
        }
    }
}
#endif
