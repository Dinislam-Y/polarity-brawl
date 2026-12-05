using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    // Controlled fixtures deliberately isolate saved authored bodies. These are
    // physical regression tests, separate from the ordinary populated city run.
    public sealed class HolePhysicsRecoveryPlayModeTests
    {
        private PlayerProfile profileBefore;

        private void PrepareCompletedTutorial()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var tutorialDone = PlayerProfileModel.Copy(profileBefore);
            tutorialDone.tutorialCompleted = true;
            PlayerProfileService.ReplaceForTests(tutorialDone);
        }

        private void RestoreTutorialPreference()
        {
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
        }

        private PolarityArenaSession session;
        private bool originalBackground;
        private static readonly WaitForFixedUpdate Fixed = new();

        [UnitySetUp]
        public IEnumerator StartCity()
        {
            PrepareCompletedTutorial();
            originalBackground = Application.runInBackground;
            Application.runInBackground = true;
            yield return SceneManager.LoadSceneAsync("Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity");
            yield return null;
            session = Object.FindFirstObjectByType<PolarityArenaSession>();
            Assert.That(session, Is.Not.Null);
            var flow = FrontendFlowController.Active;
            flow.OpenArena();
            var catalog = Object.FindFirstObjectByType<PolarityBrawl.Runtime.CityMaps.CityMapCatalogController>();
            Assert.That(catalog, Is.Not.Null);
            // Pin the already loaded map via the ordinary catalog selection.
            // Fresh Start intentionally defaults to Grand Districts otherwise.
            ((UnityEngine.UI.Button)catalog.InitialSelection).onClick.Invoke();
            flow.SetSelectedMode(FrontendMatchMode.Solo);
            flow.BeginStartRequest();
            var deadline = Time.realtimeSinceStartup + 10f;
            while (flow != null && flow.Route != FrontendRoute.Match && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(flow, Is.SameAs(FrontendFlowController.Active));
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Match));
            Assert.That(SceneManager.GetActiveScene().path,
                Is.EqualTo("Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity"));
            foreach (var platform in Object.FindObjectsByType<PlatformRuntimeController>(FindObjectsSortMode.None))
                typeof(PlatformRuntimeController).GetMethod("OnApplicationFocus", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(platform, new object[] { true });
            session.RestartSession();
            session.SetMoveIntentOverride(Vector2.zero);
            session.SetAperturePositionForValidation(new Vector2(25, 25));
            yield return Fixed;
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            RestoreTutorialPreference();
            Application.runInBackground = originalBackground;
            session?.ClearMoveIntentOverride();
            yield return null;
        }

        private RuntimeCollectibleBody Crate() => session.CollectibleBodies.First(b => b.StableInstanceId.Contains("market-crate"));

        private void Isolate(RuntimeCollectibleBody target, Vector3 position)
        {
            foreach (var b in session.CollectibleBodies) if (b != target) b.gameObject.SetActive(false);
            target.Body.position = position;
            target.transform.position = position;
            target.Body.linearVelocity = Vector3.zero;
            target.Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator AdjacentAndPartlySupportedCrateIsNotPulled()
        {
            var target = Crate();
            Isolate(target, new Vector3(0, 1, 0));
            for (var i = 0; i < 60; i++) yield return Fixed;
            var initial = target.Body.position;
            var radius = session.VisibleOpeningDiameter * .5f;
            foreach (var offset in new[] { radius + .5f, radius + .12f })
            {
                session.SetAperturePositionForValidation(new Vector2(initial.x + offset, initial.z));
                for (var i = 0; i < 70; i++) yield return Fixed;
                Assert.That(Vector2.Distance(new Vector2(initial.x, initial.z), new Vector2(target.Body.position.x, target.Body.position.z)),
                    Is.LessThan(.035f), "A supported crate drifted horizontally toward the hole.");
                Assert.That(target.WorldBounds.min.y, Is.GreaterThan(.08f));
                Assert.That(target.ScoreCommitted, Is.False);
            }
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator BoundaryInputDoesNotPullSupportedCargo()
        {
            var target = Crate();
            var boundary = (ConvexArenaBoundary)typeof(PolarityArenaSession).GetField("boundary", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
            var a = boundary.Vertices[0]; var b = boundary.Vertices[1];
            var edge = new Vector2(b.X - a.X, b.Y - a.Y).normalized;
            var inward = new Vector2(-edge.y, edge.x);
            var midpoint = new Vector2((a.X + b.X) * .5f, (a.Y + b.Y) * .5f);
            var cargo = midpoint + inward * .45f;
            Isolate(target, new Vector3(cargo.x, 1f, cargo.y));
            for (var i = 0; i < 60; i++) yield return Fixed;
            var initial = target.Body.position;
            var mouth = midpoint + inward * (session.VisualDiameter * .5f + .08f) + edge * 1.1f;
            session.SetMoveIntentOverride((cargo - mouth).normalized);
            for (var i = 0; i < 60; i++)
            {
                session.SetAperturePositionForValidation(mouth);
                yield return Fixed;
            }
            Assert.That(Vector2.Distance(new Vector2(initial.x, initial.z), new Vector2(target.Body.position.x, target.Body.position.z)), Is.LessThan(.035f));
            Assert.That(target.ScoreCommitted, Is.False);
            Assert.That(target.WorldBounds.min.y, Is.GreaterThan(.07f));
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator CrateKeepsFallingAfterHoleLeavesAndResetRestoresCollisions()
        {
            var target = Crate();
            Isolate(target, new Vector3(0, 1, 0));
            for (var i = 0; i < 60; i++) yield return Fixed;
            var events = 0;
            session.ScoreCommitted += (b, _) => { if (b == target) events++; };
            session.SetAperturePositionForValidation(Vector2.zero);
            var departed = false;
            var committed = false;
            GameObject collisionProbe = null;
            var previousY = float.PositiveInfinity;
            for (var i = 0; i < 250 && target.State != CaptureLifecycleState.Pooled; i++)
            {
                yield return Fixed;
                if (target.State == CaptureLifecycleState.Pooled) break;
                var bounds = target.VisibleWorldBounds;
                if (!departed && bounds.max.y < .095f && target.Body.linearVelocity.y < -.2f)
                {
                    SaveGameCameraEvidence("falling-crate-editor");
                    departed = true;
                    session.SetAperturePositionForValidation(new Vector2(5, 5));
                }
                if (departed)
                {
                    Assert.That(target.Body.position.y, Is.LessThanOrEqualTo(previousY + .012f), "Floor recaptured and ejected a descending body.");
                    previousY = target.Body.position.y;
                }
                if (target.State == CaptureLifecycleState.CaptureCommitted)
                {
                    committed = true;
                    Assert.That(bounds.size.sqrMagnitude, Is.GreaterThan(.05f), "Committed bounds must remain measurable.");
                    Assert.That(bounds.max.y, Is.LessThan(.1f));
                    if (collisionProbe == null)
                    {
                        collisionProbe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        collisionProbe.name = "HPR upward collision fixture";
                        collisionProbe.transform.localScale = new Vector3(1f, .3f, 1f);
                        collisionProbe.transform.position = new Vector3(bounds.center.x, bounds.min.y - .2f, bounds.center.z);
                        var impact = collisionProbe.AddComponent<Rigidbody>();
                        impact.mass = 1000f;
                        impact.useGravity = false;
                        impact.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                        impact.linearVelocity = Vector3.up * 8f;
                    }
                }
            }
            Assert.That(departed && committed, Is.True);
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            Assert.That(events, Is.EqualTo(1));
            if (collisionProbe != null) Object.Destroy(collisionProbe);
            target.ResetToSpawn(Time.fixedTime);
            Assert.That(target.Body.detectCollisions, Is.True);
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(target.gameObject.activeSelf, Is.True);
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator PartiallyEnteredCrateRegainsSolidSupportWithoutScoring()
        {
            var target = Crate();
            Isolate(target, new Vector3(0, 1, 0));
            for (var i = 0; i < 60; i++) yield return Fixed;
            session.SetAperturePositionForValidation(Vector2.zero);
            var departed = false;
            for (var i = 0; i < 120; i++)
            {
                yield return Fixed;
                var visible = target.VisibleWorldBounds;
                if (visible.min.y >= .065f || target.Body.linearVelocity.y >= -.2f) continue;
                Assert.That(visible.max.y, Is.GreaterThan(.12f), "Fixture must leave before the whole object clears the surface.");
                Assert.That(target.ScoreCommitted, Is.False);
                session.SetAperturePositionForValidation(new Vector2(5, 5));
                departed = true;
                break;
            }
            Assert.That(departed, Is.True);
            for (var i = 0; i < 90; i++) yield return Fixed;
            Assert.That(target.ScoreCommitted, Is.False);
            Assert.That(target.gameObject.activeSelf, Is.True);
            Assert.That(target.VisibleWorldBounds.min.y, Is.GreaterThan(.07f));
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator PersonAndVehicleCanFallWithoutTurbo()
        {
            foreach (var role in new[] { LivingTrafficRole.Person, LivingTrafficRole.Vehicle })
            {
                session.RestartSession();
                session.SetMoveIntentOverride(Vector2.zero);
                session.SetAperturePositionForValidation(new Vector2(25, 25));
                var agent = session.LivingTrafficCoordinator.Agents.First(a => a.Role == role);
                Assert.That(session.BoostActive, Is.False);
                Assert.That(agent.CanBeginCapture(false), Is.True);
                Isolate(agent.CollectibleBody, new Vector3(0, 1, 0));
                session.SetApertureDiameterForValidation(Mathf.Max(3f, agent.CollectibleBody.RequiredCaptureDiameter * 1.5f));
                for (var i = 0; i < 40; i++) yield return Fixed;
                var events = 0;
                Action<RuntimeCollectibleBody, int> scored = (body, _) => { if (body == agent.CollectibleBody) events++; };
                session.ScoreCommitted += scored;
                for (var i = 0; i < 300 && agent.CollectibleBody.State != CaptureLifecycleState.Pooled; i++)
                {
                    session.SetAperturePositionForValidation(new Vector2(agent.Body.position.x, agent.Body.position.z));
                    yield return Fixed;
                }
                session.ScoreCommitted -= scored;
                Assert.That(agent.CollectibleBody.State, Is.EqualTo(CaptureLifecycleState.Pooled), role.ToString());
                Assert.That(agent.IsMotorEligible, Is.False);
                Assert.That(events, Is.EqualTo(1));
                Assert.That(session.BoostActive, Is.False);
            }
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator OversizedPersonKeepsSupport()
        {
            var person = session.LivingTrafficCoordinator.Agents.First(a => a.Role == LivingTrafficRole.Person);
            Isolate(person.CollectibleBody, new Vector3(0, 1, 0));
            session.SetApertureDiameterForValidation(.2f);
            for (var i = 0; i < 150; i++)
            {
                session.SetAperturePositionForValidation(new Vector2(person.Body.position.x, person.Body.position.z));
                yield return Fixed;
            }
            Assert.That(person.CollectibleBody.IsCaptureEligible(session.VisibleOpeningDiameter), Is.False);
            Assert.That(person.CollectibleBody.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(person.CollectibleBody.WorldBounds.min.y, Is.GreaterThan(.07f));
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator PersonExitsNarrowBoxPocket() { yield return Pocket(false, false); }

        [UnityTest, Timeout(60000)]
        public IEnumerator PersonExitsNarrowMeshPocket() { yield return Pocket(true, false); }

        [UnityTest, Timeout(60000)]
        public IEnumerator EnclosedPersonWaitsThenUsesReopenedExit() { yield return Pocket(false, true); }

        [UnityTest, Timeout(60000)]
        public IEnumerator PersonClearsRightAngleCorridorWithoutCuttingCorner() { yield return Pocket(false, false, true); }

        private IEnumerator Pocket(bool mesh, bool closed, bool corner = false)
        {
            var person = session.LivingTrafficCoordinator.Agents.First(a => a.StableInstanceId == "dx-person-97");
            Isolate(person.CollectibleBody, new Vector3(0, 1, 0));
            for (var i = 0; i < 50; i++) yield return Fixed;
            var position = person.Body.position;
            position.x = position.z = 0f;
            person.Body.position = position;
            person.transform.position = position;
            person.Body.linearVelocity = person.Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            var forward = person.MotionRig.WorldPlanarForward(person.Body.rotation).normalized;
            var right = Vector3.Cross(Vector3.up, forward).normalized;
            var yaw = Quaternion.LookRotation(forward);
            var footprint = (BoxCollider)typeof(LivingTrafficAgent).GetProperty("FootprintCollider", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(person);
            // Project the oriented authored hull, never its already-expanded world AABB.
            // Otherwise a rotated resident silently receives a much wider test corridor.
            var half = Vector3.Scale(footprint.size * .5f, footprint.transform.lossyScale);
            var rotation = footprint.transform.rotation;
            float Support(Vector3 axis) => Mathf.Abs(Vector3.Dot(rotation * Vector3.right, axis)) * half.x +
                Mathf.Abs(Vector3.Dot(rotation * Vector3.up, axis)) * half.y +
                Mathf.Abs(Vector3.Dot(rotation * Vector3.forward, axis)) * half.z;
            var halfSide = Support(right);
            var halfFront = Support(forward);
            var centre = footprint.transform.TransformPoint(footprint.center);
            var layer = 0;
            while ((session.LivingTrafficCoordinator.ObstacleMask.value & (1 << layer)) == 0 && layer < 31) layer++;
            var walls = new System.Collections.Generic.List<Collider>();
            Collider Wall(Vector3 offset, Vector3 size)
            {
                var obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
                obj.name = "HPR pocket fixture";
                obj.layer = layer;
                obj.transform.SetPositionAndRotation(centre + offset, yaw);
                obj.transform.localScale = size;
                Collider collider = obj.GetComponent<BoxCollider>();
                if (mesh)
                {
                    Object.DestroyImmediate(collider);
                    var mc = obj.AddComponent<MeshCollider>();
                    mc.sharedMesh = obj.GetComponent<MeshFilter>().sharedMesh;
                    collider = mc;
                }
                walls.Add(collider);
                return collider;
            }
            const float sideGap = .035f, wallThickness = .2f;
            Wall(forward * (halfFront + .14f), new Vector3(halfSide * 2 + .5f, 3f, .2f));
            Wall(right * (halfSide + sideGap + wallThickness * .5f) - forward * .25f, new Vector3(wallThickness, 3f, halfFront * 2 + .9f));
            Wall(-right * (halfSide + sideGap + wallThickness * .5f) - forward * .25f, new Vector3(wallThickness, 3f, halfFront * 2 + .9f));
            if (corner) Wall(-forward * 2.6f, new Vector3(3f, 3f, .2f));
            var rear = closed ? Wall(-forward * (halfFront + .14f), new Vector3(halfSide * 2 + .5f, 3f, .2f)) : null;
            Physics.SyncTransforms();
            var originalSize = footprint.size;
            var originalScale = person.transform.localScale;
            var rearTravel = 0f;
            var sideTravel = 0f;
            var recoveringField = typeof(LivingTrafficAgent).GetField("personRetreating", BindingFlags.Instance | BindingFlags.NonPublic);
            var turned = false;
            var ordinarySegment = 0f;
            var longestOrdinarySegment = 0f;
            var previousPosition = person.Body.position;
            var evidence = Environment.GetEnvironmentVariable("PB_HOLE_TEST_EVIDENCE");
            var rows = new System.Collections.Generic.List<string> { "time,x,y,z,rearTravel,forwardDot,commandSpeed,collisionEnabled,path" };
            try
            {
                for (var i = 0; i < 1100; i++)
                {
                    if (closed && i == 150) { rear.gameObject.SetActive(false); Physics.SyncTransforms(); }
                    yield return Fixed;
                    var delta = person.Body.position - position;
                    var rearDistance = Vector3.Dot(delta, -forward);
                    rearTravel = Mathf.Max(rearTravel, rearDistance);
                    sideTravel = Mathf.Max(sideTravel, Mathf.Abs(Vector3.Dot(delta, right)));
                    var direction = Vector3.Dot(person.MotionRig.WorldPlanarForward(person.Body.rotation), forward);
                    if (direction < .7071f && !turned) { turned = true; }
                    if (!(bool)recoveringField.GetValue(person) && (turned || corner && rearTravel > .6f) && Vector3.Dot(person.Body.linearVelocity, person.MotionRig.WorldPlanarForward(person.Body.rotation)) > .5f && person.MotionRig.LibraryGaitWeight > .05f)
                    {
                        ordinarySegment += Mathf.Max(0f, Vector3.Dot(person.Body.position - previousPosition, person.MotionRig.WorldPlanarForward(person.Body.rotation)));
                        longestOrdinarySegment = Mathf.Max(longestOrdinarySegment, ordinarySegment);
                    }
                    else ordinarySegment = 0f;
                    previousPosition = person.Body.position;
                    rows.Add($"{i * Time.fixedDeltaTime},{person.Body.position.x},{person.Body.position.y},{person.Body.position.z},{rearDistance},{direction},{person.Body.linearVelocity.magnitude},{person.Body.detectCollisions},{DescribePath(person)}");
                    Assert.That(person.Body.detectCollisions && footprint.enabled, Is.True);
                    Assert.That(footprint.size, Is.EqualTo(originalSize));
                    Assert.That(person.transform.localScale, Is.EqualTo(originalScale));
                    foreach (var wall in walls.Where(w => w.gameObject.activeSelf))
                        if (Physics.ComputePenetration(footprint, footprint.transform.position,
                            footprint.transform.rotation, wall, wall.transform.position, wall.transform.rotation, out _, out var depth))
                            Assert.That(depth, Is.LessThan(.025f), "Recovery penetrated a solid wall.");
                    if (closed && i < 150) Assert.That(delta.magnitude, Is.LessThan(.15f), "An enclosed person crossed a solid.");
                }
                Assert.That(rearTravel, Is.GreaterThan(.6f), "A clear rear exit remained unused.");
                if (!corner) Assert.That(turned, Is.True, "Rear retreat never created a real return turn.");
                else Assert.That(sideTravel, Is.GreaterThan(halfSide * 2f + sideGap + wallThickness), "The L exit never cleared the side wall with the full hull.");
                Assert.That(longestOrdinarySegment, Is.GreaterThan(.6f), "Person failed to resume continuous ordinary travel after recovery.");
            }
            finally
            {
                if (!string.IsNullOrEmpty(evidence)) { Directory.CreateDirectory(evidence); File.WriteAllLines(Path.Combine(evidence, "pocket-" + mesh + "-" + closed + "-corner-" + corner + ".csv"), rows); }
                foreach (var wall in walls) Object.Destroy(wall.gameObject);
            }
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator DistantCruisingPersonReturnsToTheirDistrict()
        {
            var person = session.LivingTrafficCoordinator.Agents.First(a => a.Role == LivingTrafficRole.Person);
            var home = person.CollectibleBody.SpawnPosition;
            var direction = new Vector3(-home.x, 0f, -home.z).normalized;
            Isolate(person.CollectibleBody, home + direction * 18f);
            var minimum = 18f;
            for (var i = 0; i < 1250; i++)
            {
                yield return Fixed;
                var delta = person.Body.position - home;
                delta.y = 0f;
                minimum = Mathf.Min(minimum, delta.magnitude);
            }
            Assert.That(minimum, Is.LessThan(10f), "Cruise kept taking a resident away from their district.");
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator ASeparatingCornerTurnRemainsAvailable()
        {
            var person = session.LivingTrafficCoordinator.Agents.First(a => a.StableInstanceId == "dx-person-97");
            Isolate(person.CollectibleBody, new Vector3(0f, .12f, 0f));
            person.Body.rotation = Quaternion.Euler(0f, -14.88f, 0f);
            person.transform.rotation = person.Body.rotation;
            var barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
            barrier.name = "Corner-turn regression obstacle";
            barrier.transform.position = new Vector3(1.71388f, 1.12f, .34282f);
            barrier.transform.localScale = new Vector3(2.2618f, 2f, .7659f);
            barrier.layer = person.gameObject.layer;
            Physics.SyncTransforms();
            try
            {
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var boundary = typeof(PolarityArenaSession).GetField("boundary", flags).GetValue(session);
                var method = typeof(LivingTrafficCoordinator).GetMethod("CertifyPersonYaw", flags);
                var result = (bool)method.Invoke(session.LivingTrafficCoordinator,
                    new object[] { person, 15f, boundary, null, Vector3.zero, 0, Vector3.zero, 0f });
                Assert.That(result, Is.True, "A full-hull corner-separating turn was falsely blocked.");
                result = (bool)method.Invoke(session.LivingTrafficCoordinator,
                    new object[] { person, -15f, boundary, null, Vector3.zero, 0, Vector3.zero, 0f });
                Assert.That(result, Is.False, "The opposite turn rotates the same full hull into the obstacle.");
            }
            finally { Object.Destroy(barrier); }
            yield return null;
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator ASeparateNeighborPivotLeavesARealExitAvailable()
        {
            var person = session.LivingTrafficCoordinator.Agents.First(a => a.StableInstanceId == "dx-person-100");
            var peer = session.LivingTrafficCoordinator.Agents.First(a => a.StableInstanceId == "dx-person-99");
            Isolate(person.CollectibleBody, new Vector3(0f, .12f, 0f));
            peer.gameObject.SetActive(true);
            // Clear any turn retained during the one startup physics tick.
            var reset = typeof(LivingTrafficAgent).GetMethod("ResetMotionState", BindingFlags.Instance | BindingFlags.NonPublic);
            reset.Invoke(person, null);
            reset.Invoke(peer, null);
            person.transform.rotation = person.Body.rotation = Quaternion.Euler(0f, 91.925f, 0f);
            peer.transform.position = peer.Body.position = new Vector3(1.12161f, .12f, -1.10152f);
            peer.transform.rotation = peer.Body.rotation = Quaternion.Euler(0f, -16.083f, 0f);
            peer.Body.linearVelocity = Vector3.zero;
            peer.Body.angularVelocity = Vector3.up * (-5f * Mathf.Deg2Rad);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var context = typeof(LivingTrafficAgent).GetMethod("SetPersonCourseTurnContext", flags);
            var decision = typeof(LivingTrafficAgent).GetMethod("SetMotorDecision", flags);
            context.Invoke(peer, new object[] { true, true });
            decision.Invoke(peer, new object[] { Quaternion.Euler(0f, -21.7f, 0f) * Vector3.forward, 0f, .1f });
            Physics.SyncTransforms();
            var boundary = typeof(PolarityArenaSession).GetField("boundary", flags).GetValue(session);
            var clear = typeof(LivingTrafficCoordinator).GetMethod("PersonRetreatIsClear", flags);
            var heading = new Vector3(.974f, 0f, .226f).normalized;
            Assert.That((bool)clear.Invoke(session.LivingTrafficCoordinator,
                new object[] { person, heading, .6f, boundary, Vector3.zero, 0f }), Is.True,
                "A separate small neighbor pivot reserved an unrelated full-turn square.");
            decision.Invoke(peer, new object[] { Vector3.left, 0f, .1f });
            Assert.That((bool)clear.Invoke(session.LivingTrafficCoordinator,
                new object[] { person, heading, .6f, boundary, Vector3.zero, 0f }), Is.False,
                "A genuinely crossing neighbor pivot must keep its physical reservation.");
            yield return null;
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator ProductionResidentsEscapePocketsAndKeepCruising()
        {
            var people = session.LivingTrafficCoordinator.Agents.Where(a => a.Role == LivingTrafficRole.Person).ToArray();
            Assert.That(people.Length, Is.EqualTo(30));
            Assert.That(people.Count(a => a.StableInstanceId.StartsWith("st-person-")), Is.EqualTo(12));
            var origins = people.Select(a => a.Body.position).ToArray();
            var maximum = new float[people.Length];
            var forwardTravel = new float[people.Length];
            var segment = new float[people.Length];
            var longestSegment = new float[people.Length];
            var windowMin = new Vector2[people.Length, 3];
            var windowMax = new Vector2[people.Length, 3];
            var windowWalking = new int[people.Length, 4];
            var windowRecoveryTravel = new float[people.Length, 3];
            var recovery = typeof(LivingTrafficAgent).GetField("personRetreating", BindingFlags.Instance | BindingFlags.NonPublic);
            var previous = (Vector3[])origins.Clone();
            var rows = new System.Collections.Generic.List<string> { "time,id,x,z,speed,forwardSpeed,gaitWeight,recovery,path,y,yawRate,upDot,state,eligible,reaction,standingBlocked" };
            var windowRows = new System.Collections.Generic.List<string> { "id,from,to,range,ordinaryFrames,recoveryTravel,followingOrdinaryFrames,recoveryException,passed" };
            var output = Environment.GetEnvironmentVariable("PB_HOLE_TEST_EVIDENCE");
            try
            {
                // Score 0–60 s, then observe 60–80 s only to verify a bounded
                // return to ordinary walking after the final recovery window.
                for (var frame = 0; frame < 4800; frame++)
                {
                    yield return Fixed;
                    for (var i = 0; i < people.Length; i++)
                    {
                        var person = people[i];
                        var window = frame / 1200;
                        var position = new Vector2(person.Body.position.x, person.Body.position.z);
                        if (window < 3)
                        {
                            if (frame % 1200 == 0) windowMin[i, window] = windowMax[i, window] = position;
                            windowMin[i, window] = Vector2.Min(windowMin[i, window], position);
                            windowMax[i, window] = Vector2.Max(windowMax[i, window], position);
                        }
                        var delta = person.Body.position - origins[i]; delta.y = 0f;
                        if (window < 3) maximum[i] = Mathf.Max(maximum[i], delta.magnitude);
                        var facing = person.MotionRig.WorldPlanarForward(person.Body.rotation);
                        var speed = Vector3.Dot(person.Body.linearVelocity, facing);
                        var recovering = (bool)recovery.GetValue(person);
                        if (window < 3 && (recovering || person.PersonReaction?.IsActive == true))
                            windowRecoveryTravel[i, window] += Vector2.Distance(position, new Vector2(previous[i].x, previous[i].z));
                        if (!recovering && person.PersonReaction?.IsActive != true && speed > .5f && person.MotionRig.LibraryGaitWeight > .05f)
                        {
                            var travel = Mathf.Max(0f, Vector3.Dot(person.Body.position - previous[i], facing));
                            windowWalking[i, window]++;
                            if (window < 3)
                            {
                                forwardTravel[i] += travel;
                                if (maximum[i] > 3f) segment[i] += travel;
                                longestSegment[i] = Mathf.Max(longestSegment[i], segment[i]);
                            }
                        }
                        else segment[i] = 0f;
                        previous[i] = person.Body.position;
                        if (frame % 15 == 0) rows.Add($"{frame * Time.fixedDeltaTime},{person.StableInstanceId},{person.Body.position.x},{person.Body.position.z},{person.Body.linearVelocity.magnitude},{speed},{person.MotionRig.LibraryGaitWeight},{recovering},{DescribePath(person)},{person.Body.position.y},{person.Body.angularVelocity.y},{Vector3.Dot(person.Body.rotation * Vector3.up, Vector3.up)},{person.CollectibleBody.State},{person.IsMotorEligible},{person.PersonReaction?.State},{person.PersonReaction?.StandingBlocked}");
                    }
                }
                var failures = new System.Collections.Generic.List<string>();
                for (var i = 0; i < people.Length; i++)
                {
                    for (var window = 0; window < 3; window++)
                    {
                        var range = (windowMax[i, window] - windowMin[i, window]).magnitude;
                        var recoveryException = windowWalking[i, window] == 0 && windowRecoveryTravel[i, window] >= .10f && windowWalking[i, window + 1] > 0;
                        var passed = range >= .35f && (windowWalking[i, window] > 0 || recoveryException);
                        windowRows.Add($"{people[i].StableInstanceId},{window * 20},{(window + 1) * 20},{range},{windowWalking[i, window]},{windowRecoveryTravel[i, window]},{windowWalking[i, window + 1]},{recoveryException},{passed}");
                        if (!passed)
                            failures.Add(people[i].StableInstanceId + " stalled in " + window * 20 + ".." + (window + 1) * 20 + "s: range=" + range + "; walkingFrames=" + windowWalking[i, window] + "; recoveryTravel=" + windowRecoveryTravel[i, window] + "; followingWalkingFrames=" + windowWalking[i, window + 1]);
                    }
                    if (maximum[i] <= 3f) failures.Add(people[i].StableInstanceId + " sustained displacement: " + maximum[i]);
                    if (forwardTravel[i] <= 6f) failures.Add(people[i].StableInstanceId + " ordinary forward travel: " + forwardTravel[i]);
                    if (longestSegment[i] <= 1.5f) failures.Add(people[i].StableInstanceId + " longest forward segment after escape: " + longestSegment[i]);
                }
                Assert.That(failures, Is.Empty, string.Join("; ", failures));
            }
            finally
            {
                if (!string.IsNullOrEmpty(output)) { Directory.CreateDirectory(output); File.WriteAllLines(Path.Combine(output, "production-residents.csv"), rows); File.WriteAllLines(Path.Combine(output, "production-windows.csv"), windowRows); }
            }
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator StadiumFamiliesAndEveryAddedPersonCaptureAndReset()
        {
            var props = session.CollectibleBodies.Where(b => b.StableInstanceId.StartsWith("st-prop-"))
                .GroupBy(b => b.Collectible.definition.stableId).Select(g => g.First()).ToArray();
            var people = session.CollectibleBodies.Where(b => b.StableInstanceId.StartsWith("st-person-" )).ToArray();
            Assert.That(props.Length, Is.EqualTo(8));
            Assert.That(people.Length, Is.EqualTo(12));
            var rows = new System.Collections.Generic.List<string> { "id,family,band,states,descent,fallingFrames,scoreEvents,resetCollisions,resetGrounded" };
            var output = Environment.GetEnvironmentVariable("PB_HOLE_TEST_EVIDENCE");
            try
            {
                foreach (var target in props.Concat(people))
                foreach (var full in new[] { false, true })
                {
                    session.RestartSession();
                    session.SetMoveIntentOverride(Vector2.zero);
                    session.SetAperturePositionForValidation(new Vector2(25, 25));
                    foreach (var other in session.CollectibleBodies) if (other != target) other.gameObject.SetActive(false);
                    // The former .55 authored-diameter band can exceed a person's
                    // complete visible footprint. Use an unmistakably small hole
                    // for rejection; keep the generous positive fixture unchanged.
                    var visibleSize = target.VisibleWorldBounds.size;
                    var opening = full ? target.RequiredCaptureDiameter * 1.3f :
                        Mathf.Min(visibleSize.x, visibleSize.z) * .35f;
                    session.SetApertureDiameterForValidation(opening * GrowthCurve.BaseDiameter / (ApertureVisualContract.OuterRadius * 2f));
                    var initialY = target.WorldBounds.min.y;
                    var minY = initialY;
                    var scoreCount = 0;
                    var fallingFrames = 0;
                    var states = new System.Collections.Generic.List<CaptureLifecycleState> { target.State };
                    var colliders = target.GetComponentsInChildren<Collider>(true);
                    var flags = colliders.Select(c => c.enabled).ToArray();
                    void Score(RuntimeCollectibleBody body, int value) { if (body == target) scoreCount++; }
                    session.ScoreCommitted += Score;
                    try
                    {
                        for (var frame = 0; frame < (full ? 420 : 90); frame++)
                        {
                            var centre = target.WorldBounds.center;
                            session.SetAperturePositionForValidation(new Vector2(centre.x, centre.z));
                            yield return Fixed;
                            if (states[states.Count - 1] != target.State) states.Add(target.State);
                            Assert.That(session.BoostActive, Is.False, target.StableInstanceId);
                            if (target.State == CaptureLifecycleState.Falling) fallingFrames++;
                            if (target.State == CaptureLifecycleState.Pooled) break;
                            minY = Mathf.Min(minY, target.WorldBounds.min.y);
                            if (target.State == CaptureLifecycleState.CaptureCommitted)
                                Assert.That(target.WorldBounds.max.y, Is.LessThan(.1f), target.StableInstanceId + " committed above ground");
                        }
                        if (full)
                        {
                            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), target.StableInstanceId);
                            Assert.That(scoreCount, Is.EqualTo(1), target.StableInstanceId);
                            Assert.That(fallingFrames, Is.GreaterThanOrEqualTo(3), target.StableInstanceId);
                            Assert.That(initialY - minY, Is.GreaterThan(.3f), target.StableInstanceId);
                        }
                        else
                        {
                            Assert.That(target.ScoreCommitted, Is.False, target.StableInstanceId);
                            Assert.That(scoreCount, Is.Zero, target.StableInstanceId);
                            Assert.That(target.WorldBounds.max.y, Is.GreaterThan(.1f), target.StableInstanceId);
                        }
                        session.SetAperturePositionForValidation(new Vector2(25, 25));
                        target.ResetToSpawn(Time.fixedTime);
                        Assert.That(target.Body.detectCollisions, Is.True, target.StableInstanceId);
                        Assert.That(colliders.Select(c => c.enabled), Is.EqualTo(flags), target.StableInstanceId);
                        Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded), target.StableInstanceId);
                        Assert.That(target.ScoreCommitted, Is.False, target.StableInstanceId);
                        var person = target.GetComponent<LivingTrafficAgent>();
                        if (person != null) Assert.That(person.IsMotorEligible, Is.True, target.StableInstanceId);
                        rows.Add($"{target.StableInstanceId},{target.Collectible.definition.stableId},{(full ? "full" : "small")},{string.Join(">", states)},{initialY - minY},{fallingFrames},{scoreCount},{target.Body.detectCollisions},{target.State == CaptureLifecycleState.Grounded}");
                    }
                    finally { session.ScoreCommitted -= Score; }
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(output)) { Directory.CreateDirectory(output); File.WriteAllLines(Path.Combine(output, "stadium-capture-reset.csv"), rows); }
            }
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator StadiumFieldPreservesCavityAndPhysicalDrop()
        {
            var field = GameObject.Find("ST_Field");
            Assert.That(field, Is.Not.Null);
            Assert.That(field.GetComponent<Collider>(), Is.Null, "Stadium turf must not create a second support layer.");
            var target = session.CollectibleBodies.First(b => b.StableInstanceId == "st-prop-16");
            var point = new Vector2(-49f, -49f);
            session.SetAperturePositionForValidation(point);
            for (var frame = 0; frame < 30; frame++) yield return Fixed;
            SaveGameCameraEvidence("stadium-field-empty-editor");
            session.SetAperturePositionForValidation(new Vector2(25f, 25f));
            // Explicitly controlled goal-on-turf fixture; saved-position coverage is separate above.
            Isolate(target, new Vector3(point.x, 1f, point.y));
            for (var frame = 0; frame < 60; frame++) yield return Fixed;
            session.SetApertureDiameterForValidation(target.RequiredCaptureDiameter * 1.5f);
            session.SetAperturePositionForValidation(point);
            var submerged = false;
            for (var frame = 0; frame < 300 && target.State != CaptureLifecycleState.Pooled; frame++)
            {
                yield return Fixed;
                if (!submerged && target.WorldBounds.min.y < -.3f && target.WorldBounds.max.y > .15f)
                {
                    submerged = true;
                    SaveGameCameraEvidence("stadium-field-half-fallen-editor");
                }
            }
            Assert.That(submerged, Is.True);
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled));
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator DownPersonMovesOutFromBesideWallAndGetsUp() { yield return DownRecovery(false); }

        [UnityTest, Timeout(60000)]
        public IEnumerator DownPersonWaitsForAnExitThenGetsUp() { yield return DownRecovery(true); }

        [UnityTest, Timeout(60000)]
        public IEnumerator PausingDownClearanceRevokesTheOldTarget() { yield return DownRecovery(false, true); }

        [UnityTest]
        public IEnumerator DownPersonReservesRoomForPhysicalGetUpBesideACorner() { yield return DownRecovery(false, false, true); }

        [UnityTest]
        public IEnumerator DownPersonFindsTheObliqueExitBetweenTwoSolids() { yield return DownRecovery(false, false, false, true); }

        private IEnumerator DownRecovery(bool closed, bool pause = false, bool corner = false, bool oblique = false)
        {
            var person = session.LivingTrafficCoordinator.Agents.First(a => a.StableInstanceId == (oblique ? "st-person-11" : "st-person-05"));
            Isolate(person.CollectibleBody, new Vector3(0f, .12f, 0f));
            typeof(LivingTrafficAgent).GetMethod("ResetMotionState", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(person, null);
            person.Body.rotation = person.transform.rotation = oblique ? new Quaternion(0f, .63694f, 0f, .77091f).normalized : Quaternion.identity;
            Physics.SyncTransforms();
            Assert.That(person.PersonReaction.RequestImpact(oblique ? new Vector3(-.9641f, 0f, .26554f) : Vector3.forward, 3f, 1701, true), Is.True);
            for (var frame = 0; frame < 300 && person.PersonReaction.State != LivingTrafficPersonReactionState.Down; frame++) yield return Fixed;
            Assert.That(person.PersonReaction.State, Is.EqualTo(LivingTrafficPersonReactionState.Down), "Controlled reaction must first land physically.");
            var box = (BoxCollider)typeof(LivingTrafficAgent).GetProperty("FootprintCollider", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(person);
            var bounds = box.bounds;
            var walls = new System.Collections.Generic.List<GameObject>();
            GameObject Wall(Vector3 centre, Vector3 size)
            {
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "HPR down-clearance wall";
                wall.transform.position = centre;
                wall.transform.localScale = size;
                walls.Add(wall);
                return wall;
            }
            if (oblique)
            {
                // Relative solid geometry from the observed person-11 pinch:
                // a stand behind the body and an angled parked vehicle ahead.
                var anchor = person.Body.position;
                Wall(new Vector3(anchor.x - 3.277008f, 1.892706f, anchor.z + 4.36309f), new Vector3(10.7155f, 3.545413f, 7.174713f));
                var vehicle = Wall(new Vector3(anchor.x + 1.852183f, 1.032787f, anchor.z - 2.11602f), new Vector3(2.488306f, 1.825573f, 4.599997f));
                vehicle.transform.rotation = new Quaternion(0f, .605994f, 0f, -.7954692f).normalized;
            }
            else Wall(new Vector3(bounds.min.x - .135f, 1.5f, bounds.center.z), new Vector3(.2f, 3f, bounds.size.z + 2f));
            if (corner)
                Wall(new Vector3(bounds.center.x, 1.5f, bounds.min.z - .135f), new Vector3(bounds.size.x + 2f, 3f, .2f));
            GameObject exit = null;
            if (closed)
            {
                exit = Wall(new Vector3(bounds.max.x + .135f, 1.5f, bounds.center.z), new Vector3(.2f, 3f, bounds.size.z + 2f));
                Wall(new Vector3(bounds.center.x, 1.5f, bounds.min.z - .135f), new Vector3(bounds.size.x + .47f, 3f, .2f));
                Wall(new Vector3(bounds.center.x, 1.5f, bounds.max.z + .135f), new Vector3(bounds.size.x + .47f, 3f, .2f));
            }
            Physics.SyncTransforms();
            var origin = person.Body.position;
            var oldPosition = origin;
            var rows = new System.Collections.Generic.List<string> { "time,x,y,z,state,blocked,collisions,step,penetration,forwardSpeed,gait,planarSpeed,driveTravel,drive" };
            var output = Environment.GetEnvironmentVariable("PB_HOLE_TEST_EVIDENCE");
            var gotUp = false;
            var ordinaryTravel = 0f;
            var cleared = false;
            var paused = false;
            var oldCentre = person.Body.worldCenterOfMass;
            var wasDriving = false;
            var driveTravel = 0f;
            try
            {
                for (var frame = 0; frame < 1200; frame++)
                {
                    var reactionFlags = BindingFlags.Instance | BindingFlags.NonPublic;
                    var activeField = typeof(LivingTrafficPersonReaction).GetField("downClearanceActive", reactionFlags);
                    var targetField = typeof(LivingTrafficPersonReaction).GetField("downClearanceTarget", reactionFlags);
                    if (pause && !paused && (bool)activeField.GetValue(person.PersonReaction) && person.Body.linearVelocity.magnitude > .08f)
                    {
                        session.Pause();
                        paused = true;
                        Assert.That((bool)activeField.GetValue(person.PersonReaction), Is.False);
                        Assert.That((Vector3)targetField.GetValue(person.PersonReaction), Is.EqualTo(Vector3.zero));
                        var heldPosition = person.Body.position;
                        var heldRotation = person.Body.rotation;
                        var heldPhase = person.PersonReaction.Phase;
                        for (var held = 0; held < 10; held++) yield return null;
                        Assert.That(person.Body.position, Is.EqualTo(heldPosition));
                        Assert.That(person.Body.rotation, Is.EqualTo(heldRotation));
                        Assert.That(person.PersonReaction.Phase, Is.EqualTo(heldPhase));
                        session.Resume();
                    }
                    if (closed && frame == 180) { Object.Destroy(exit); yield return Fixed; Physics.SyncTransforms(); }
                    yield return Fixed;
                    var position = person.Body.position;
                    var centre = person.Body.worldCenterOfMass;
                    if (wasDriving) driveTravel += Vector2.Distance(new Vector2(centre.x, centre.z), new Vector2(oldCentre.x, oldCentre.z));
                    var driving = (bool)activeField.GetValue(person.PersonReaction);
                    var planarSpeed = new Vector2(person.Body.linearVelocity.x, person.Body.linearVelocity.z).magnitude;
                    if (driving) Assert.That(planarSpeed, Is.LessThanOrEqualTo(.45f), "Down clearance exceeded its physical speed limit.");
                    Assert.That(driveTravel, Is.LessThanOrEqualTo(1.5f), "Repeated Down clearance attempts exceeded their total physical path limit.");
                    oldCentre = centre;
                    wasDriving = driving;
                    var step = Vector3.Distance(position, oldPosition);
                    var depth = 0f;
                    foreach (var wall in walls)
                    {
                        if (wall == null) continue;
                        var obstacle = wall.GetComponent<Collider>();
                        if (Physics.ComputePenetration(box, box.transform.position, box.transform.rotation,
                            obstacle, obstacle.transform.position, obstacle.transform.rotation, out _, out var overlap)) depth = Mathf.Max(depth, overlap);
                    }
                    Assert.That(person.Body.detectCollisions && box.enabled, Is.True);
                    Assert.That(step, Is.LessThan(.065f), "Recovery must remain continuous physical movement.");
                    Assert.That(depth, Is.LessThan(.025f), "Recovery penetrated its enclosing wall.");
                    if (frame == 20) Assert.That(person.PersonReaction.StandingBlocked, Is.True, "Fixture must block the original get-up volume.");
                    if (closed && frame < 180)
                    {
                        Assert.That(person.PersonReaction.State, Is.EqualTo(LivingTrafficPersonReactionState.Down));
                        Assert.That(Vector2.Distance(new Vector2(origin.x, origin.z), new Vector2(position.x, position.z)), Is.LessThan(.08f));
                    }
                    if (oblique ? Vector2.Distance(new Vector2(position.x, position.z), new Vector2(origin.x, origin.z)) > .15f : position.x > origin.x + .15f) cleared = true;
                    if (person.PersonReaction.State == LivingTrafficPersonReactionState.None) gotUp = true;
                    var forwardSpeed = Vector3.Dot(person.Body.linearVelocity, person.MotionRig.WorldPlanarForward(person.Body.rotation));
                    if (gotUp && forwardSpeed > .5f && person.MotionRig.LibraryGaitWeight > .05f)
                        ordinaryTravel += Mathf.Max(0f, Vector3.Dot(position - oldPosition, person.MotionRig.WorldPlanarForward(person.Body.rotation)));
                    rows.Add($"{frame * Time.fixedDeltaTime},{position.x},{position.y},{position.z},{person.PersonReaction.State},{person.PersonReaction.StandingBlocked},{person.Body.detectCollisions},{step},{depth},{forwardSpeed},{person.MotionRig.LibraryGaitWeight},{planarSpeed},{driveTravel},{driving}");
                    oldPosition = position;
                    if (gotUp && ordinaryTravel > 1f) break;
                }
                Assert.That(cleared && gotUp, Is.True, "A Down person with an open side never made room to stand.");
                if (pause) Assert.That(paused, Is.True, "Pause must interrupt actual clearance movement.");
                Assert.That(ordinaryTravel, Is.GreaterThan(1f), "Get-up must hand back to ordinary visible locomotion.");
            }
            finally
            {
                session.Resume();
                foreach (var wall in walls) if (wall != null) Object.Destroy(wall);
                if (!string.IsNullOrEmpty(output)) { Directory.CreateDirectory(output); File.WriteAllLines(Path.Combine(output, "down-recovery-" + closed + (pause ? "-pause" : "") + (corner ? "-corner" : "") + (oblique ? "-oblique" : "") + ".csv"), rows); }
            }
        }

        private string DescribePath(LivingTrafficAgent person)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var states = (Array)typeof(LivingTrafficCoordinator).GetField("personRetreats", flags).GetValue(session.LivingTrafficCoordinator);
            var state = states.GetValue(person.CoordinatorOrder);
            var type = state.GetType();
            var path = (Vector3[])type.GetField("Waypoints").GetValue(state);
            var index = (int)type.GetField("NextWaypoint").GetValue(state);
            var active = type.GetField("Active").GetValue(state);
            var goal = path == null ? Vector3.zero : path[Mathf.Min(index, path.Length - 1)];
            var coordinator = session.LivingTrafficCoordinator;
            var order = person.CoordinatorOrder;
            var progressAt = ((float[])typeof(LivingTrafficCoordinator).GetField("personProgressAt", flags).GetValue(coordinator))[order];
            var course = ((bool[])typeof(LivingTrafficCoordinator).GetField("personCourseActive", flags).GetValue(coordinator))[order];
            var command = (Vector3)typeof(LivingTrafficAgent).GetField("targetPlanarVelocity", flags).GetValue(person);
            var blocked = typeof(LivingTrafficAgent).GetField("obstacleBlocked", flags).GetValue(person);
            var cooldown = type.GetField("CooldownUntil").GetValue(state);
            return $"{active}|{index}/{path?.Length ?? 0}|{goal.x:F3}:{goal.z:F3}|cd={cooldown}|stagnant={Time.fixedTime - progressAt:F3}|course={course}|cmd={command.magnitude:F3}|blocked={blocked}";
        }

        private void SaveGameCameraEvidence(string name)
        {
            var output = Environment.GetEnvironmentVariable("PB_HOLE_TEST_EVIDENCE");
            if (string.IsNullOrEmpty(output)) return;
            Directory.CreateDirectory(output);
            var follow = Object.FindFirstObjectByType<ArenaFollowCamera>();
            var camera = follow.GameplayCamera;
            foreach (var size in new[] { new Vector2Int(1440, 900), new Vector2Int(1024, 1366), new Vector2Int(390, 844) })
            {
                var old = camera.targetTexture;
                var active = RenderTexture.active;
                var aspect = camera.aspect;
                var rt = RenderTexture.GetTemporary(size.x, size.y, 24);
                var pixels = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
                try
                {
                    follow.ApplyResponsiveFraming(size.x, size.y, true);
                    camera.targetTexture = rt;
                    camera.aspect = (float)size.x / size.y;
                    camera.Render();
                    RenderTexture.active = rt;
                    pixels.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(output, name + "-" + size.x + "x" + size.y + ".png"), pixels.EncodeToPNG());
                }
                finally
                {
                    camera.targetTexture = old;
                    camera.aspect = aspect;
                    RenderTexture.active = active;
                    Object.Destroy(pixels);
                    RenderTexture.ReleaseTemporary(rt);
                }
            }
            follow.ApplyResponsiveFraming(Screen.width, Screen.height, true);
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator CavityGameCameraEvidence()
        {
            session.SetAperturePositionForValidation(new Vector2(0, 2));
            for (var i = 0; i < 30; i++) yield return Fixed;
            var root = Environment.GetEnvironmentVariable("PB_HOLE_TEST_EVIDENCE");
            if (!string.IsNullOrEmpty(root)) Directory.CreateDirectory(root);
            var p = session.AperturePosition;
            if (!string.IsNullOrEmpty(root)) File.WriteAllLines(Path.Combine(root, "renderers-at-hole.txt"), Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                .Where(r => r.bounds.min.x <= p.x && r.bounds.max.x >= p.x && r.bounds.min.z <= p.z && r.bounds.max.z >= p.z)
                .Select(r => r.name + " bounds=" + r.bounds + " materials=" + string.Join(",", r.sharedMaterials.Select(m => m.name + ":" + m.shader.name))));
            var camera = Object.FindFirstObjectByType<ArenaFollowCamera>().GameplayCamera;
            foreach (var size in new[] { new Vector2Int(1440, 900), new Vector2Int(1024, 1366), new Vector2Int(390, 844) })
            {
                Object.FindFirstObjectByType<ArenaFollowCamera>().ApplyResponsiveFraming(size.x, size.y, true);
                var rt = RenderTexture.GetTemporary(size.x, size.y, 24);
                var old = camera.targetTexture;
                var active = RenderTexture.active;
                var aspect = camera.aspect;
                camera.targetTexture = rt;
                camera.aspect = (float)size.x / size.y;
                camera.Render();
                RenderTexture.active = rt;
                var pixels = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                pixels.Apply();
                if (!string.IsNullOrEmpty(root)) File.WriteAllBytes(Path.Combine(root, "empty-editor-" + size.x + "x" + size.y + ".png"), pixels.EncodeToPNG());
                var bottomPixel = camera.WorldToViewportPoint(new Vector3(p.x, .12f, p.z));
                var bottomColor = pixels.GetPixel(Mathf.RoundToInt(bottomPixel.x * size.x), Mathf.RoundToInt(bottomPixel.y * size.y));
                Assert.That(Mathf.Max(bottomColor.r, bottomColor.g, bottomColor.b), Is.LessThan(.2f), "An unmasked ground layer covers the black cavity bottom.");
                var towardCamera = camera.transform.position - p;
                towardCamera.y = 0f;
                var wallPoint = p - towardCamera.normalized * .55f + Vector3.down * .1f;
                var wallPixel = camera.WorldToViewportPoint(wallPoint);
                var wallColor = pixels.GetPixel(Mathf.RoundToInt(wallPixel.x * size.x), Mathf.RoundToInt(wallPixel.y * size.y));
                if (!string.IsNullOrEmpty(root)) File.AppendAllText(Path.Combine(root, "pixel-samples.txt"), $"{size}: centre={bottomPixel} color={bottomColor}; wall={wallPixel} color={wallColor}\n");
                Assert.That(Mathf.Max(wallColor.r, wallColor.g, wallColor.b), Is.InRange(.04f, .4f), "The recessed wall must remain visible against the dark bottom.");
                Object.Destroy(pixels);
                camera.targetTexture = old;
                camera.aspect = aspect;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(rt);
            }
            var target = Crate();
            session.SetAperturePositionForValidation(new Vector2(25f, 25f));
            Isolate(target, new Vector3(0f, 1f, 2f));
            for (var frame = 0; frame < 60; frame++) yield return Fixed;
            session.SetAperturePositionForValidation(new Vector2(0f, 2f));
            var halfFallen = false;
            for (var frame = 0; frame < 120 && target.State != CaptureLifecycleState.Pooled; frame++)
            {
                yield return Fixed;
                if (target.WorldBounds.min.y < -.3f && target.WorldBounds.max.y > .15f)
                {
                    halfFallen = true;
                    SaveGameCameraEvidence("half-fallen-crate-editor");
                    break;
                }
            }
            Assert.That(halfFallen, Is.True, "The full rendered crate skipped its partially submerged state.");
        }
    }
}
