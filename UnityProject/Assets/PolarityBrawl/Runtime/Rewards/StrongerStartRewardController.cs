using System;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Voluntary stronger-start CTA on Home. It owns only request state and presentation of the
    /// existing approved `home-ad` slot: the provider callback alone creates the grant, the
    /// durable profile receipt alone arms the button, and consume happens where the Solo run
    /// actually starts (GhostBattleFlowController). A tap while armed or while the provider is
    /// unavailable only explains; it never grants and never touches the free Start.
    /// </summary>
    [DefaultExecutionOrder(2000)]
    [DisallowMultipleComponent]
    public sealed class StrongerStartRewardController : MonoBehaviour
    {
        internal const string Placement = "stronger-start";
        internal const string BenefitItemId = "diameter-x2";

        internal enum CtaState
        {
            Offer = 0,
            Requesting = 1,
            Armed = 2,
            Unavailable = 3
        }

        private FrontendFlowController frontend;
        private HomeSurfaceView home;
        private ApprovedHomePresentation presentation;
        private UiLocalizationController localization;
        private PublicationServices services;
        private UnityEngine.UI.Button rewardButton;
        private bool requestInFlight;
        private bool rewardHooked;
        private CtaState appliedState = (CtaState)(-1);

        internal CtaState State => Evaluate();
        internal bool RequestInFlight => requestInFlight;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterSceneBootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void BootstrapInitialScene() => EnsureInstalled(SceneManager.GetActiveScene());

        private static void OnSceneLoaded(Scene scene, LoadSceneMode _) => EnsureInstalled(scene);

        private static void EnsureInstalled(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || !CityMapSceneCatalog.IsCatalogScene(scene.path)) return;
            foreach (var sceneRoot in scene.GetRootGameObjects())
            {
                var flow = sceneRoot.GetComponentInChildren<FrontendFlowController>(true);
                if (flow == null || flow.GetComponent<StrongerStartRewardController>() != null) continue;
                flow.gameObject.AddComponent<StrongerStartRewardController>();
            }
        }

        private void Start()
        {
            frontend = GetComponent<FrontendFlowController>();
            home = GetComponentInChildren<HomeSurfaceView>(true);
            var hud = GetComponent<GameplayHudPresenter>();
            localization = hud == null ? null : hud.UiLocalization;
            if (localization != null) localization.LocaleChanged += RefreshCta;
            PlayerProfileService.Changed += OnProfileChanged;
        }

        private void Update()
        {
            if (services == null) BindServices();
            if (!rewardHooked) TryHookRewardButton();
            var state = Evaluate();
            if (state != appliedState) ApplyState(state);
        }

        private void OnDestroy()
        {
            if (localization != null) localization.LocaleChanged -= RefreshCta;
            PlayerProfileService.Changed -= OnProfileChanged;
            if (services != null) services.Changed -= OnPublicationChanged;
            if (rewardButton != null) rewardButton.onClick.RemoveListener(OnRewardRequested);
        }

        private void BindServices()
        {
            services = PublicationServices.Instance;
            if (services != null) services.Changed += OnPublicationChanged;
        }

        private void TryHookRewardButton()
        {
            if (presentation == null)
            {
                if (home == null) return;
                presentation = home.GetComponent<ApprovedHomePresentation>();
                if (presentation == null) return;
            }
            rewardButton = presentation.RewardButton;
            if (rewardButton == null) return;
            rewardButton.onClick.AddListener(OnRewardRequested);
            rewardHooked = true;
            appliedState = (CtaState)(-1);
        }

        private void OnProfileChanged(PlayerProfile _) => RefreshCta();
        private void OnPublicationChanged(PublicationSnapshot _) => RefreshCta();
        private void RefreshCta() => appliedState = (CtaState)(-1);

        private CtaState Evaluate()
        {
            if (requestInFlight) return CtaState.Requesting;
            if (PlayerProfileModel.HasPendingStrongerStart(PlayerProfileService.Profile))
                return CtaState.Armed;
            var snapshot = services == null ? null : services.Current;
            return snapshot != null && snapshot.status.ad == "available" &&
                   snapshot.status.storage == "local"
                ? CtaState.Offer
                : CtaState.Unavailable;
        }

        private void ApplyState(CtaState state)
        {
            appliedState = state;
            if (rewardButton != null) rewardButton.interactable = state != CtaState.Requesting;
            presentation?.SetRewardArmed(state == CtaState.Armed,
                localization == null
                    ? UiTextCatalog.Get(UiTextCatalog.FallbackLocale, UiTextKey.RewardStrongerStartArmedLabel)
                    : localization.Get(UiTextKey.RewardStrongerStartArmedLabel));
        }

        private void OnRewardRequested()
        {
            if (frontend == null || frontend.Route != FrontendRoute.Home || requestInFlight) return;
            switch (Evaluate())
            {
                case CtaState.Armed:
                    frontend.PostRouteNotice(UiTextKey.RewardStrongerStartArmed);
                    return;
                case CtaState.Offer:
                    RequestAsync();
                    return;
                default:
                    frontend.PostRouteNotice(UiTextKey.RewardUnavailable);
                    return;
            }
        }

        private async void RequestAsync()
        {
            requestInFlight = true;
            RefreshCta();
            PublicationRewardResult result;
            try
            {
                result = await services.RequestRewardAsync(Placement, BenefitItemId, true);
            }
            catch (Exception)
            {
                result = null;
            }
            requestInFlight = false;
            if (this == null || frontend == null) return;
            // Only the provider's confirmed onRewarded creates a grant; the receipt reaches the
            // profile through the publication snapshot merge. Nothing here grants locally, and
            // every non-success outcome — cancel, close, error, unavailable — is stated honestly.
            frontend.PostRouteNotice(result != null && result.Succeeded
                ? UiTextKey.RewardStrongerStartArmed
                : UiTextKey.RewardNotGranted);
            RefreshCta();
        }
    }
}
