using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
#if UNITY_EDITOR
using Unity.Collections;
using UnityEditor;
#endif

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class AbsorptionGeometryPlayModeTests
    {
        private PlayerProfile profileBefore;
        private bool previousExplicitMapSelection;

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
        private bool background;
        private static readonly WaitForFixedUpdate Fixed = new();
        private string Evidence => Environment.GetEnvironmentVariable("PB_HOLE_TEST_EVIDENCE");

        [UnitySetUp]
        public IEnumerator StartCity()
        {
            PrepareCompletedTutorial();
            background = Application.runInBackground;
            Application.runInBackground = true;
            yield return SceneManager.LoadSceneAsync("Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity");
            yield return null;
            session = Object.FindFirstObjectByType<PolarityArenaSession>();
            Assert.That(session, Is.Not.Null);
            // This fixture explicitly targets the loaded legacy city. Fresh Start
            // now defaults to Grand Districts and would destroy this session.
            var mapSelection = typeof(PolarityBrawl.Runtime.CityMaps.CityMapCatalogController)
                .GetField("explicitMapSelection", BindingFlags.Static | BindingFlags.NonPublic);
            previousExplicitMapSelection = (bool)mapSelection.GetValue(null);
            mapSelection.SetValue(null, true);
            FrontendFlowController.Active.SetSelectedMode(FrontendMatchMode.Solo);
            FrontendFlowController.Active.BeginStartRequest();
            for (var i = 0; i < 300 && FrontendFlowController.Active.Route != FrontendRoute.Match; i++) yield return null;
            Assert.That(FrontendFlowController.Active.Route, Is.EqualTo(FrontendRoute.Match));
            foreach (var platform in Object.FindObjectsByType<PlatformRuntimeController>(FindObjectsSortMode.None))
                typeof(PlatformRuntimeController).GetMethod("OnApplicationFocus", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(platform, new object[] { true });
            session.RestartSession();
            session.SetMoveIntentOverride(Vector2.zero);
            session.SetAperturePositionForValidation(new Vector2(25, 25));
            if (!string.IsNullOrEmpty(Evidence)) Directory.CreateDirectory(Evidence);
            yield return Fixed;
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            RestoreTutorialPreference();
            typeof(PolarityBrawl.Runtime.CityMaps.CityMapCatalogController)
                .GetField("explicitMapSelection", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, previousExplicitMapSelection);
            session?.ClearMoveIntentOverride();
            Application.runInBackground = background;
            yield return null;
        }

        private static Bounds VisibleBounds(RuntimeCollectibleBody body)
        {
            var points = VisiblePoints(body);
            Assert.That(points.Count, Is.GreaterThan(0), body.StableInstanceId);
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var point in points) bounds.Encapsulate(point);
            return bounds;
        }

        private static List<Vector3> VisiblePoints(RuntimeCollectibleBody body)
        {
            var result = new List<Vector3>();
            foreach (var filter in body.GetComponentsInChildren<MeshFilter>())
            {
                var renderer = filter.GetComponent<Renderer>();
                if (renderer == null || !renderer.enabled || filter.sharedMesh == null) continue;
                var mesh = filter.sharedMesh;
#if UNITY_EDITOR
                using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh);
                using var vertices = new NativeArray<Vector3>(snapshot[0].vertexCount, Allocator.Temp);
                snapshot[0].GetVertices(vertices);
                result.AddRange(vertices.ToArray().Select(filter.transform.TransformPoint));
#else
                result.AddRange(mesh.vertices.Select(filter.transform.TransformPoint));
#endif
            }
            foreach (var skin in body.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!skin.enabled || skin.sharedMesh == null) continue;
                var baked = new Mesh();
                // Unity 6.3 compensates renderer scale only with useScale=true;
                // TransformPoint below then applies that scale exactly once.
                skin.BakeMesh(baked, true);
                result.AddRange(baked.vertices.Select(skin.transform.TransformPoint));
                Object.Destroy(baked);
            }
            return result;
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator AuthoredVisualAndColliderEnvelopeAudit()
        {
            var rows = new List<string> { "id,name,definition,visualX,visualY,visualZ,colliderX,colliderY,colliderZ,required,override,normalizedX,normalizedY,normalizedZ,constraints,colliders" };
            foreach (var body in session.CollectibleBodies.Where(b => b.gameObject.activeInHierarchy))
            {
                var points = VisiblePoints(body);
                var visualBounds = VisibleBounds(body);
                var visible = visualBounds.size;
                var radius = points.Max(p => new Vector2(p.x - visualBounds.center.x, p.z - visualBounds.center.z).magnitude);
                Assert.That(body.IsFullyInsideAperture(visualBounds.center, radius + .001f), Is.True, body.StableInstanceId);
                Assert.That(body.IsFullyInsideAperture(visualBounds.center, radius - .001f), Is.False, body.StableInstanceId);
                Assert.That(Vector3.Distance(body.VisibleWorldBounds.size, visible), Is.LessThan(.005f), body.StableInstanceId);
                var physics = body.WorldBounds.size;
                var normalized = body.Collectible.definition.normalizedDimensions;
                rows.Add($"{body.StableInstanceId},{body.name},{body.Collectible.definition.stableId},{visible.x},{visible.y},{visible.z},{physics.x},{physics.y},{physics.z},{body.RequiredCaptureDiameter},{body.RequiredCaptureDiameterOverride},{normalized.x},{normalized.y},{normalized.z},{body.Body.constraints.ToString().Replace(',', '|')},{body.GetComponentsInChildren<Collider>().Length}");
            }
            if (!string.IsNullOrEmpty(Evidence)) File.WriteAllLines(Path.Combine(Evidence, "geometry-audit.csv"), rows);
            Assert.That(rows.Count, Is.GreaterThan(100));
            yield return null;
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator HouseAndPlaneDescendFullyBeforeScoringAndPooling()
        {
            foreach (var family in new[] { "house", "plane" })
            {
                session.RestartSession();
                session.SetMoveIntentOverride(Vector2.zero);
                session.SetAperturePositionForValidation(new Vector2(25, 25));
                var target = session.CollectibleBodies.First(b => b.name.ToLowerInvariant().Contains(family));
                foreach (var body in session.CollectibleBodies) if (body != target) body.gameObject.SetActive(false);
                target.Body.position = new Vector3(0, 2, 2);
                target.transform.position = target.Body.position;
                Physics.SyncTransforms();
                target.Body.position += Vector3.up * (.12f - target.WorldBounds.min.y);
                target.transform.position = target.Body.position;
                target.Body.linearVelocity = Vector3.zero;
                target.Body.angularVelocity = Vector3.zero;
                Physics.SyncTransforms();
                for (var i = 0; i < 60; i++) yield return Fixed;
                var bounds = VisibleBounds(target);
                var diameter = Mathf.Max(target.RequiredCaptureDiameter * 1.5f,
                    new Vector2(bounds.size.x, bounds.size.z).magnitude * 1.2f);
                session.SetApertureDiameterForValidation(diameter);
                session.SetAperturePositionForValidation(new Vector2(target.Body.position.x, target.Body.position.z));
                var events = 0;
                Action<RuntimeCollectibleBody, int> scored = (body, _) =>
                {
                    if (body != target) return;
                    events++;
                    Assert.That(VisibleBounds(body).max.y, Is.LessThanOrEqualTo(.10f));
                };
                session.ScoreCommitted += scored;
                var observedPartial = false;
                var observedCommitted = false;
                var rows = new List<string> { "frame,state,minY,maxY,visualMinY,visualMaxY" };
                for (var frame = 0; frame < 250 && target.gameObject.activeInHierarchy; frame++)
                {
                    yield return Fixed;
                    if (!target.gameObject.activeInHierarchy) break;
                    bounds = VisibleBounds(target);
                    if (bounds.min.y < -.6f && bounds.max.y > .12f)
                    {
                        observedPartial = true;
                        Assert.That(events, Is.Zero);
                    }
                    observedCommitted |= target.State == CaptureLifecycleState.CaptureCommitted;
                    rows.Add($"{frame},{target.State},{target.WorldBounds.min.y},{target.WorldBounds.max.y},{bounds.min.y},{bounds.max.y}");
                    if (frame % 3 == 0 && frame < 90) Capture($"{family}-{frame:000}");
                }
                session.ScoreCommitted -= scored;
                if (!string.IsNullOrEmpty(Evidence)) File.WriteAllLines(Path.Combine(Evidence, family + "-fall.csv"), rows);
                Assert.That(observedPartial, Is.True, family);
                Assert.That(observedCommitted, Is.True, family);
                Assert.That(events, Is.EqualTo(1), family);
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), family);
            }
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator CompatibleBenchTipsEndFirstAndIsConsumed()
        {
            var target = session.CollectibleBodies.First(b => b.StableInstanceId == "dapa-city-057-6458a4c9");
            foreach (var body in session.CollectibleBodies) if (body != target) body.gameObject.SetActive(false);
            target.Body.position = new Vector3(0, 1, 2);
            target.transform.position = target.Body.position;
            Physics.SyncTransforms();
            target.Body.position += Vector3.up * (.12f - target.WorldBounds.min.y);
            target.transform.position = target.Body.position;
            target.Body.linearVelocity = Vector3.zero;
            target.Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            for (var i = 0; i < 60; i++) yield return Fixed;
            var center = VisibleBounds(target).center;
            session.SetApertureDiameterForValidation(1.5f * session.SavedVisualDiameterForValidation / session.VisibleOpeningDiameter);
            session.SetAperturePositionForValidation(new Vector2(center.x, center.z + .4f));
            Assert.That(target.IsCaptureEligible(session.VisibleOpeningDiameter), Is.False);
            for (var frame = 0; frame < 60; frame++) yield return Fixed;
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(target.ScoreCommitted, Is.False, "An oversized bench must retain support.");

            // Full-skeleton admission supersedes the old 1.5 m opening. Measure
            // actual vertices; leave room for the same bench as it tips, while
            // deliberately retaining a partial overlap with the rim.
            var opening = 2.1f * VisiblePoints(target).Max(p => (p - center).magnitude);
            session.SetApertureDiameterForValidation(opening * session.SavedVisualDiameterForValidation / session.VisibleOpeningDiameter);
            var hole = new Vector3(center.x, 0f, center.z + opening * .25f);
            session.SetAperturePositionForValidation(new Vector2(hole.x, hole.z));
            Assert.That(target.IsCaptureEligible(session.VisibleOpeningDiameter), Is.True);
            Assert.That(target.IsFullyInsideAperture(hole, session.VisibleOpeningDiameter * .5f), Is.False);
            var tilted = false;
            var events = 0;
            session.ScoreCommitted += (body, _) => { if (body == target) events++; };
            var rows = new List<string> { "frame,state,minY,maxY,upY,comX,comY,comZ,velocityY" };
            for (var frame = 0; frame < 240 && target.gameObject.activeInHierarchy; frame++)
            {
                yield return Fixed;
                if (target.State != CaptureLifecycleState.Pooled && (target.Body.rotation * Vector3.up).y < .7f) tilted = true;
                var com = target.Body.worldCenterOfMass;
                rows.Add($"{frame},{target.State},{target.WorldBounds.min.y},{target.WorldBounds.max.y},{(target.Body.rotation * Vector3.up).y},{com.x},{com.y},{com.z},{target.Body.linearVelocity.y}");
                if (frame % 12 == 0) Capture($"bench-{frame:000}");
            }
            if (!string.IsNullOrEmpty(Evidence)) File.WriteAllLines(Path.Combine(Evidence, "bench-fall.csv"), rows);
            Assert.That(tilted, Is.True);
            Assert.That(events, Is.EqualTo(1));
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled));
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator WorkshopObservationReportsRealSectionForFullyInsideBody()
        {
            var target = session.CollectibleBodies.First(b => b.StableInstanceId == "dapa-city-057-6458a4c9");
            foreach (var body in session.CollectibleBodies) if (body != target) body.gameObject.SetActive(false);
            PlaceOnFloor(target, new Vector3(0, 1, 2));
            for (var i = 0; i < 60; i++) yield return Fixed;
            var center = VisibleBounds(target).center;
            // An opening comfortably larger than the whole silhouette: fully inside.
            var opening = 2f * VisiblePoints(target).Max(p => (p - center).magnitude);
            session.SetApertureDiameterForValidation(opening * session.SavedVisualDiameterForValidation / session.VisibleOpeningDiameter);
            session.SetAperturePositionForValidation(new Vector2(center.x, center.z));
            var surface = new List<PolarityArenaSession.WorkshopObservation>();
            var states = new List<CaptureLifecycleState>();
            session.WorkshopObservedBody = target;
            session.WorkshopObserved += OnObservation;
            for (var frame = 0; frame < 60 && surface.Count == 0; frame++) yield return Fixed;
            session.WorkshopObserved -= OnObservation;
            session.WorkshopObservedBody = null;
            void OnObservation(PolarityArenaSession.WorkshopObservation o)
            {
                if (o.Stage != "Surface") return;
                surface.Add(o);
                states.Add(target.State);
            }
            Assert.That(target.IsFullyInsideAperture(new Vector3(center.x, 0f, center.z),
                session.VisibleOpeningDiameter * .5f), Is.True);
            Assert.That(surface, Is.Not.Empty);
            // The first observation fires while the body is still settled on the
            // floor; capture may legitimately start tipping it afterwards, so
            // lifecycle assertions must bind to the observation moment.
            Assert.That(states[0], Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(surface[0].FullyInside, Is.True);
            Assert.That(surface[0].SectionInside, Is.True,
                "Observed fully-inside body must report its real section geometry, not a skipped false.");
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator VisiblePersonBushCarAndCrateFitWithoutProxyClearanceOrTurbo()
        {
            var reducedProxyGates = 0;
            foreach (var id in new[] { "dx-person-92", "dapa-city-043-f75f2326", "dapa-cars-002-f4e73d78", "dx-market-crate-123" })
            {
                session.RestartSession();
                session.SetMoveIntentOverride(Vector2.zero);
                session.SetAperturePositionForValidation(new Vector2(25, 25));
                var target = session.CollectibleBodies.First(b => b.StableInstanceId == id);
                foreach (var body in session.CollectibleBodies) if (body != target) body.gameObject.SetActive(false);
                PlaceOnFloor(target, new Vector3(0, 1, 2));
                for (var i = 0; i < 60; i++) yield return Fixed;
                var bounds = VisibleBounds(target);
                var points = VisiblePoints(target);
                var radius = points.Max(p => new Vector2(p.x - bounds.center.x, p.z - bounds.center.z).magnitude);
                var opening = 2f * radius + .06f;
                if (opening < target.RequiredCaptureDiameter - .05f) reducedProxyGates++;
                session.SetApertureDiameterForValidation(opening * session.SavedVisualDiameterForValidation / session.VisibleOpeningDiameter);
                var events = 0;
                Action<RuntimeCollectibleBody, int> scored = (body, _) =>
                {
                    if (body != target) return;
                    events++;
                    Assert.That(VisibleBounds(body).max.y, Is.LessThanOrEqualTo(.10f), id);
                };
                session.ScoreCommitted += scored;
                var partial = false;
                for (var i = 0; i < 300 && target.State != CaptureLifecycleState.Pooled; i++)
                {
                    bounds = VisibleBounds(target);
                    session.SetAperturePositionForValidation(new Vector2(bounds.center.x, bounds.center.z));
                    yield return Fixed;
                    if (!partial && target.State != CaptureLifecycleState.Pooled && bounds.min.y < -.15f && bounds.max.y > .15f)
                    {
                        partial = true;
                        Capture(id + "-partial-desktop");
                        Capture(id + "-partial-tablet", 1024, 1366);
                        Capture(id + "-partial-mobile", 390, 844);
                    }
                }
                session.ScoreCommitted -= scored;
                Assert.That(session.BoostActive, Is.False);
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), id);
                Assert.That(events, Is.EqualTo(1), id);
            }
            Assert.That(reducedProxyGates, Is.GreaterThanOrEqualTo(2), "Exercise visibly fitting geometry rejected by old proxy gates.");
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator BenchBridgingBothSidesKeepsRealSupport()
        {
            var target = session.CollectibleBodies.First(b => b.StableInstanceId == "dapa-city-057-6458a4c9");
            foreach (var body in session.CollectibleBodies) if (body != target) body.gameObject.SetActive(false);
            PlaceOnFloor(target, new Vector3(0, 1, 2));
            for (var i = 0; i < 60; i++) yield return Fixed;
            var center = target.WorldBounds.center;
            var start = target.Body.position;
            var rotation = target.Body.rotation;
            session.SetApertureDiameterForValidation(1.3f * session.SavedVisualDiameterForValidation / session.VisibleOpeningDiameter);
            session.SetAperturePositionForValidation(new Vector2(center.x, center.z));
            for (var i = 0; i < 180; i++)
            {
                yield return Fixed;
                Assert.That(target.WorldBounds.min.y, Is.GreaterThan(.08f));
                Assert.That(target.ScoreCommitted, Is.False);
            }
            Assert.That(Vector3.Distance(target.Body.position, start), Is.LessThan(.035f));
            Assert.That(Quaternion.Angle(target.Body.rotation, rotation), Is.LessThan(3f));
            Capture("bench-real-bridge");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator PopulatedCityConsumesThroughOrdinaryMovementWithoutTurbo()
        {
            session.RestartSession();
            session.SetMoveIntentOverride(Vector2.zero);
            var captured = new HashSet<string>();
            session.ScoreCommitted += (body, _) => captured.Add(body.StableInstanceId);
            RuntimeCollectibleBody target = null;
            var rows = new List<string> { "frame,holeX,holeZ,target,captured,opening" };
            for (var frame = 0; frame < 2400; frame++)
            {
                var hole = session.AperturePosition;
                if (target == null || !target.gameObject.activeInHierarchy || target.ScoreCommitted || frame % 120 == 0)
                {
                    target = session.CollectibleBodies.Where(body => body.gameObject.activeInHierarchy &&
                            !body.ScoreCommitted && body.IsCaptureEligible(session.VisibleOpeningDiameter))
                        .OrderBy(body => (body.Body.position - hole).sqrMagnitude).FirstOrDefault();
                }
                if (target != null)
                {
                    var delta = target.VisibleWorldBounds.center - hole;
                    session.SetMoveIntentOverride(new Vector2(delta.x, delta.z).magnitude > .04f
                        ? new Vector2(delta.x, delta.z).normalized : Vector2.zero);
                }
                yield return Fixed;
                Assert.That(session.BoostActive, Is.False);
                if (frame % 60 == 0)
                    rows.Add($"{frame},{hole.x},{hole.z},{target?.StableInstanceId},{captured.Count},{session.VisibleOpeningDiameter}");
                if (frame == 120 || frame == 1200) Capture("populated-input-" + frame);
            }
            if (!string.IsNullOrEmpty(Evidence)) File.WriteAllLines(Path.Combine(Evidence, "populated-input.csv"), rows);
            Assert.That(captured.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(session.CollectibleBodies.Count(body => body.gameObject.activeInHierarchy), Is.GreaterThan(900));
        }

        private static void PlaceOnFloor(RuntimeCollectibleBody target, Vector3 position)
        {
            target.Body.position = target.transform.position = position;
            Physics.SyncTransforms();
            target.Body.position += Vector3.up * (.12f - target.WorldBounds.min.y);
            target.transform.position = target.Body.position;
            target.Body.linearVelocity = target.Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
        }

        private void Capture(string name, int width = 1440, int height = 900)
        {
            if (string.IsNullOrEmpty(Evidence)) return;
            var follow = Object.FindFirstObjectByType<ArenaFollowCamera>();
            follow.ApplyResponsiveFraming(width, height, true);
            var camera = follow.GameplayCamera;
            var rt = RenderTexture.GetTemporary(width, height, 24);
            var old = camera.targetTexture;
            var active = RenderTexture.active;
            var aspect = camera.aspect;
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = rt;
                camera.aspect = (float)width / height;
                camera.Render();
                RenderTexture.active = rt;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                File.WriteAllBytes(Path.Combine(Evidence, name + ".png"), pixels.EncodeToPNG());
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
    }
}
