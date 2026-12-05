using System.Collections;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using System.Collections.Generic;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class GhostBattlePlayModeTests
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";

        private PlayerProfile profileBefore;
        [SetUp]
        public void PreserveTutorialPreference()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var tutorialDone = PlayerProfileModel.Copy(profileBefore);
            tutorialDone.tutorialCompleted = true;
            PlayerProfileService.ReplaceForTests(tutorialDone);
        }

        [TearDown]
        public void RestoreTutorialPreference()
        {
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
            Time.timeScale = 1;
        }

        private static IEnumerator LoadHome()
        {
            var load = SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            while (!load.isDone) yield return null;
            yield return null;
            Assert.That(FrontendFlowController.Active.Route, Is.EqualTo(FrontendRoute.Home));
        }

        private static IEnumerator StartMatch(FrontendMatchMode mode)
        {
            FrontendFlowController.Active.SetSelectedMode(mode);
            FrontendFlowController.Active.BeginStartRequest();
            var deadline = Time.realtimeSinceStartup + 25;
            while (Time.realtimeSinceStartup < deadline &&
                   (FrontendFlowController.Active == null || FrontendFlowController.Active.Route != FrontendRoute.Match))
                yield return null;
            Assert.That(FrontendFlowController.Active.Route, Is.EqualTo(FrontendRoute.Match));
            yield return null;
        }

        [UnityTest]
        public IEnumerator HomeModes_DefaultSoloPersistSelectionAndStartChosenMode()
        {
            var savedMode = PlayerProfileService.Profile.selectedMode;
            try
            {
                var freshMode = PlayerProfileModel.Copy(PlayerProfileService.Profile);
                freshMode.selectedMode = PlayerProfileModel.SoloModeValue;
                PlayerProfileService.ReplaceForTests(freshMode);
                yield return LoadHome();
                Assert.That(FrontendFlowController.Active.SelectedMode, Is.EqualTo(FrontendMatchMode.Solo));
                var selector = Object.FindFirstObjectByType<HomeModeSelector>();
                Assert.That(selector.SoloButton.interactable, Is.True);
                selector.OpponentsButton.onClick.Invoke();
                Assert.That(HomeModeSelector.RememberedMode, Is.EqualTo(FrontendMatchMode.GhostBattle));
                yield return LoadHome();
                Assert.That(FrontendFlowController.Active.SelectedMode, Is.EqualTo(FrontendMatchMode.GhostBattle));
                FrontendFlowController.Active.BeginStartRequest();
                var deadline = Time.realtimeSinceStartup + 25;
                while (Time.realtimeSinceStartup < deadline && FrontendFlowController.Active.Route != FrontendRoute.Match)
                    yield return null;
                Assert.That(FrontendFlowController.Active.Route, Is.EqualTo(FrontendRoute.Match));
                Assert.That(Object.FindFirstObjectByType<GhostBattleFlowController>().Mode, Is.EqualTo(GhostBattleMode.GhostBattle));
                yield return LoadHome();
                selector = Object.FindFirstObjectByType<HomeModeSelector>();
                selector.SoloButton.onClick.Invoke();
                yield return LoadHome();
                Assert.That(FrontendFlowController.Active.SelectedMode, Is.EqualTo(FrontendMatchMode.Solo));
            }
            finally
            {
                var restoreMode = PlayerProfileModel.Copy(PlayerProfileService.Profile);
                restoreMode.selectedMode = savedMode;
                PlayerProfileService.ReplaceForTests(restoreMode);
            }
        }

        [UnityTest]
        public IEnumerator MinimalHud_TurboGaugeTracksExistingReserve()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.Solo);
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            var session = hud.BoundSession;
            session.SetMoveIntentOverride(Vector2.right);
            session.SetTurboRequestForValidation(true);
            session.AdvanceTurboForValidation(.5f);
            yield return null;
            Assert.That(session.BoostActive, Is.True);
            hud.GetComponentInChildren<MinimalGameplayHud>(true).Refresh();
            Assert.That(hud.TurboIndicatorRoot.gameObject.activeInHierarchy, Is.True);
            Assert.That(hud.TurboFillAmount, Is.EqualTo(session.TurboCharge01).Within(.001f));
            Assert.That(session.TurboCharge01, Is.LessThan(1f));
            Assert.That(hud.GetComponentInChildren<MinimalGameplayHud>(true).transform.Find("PlayerTurbo"), Is.Null);
            session.ClearTurboRequestOverrideForValidation();
            session.ClearMoveIntentOverride();
        }

        [UnityTest]
        public IEnumerator MinimalHud_PauseExitCancelPreservesFractionalScoreAndRun()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.Solo);
            var frontend = FrontendFlowController.Active;
            var hud = frontend.GetComponent<GameplayHudPresenter>();
            var view = hud.GetComponentInChildren<MinimalGameplayHud>(true);
            var run = frontend.CurrentRunId;
            hud.UiLocalization.SetLocalizer(new BuiltInUiLocalizer("en"));
            Assert.That(frontend.GameplayHomeVisible, Is.False);
            Assert.That(hud.BoundSession.TryCommitGhostDefeat("hud-fractional-fixture", 3), Is.True);
            yield return null;
            view.Refresh();
            var labels = view.GetComponentsInChildren<TMPro.TMP_Text>(true);
            Assert.That(labels.Single(t => t.name == "ScoreAndThreshold").text, Does.StartWith("1.5 / "));
            Assert.That(labels.Single(t => t.name == "GhostCountdown").gameObject.activeSelf, Is.True,
                "Solo now owns a live 10:00 match timer through the shared HUD surface.");
            hud.UiLocalization.SetLocalizer(new BuiltInUiLocalizer("ru"));
            view.Refresh();
            Assert.That(labels.Single(t => t.name == "ScoreAndThreshold").text, Does.StartWith("1,5 / "));
            hud.PauseButton.onClick.Invoke();
            yield return null;
            Assert.That(frontend.Route, Is.EqualTo(FrontendRoute.PausedMatch));
            frontend.RequestHomeFromMatch();
            yield return null;
            Assert.That(frontend.Route, Is.EqualTo(FrontendRoute.ExitConfirmation));
            frontend.CancelExitConfirmation();
            yield return null;
            Assert.That(frontend.CurrentRunId, Is.EqualTo(run));
            Assert.That(hud.BoundSession.ScoreHalfUnits, Is.EqualTo(3));
            hud.BoundSession.Resume();
            yield return null;
            frontend.RequestHomeFromMatch();
            frontend.ConfirmExitToHome();
            yield return null;
            Assert.That(frontend.Route, Is.EqualTo(FrontendRoute.Home));
            Assert.That(view.transform.Find("View").gameObject.activeSelf, Is.False);
            yield return StartMatch(FrontendMatchMode.Solo);
            Assert.That(hud.BoundSession.ScoreHalfUnits, Is.Zero);
            Assert.That(frontend.CurrentRunId, Is.GreaterThan(run));
        }

        [UnityTest]
        public IEnumerator MinimalHud_GhostCountdownAndDefeatsUseBattleState()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.GhostBattle);
            var frontend = FrontendFlowController.Active;
            var hud = frontend.GetComponent<GameplayHudPresenter>();
            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var view = hud.GetComponentInChildren<MinimalGameplayHud>(true);
            var timer = view.GetComponentsInChildren<TMPro.TMP_Text>(true).Single(t => t.name == "GhostCountdown");
            view.Refresh();
            Assert.That(timer.gameObject.activeInHierarchy, Is.True);
            Assert.That(flow.RemainingSeconds, Is.InRange(0, 90));
            hud.BoundSession.Pause();
            var remaining = flow.RemainingSeconds;
            yield return new WaitForSecondsRealtime(.15f);
            Assert.That(flow.RemainingSeconds, Is.EqualTo(remaining).Within(.001f));
            hud.BoundSession.Resume();
            var data = new List<GhostBattleFlowController.HudStanding>();
            flow.CopyHudStandings(data);
            Assert.That(data.Count, Is.EqualTo(flow.LoadedGhostCount + 1));
            var methods = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(GhostBattleFlowController).GetMethod("RecordHudDefeat", methods).Invoke(flow,
                new object[] { GhostBattleFlowController.HudLocalPlayerId, data.First(item => !item.IsLocal).Id });
            view.Refresh();
            var kills = view.GetComponentsInChildren<TMPro.TMP_Text>(true).Single(t => t.name == "DefeatCount");
            Assert.That(kills.text, Is.EqualTo(flow.LocalDefeatCount.ToString()));
            Assert.That(flow.LocalDefeatCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator MinimalHud_FirstTutorialBlocksSimulationAndCancelDoesNotComplete()
        {
            var freshTutorial = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            freshTutorial.tutorialCompleted = false;
            PlayerProfileService.ReplaceForTests(freshTutorial);
            yield return LoadHome();
            FrontendFlowController.Active.BeginStartRequest();
            var deadline = Time.realtimeSinceStartup + 20;
            while (Time.realtimeSinceStartup < deadline &&
                   (FrontendFlowController.Active == null || FrontendFlowController.Active.Route != FrontendRoute.Tutorial))
                yield return null;
            var frontend = FrontendFlowController.Active;
            Assert.That(frontend.Route, Is.EqualTo(FrontendRoute.Tutorial));
            var session = frontend.GetComponent<GameplayHudPresenter>().BoundSession;
            var position = session.AperturePosition;
            yield return new WaitForSecondsRealtime(.15f);
            Assert.That(session.GameplaySimulationActive, Is.False);
            Assert.That(session.AperturePosition, Is.EqualTo(position));
            Assert.That(session.ScoreHalfUnits, Is.Zero);
            Assert.That(frontend.TryHandleBack(), Is.True);
            Assert.That(frontend.Route, Is.EqualTo(FrontendRoute.Home));
            Assert.That(FirstMatchTutorialPresentation.Completed, Is.False);
        }

        [UnityTest]
        public IEnumerator GhostResult_FocusesPlayAgainThenNavigatesAndSubmits()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.GhostBattle);

            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var finish = typeof(GhostBattleFlowController).GetMethod("FinishGhostMatch", flags);
            Assert.That(finish, Is.Not.Null);

            finish.Invoke(flow, new object[] { false });
            var deadline = Time.realtimeSinceStartup + 15f;
            Button playAgain = null;
            Button home = null;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (flow.GhostResultPanel.activeInHierarchy)
                {
                    var buttons = flow.GhostResultPanel.GetComponentsInChildren<Button>(true);
                    playAgain = buttons.SingleOrDefault(button => button.name == "PlayAgainButton");
                    home = buttons.SingleOrDefault(button => button.name == "HomeButton");
                    if (playAgain != null && home != null && playAgain.IsInteractable() && home.IsInteractable())
                        break;
                }
                yield return null;
            }

            Assert.That(flow.GhostResultPanel.activeInHierarchy, Is.True);
            Assert.That(hud.ResultPanel.activeInHierarchy, Is.False,
                "Ghost terminal ownership must keep the generic result inactive.");
            Assert.That(playAgain, Is.Not.Null);
            Assert.That(home, Is.Not.Null);
            Assert.That(playAgain.IsInteractable(), Is.True);
            Assert.That(home.IsInteractable(), Is.True);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(playAgain.gameObject),
                "Ghost Result must immediately focus its visible primary action once actions are usable.");

            ExecuteEvents.Execute(playAgain.gameObject,
                new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Down },
                ExecuteEvents.moveHandler);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(home.gameObject));

            ExecuteEvents.Execute(home.gameObject,
                new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Up },
                ExecuteEvents.moveHandler);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(playAgain.gameObject));

            ExecuteEvents.Execute(playAgain.gameObject,
                new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
            deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline && !flow.MatchRunning) yield return null;

            Assert.That(flow.MatchRunning, Is.True);
            Assert.That(flow.GhostResultPanel.activeInHierarchy, Is.False);
            Assert.That(hud.ResultPanel.activeInHierarchy, Is.False);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null,
                "Replay must not leave keyboard/controller focus on the hidden result action.");
        }

        [UnityTest]
        public IEnumerator GhostResult_ResponsiveReflowKeepsNavigationFeedbackAnchored()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.GhostBattle);

            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var flags = System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.Public |
                        System.Reflection.BindingFlags.NonPublic;
            var finish = typeof(GhostBattleFlowController).GetMethod("FinishGhostMatch", flags);
            Assert.That(finish, Is.Not.Null);
            finish.Invoke(flow, new object[] { false });

            var deadline = Time.realtimeSinceStartup + 15f;
            Button playAgain = null;
            Button home = null;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (flow.GhostResultPanel.activeInHierarchy)
                {
                    var buttons = flow.GhostResultPanel.GetComponentsInChildren<Button>(true);
                    playAgain = buttons.SingleOrDefault(button => button.name == "PlayAgainButton");
                    home = buttons.SingleOrDefault(button => button.name == "HomeButton");
                    if (playAgain != null && home != null &&
                        playAgain.IsInteractable() && home.IsInteractable())
                        break;
                }
                yield return null;
            }

            Assert.That(playAgain, Is.Not.Null);
            Assert.That(home, Is.Not.Null);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(playAgain.gameObject));

            var presentationType = typeof(GhostBattleFlowController).Assembly
                .GetType("PolarityBrawl.Runtime.ApprovedGhostResultPresentation");
            Assert.That(presentationType, Is.Not.Null);
            var presentation = flow.GhostResultPanel.GetComponent(presentationType);
            Assert.That(presentation, Is.Not.Null);
            var apply = presentationType.GetMethod("Apply", flags);
            Assert.That(apply, Is.Not.Null);

            foreach (var viewport in new[]
                     {
                         new Vector2Int(1440, 900),
                         new Vector2Int(1024, 1366),
                         new Vector2Int(390, 844),
                         new Vector2Int(844, 390)
                     })
            {
                var canvasScale = GameplayHudPresenter.ExpectedCanvasScale(viewport.x, viewport.y);
                apply.Invoke(presentation, new object[]
                {
                    (float)viewport.x,
                    (float)viewport.y,
                    1f / Mathf.Max(.0001f, canvasScale)
                });
                Canvas.ForceUpdateCanvases();
                for (var frame = 0; frame < 8; frame++) yield return null;

                var playRect = (RectTransform)playAgain.transform;
                var homeRect = (RectTransform)home.transform;
                var playBefore = playRect.anchoredPosition;
                var homeBefore = homeRect.anchoredPosition;

                ExecuteEvents.Execute(playAgain.gameObject,
                    new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Down },
                    ExecuteEvents.moveHandler);
                for (var frame = 0; frame < 8; frame++) yield return null;

                var tolerance = 8f / Mathf.Max(.0001f, canvasScale);
                Assert.That(Vector2.Distance(playRect.anchoredPosition, playBefore),
                    Is.LessThanOrEqualTo(tolerance),
                    $"Play Again snapped after {viewport.x}x{viewport.y} reflow.");
                Assert.That(Vector2.Distance(homeRect.anchoredPosition, homeBefore),
                    Is.LessThanOrEqualTo(tolerance),
                    $"Home snapped after {viewport.x}x{viewport.y} reflow.");
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(home.gameObject));

                ExecuteEvents.Execute(home.gameObject,
                    new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Up },
                    ExecuteEvents.moveHandler);
                for (var frame = 0; frame < 8; frame++) yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(playAgain.gameObject));
            }
        }

        [UnityTest]
        public IEnumerator SavedFlow_StartsOfflineBattleRecordsAndFreezesWithSessionPause()
        {
            var load = SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            while (!load.isDone) yield return null;
            yield return null;

            var controller = Object.FindObjectsByType<GhostBattleFlowController>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
            var session = Object.FindObjectsByType<PolarityArenaSession>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Single();
            var bridge = controller.GetComponent<GhostSessionBridge>();
            controller.ValidateOrThrow();

            controller.StartGhostBattle();
            var deadline = Time.realtimeSinceStartup + 5f;
            while (!controller.MatchRunning && Time.realtimeSinceStartup < deadline) yield return null;
            yield return null;

            Assert.That(controller.MatchRunning, Is.True);
            Assert.That(controller.Mode, Is.EqualTo(GhostBattleMode.GhostBattle));
            Assert.That(controller.LoadedGhostCount, Is.EqualTo(GhostBattleFlowController.ArenaParticipantLimit - 1),
                "The async arena fills every non-local participant slot.");
            Assert.That(controller.ActiveGhostCount, Is.EqualTo(GhostBattleFlowController.ArenaParticipantLimit - 1));
            Assert.That(controller.TimerPanel.activeSelf, Is.False,
                "The async arena intentionally keeps the legacy timer panel hidden; MinimalGameplayHud draws the clock.");
            Assert.That(session.GameplaySimulationActive, Is.True);
            Assert.That(bridge.IsReady, Is.True);
            Assert.That(bridge.Provider, Is.EqualTo("local-mock"));

            var actorRoot = SceneManager.GetActiveScene().GetRootGameObjects()
                .Single(root => root.name == "PB_GHOST_RuntimeActors");
            Assert.That(actorRoot.GetComponentsInChildren<Collider>(true), Is.Empty,
                "Replay ghosts must never participate in local collectible physics.");
            Assert.That(actorRoot.GetComponentsInChildren<Rigidbody>(true), Is.Empty,
                "Replay ghosts must remain visual-only actors.");

            session.Pause();
            var pausedAt = controller.MatchElapsedSeconds;
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(controller.MatchElapsedSeconds, Is.EqualTo(pausedAt).Within(0.0001f));

            session.Resume();
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(controller.MatchElapsedSeconds, Is.GreaterThan(pausedAt));

            controller.StartSolo();
            yield return null;
            yield return null;
            Assert.That(controller.Mode, Is.EqualTo(GhostBattleMode.Solo));
            Assert.That(actorRoot.transform.childCount, Is.EqualTo(0));
            Assert.That(session.GameplaySimulationActive, Is.True);
        }

        [UnityTest]
        public IEnumerator MinimalHud_SoloShowsTenMinuteOwnerLockedCountdown()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.Solo);
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var view = hud.GetComponentInChildren<MinimalGameplayHud>(true);
            view.Refresh();
            var timer = view.GetComponentsInChildren<TMPro.TMP_Text>(true).Single(t => t.name == "GhostCountdown");
            Assert.That(flow.MatchTimerVisible, Is.True);
            Assert.That(timer.gameObject.activeInHierarchy, Is.True);
            Assert.That(flow.MatchSnapshot.Mode, Is.EqualTo(PolarityBrawl.Core.Match.MatchMode.Solo));
            Assert.That(flow.MatchSnapshot.DurationSeconds, Is.EqualTo(600f));
            Assert.That(flow.RemainingSeconds, Is.LessThanOrEqualTo(600f));
            Assert.That(flow.RemainingSeconds, Is.GreaterThan(90f),
                "The Solo countdown must exceed the 90 s async arena envelope.");
            var shown = Mathf.Max(0, Mathf.CeilToInt(flow.RemainingSeconds));
            Assert.That(timer.text,
                Is.EqualTo((shown / 60).ToString("00") + ":" + (shown % 60).ToString("00")));
        }

        [UnityTest]
        public IEnumerator GhostMatch_LocalDefeatRespawnsProtectedAndRejectsDuplicateCommit()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.GhostBattle);
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var session = hud.BoundSession;

            var deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline &&
                   flow.MatchSnapshot.LocalLifePhase != PolarityBrawl.Core.Match.LocalLifePhase.Alive)
                yield return null;
            Assert.That(flow.MatchSnapshot.LocalLifePhase,
                Is.EqualTo(PolarityBrawl.Core.Match.LocalLifePhase.Alive),
                "Match-start protection must expire into Alive.");

            Assert.That(flow.DebugCommitLocalDefeatForValidation(1), Is.True);
            Assert.That(flow.MatchRunning, Is.True, "Local defeat must not end the match.");
            Assert.That(session.LocalPlayerDowned, Is.True);
            Assert.That(flow.MatchSnapshot.LocalLifePhase,
                Is.EqualTo(PolarityBrawl.Core.Match.LocalLifePhase.DefeatedWaitingRespawn));

            var defeats = flow.ArenaDefeats.Count;
            Assert.That(flow.DebugCommitLocalDefeatForValidation(1), Is.False,
                "The same defeated life must reject a duplicate commit.");
            Assert.That(flow.ArenaDefeats.Count, Is.EqualTo(defeats),
                "A rejected defeat must not append a kill record.");

            deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline && session.LocalPlayerDowned)
                yield return null;
            Assert.That(session.LocalPlayerDowned, Is.False, "Respawn must restore the local player.");
            Assert.That(flow.MatchSnapshot.LocalLifePhase,
                Is.EqualTo(PolarityBrawl.Core.Match.LocalLifePhase.SpawnProtected));

            deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline &&
                   flow.MatchSnapshot.LocalLifePhase != PolarityBrawl.Core.Match.LocalLifePhase.Alive)
                yield return null;
            Assert.That(flow.MatchSnapshot.LocalLifePhase,
                Is.EqualTo(PolarityBrawl.Core.Match.LocalLifePhase.Alive));
            Assert.That(flow.MatchRunning, Is.True);
        }

        [UnityTest]
        public IEnumerator SessionRestart_AbandonsRunAndProductRetryCreatesFreshIdentity()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.Solo);
            var frontend = FrontendFlowController.Active;
            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var session = frontend.GetComponent<GameplayHudPresenter>().BoundSession;
            var firstRun = flow.MatchSnapshot.RunId;
            Assert.That(firstRun.IsValid, Is.True);

            session.RestartSession();
            yield return null;
            Assert.That(flow.MatchRunning, Is.False,
                "A raw session restart must abandon the live run identity.");
            Assert.That(flow.MatchSnapshot.RunId.IsValid, Is.False);

            Assert.That(frontend.RestartCurrentRun(), Is.True);
            var deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline &&
                   (!flow.MatchRunning || frontend.Route != FrontendRoute.Match))
                yield return null;
            Assert.That(frontend.Route, Is.EqualTo(FrontendRoute.Match));
            Assert.That(flow.MatchRunning, Is.True);
            Assert.That(flow.MatchSnapshot.RunId.IsValid, Is.True);
            Assert.That(flow.MatchSnapshot.RunId, Is.Not.EqualTo(firstRun),
                "A fresh run must carry a new identity so stale callbacks die with the old one.");
        }

        private static IEnumerator WaitForLocalPhase(GhostBattleFlowController flow,
            PolarityBrawl.Core.Match.LocalLifePhase phase, float timeoutSeconds)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (Time.realtimeSinceStartup < deadline &&
                   flow.MatchSnapshot.LocalLifePhase != phase)
                yield return null;
            Assert.That(flow.MatchSnapshot.LocalLifePhase, Is.EqualTo(phase));
        }

        [UnityTest]
        public IEnumerator GhostMatch_NaturalContactDefeatRespawnsPreservingRunState()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.GhostBattle);
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var session = hud.BoundSession;

            // Scene contract: the serialized envelope is bound to the owner-locked domain constant.
            Assert.That(flow.MatchDurationSeconds,
                Is.EqualTo(PolarityBrawl.Core.Match.MatchRules.AsyncArenaDurationSeconds));
            Assert.That(PolarityBrawl.Core.Match.MatchRules.AsyncArenaDurationSeconds, Is.EqualTo(90f));

            yield return WaitForLocalPhase(flow, PolarityBrawl.Core.Match.LocalLifePhase.Alive, 15f);

            // Give the local run real ledger state to preserve across the defeat.
            Assert.That(session.TryCommitGhostDefeat("fixture-ghost-1", 10), Is.True);
            var scoreBefore = session.ScoreHalfUnits;
            var commitsBefore = session.SuccessfulScoreCommitCount;
            var lifeBefore = flow.MatchSnapshot.LocalLifeId;
            var apertureRootBefore = session.ApertureVisualRoot;
            var participants = new List<ArenaParticipantSnapshot>();

            // Natural physical defeat: shrink the local aperture and park it on a live bot so the
            // real ResolveArenaContacts pipeline commits the defeat — no debug seam involved.
            session.SetApertureDiameterForValidation(0.3f);
            var sizeBefore = session.VisualDiameter;
            var defeatDeadline = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < defeatDeadline && !session.LocalPlayerDowned)
            {
                flow.CopyArenaParticipants(participants);
                var threat = participants.FirstOrDefault(p => !p.IsLocal && p.Alive && !p.Protected);
                if (threat.Source == ArenaParticipantSource.Local) { yield return null; continue; }
                session.SetAperturePositionForValidation(
                    new Vector2(threat.Position.x, threat.Position.z));
                yield return null;
            }
            Assert.That(session.LocalPlayerDowned, Is.True,
                "Natural contact must down the local player through the production pipeline.");
            Assert.That(flow.MatchRunning, Is.True, "Local defeat must not end the match.");
            Assert.That(flow.MatchSnapshot.LocalLifePhase,
                Is.EqualTo(PolarityBrawl.Core.Match.LocalLifePhase.DefeatedWaitingRespawn));
            Assert.That(flow.MatchSnapshot.RespawnRemainingSeconds, Is.EqualTo(3f).Within(0.05f));
            var defeatedAt = flow.MatchElapsedSeconds;

            // Pause inside the respawn window freezes the owned clock.
            session.Pause();
            var frozenRespawn = flow.MatchSnapshot.RespawnRemainingSeconds;
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(flow.MatchSnapshot.RespawnRemainingSeconds, Is.EqualTo(frozenRespawn));
            session.Resume();

            // Exactly 3 s of owned match time to respawn.
            var respawnedAt = -1f;
            var waitDeadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < waitDeadline)
            {
                if (flow.MatchSnapshot.LocalLifePhase == PolarityBrawl.Core.Match.LocalLifePhase.SpawnProtected)
                {
                    respawnedAt = flow.MatchElapsedSeconds;
                    break;
                }
                yield return null;
            }
            Assert.That(respawnedAt, Is.GreaterThan(0f), "Respawn must land on the owned clock.");
            Assert.That(respawnedAt - defeatedAt, Is.EqualTo(3f).Within(0.25f));
            Assert.That(session.LocalPlayerDowned, Is.False);
            Assert.That(flow.MatchSnapshot.ProtectionRemainingSeconds, Is.EqualTo(3f).Within(0.05f));

            // Preservation and identity: same run and slot, a new life, untouched score/size/ledger,
            // and no second player object.
            Assert.That(flow.MatchSnapshot.LocalLifeId, Is.Not.EqualTo(lifeBefore));
            Assert.That(flow.MatchSnapshot.RunId.IsValid, Is.True);
            Assert.That(session.ScoreHalfUnits, Is.EqualTo(scoreBefore));
            Assert.That(flow.MatchSnapshot.ScoreHalfUnits, Is.EqualTo(scoreBefore),
                "The domain score mirror must be preserved too.");
            Assert.That(session.VisualDiameter, Is.EqualTo(sizeBefore).Within(0.001f));
            Assert.That(session.SuccessfulScoreCommitCount, Is.EqualTo(commitsBefore));
            Assert.That(session.ApertureVisualRoot, Is.SameAs(apertureRootBefore),
                "Respawn reuses the existing player object — no clone may appear.");
            flow.CopyArenaParticipants(participants);
            Assert.That(participants.Count, Is.EqualTo(GhostBattleFlowController.ArenaParticipantLimit));
            Assert.That(participants[0].IsLocal, Is.True);
            Assert.That(participants[0].Slot, Is.EqualTo(0));
            Assert.That(participants[0].LifeId, Is.EqualTo(flow.MatchSnapshot.LocalLifeId));
            var apertureBody = session.ApertureVisualRoot.GetComponentInParent<Rigidbody>();
            Assert.That(apertureBody, Is.Not.Null);
            Assert.That(apertureBody.linearVelocity, Is.EqualTo(Vector3.zero));
            Assert.That(apertureBody.angularVelocity, Is.EqualTo(Vector3.zero));

            // Pause inside the protection window freezes it too.
            session.Pause();
            var frozenProtection = flow.MatchSnapshot.ProtectionRemainingSeconds;
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(flow.MatchSnapshot.ProtectionRemainingSeconds, Is.EqualTo(frozenProtection));
            session.Resume();

            // A stale physical contact while protected cannot defeat the new life. The loop runs a
            // fixed, short frame count — well inside the 3 s protection window — so the player is
            // moved clear of every threat before protection can expire mid-assertion.
            var defeatsBefore = flow.ArenaDefeats.Count;
            var protectedLife = flow.MatchSnapshot.LocalLifeId;
            for (var frame = 0;
                 frame < 15 &&
                 flow.MatchSnapshot.LocalLifePhase == PolarityBrawl.Core.Match.LocalLifePhase.SpawnProtected;
                 frame++)
            {
                flow.CopyArenaParticipants(participants);
                var threat = participants.FirstOrDefault(p => !p.IsLocal && p.Alive);
                if (threat.Source != ArenaParticipantSource.Local)
                    session.SetAperturePositionForValidation(
                        new Vector2(threat.Position.x, threat.Position.z));
                yield return null;
            }
            session.SetAperturePositionForValidation(session.SpawnXZ);
            Assert.That(flow.MatchSnapshot.LocalLifeId, Is.EqualTo(protectedLife),
                "Contacts during spawn protection must not retire the new life.");
            Assert.That(flow.ArenaDefeats.Count, Is.EqualTo(defeatsBefore));

            // The exact 3 s protection then expires into Alive with the run still live.
            yield return WaitForLocalPhase(flow, PolarityBrawl.Core.Match.LocalLifePhase.Alive, 15f);
            Assert.That(flow.MatchSnapshot.ProtectionRemainingSeconds, Is.EqualTo(0f));
            Assert.That(flow.MatchRunning, Is.True);
        }

        [UnityTest]
        public IEnumerator GhostMatch_RetryAndQuitCancelPendingRespawn()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.GhostBattle);
            var frontend = FrontendFlowController.Active;
            var hud = frontend.GetComponent<GameplayHudPresenter>();
            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var session = hud.BoundSession;
            yield return WaitForLocalPhase(flow, PolarityBrawl.Core.Match.LocalLifePhase.Alive, 15f);

            var firstRun = flow.MatchSnapshot.RunId;
            Assert.That(flow.DebugCommitLocalDefeatForValidation(1), Is.True);
            Assert.That(flow.MatchSnapshot.LocalLifePhase,
                Is.EqualTo(PolarityBrawl.Core.Match.LocalLifePhase.DefeatedWaitingRespawn));

            Assert.That(frontend.RestartCurrentRun(), Is.True);
            var deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline &&
                   (!flow.MatchRunning || frontend.Route != FrontendRoute.Match))
                yield return null;
            Assert.That(frontend.Route, Is.EqualTo(FrontendRoute.Match));
            Assert.That(flow.MatchRunning, Is.True);
            Assert.That(flow.MatchSnapshot.RunId, Is.Not.EqualTo(firstRun));
            Assert.That(flow.MatchSnapshot.LocalLifePhase,
                Is.EqualTo(PolarityBrawl.Core.Match.LocalLifePhase.SpawnProtected),
                "A fresh run starts protected — the old run's pending respawn is gone.");
            Assert.That(session.LocalPlayerDowned, Is.False);

            // Quit path: a pending respawn must not outlive the abandoned run.
            yield return WaitForLocalPhase(flow, PolarityBrawl.Core.Match.LocalLifePhase.Alive, 15f);
            var secondRun = flow.MatchSnapshot.RunId;
            Assert.That(flow.DebugCommitLocalDefeatForValidation(1), Is.True);
            Assert.That(session.LocalPlayerDowned, Is.True);
            frontend.RequestHomeFromMatch();
            yield return null;
            frontend.ConfirmExitToHome();
            deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline && frontend.Route != FrontendRoute.Home)
                yield return null;
            Assert.That(frontend.Route, Is.EqualTo(FrontendRoute.Home));
            Assert.That(flow.MatchRunning, Is.False);
            Assert.That(flow.MatchSnapshot.RunId.IsValid, Is.False);
            Assert.That(flow.MatchSnapshot.RunId, Is.Not.EqualTo(secondRun));
        }

        [UnityTest]
        public IEnumerator GhostBridge_DropsForeignErrorsAndAbandonedProviderCalls()
        {
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.GhostBattle);
            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var bridge = flow.GetComponent<GhostSessionBridge>();
            Assert.That(bridge.IsReady, Is.True);

            GhostSessionErrorInfo captured = null;
            bridge.Error += error => captured = error;
            // A stale/foreign request id must never reach subscribers.
            bridge.OnAsyncGhostBridgeError(
                "{\"requestId\":\"foreign-stale-999\",\"operation\":\"commit\",\"code\":\"x\",\"message\":\"foreign\",\"recoverable\":true}");
            Assert.That(captured, Is.Null);
            // An empty request id never matches the active session.
            bridge.OnAsyncGhostBridgeError(
                "{\"requestId\":\"\",\"operation\":\"commit\",\"code\":\"x\",\"message\":\"empty\",\"recoverable\":true}");
            Assert.That(captured, Is.Null);
            // Malformed payloads are rejected by the parser, not thrown.
            Assert.DoesNotThrow(() => bridge.OnAsyncGhostBridgeError("not-json"));
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured.Code, Is.EqualTo("invalid-error-callback"));
            captured = null;
            // Foreign transaction/finish callbacks are filtered by request identity too.
            GhostSessionFinishInfo finished = null;
            bridge.OpponentFinished += info => finished = info;
            bridge.OnAsyncGhostBridgeFinish("{\"requestId\":\"foreign\",\"opponentId\":\"x\"}");
            Assert.That(finished, Is.Null);
            bridge.OnAsyncGhostBridgeTransaction(
                "{\"requestId\":\"foreign\",\"opponentId\":\"x\",\"transactions\":[{\"id\":\"t\",\"time\":1,\"payloadJson\":\"{}\"}]}");

            // Abandon the run; the dead session must dispatch nothing to the provider.
            var frontend = FrontendFlowController.Active;
            frontend.RequestHomeFromMatch();
            yield return null;
            frontend.ConfirmExitToHome();
            var deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline && frontend.Route != FrontendRoute.Home)
                yield return null;
            Assert.That(frontend.Route, Is.EqualTo(FrontendRoute.Home));
            Assert.That(flow.MatchRunning, Is.False);
            Assert.That(bridge.IsReady, Is.False, "CancelSession must retire the session readiness.");

            var initDispatched = bridge.InitDispatchCount;
            var commitDispatched = bridge.CommitDispatchCount;
            var pushDispatched = bridge.PushDispatchCount;
            var commit = bridge.Commit("{}");
            var push = bridge.Push("{}");
            Assert.That(commit.IsCompleted && !commit.Result.Success, Is.True);
            Assert.That(push.IsCompleted && !push.Result.Success, Is.True);
            Assert.That(bridge.InitDispatchCount, Is.EqualTo(initDispatched));
            Assert.That(bridge.CommitDispatchCount, Is.EqualTo(commitDispatched));
            Assert.That(bridge.PushDispatchCount, Is.EqualTo(pushDispatched));
        }
    }
}
