using System.Collections;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>
    /// Shared production-path session bootstrap. Loads a real scene and starts
    /// the match through the ordinary frontend route — the same path a player
    /// takes — before any fixture arrangement begins.
    /// </summary>
    public sealed class AbsorptionSessionBootstrap
    {
        public const string CityDowntownScene =
            "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity";

        public sealed class Context
        {
            public PolarityArenaSession Session;
            public Scene Scene;
            public ArenaSceneBindings Bindings;
            public ArenaFollowCamera FollowCamera;
            public ApertureContactModifier ContactModifier;
            public GameplayHudPresenter Hud;
            public float SupportY;
            public PlayerProfile ProfileBefore;
            public bool PreviousExplicitMapSelection;
            public bool PreviousRunInBackground;
        }

        /// <summary>
        /// Load the populated legacy city through the ordinary frontend match route.
        /// Identical entry to the existing absorption geometry suite.
        /// </summary>
        public static IEnumerator EnterCityMatch(Context ctx)
        {
            PrepareCompletedTutorial(ctx);
            ctx.PreviousRunInBackground = Application.runInBackground;
            Application.runInBackground = true;
            yield return SceneManager.LoadSceneAsync(CityDowntownScene);
            yield return null;
            ctx.Scene = SceneManager.GetActiveScene();
            ctx.Session = Object.FindFirstObjectByType<PolarityArenaSession>();
            Assert.That(ctx.Session, Is.Not.Null, "CityDowntown: no PolarityArenaSession.");
            // Pin the loaded legacy city: Fresh Start would otherwise switch to Grand
            // Districts and destroy this session.
            // HR-02 scope note: reflection here is confined to session bootstrap —
            // the spec's sanctioned legacy-city selection seam — never to oracles.
            var mapSelection = typeof(PolarityBrawl.Runtime.CityMaps.CityMapCatalogController)
                .GetField("explicitMapSelection", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(mapSelection, Is.Not.Null,
                "CityMapCatalogController.explicitMapSelection seam missing — bootstrap contract broken.");
            ctx.PreviousExplicitMapSelection = (bool)mapSelection.GetValue(null);
            mapSelection.SetValue(null, true);
            FrontendFlowController.Active.SetSelectedMode(FrontendMatchMode.Solo);
            FrontendFlowController.Active.BeginStartRequest();
            for (var i = 0; i < 300 && FrontendFlowController.Active.Route != FrontendRoute.Match; i++)
                yield return null;
            Assert.That(FrontendFlowController.Active.Route, Is.EqualTo(FrontendRoute.Match),
                "CityDowntown: frontend never reached the Match route.");
            FocusPlatforms();
            ctx.Session.RestartSession();
            ctx.Session.SetMoveIntentOverride(Vector2.zero);
            ctx.Session.SetAperturePositionForValidation(new Vector2(25, 25));
            ResolveCommon(ctx);
            yield return new WaitForFixedUpdate();
        }

        private static void ResolveCommon(Context ctx)
        {
            ctx.FollowCamera = Object.FindFirstObjectByType<ArenaFollowCamera>();
            ctx.ContactModifier = Object.FindFirstObjectByType<ApertureContactModifier>();
            ctx.Hud = Object.FindFirstObjectByType<GameplayHudPresenter>();
            ctx.SupportY = ctx.Session.WorkshopSupportY;
            Assert.That(float.IsNaN(ctx.SupportY), Is.False, "support surface height is NaN.");
        }

        private static void FocusPlatforms()
        {
            // Setup-only bootstrap seam: fail loudly if the production method is
            // renamed so the fixture cannot silently degrade.
            var focus = typeof(PlatformRuntimeController)
                .GetMethod("OnApplicationFocus", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(focus, Is.Not.Null,
                "PlatformRuntimeController.OnApplicationFocus seam missing — bootstrap contract broken.");
            foreach (var platform in Object.FindObjectsByType<PlatformRuntimeController>(FindObjectsSortMode.None))
                focus.Invoke(platform, new object[] { true });
        }

        private static void PrepareCompletedTutorial(Context ctx)
        {
            ctx.ProfileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var tutorialDone = PlayerProfileModel.Copy(ctx.ProfileBefore);
            tutorialDone.tutorialCompleted = true;
            PlayerProfileService.ReplaceForTests(tutorialDone);
        }

        public static IEnumerator Teardown(Context ctx)
        {
            if (ctx.ProfileBefore != null)
                PlayerProfileService.ReplaceForTests(ctx.ProfileBefore);
            typeof(PolarityBrawl.Runtime.CityMaps.CityMapCatalogController)
                .GetField("explicitMapSelection", BindingFlags.Static | BindingFlags.NonPublic)
                ?.SetValue(null, ctx.PreviousExplicitMapSelection);
            ctx.Session?.ClearMoveIntentOverride();
            Application.runInBackground = ctx.PreviousRunInBackground;
            yield return null;
        }
    }
}
