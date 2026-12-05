using System.Collections;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>
    /// R5 frontend/core-loop integration: the real boot chain, persisted-map Start, the Arena card
    /// route, the honest Solo copy, the load-failure recovery, and the Solo result → replay → Home
    /// round trip. Every step drives the production UI path, never private shortcuts.
    /// </summary>
    public sealed class FrontendCoreLoopPlayModeTests
    {
        private const string ScenePath = CityMapSceneCatalog.OriginalScenePath;

        private PlayerProfile profileBefore;

        [UnitySetUp]
        public IEnumerator LoadSupportScene()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var prepared = PlayerProfileModel.Copy(profileBefore);
            prepared.tutorialCompleted = true;
            PlayerProfileService.ReplaceForTests(prepared);
#if UNITY_EDITOR
            CityMapCatalogController.SceneAvailabilityForTests = null;
            // Session-scoped navigation state survives scene loads inside a test run; each
            // case must observe the fresh-boot contract (persisted selection routes Start).
            CityMapCatalogController.ResetNavigationStateForTests();
#endif
            // Batchmode never reaches WaitForEndOfFrame, so a map-load curtain would linger
            // as the DDOL singleton and suppress the next scene's own loading instance.
            LoadingScreenPresentation.Cancel();
            Time.timeScale = 1f;
            Application.runInBackground = true;
            yield return SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator RestoreProfile()
        {
#if UNITY_EDITOR
            CityMapCatalogController.SceneAvailabilityForTests = null;
#endif
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
            yield break;
        }

        private static IEnumerator WaitForRoute(FrontendRoute expected, float timeoutSeconds)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (Time.realtimeSinceStartup < deadline &&
                   (FrontendFlowController.Active == null ||
                    FrontendFlowController.Active.Route != expected))
                yield return null;
            Assert.That(FrontendFlowController.Active, Is.Not.Null);
            Assert.That(FrontendFlowController.Active.Route, Is.EqualTo(expected));
        }

        private static IEnumerator WaitForActiveScene(string path, float timeoutSeconds)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (Time.realtimeSinceStartup < deadline &&
                   SceneManager.GetActiveScene().path != path)
                yield return null;
            Assert.That(SceneManager.GetActiveScene().path, Is.EqualTo(path));
        }

        private static IEnumerator StartThroughPersistedMap(string arenaId, string scenePath)
        {
            PlayerProfileService.SetSelection(null, arenaId);
            var home = FrontendFlowController.Active.GetComponentInChildren<HomeSurfaceView>(true);
            Assert.That(home, Is.Not.Null);
            Assert.That(home.StartButton.interactable, Is.True);
            home.StartButton.onClick.Invoke();
            yield return WaitForActiveScene(scenePath, 30f);
            yield return WaitForRoute(FrontendRoute.Match, 30f);
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            Assert.That(hud.BoundSession, Is.Not.Null);
            Assert.That(hud.BoundSession.PresentationState,
                Is.EqualTo(ArenaPresentationState.Playing), "Start must land in a live match.");
        }

        [UnityTest]
        public IEnumerator BootLoadingScene_ReachesInteractiveHome()
        {
            yield return SceneManager.LoadSceneAsync(CityMapSceneCatalog.LoadingScenePath,
                LoadSceneMode.Single);
            yield return WaitForActiveScene(ScenePath, 30f);
            yield return WaitForRoute(FrontendRoute.Home, 30f);
            var home = FrontendFlowController.Active.GetComponentInChildren<HomeSurfaceView>(true);
            Assert.That(home, Is.Not.Null);
            Assert.That(home.StartButton.interactable, Is.True,
                "Home must be interactive immediately after the loading handoff.");
        }

        [UnityTest]
        public IEnumerator SoloModeDescription_IsHonestAboutTheTimer()
        {
            var selector = Object.FindFirstObjectByType<HomeModeSelector>();
            Assert.That(selector, Is.Not.Null);
            // Drive the production path: the Solo chip is the only way Home selects the mode.
            selector.SoloButton.onClick.Invoke();
            yield return null;
            var actual = selector.Description.text;
            var localization = FrontendFlowController.Active
                .GetComponent<GameplayHudPresenter>().UiLocalization;
            var expected = localization != null && localization.ActiveLocale == "ru"
                ? "Соло с таймером — поглощай и расти"
                : "Timed solo run — absorb and grow";
            Assert.That(actual, Is.EqualTo(expected));
            Assert.That(selector.Description.text, Does.Not.Contain("No timer"));
            Assert.That(selector.Description.text, Does.Not.Contain("Без таймера"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator StartButton_LoadsPersistedMapAndAutoStarts(
            [Values("downtown", "harbor", "gardens", "grand-districts")] string arenaId)
        {
            var map = CityMapSceneCatalog.FindById(arenaId);
            Assert.That(map, Is.Not.Null);
            Assert.That(CityMapSceneCatalog.IsPlayableScene(map.ScenePath), Is.True);
            yield return StartThroughPersistedMap(arenaId, map.ScenePath);
            Assert.That(PlayerProfileService.Profile.selectedArena, Is.EqualTo(arenaId),
                "A persisted selection must survive the start, not be rewritten by the default.");
        }

        [UnityTest]
        public IEnumerator ArenaCardTap_LoadsMapAndRestoresHomeState()
        {
            var flow = FrontendFlowController.Active;
            flow.SetSelectedMode(FrontendMatchMode.GhostBattle);
            PlayerProfileService.SetMode(FrontendMatchMode.GhostBattle);
            flow.OpenArena();
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Arena));
            var card = flow.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t.name == "Card_harbor");
            Assert.That(card, Is.Not.Null, "The Harbor card must exist in the Arena catalog.");
            var select = card.GetComponentInChildren<Button>(true);
            Assert.That(select, Is.Not.Null);
            Assert.That(select.interactable, Is.True);
            select.onClick.Invoke();
            yield return WaitForActiveScene(CityMapSceneCatalog.HarborScenePath, 30f);
            yield return WaitForRoute(FrontendRoute.Home, 30f);
            var restored = FrontendFlowController.Active;
            Assert.That(restored.SelectedMode, Is.EqualTo(FrontendMatchMode.GhostBattle),
                "The selected mode must survive the map hop.");
            Assert.That(PlayerProfileService.Profile.selectedArena, Is.EqualTo("harbor"));
            var restoredHome = restored.GetComponentInChildren<HomeSurfaceView>(true);
            Assert.That(restoredHome.StartButton.interactable, Is.True,
                "An explicit map selection restores a usable Home, not a match.");
        }

        [UnityTest]
        public IEnumerator Start_WhenMapUnavailable_KeepsHomeUsableWithNotice()
        {
#if UNITY_EDITOR
            CityMapCatalogController.SceneAvailabilityForTests = _ => false;
#endif
            var flow = FrontendFlowController.Active;
            var home = flow.GetComponentInChildren<HomeSurfaceView>(true);
            home.StartButton.onClick.Invoke();
            yield return null;
            yield return null;
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Home),
                "A map that cannot stream must retain the Home route.");
            Assert.That(home.Notice.text, Is.EqualTo(
                UiTextCatalog.Get(UiTextCatalog.ResolveLocale(
                    flow.GetComponent<GameplayHudPresenter>().UiLocalization.ActiveLocale),
                UiTextKey.ArenaUnavailable)));
            Assert.That(home.StartButton.interactable, Is.True,
                "The failure path must leave Start usable for a retry.");
        }

        [UnityTest]
        public IEnumerator SoloResult_ReplayStartsCleanRun_AndHomeRestoresState()
        {
            PlayerProfileService.SetPlayerName("Metro Tester");
            FrontendFlowController.Active.SetSelectedMode(FrontendMatchMode.Solo);
            PlayerProfileService.SetMode(FrontendMatchMode.Solo);
            yield return StartThroughPersistedMap("downtown", CityMapSceneCatalog.DowntownScenePath);
            var flow = FrontendFlowController.Active;
            var hud = flow.GetComponent<GameplayHudPresenter>();
            var session = hud.BoundSession;
            var firstRun = flow.CurrentRunId;

            Assert.That(session.TryCommitGhostDefeat("r5-exactly-once", 5), Is.True);
            Assert.That(session.TryCommitGhostDefeat("r5-exactly-once", 5), Is.False,
                "A score id may only be committed once per run.");
            var scoreAtResult = session.ScoreHalfUnits;
            session.EndExternalMatch(false);
            yield return null;
            Assert.That(hud.ResultPanel.activeInHierarchy, Is.True,
                "A finished run must surface the result panel.");
            Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Result));

            hud.ResultRestartButton.onClick.Invoke();
            yield return WaitForRoute(FrontendRoute.Match, 15f);
            Assert.That(flow.CurrentRunId, Is.Not.EqualTo(firstRun),
                "Replay must create a new run, not reuse the finished one.");
            Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Playing));
            Assert.That(session.ScoreHalfUnits, Is.EqualTo(0),
                "Replay must start with a clean score, not carry the previous run's ledger.");
            Assert.That(scoreAtResult, Is.GreaterThan(0));

            flow.RequestHomeFromMatch();
            yield return null;
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.ExitConfirmation));
            var confirm = flow.GetComponentsInChildren<Button>(true)
                .FirstOrDefault(b => b.name == "FrontendExitConfirmButton");
            Assert.That(confirm, Is.Not.Null);
            confirm.onClick.Invoke();
            yield return WaitForRoute(FrontendRoute.Home, 15f);
            Assert.That(flow.SelectedMode, Is.EqualTo(FrontendMatchMode.Solo));
            Assert.That(PlayerProfileService.Profile.selectedArena, Is.EqualTo("downtown"));
            Assert.That(PlayerProfileService.Profile.name, Is.EqualTo("Metro Tester"));
            var home = flow.GetComponentInChildren<HomeSurfaceView>(true);
            Assert.That(home.StartButton.interactable, Is.True);
        }
    }
}
