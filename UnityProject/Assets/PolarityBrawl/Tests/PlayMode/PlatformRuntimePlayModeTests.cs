using System.Collections;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>
    /// R6 platform lifecycle on the production scene: duplicate/late/malformed SDK
    /// callbacks are dropped, suspend reasons aggregate (the ad-during-hidden edge),
    /// audio and the match clock freeze/resume exactly, PlatformPause stays out of the
    /// host gameplay projection, and a provider reward request is bounded even when its
    /// callback never arrives.
    /// </summary>
    public sealed class PlatformRuntimePlayModeTests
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
            PublicationServices.RequestRewardDispatchForTests = null;
            PublicationServices.RewardRequestTimeoutOverrideForTests = -1f;
#endif
            AudioListener.pause = false;
            Time.timeScale = 1f;
            Application.runInBackground = true;
            yield return SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator RestoreState()
        {
#if UNITY_EDITOR
            PublicationServices.RequestRewardDispatchForTests = null;
            PublicationServices.RewardRequestTimeoutOverrideForTests = -1f;
#endif
            AudioListener.pause = false;
            Time.timeScale = 1f;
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

        private static IEnumerator StartMatchOnDowntown()
        {
            PlayerProfileService.SetSelection(null, "downtown");
            var home = FrontendFlowController.Active.GetComponentInChildren<HomeSurfaceView>(true);
            Assert.That(home, Is.Not.Null);
            home.StartButton.onClick.Invoke();
            yield return WaitForActiveScene(CityMapSceneCatalog.DowntownScenePath, 30f);
            yield return WaitForRoute(FrontendRoute.Match, 30f);
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            Assert.That(hud.BoundSession, Is.Not.Null);
            Assert.That(hud.BoundSession.PresentationState,
                Is.EqualTo(ArenaPresentationState.Playing));
        }

        [UnityTest]
        public IEnumerator DuplicateAndMalformedInitCallbacks_AreDropped()
        {
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            var platform = hud.PlatformRuntime;
            Assert.That(platform, Is.Not.Null);
            Assert.That(platform.Current.Initialized, Is.True,
                "The browser fallback must initialize the gate when no SDK answers.");
            Assert.That(platform.Current.Provider, Is.EqualTo(PlatformRuntimeProvider.BrowserFallback));

            var revision = platform.Current.Revision;
            platform.OnPlatformInitialized("{\"provider\":\"yandex\",\"locale\":\"ru\"}");
            platform.OnPlatformInitialized("{malformed json");
            Assert.That(platform.Current.Revision, Is.EqualTo(revision),
                "Late/duplicate/malformed init callbacks must be dropped at the once-only gate.");
            Assert.That(platform.Current.Provider, Is.EqualTo(PlatformRuntimeProvider.BrowserFallback));
            yield return null;
        }

        [UnityTest]
        public IEnumerator SuspendAggregation_AdDuringHiddenRequiresAllReasonsClear()
        {
            yield return StartMatchOnDowntown();
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            var platform = hud.PlatformRuntime;
            var session = hud.BoundSession;
            Assert.That(session.GameplaySimulationActive, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(1f));
            var audioBefore = AudioListener.pause;

            platform.OnBrowserVisibilityChanged("hidden");
            Assert.That(session.PlatformSuspended, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(0f), "Suspend must freeze the match clock.");
            Assert.That(AudioListener.pause, Is.True, "Suspend must pause the audio listener.");

            // Ad opens while hidden; visibility returning alone must not resume the session.
            platform.OnRewardedAdPauseChanged("1");
            platform.OnBrowserVisibilityChanged("visible");
            Assert.That(platform.Current.Suspended, Is.True);
            Assert.That(session.PlatformSuspended, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(0f));
            Assert.That(AudioListener.pause, Is.True);

            platform.OnRewardedAdPauseChanged("0");
            Assert.That(platform.Current.Suspended, Is.False);
            Assert.That(session.GameplaySimulationActive, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(1f));
            Assert.That(AudioListener.pause, Is.EqualTo(audioBefore),
                "Resume must restore the audio listener to its pre-suspend state.");
        }

        [UnityTest]
        public IEnumerator PlatformPause_StaysOutOfHostGameplayProjection()
        {
            yield return StartMatchOnDowntown();
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            var platform = hud.PlatformRuntime;
            var session = hud.BoundSession;

            // The playing state already requested gameplay; the projection is live.
            Assert.That(platform.Current.HostGameplayActive, Is.True);
            var publications = platform.GameplayPublicationCount;

            platform.OnPlatformPauseRequested("sdk");
            Assert.That(platform.Current.Suspended, Is.True);
            Assert.That(session.PlatformSuspended, Is.True);
            Assert.That(platform.Current.HostGameplayActive, Is.True,
                "The SDK owns its own stop marker; the host projection must not echo it.");
            Assert.That(platform.GameplayPublicationCount, Is.EqualTo(publications),
                "An SDK-owned pause must not publish a host gameplay transition.");

            platform.OnPlatformResumeRequested("sdk");
            Assert.That(platform.Current.Suspended, Is.False);
            Assert.That(session.GameplaySimulationActive, Is.True);
        }

        [UnityTest]
        public IEnumerator RewardRequest_CompletesOnce_DuplicateAndMalformedCallbacksDropped()
        {
            var services = PublicationServices.Instance;
            Assert.That(services, Is.Not.Null);
            // Drive the real provider-snapshot callback so the request guard passes.
            services.OnPublicationChanged(JsonUtility.ToJson(new PublicationSnapshot
            {
                status = new PublicationStatus
                {
                    initialized = true, storage = "local", cloud = "unavailable",
                    ad = "available", error = ""
                },
                profile = new PublicationProfile()
            }));
            Assert.That(services.Current.status.storage, Is.EqualTo("local"));

            string capturedRequest = null;
            PublicationServices.RequestRewardDispatchForTests =
                (receiver, requestId, placement, item) => capturedRequest = requestId;
            var task = services.RequestRewardAsync("appearance", "skin-x", true);
            Assert.That(capturedRequest, Is.Not.Null);

            var resultJson = JsonUtility.ToJson(new PublicationRewardResult
            {
                requestId = capturedRequest, state = "success", transactionId = "tx-1"
            });
            services.OnPublicationReward(resultJson);
            services.OnPublicationReward(resultJson);   // duplicate must be dropped
            services.OnPublicationReward("{malformed"); // malformed must be dropped
            services.OnPublicationReward(JsonUtility.ToJson(new PublicationRewardResult
            {
                requestId = "foreign-request", state = "success"
            }));                                        // unknown requestId dropped

            Assert.That(task.IsCompleted, Is.True);
            Assert.That(task.Result.state, Is.EqualTo("success"));
            Assert.That(task.Result.transactionId, Is.EqualTo("tx-1"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator RewardRequest_WatchdogBoundsALostCallback()
        {
            var services = PublicationServices.Instance;
            Assert.That(services, Is.Not.Null);
            services.OnPublicationChanged(JsonUtility.ToJson(new PublicationSnapshot
            {
                status = new PublicationStatus
                {
                    initialized = true, storage = "local", cloud = "unavailable",
                    ad = "available", error = ""
                },
                profile = new PublicationProfile()
            }));

            string capturedRequest = null;
            PublicationServices.RequestRewardDispatchForTests =
                (receiver, requestId, placement, item) => capturedRequest = requestId;
            PublicationServices.RewardRequestTimeoutOverrideForTests = 0.05f;

            var task = services.RequestRewardAsync("stronger-start", "boost", true);
            Assert.That(capturedRequest, Is.Not.Null);

            // Single-flight guard: a second request while one is pending is rejected at once.
            var concurrent = services.RequestRewardAsync("stronger-start", "boost", true);
            Assert.That(concurrent.Result.state, Is.EqualTo("unavailable"));

            // The provider never answers; the watchdog must resolve it failed, not hang.
            var deadline = Time.realtimeSinceStartup + 10f;
            while (!task.IsCompleted && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(task.IsCompleted, Is.True, "The watchdog never expired the request.");
            Assert.That(task.Result.state, Is.EqualTo("failed"));
            Assert.That(task.Result.error, Is.EqualTo("callback-timeout"));

            // A late callback after expiry is a drop, not a resurrected success.
            services.OnPublicationReward(JsonUtility.ToJson(new PublicationRewardResult
            {
                requestId = capturedRequest, state = "success", transactionId = "late"
            }));
            yield return null;
        }
    }
}
