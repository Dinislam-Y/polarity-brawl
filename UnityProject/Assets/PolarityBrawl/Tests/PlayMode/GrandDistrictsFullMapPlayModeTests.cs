#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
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
        private bool background;
        private static readonly WaitForFixedUpdate Fixed = new WaitForFixedUpdate();

        [UnitySetUp]
        public IEnumerator LoadFullMap()
        {
            PrepareCompletedTutorial();
            background = Application.runInBackground;
            Application.runInBackground = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(CityMapSceneCatalog.GrandDistrictsScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            session = Object.FindFirstObjectByType<PolarityArenaSession>();
            Assert.That(session, Is.Not.Null);
            FrontendFlowController.Active.BeginStartRequest();
            for (var i = 0; i < 300 && FrontendFlowController.Active.Route != FrontendRoute.Match; i++) yield return null;
            Assert.That(FrontendFlowController.Active.Route, Is.EqualTo(FrontendRoute.Match));
            foreach (var platform in Object.FindObjectsByType<PlatformRuntimeController>(FindObjectsSortMode.None))
                typeof(PlatformRuntimeController).GetMethod("OnApplicationFocus", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(platform, new object[] { true });
            session.RestartSession();
            session.SetMoveIntentOverride(Vector2.zero);
            yield return Fixed;
        }

        [UnityTearDown]
        public IEnumerator RestoreEnvironment()
        {
            RestoreTutorialPreference();
            session?.ClearMoveIntentOverride();
            Application.runInBackground = background;
            yield return null;
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator SceneKeepsLegacyCatalogAndGrowthAndFullScaleTargets()
        {
            Object.FindFirstObjectByType<ArenaSceneBindings>().ValidateOrThrow();
            Assert.That(session.GrowthProfile, Is.EqualTo(GrowthProfileId.GrandDistricts));
            Assert.That(CityMapSceneCatalog.Maps.Where(x => x.IsVisibleInCatalog).Select(x => x.Id),
                Is.EqualTo(new[] { "downtown", "harbor", "gardens", "grand-districts" }));
            Assert.That(CityMapSceneCatalog.FindById("grand-districts").IsPlayable, Is.True);
            var expectedCityDiameters = new[] {1.9f, 2.5f, 3.35f, 4.45f, 5.8f, 7.4f, 9.2f, 11.5f, 14.5f, 18f, 24f};
            for (var i = 0; i < expectedCityDiameters.Length; i++)
            {
                Assert.That(GrowthCurve.DiameterForLevel(i + 1, GrowthProfileId.City), Is.EqualTo(expectedCityDiameters[i]).Within(.001f));
                Assert.That(GrowthCurve.DiameterForLevel(i + 1, GrowthProfileId.GrandDistricts), Is.EqualTo(expectedCityDiameters[i]).Within(.001f));
            }
            Assert.That(GrowthCurve.ThresholdHalfUnitsFor(GrowthProfileId.Classic).Count, Is.EqualTo(6));
            Assert.That(GrowthCurve.ThresholdHalfUnitsFor(GrowthProfileId.City).Count, Is.EqualTo(11));
            Assert.That(GrowthCurve.LevelFor(10800, GrowthProfileId.GrandDistricts), Is.EqualTo(16));
            Assert.That(GrowthCurve.DiameterForLevel(16, GrowthProfileId.GrandDistricts), Is.EqualTo(112));
            Assert.That(Find("tower").VisibleWorldBounds.size.y, Is.InRange(27.7f, 28f));
            Assert.That(Find("house").VisibleWorldBounds.size.y, Is.InRange(8.9f, 9.2f));
            Assert.That(Find("boat").VisibleWorldBounds.size.z + Find("boat").VisibleWorldBounds.size.x, Is.GreaterThan(6));
            yield return null;
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator CratePhysicallyPoolsThenRestoresOnlyOutsideWholeCameraVolume()
        {
            var target = ById("gd-start-00-0-0");
            var p = target.SpawnPosition;
            session.SetApertureDiameterForValidation(3.5f);
            session.SetAperturePositionForValidation(new Vector2(p.x, p.z));
            var events = 0;
            Action<RuntimeCollectibleBody, int> count = (body, _) => { if (body == target) events++; };
            session.ScoreCommitted += count;
            var start = Time.fixedTime;
            while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime - start < 12) yield return Fixed;
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), "Capture must complete through actual contact and falling.");
            Assert.That(events, Is.EqualTo(1));
            var camera = session.GameplayCamera;
            camera.GetComponent<ArenaFollowCamera>().enabled = false;
            var recovery = session.GetComponent<GrandDistrictsRecovery>();
            var slot = recovery.Slots.Single(x => x.body == target);
            var expanded = slot.authoredVisualBounds;
            expanded.Expand(2);
            Assert.That(GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), expanded), Is.True);
            var observedPosition = camera.transform.position;
            var observedRotation = camera.transform.rotation;
            session.SetAperturePositionForValidation(new Vector2(52, -52));
            // The existing validation teleport explicitly snaps even a disabled
            // follow component. Keep this observer at the original recorded pose.
            camera.transform.SetPositionAndRotation(observedPosition, observedRotation);
            Assert.That(GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), expanded), Is.True);
            start = Time.fixedTime;
            while (Time.fixedTime - start < 3) yield return Fixed;
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), "Visible full-size spawn must stay pooled even with the hole far away.");
            camera.transform.position += new Vector3(250, 0, 250);
            Assert.That(GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), expanded), Is.False);
            start = Time.fixedTime;
            while (target.Generation == 0 && Time.fixedTime - start < 4) yield return Fixed;
            Assert.That(target.Generation, Is.EqualTo(1));
            Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(Vector3.Distance(target.transform.position, p), Is.LessThan(.03f));
            Assert.That(target.ScoreCommitted, Is.False);
            Assert.That(events, Is.EqualTo(1), "Restoration is not a reward.");
            session.SetAperturePositionForValidation(new Vector2(p.x, p.z));
            start = Time.fixedTime;
            while (events < 2 && Time.fixedTime - start < 12) yield return Fixed;
            Assert.That(events, Is.EqualTo(2), "The next physical generation must score once.");
            session.ScoreCommitted -= count;
        }

        private RuntimeCollectibleBody ById(string id) => session.CollectibleBodies.Single(x => x.StableInstanceId == id);

        private RuntimeCollectibleBody Find(string id)
        {
            var guid = id switch
            {
                "tower" => "57035b75116f30f4eadb1e73b6eb3409",
                "house" => "66131d8838f42f545a30ce8606ce5365",
                "tree" => "53164531c5bc27d49b4169bcb1ad478b",
                "lamp" => "623ab09eb95341440980e5767ab34470",
                "bench" => "9e7a8bebdab867e478a0231ba85086c4",
                "boat" => "e6e50a3df58977742a60bd31ec35aff3",
                _ => throw new ArgumentOutOfRangeException(nameof(id))
            };
            return Object.FindFirstObjectByType<GrandDistrictsWorldLayout>().Instances
                .Where(x => x.sourceGuid == guid).OrderBy(x => x.body.StableInstanceId).First().body;
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator FullScaleRepresentativeTargetsPhysicallyClearBeforeScoring()
        {
            var targets = new[] { Find("tower"), Find("house"), Find("tree"), Find("lamp"), Find("bench"), Find("boat"), ById("gd-ccd7266a16b1-00") };
            Assert.That(targets.Distinct().Count(), Is.EqualTo(7), "The full-map sample must not silently become empty or duplicate.");
            var rows = new System.Collections.Generic.List<string> { "id,time,state,visualTopY,events,generation" };
            var output = Environment.GetEnvironmentVariable("PB_FOURTH_MAP_TEST_EVIDENCE");
            foreach (var target in targets)
            {
                session.RestartSession();
                session.SetMoveIntentOverride(Vector2.zero);
                var p = target.SpawnPosition;
                var diameter = Mathf.Max(3, target.RequiredCaptureDiameter * 1.35f);
                Assert.That(diameter, Is.LessThanOrEqualTo(112), target.StableInstanceId);
                // Keep a real growth level while neighbouring small props score.
                // A one-off diameter injection is otherwise replaced by their
                // low-score tween before the larger anchored target can fall.
                while (GrowthCurve.DiameterForLevel(session.DebugSizeLevel, GrowthProfileId.GrandDistricts) < diameter)
                    session.AdjustDebugSize(1);
                session.SetApertureDiameterForValidation(GrowthCurve.DiameterForLevel(session.DebugSizeLevel, GrowthProfileId.GrandDistricts));
                session.SetAperturePositionForValidation(new Vector2(p.x, p.z));
                var events = 0;
                Action<RuntimeCollectibleBody, int> count = (body, _) =>
                {
                    if (body != target) return;
                    events++;
                    Assert.That(body.VisibleWorldBounds.max.y, Is.LessThan(.12f), target.StableInstanceId + " scored above the support plane");
                };
                session.ScoreCommitted += count;
                var start = Time.fixedTime;
                while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime - start < 12)
                {
                    yield return Fixed;
                    rows.Add($"{target.StableInstanceId},{Time.fixedTime:R},{target.State},{target.VisibleWorldBounds.max.y:R},{events},{target.Generation}");
                }
                if (!string.IsNullOrEmpty(output)) { Directory.CreateDirectory(output); File.WriteAllLines(Path.Combine(output, "static-capture.csv"), rows); }
                Assert.That(target.State, Is.EqualTo(CaptureLifecycleState.Pooled), target.StableInstanceId);
                Assert.That(events, Is.EqualTo(1), target.StableInstanceId);
                Assert.That(Object.FindFirstObjectByType<ArenaSceneBindings>().supportCollider.enabled, Is.True);
                session.ScoreCommitted -= count;
            }
        }

        [UnityTest, Timeout(60000)]
        public IEnumerator UndersizedTowerBoundsAreRejectedAndMissingSupportReferenceHoldsRecovery()
        {
            var recovery = session.GetComponent<GrandDistrictsRecovery>();
            var slot = recovery.Slots.Single(x => x.body == Find("tower"));
            var original = slot.authoredVisualBounds;
            slot.authoredVisualBounds = new Bounds(original.center, new Vector3(1, 1, 1));
            Assert.Throws<InvalidOperationException>(() => recovery.ValidateOrThrow());
            slot.authoredVisualBounds = original;
            recovery.ValidateOrThrow();
            Assert.That(slot.requiredSupports.Length, Is.GreaterThan(0));
            var rail = ById("gd-start-00-0-0");
            var dependentSlot = recovery.Slots.Single(x => x.body == rail);
            session.SetApertureDiameterForValidation(4);
            session.SetAperturePositionForValidation(new Vector2(rail.SpawnPosition.x, rail.SpawnPosition.z));
            var start = Time.fixedTime;
            while (rail.State != CaptureLifecycleState.Pooled && Time.fixedTime - start < 12) yield return Fixed;
            Assert.That(rail.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            var floor = Object.FindFirstObjectByType<ArenaSceneBindings>().supportCollider;
            Assert.That(floor.enabled, Is.True, "Capturing a starter item must preserve the shared support.");
            var follow = session.GameplayCamera.GetComponent<ArenaFollowCamera>();
            follow.enabled = false;
            session.SetAperturePositionForValidation(new Vector2(52, -52));
            session.GameplayCamera.transform.position += new Vector3(250, 0, 250);
            var originalSupports = dependentSlot.requiredSupports;
            dependentSlot.requiredSupports = new Collider[] { null };
            start = Time.fixedTime;
            while (Time.fixedTime - start < 3) yield return Fixed;
            Assert.That(rail.Generation, Is.Zero, "A missing required support reference must block its dependent slot without changing the world floor.");
            dependentSlot.requiredSupports = originalSupports;
            start = Time.fixedTime;
            while (rail.Generation == 0 && Time.fixedTime - start < 4) yield return Fixed;
            Assert.That(rail.Generation, Is.EqualTo(1));
        }
    }
}
#endif
