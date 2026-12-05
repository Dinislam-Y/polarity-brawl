#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest, Timeout(60000)]
        public IEnumerator WeakContactAndJoltReleaseDifferentPartialLoadsThroughCollision()
        {
            var truck = Object.FindObjectsByType<CargoTruck>(FindObjectsSortMode.None).Single(x => x.Carrier.StableInstanceId == "gd-pilot-saved-02");
            for (var fixture = 0; fixture < 2; fixture++)
            {
                session.RestartSession();
                session.SetMoveIntentOverride(Vector2.zero);
                session.SetAperturePositionForValidation(new Vector2(-52, -52));
                var bounds = truck.Carrier.CollectibleBody.WorldBounds;
                var wall = new GameObject("FourthMap_Test_PartialImpactWall");
                var shape = wall.AddComponent<BoxCollider>();
                shape.size = new Vector3(.5f, fixture == 0 ? 1f : .6f, 8);
                wall.transform.position = new Vector3(bounds.max.x + (fixture == 0 ? .265f : .29f), fixture == 0 ? 1.1f : .42f, bounds.center.z);
                if (fixture == 0)
                {
                    // A light moving bumper makes a real glancing side contact.
                    // Stopping the saved northbound truck against a front wall
                    // is a jolt, even when its initial speed is only 1.8 m/s.
                    var bumper = wall.AddComponent<Rigidbody>();
                    bumper.mass = truck.Carrier.Body.mass * .2f;
                    bumper.useGravity = false;
                    bumper.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotation;
                    bumper.linearVelocity = Vector3.left * 1.5f;
                }
                Physics.SyncTransforms();
                truck.Carrier.Body.linearVelocity = fixture == 0 ? Vector3.forward * truck.Carrier.Profile.CruiseSpeed : Vector3.right * 2.2f;
                truck.Carrier.Body.WakeUp();
                var start = Time.fixedTime;
                while (truck.SpillCount == 0 && Time.fixedTime - start < 3) yield return Fixed;
                Object.Destroy(wall);
                start = Time.fixedTime;
                while (Time.fixedTime - start < .8f) yield return Fixed;
                Assert.That(truck.SpillCount, Is.GreaterThan(0), "Collision fixture " + fixture);
                Assert.That(truck.LastSpillCause, Is.EqualTo(fixture == 0 ? "collision-glance" : "collision-jolt"));
                Assert.That(truck.LoadedCargoCount, Is.EqualTo(fixture == 0 ? 10 : 6));
                Assert.That(truck.Cargo.Where(x => !truck.IsCarrying(x)).All(x => !x.Body.isKinematic && !x.ScoreCommitted), Is.True);
                Debug.Log($"PB FOURTH PARTIAL cause={truck.LastSpillCause}; loaded={truck.LoadedCargoCount}; released={12-truck.LoadedCargoCount}");
            }
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator LoadedTruckPhysicallyCapturesOncePerCargoAndRestoresCompleteLoad()
        {
            var truck = Object.FindObjectsByType<CargoTruck>(FindObjectsSortMode.None).Single(x => x.Carrier.StableInstanceId == "gd-pilot-saved-02");
            var body = truck.Carrier.CollectibleBody;
            var rewards = new Dictionary<string, int>();
            Action<RuntimeCollectibleBody, int> count = (item, _) =>
            {
                if (item != body && item.CargoCarrier != truck) return;
                var key = item.StableInstanceId + "/" + item.Generation;
                rewards[key] = rewards.TryGetValue(key, out var n) ? n + 1 : 1;
                Assert.That(item.VisibleWorldBounds.max.y, Is.LessThan(.12f), key + " scored before clearing the floor");
            };
            session.ScoreCommitted += count;
            Assert.That(truck.LoadedCargoCount, Is.EqualTo(12));
            yield return CaptureTruck(truck);
            Assert.That(truck.LastBundledCargoCount, Is.EqualTo(12));
            Assert.That(rewards.Count, Is.EqualTo(13));
            Assert.That(rewards.Values.All(x => x == 1), Is.True);
            foreach (var item in truck.Cargo)
            {
                Assert.That(item.State, Is.EqualTo(CaptureLifecycleState.Pooled));
                Assert.That(item.CapturedWithCarrier, Is.True);
            }
            MoveObserverAndHoleAway();
            var start = Time.fixedTime;
            while (body.Generation == 0 && Time.fixedTime - start < 6) yield return Fixed;
            Assert.That(body.Generation, Is.EqualTo(1));
            Assert.That(truck.LoadedCargoCount, Is.EqualTo(12));
            foreach (var item in truck.Cargo)
            {
                Assert.That(item.Generation, Is.EqualTo(1));
                Assert.That(truck.IsCarrying(item), Is.True);
                Assert.That(item.ScoreCommitted, Is.False);
            }
            yield return CaptureTruck(truck);
            Assert.That(rewards.Count, Is.EqualTo(26));
            Assert.That(rewards.Values.All(x => x == 1), Is.True);
            session.ScoreCommitted -= count;
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator PhysicalImpactReleasesCargoAndDirectCargoReturnsWithoutReattachment()
        {
            var truck = Object.FindObjectsByType<CargoTruck>(FindObjectsSortMode.None).Single(x => x.Carrier.StableInstanceId == "gd-pilot-saved-02");
            var body = truck.Carrier.CollectibleBody;
            session.SetAperturePositionForValidation(new Vector2(-52, -52));
            var bounds = body.WorldBounds;
            var wall = new GameObject("FourthMap_Test_ImpactWall");
            var shape = wall.AddComponent<BoxCollider>();
            shape.size = new Vector3(.5f, .6f, 8);
            wall.transform.position = new Vector3(bounds.max.x + .29f, .42f, bounds.center.z);
            Physics.SyncTransforms();
            // Only initial vehicle momentum is controlled. The saved load receives
            // the real collision callback and its existing release/inertia rules.
            truck.Carrier.Body.linearVelocity = Vector3.right * 8f;
            truck.Carrier.Body.WakeUp();
            var start = Time.fixedTime;
            while (truck.SpillCount == 0 && Time.fixedTime - start < 3) yield return Fixed;
            Object.Destroy(wall);
            Assert.That(truck.SpillCount, Is.GreaterThan(0), "A real lateral contact must release cargo.");
            start = Time.fixedTime;
            while (Time.fixedTime - start < .8f) yield return Fixed;
            Assert.That(truck.LoadedCargoCount, Is.Zero, truck.LastSpillCause);
            Assert.That(truck.LastSpillCause, Is.EqualTo("collision-stop"));
            var loose = truck.Cargo.Where(x => !truck.IsCarrying(x)).ToArray();
            Assert.That(loose.All(x => !x.Body.isKinematic && !x.ScoreCommitted), Is.True);
            Debug.Log("PB FOURTH CARGO JOLT cause=" + truck.LastSpillCause + "; loaded=" + truck.LoadedCargoCount);

            // Let the carrier drive away; use the actual released body's current
            // position for contact, without moving it or granting a score directly.
            start = Time.fixedTime;
            while (Time.fixedTime - start < 4) yield return Fixed;
            var target = loose.OrderByDescending(x => Vector3.Distance(x.Body.position, body.Body.position)).First();
            session.SetApertureDiameterForValidation(Mathf.Max(1.9f, target.RequiredCaptureDiameter * 1.35f));
            start = Time.fixedTime;
            while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime - start < 12)
            {
                session.SetAperturePositionForValidation(new Vector2(target.Body.position.x, target.Body.position.z));
                yield return Fixed;
            }
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled),
                $"{target.StableInstanceId} at {target.Body.position}, bounds {target.VisibleWorldBounds}, carrier {body.Body.position}, velocity {target.Body.linearVelocity}");
            Assert.That(target.CapturedWithCarrier, Is.False);
            Assert.That(body.ScoreCommitted, Is.False);
            var remaining = truck.LoadedCargoCount;
            MoveObserverAndHoleAway();
            start = Time.fixedTime;
            while (target.Generation == 0 && Time.fixedTime - start < 6) yield return Fixed;
            Assert.That(target.Generation, Is.EqualTo(1));
            Assert.That(truck.IsCarrying(target), Is.False, "Independent recovery must never silently attach loose cargo.");
            Assert.That(truck.LoadedCargoCount, Is.EqualTo(remaining));
            Assert.That(target.ScoreCommitted, Is.False);
            Assert.That(new Vector2(target.Body.position.x - target.SpawnPosition.x,
                target.Body.position.z - target.SpawnPosition.z).magnitude, Is.LessThan(.1f));
        }

        private IEnumerator CaptureTruck(CargoTruck truck)
        {
            var body = truck.Carrier.CollectibleBody;
            session.SetApertureDiameterForValidation(body.RequiredCaptureDiameter * 1.5f);
            var start = Time.fixedTime;
            while (body.State != CaptureLifecycleState.Pooled && Time.fixedTime - start < 12)
            {
                session.SetAperturePositionForValidation(new Vector2(body.Body.position.x, body.Body.position.z));
                yield return Fixed;
            }
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Pooled), "The full truck must clear through physical falling.");
        }

        private void MoveObserverAndHoleAway()
        {
            session.GameplayCamera.GetComponent<ArenaFollowCamera>().enabled = false;
            session.SetAperturePositionForValidation(new Vector2(52, -52));
            session.GameplayCamera.transform.position += new Vector3(250, 0, 250);
        }
    }
}
#endif
