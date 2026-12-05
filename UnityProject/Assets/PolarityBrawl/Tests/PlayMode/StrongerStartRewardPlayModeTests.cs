using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Core.Match;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.GhostBattle;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>
    /// R4 voluntary rewarded stronger-start: the Home CTA, honest states, exactly-once consume at
    /// the real Solo run start, Ghost non-consumption, and failed-start grant preservation.
    /// </summary>
    public sealed class StrongerStartRewardPlayModeTests
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";

        private PlayerProfile profileBefore;

        [UnitySetUp]
        public IEnumerator LoadSupportScene()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var prepared = PlayerProfileModel.Copy(profileBefore);
            prepared.tutorialCompleted = true;
            prepared.grants = new PublicationGrant[0];
            PlayerProfileService.ReplaceForTests(prepared);
            PublicationServices.ConsumeStrongerStartForTests = null;
            Time.timeScale = 1f;
            Application.runInBackground = true;
            yield return SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator RestoreProfile()
        {
            PublicationServices.ConsumeStrongerStartForTests = null;
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
            yield break;
        }

        private static void InjectPendingGrant()
        {
            var profile = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            profile.grants = new[]
            {
                new PublicationGrant
                { id = "tx-test-1", placement = "stronger-start", itemId = "diameter-x2" }
            };
            PlayerProfileService.ReplaceForTests(profile);
        }

        private static TMP_Text RewardLabel(HomeSurfaceView home) =>
            home.GetComponent<ApprovedHomePresentation>() == null
                ? null
                : home.GetComponent<ApprovedHomePresentation>()
                    .GetComponentsInChildren<TMP_Text>(true)
                    .FirstOrDefault(t => t.name == "home-ad-label");

        private static string Text(Component flow, UiTextKey key)
        {
            var hud = flow.GetComponent<GameplayHudPresenter>();
            var locale = hud != null && hud.UiLocalization != null
                ? hud.UiLocalization.ActiveLocale
                : UiTextCatalog.FallbackLocale;
            return UiTextCatalog.Get(UiTextCatalog.ResolveLocale(locale), key);
        }

        [UnityTest]
        public IEnumerator HomeCtaExistsAndUnavailableTapKeepsHomeUsable()
        {
            var flow = FrontendFlowController.Active;
            Assert.That(flow, Is.Not.Null);
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Home));

            var controller = flow.GetComponent<StrongerStartRewardController>();
            Assert.That(controller, Is.Not.Null, "The reward CTA controller must self-install on the frontend.");

            var home = flow.GetComponentInChildren<HomeSurfaceView>(true);
            var deadline = Time.realtimeSinceStartup + 5f;
            while (RewardLabel(home) == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            var presentation = home.GetComponent<ApprovedHomePresentation>();
            Assert.That(presentation, Is.Not.Null);
            Assert.That(presentation.RewardButton, Is.Not.Null, "The approved home-ad slot must exist.");
            Assert.That(RewardLabel(home), Is.Not.Null, "The baked reward label must exist.");

            while (controller.State != StrongerStartRewardController.CtaState.Unavailable &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(controller.State, Is.EqualTo(StrongerStartRewardController.CtaState.Unavailable),
                "The Editor has no rewarded provider; the CTA must show the honest state.");
            Assert.That(presentation.RewardButton.interactable, Is.True,
                "An unavailable provider still answers a tap with a notice, never a block.");

            presentation.RewardButton.onClick.Invoke();
            yield return null;
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Home));
            Assert.That(controller.RequestInFlight, Is.False);
            Assert.That(home.Notice.text,
                Is.EqualTo(Text(flow, UiTextKey.RewardUnavailable)));
            Assert.That(PlayerProfileService.Profile.grants.Length, Is.EqualTo(0),
                "An unavailable provider must never grant.");
        }

        [UnityTest]
        public IEnumerator PendingGrantRendersArmedAndTapExplainsWithoutRequesting()
        {
            var flow = FrontendFlowController.Active;
            var home = flow.GetComponentInChildren<HomeSurfaceView>(true);
            var controller = flow.GetComponent<StrongerStartRewardController>();
            InjectPendingGrant();
            yield return null;
            yield return null;

            Assert.That(controller.State, Is.EqualTo(StrongerStartRewardController.CtaState.Armed));
            var deadline = Time.realtimeSinceStartup + 5f;
            while (RewardLabel(home) == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(RewardLabel(home).text,
                Is.EqualTo(Text(flow, UiTextKey.RewardStrongerStartArmedLabel)),
                "The armed label must name the reward on the baked slot.");

            var presentation = home.GetComponent<ApprovedHomePresentation>();
            presentation.RewardButton.onClick.Invoke();
            yield return null;
            Assert.That(controller.RequestInFlight, Is.False,
                "An armed tap explains; it never issues a second reward request.");
            Assert.That(home.Notice.text,
                Is.EqualTo(Text(flow, UiTextKey.RewardStrongerStartArmed)));
            Assert.That(PlayerProfileModel.HasPendingStrongerStart(PlayerProfileService.Profile),
                Is.True, "The armed boost survives until a Solo run consumes it.");
        }

        [UnityTest]
        public IEnumerator SoloStartConsumesExactlyOnceAndFailedStartPreservesGrant()
        {
            var flow = FrontendFlowController.Active;
            var ghost = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var session = Object.FindFirstObjectByType<PolarityArenaSession>();
            Assert.That(ghost, Is.Not.Null);
            Assert.That(session, Is.Not.Null);
            InjectPendingGrant();

            var consumedRunIds = new List<string>();
            PublicationServices.ConsumeStrongerStartForTests = runId =>
            {
                // Provider double: consume once, durably mark the receipt like the JS store does.
                if (consumedRunIds.Count > 0 ||
                    !PlayerProfileModel.HasPendingStrongerStart(PlayerProfileService.Profile))
                    return false;
                consumedRunIds.Add(runId);
                var p = PlayerProfileModel.Copy(PlayerProfileService.Profile);
                foreach (var g in p.grants)
                    if (g.placement == "stronger-start" && string.IsNullOrEmpty(g.consumedBy))
                        g.consumedBy = runId;
                PlayerProfileService.ReplaceForTests(p);
                return true;
            };

            // Failed preparation (no completion target) must not consume the confirmed grant.
            ghost.CompletionTargetProviderForTests = new DenyCompletionTarget();
            LogAssert.Expect(LogType.Error,
                "PB match completion target unavailable; match run not started.");
            ghost.StartSolo();
            Assert.That(consumedRunIds.Count, Is.EqualTo(0),
                "A start that cannot create a run must never consume the grant.");
            Assert.That(PlayerProfileModel.HasPendingStrongerStart(PlayerProfileService.Profile),
                Is.True);
            ghost.CompletionTargetProviderForTests = null;

            // A valid Solo start consumes the armed boost exactly once.
            ghost.StartSolo();
            var expectedBonus = GrowthCurve.ThresholdHalfUnitsFor(session.GrowthProfile)[1];
            Assert.That(consumedRunIds.Count, Is.EqualTo(1));
            Assert.That(consumedRunIds[0], Does.StartWith("solo-run-"));
            Assert.That(session.ScoreHalfUnits, Is.EqualTo(expectedBonus),
                "The consumed boost applies the level-2 start score.");
            Assert.That(PlayerProfileModel.HasPendingStrongerStart(PlayerProfileService.Profile),
                Is.False, "The provider-side consume is durable: the boost is spent.");

            // A second run cannot re-apply the spent receipt (refresh/replay safety).
            ghost.StartSolo();
            Assert.That(session.ScoreHalfUnits, Is.EqualTo(0),
                "A consumed grant must not re-arm on the next run.");
            Assert.That(consumedRunIds.Count, Is.EqualTo(1),
                "The provider reports the receipt as already consumed.");
            yield return null;
        }

        [UnityTest]
        public IEnumerator GhostBattleNeverConsumesTheSoloBoost()
        {
            var flow = FrontendFlowController.Active;
            var ghost = Object.FindFirstObjectByType<GhostBattleFlowController>();
            InjectPendingGrant();

            var consumeCalls = 0;
            PublicationServices.ConsumeStrongerStartForTests = _ => { consumeCalls++; return true; };

            ghost.StartGhostBattle();
            yield return null;
            yield return null;
            Assert.That(consumeCalls, Is.EqualTo(0),
                "Ghost/async runs never consume the Solo-only stronger-start reward.");
            Assert.That(PlayerProfileModel.HasPendingStrongerStart(PlayerProfileService.Profile),
                Is.True);
        }

        private sealed class DenyCompletionTarget : IMatchCompletionTargetProvider
        {
            public bool TryGetTarget(string stableMapId, GrowthProfileId profile,
                out int targetHalfUnits)
            {
                targetHalfUnits = 0;
                return false;
            }
        }
    }
}
