#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest, Timeout(60000)]
        public IEnumerator ExternalRecoveryRequiresFreshClearancePhysicalSpaceAndCommittedGeneration()
        {
            var recovery = session.GetComponent<GrandDistrictsRecovery>();
            recovery.SetExternalSimulation(true, null);
            var body = ById("gd-start-00-0-0");
            var slot = recovery.Slots.Single(x => x.body == body);
            session.SetApertureDiameterForValidation(3.5f);
            session.SetAperturePositionForValidation(new Vector2(body.SpawnPosition.x, body.SpawnPosition.z));
            var start = Time.fixedTime;
            while (body.State != CaptureLifecycleState.Pooled && Time.fixedTime - start < 12) yield return Fixed;
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            MoveObserverAndHoleAway();
            start = Time.fixedTime;
            while (Time.fixedTime - start < 3) yield return Fixed;
            Assert.That(body.Generation, Is.Zero, "External ownership silences local FixedUpdate.");
            var now = Time.fixedTime;
            recovery.TickExternal(now, .02f);
            Assert.That(recovery.ObserverAuthorityAvailable, Is.False);
            var allowClearance = true;
            var allowCommit = false;
            var commits = 0;
            recovery.SetExternalSimulation(true, (bounds, _) =>
            {
                Assert.That(bounds, Is.EqualTo(slot.authoredVisualBounds), "The server adds the margin exactly once.");
                return allowClearance;
            }, (batch, _) =>
            {
                Assert.That(batch.Count, Is.EqualTo(1));
                Assert.That(batch[0].Body, Is.SameAs(body));
                Assert.That(batch[0].ExpectedGeneration, Is.Zero);
                Assert.That(batch[0].NextGeneration, Is.EqualTo(1));
                Assert.That(batch[0].IsCurrent, Is.True);
                commits++;
                return allowCommit;
            });
            var blocker = new GameObject("ExternalRecovery_Test_Occupancy");
            blocker.transform.position = slot.authoredVisualBounds.center;
            blocker.AddComponent<BoxCollider>().size = slot.authoredVisualBounds.size;
            Physics.SyncTransforms();
            recovery.TickExternal(now + .1f, .02f);
            recovery.TickExternal(now + .4f, .02f);
            Assert.That(commits, Is.Zero, "Occupied space cannot reach generation commit.");
            Object.DestroyImmediate(blocker);
            Physics.SyncTransforms();
            recovery.TickExternal(now + .5f, .02f);
            recovery.TickExternal(now + .8f, .02f);
            Assert.That(commits, Is.EqualTo(1));
            Assert.That(body.Generation, Is.Zero, "Rejected commit must leave the captured body unchanged.");
            allowCommit = true;
            recovery.TickExternal(now + .9f, .02f);
            allowClearance = false;
            recovery.TickExternal(now + 1.05f, .02f);
            allowClearance = true;
            recovery.TickExternal(now + 1.1f, .02f);
            recovery.TickExternal(now + 1.2f, .02f);
            Assert.That(body.Generation, Is.Zero, "Revocation resets continuous clearance.");
            recovery.TickExternal(now + 1.4f, .02f);
            Assert.That(body.Generation, Is.EqualTo(1));
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(body.ScoreCommitted, Is.False);
            Assert.That(commits, Is.EqualTo(2));
            recovery.SetExternalSimulation(false, null);
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator ExternalCarrierRecoveryCommitsAllCapturedCargoBeforeAnyReveal()
        {
            var recovery = session.GetComponent<GrandDistrictsRecovery>();
            var truck = Object.FindObjectsByType<CargoTruck>(FindObjectsSortMode.None)
                .Single(x => x.Carrier.StableInstanceId == "gd-pilot-saved-02");
            var body = truck.Carrier.CollectibleBody;
            var accept = false;
            var calls = 0;
            recovery.SetExternalSimulation(true, (_, __) => true, (batch, _) =>
            {
                Assert.That(batch.Count, Is.EqualTo(13));
                Assert.That(batch.Select(x => x.Body).Distinct().Count(), Is.EqualTo(13));
                Assert.That(batch.All(x => x.IsCurrent && x.ExpectedGeneration == 0 && x.NextGeneration == 1), Is.True);
                Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Pooled));
                Assert.That(truck.Cargo.All(x => x.CapturedWithCarrier), Is.True);
                calls++;
                return accept;
            });
            yield return CaptureTruck(truck);
            MoveObserverAndHoleAway();
            var now = Time.fixedTime + 3;
            recovery.TickExternal(now, .02f);
            recovery.TickExternal(now + .3f, .02f);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(body.Generation, Is.Zero);
            Assert.That(truck.Cargo.All(x => x.Generation == 0 && x.CapturedWithCarrier), Is.True);
            accept = true;
            recovery.TickExternal(now + .4f, .02f);
            recovery.TickExternal(now + .7f, .02f);
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(body.Generation, Is.EqualTo(1));
            Assert.That(truck.Cargo.All(x => x.Generation == 1 && !x.ScoreCommitted), Is.True);
            Assert.That(truck.LoadedCargoCount, Is.EqualTo(12));
            recovery.SetExternalSimulation(false, null);
        }

        [UnityTest]
        public IEnumerator RecoveryOverlapQueriesOnlyItsOwnPhysicsScene()
        {
            var scene = SceneManager.CreateScene("GrandDistricts_Test_IsolatedPhysics",
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var root = new GameObject("LocalRecoveryQuery");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.position = new Vector3(1000, 10, 1000);
            var section = root.AddComponent<ArenaMicroScene>();
            var local = root.AddComponent<BoxCollider>();
            var foreignObject = new GameObject("ForeignRecoveryCollider");
            foreignObject.transform.position = root.transform.position;
            var foreign = foreignObject.AddComponent<BoxCollider>();
            var buffer = new Collider[16];
            typeof(ArenaMicroScene).GetField("overlapBuffer", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(section, buffer);
            Physics.SyncTransforms();
            var count = (int)typeof(ArenaMicroScene).GetMethod("QueryExpandedCollider", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(section, new object[] { local });
            Assert.That(buffer.Take(count), Has.Member(local));
            Assert.That(buffer.Take(count), Has.No.Member(foreign));
            Object.Destroy(foreignObject);
            yield return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
#endif
