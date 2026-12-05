using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    public enum FrontendRoute
    {
        Boot = 0,
        Home = 1,
        Appearance = 2,
        Arena = 3,
        PreparingMatch = 4,
        PreparationFailed = 5,
        Match = 6,
        PausedMatch = 7,
        ExitConfirmation = 8,
        Tutorial = 9
    }

    public enum FrontendMatchMode
    {
        Solo = 0,
        GhostBattle = 1
    }

    public enum FrontendCatalogRoute
    {
        Appearance = 0,
        Arena = 1
    }

    /// <summary>
    /// Registration seam for the later catalog slices. A registered surface owns only its own
    /// presentation; all route and match lifetime decisions stay in FrontendFlowController.
    /// </summary>
    public interface IFrontendCatalogPresentation
    {
        bool IsAvailable { get; }
        Selectable InitialSelection { get; }
        void Show(Action requestClose);
        void Hide();
    }

    [DefaultExecutionOrder(-2000)]
    [DisallowMultipleComponent]
    public sealed partial class FrontendFlowController : MonoBehaviour, CityMaps.ICityMapHomeStateParticipant
    {
        public string CityMapStateKey => "home-surface-session-v1";
        public string CaptureCityMapHomeState() => savedHome == null ? null : savedHome.CaptureSessionState();
        public void RestoreCityMapHomeState(string state)
        {
            if (savedHome != null) savedHome.RestoreSessionState(state);
        }

        public const float PhoneGameplayHomeWidthCss = 64f;
        public const float WideGameplayHomeWidthCss = 104f;
        public const float PhoneLongQaGameplayHomeWidthCss = 160f;
        public const float WideLongQaGameplayHomeWidthCss = 280f;
        public const float GameplayHeaderGapCss = 12f;
        public const float GhostPreparationTimeoutSeconds = 20f;

        private static readonly Color32 BackdropColor = new Color32(66, 83, 91, 238);
        private static readonly Color32 BackdropAccent = new Color32(255, 255, 255, 255);
        private static readonly Color32 PaperColor = new Color32(255, 255, 255, 255);
        private static readonly Color32 PaperMutedColor = new Color32(244, 247, 250, 255);
        private static readonly Color32 InkColor = new Color32(9, 10, 71, 255);
        private static readonly Color32 WhiteColor = new Color32(255, 255, 255, 255);
        private static readonly Color32 PrimaryColor = new Color32(12, 181, 234, 255);
        private static readonly Color32 SelectedColor = new Color32(214, 244, 255, 255);
        private static readonly Color32 DangerColor = new Color32(221, 112, 96, 255);
        private static readonly Color32 DimColor = new Color32(12, 22, 54, 168);

        private sealed class RuntimeButtonVisual
        {
            internal Button Button;
            internal RectTransform Rect;
            internal Text Label;
            internal Image Body;
            internal Image StructuralOutline;
            internal Image Shadow;
            internal FriendlyPauseSelectableFeedback Feedback;

            internal void SetPresentation(Color bodyColor, Color labelColor)
            {
                Label.color = labelColor;
                Feedback.SetBaseTint(bodyColor);
            }
        }

        private readonly Dictionary<FrontendCatalogRoute, IFrontendCatalogPresentation> catalogPresentations =
            new Dictionary<FrontendCatalogRoute, IFrontendCatalogPresentation>();
        private readonly List<FriendlyPauseSelectableFeedback> runtimeFeedback =
            new List<FriendlyPauseSelectableFeedback>();

        private GameplayHudPresenter hud;
        private PolarityArenaSession session;
        private GhostBattleFlowController ghostFlow;
        private UiLocalizationController localization;
        private RectTransform safeAreaRoot;

        private Sprite roundedSprite;
        private Sprite outlineSprite;
        private Sprite highlightSprite;
        private Font displayFont;
        private Font strongFont;
        private Font bodyFont;

        private RectTransform homeLayer;
        private Image fullScreenBackdrop;
        private Image fullScreenExitGutterDim;
        private HomeSurfaceView savedHome;
        private CanvasGroup homeContentGroup;
        private bool homeSettingsOpen;
        private Color homeSettingsPreviousDim;
        private Material homeSettingsBlurMaterial;
        private Sprite homeSettingsBaseBackdropSprite;
        private Sprite homeSettingsCaptureSprite;
        private Texture2D homeSettingsCaptureTexture;
        private Coroutine homeSettingsCaptureRoutine;
        private bool homeSettingsModalShown;
        public bool HomeSettingsOpen => homeSettingsOpen;
        private RuntimeButtonVisual startButton;
        private RuntimeButtonVisual appearanceButton;
        private RuntimeButtonVisual arenaButton;
        private TMPro.TMP_Text routeNotice;
        private UiTextKey? routeNoticeKey;
        private double routeNoticeExpiresAt;

        private RectTransform preparationLayer;
        private RectTransform preparationCard;
        private Text preparationTitle;
        private Text preparationBody;
        private RuntimeButtonVisual preparationCancelButton;
        private RuntimeButtonVisual preparationRetryButton;
        private RuntimeButtonVisual preparationHomeButton;

        private RectTransform exitLayer;
        private RectTransform exitCard;
        private Text exitTitle;
        private Text exitBody;
        private RuntimeButtonVisual exitCancelButton;
        private RuntimeButtonVisual exitConfirmButton;
        private RuntimeButtonVisual gameplayHomeButton;

        private FrontendRoute route = FrontendRoute.Boot;
        private FrontendRoute exitSourceRoute = FrontendRoute.Match;
        private FrontendMatchMode selectedMode = FrontendMatchMode.Solo;
        private FrontendMatchMode capturedStartMode = FrontendMatchMode.Solo;
        private IFrontendCatalogPresentation activeCatalog;
        private int transitionGeneration;
        private int nextRunId = 1;
        private int pendingRunId;
        private int currentRunId;
        private Vector2Int lastScreenSize;
        private Rect lastSafeArea;
        private float lastDevicePixelRatio;
        private bool lastMobileLayout;
        private bool initialized;
        private GameplayCornerHud cornerHud;
        private FirstMatchTutorialPresentation tutorial;

        public static FrontendFlowController Active { get; private set; }
        public static bool HasActiveInstance => Active != null && Active.enabled;

        public FrontendRoute Route => route;
        public FrontendMatchMode SelectedMode => selectedMode;
        public FrontendMatchMode CapturedStartMode => capturedStartMode;
        public int CurrentRunId => currentRunId;
        public int PendingRunId => pendingRunId;
        public int TransitionGeneration => transitionGeneration;
        public bool IsPreparing => route == FrontendRoute.PreparingMatch;
        public bool IsExitConfirmationVisible => route == FrontendRoute.ExitConfirmation;
        public bool HasActiveCatalog => activeCatalog != null;
        public bool GameplayHomeVisible => cornerHud != null ? cornerHud.HomeVisible : gameplayHomeButton != null &&
                                             gameplayHomeButton.Button.gameObject.activeInHierarchy;

        private void Awake()
        {
            if (Active != null && Active != this)
            {
                Debug.LogError("PB FRONTEND duplicate routing owner disabled.", this);
                enabled = false;
                return;
            }

            Active = this;
            hud = GetComponent<GameplayHudPresenter>();
            ValidateOrThrow();
            safeAreaRoot = hud.SafeAreaFitter.transform as RectTransform;
            CacheVisualResources();
            BuildRuntimeHierarchy();
            ApplyRoutePresentation();
        }

        private void Start()
        {
            if (!enabled) return;
            session = hud.BoundSession != null
                ? hud.BoundSession
                : FindFirstObjectByType<PolarityArenaSession>();
            ghostFlow = FindFirstObjectByType<GhostBattleFlowController>();
            localization = hud.UiLocalization;
            tutorial = GetComponentInChildren<FirstMatchTutorialPresentation>(true);
            tutorial?.Bind(hud);
            if (localization != null) localization.LocaleChanged += RefreshLocalizedUi;
            savedHome.Bind(this, hud, session, ghostFlow);
            RegisterRuntimeAccessibility();
            RefreshLocalizedUi();
            SetSelectedMode(HomeModeSelector.RememberedMode);
            cornerHud = gameObject.AddComponent<GameplayCornerHud>();
            cornerHud.Initialize(hud, this, ghostFlow);
            initialized = true;
            EnterHome(true);
        }

        private void OnDestroy()
        {
            ReleaseHomeSettingsCapture();
            if (homeSettingsBlurMaterial != null) Destroy(homeSettingsBlurMaterial);
            if (localization != null) localization.LocaleChanged -= RefreshLocalizedUi;
            if (Active == this) Active = null;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus) return;
            hud?.MobileControls?.ResetInput();
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused) return;
            hud?.MobileControls?.ResetInput();
        }

        private void Update()
        {
            if (!initialized) return;
            if (routeNoticeKey.HasValue && Time.unscaledTimeAsDouble >= routeNoticeExpiresAt)
                SetRouteNotice(null);
            ApplyResponsiveLayout(false);
            SynchronizeMatchPresentationState();
            UpdateGameplayHomeVisibility();

            // The session consumes Back while it is enabled. Frontend-owned states disable the
            // session, so they handle Back directly without creating a double transition.
            if ((session == null || !session.enabled || route == FrontendRoute.Tutorial) && Input.GetKeyDown(KeyCode.Escape))
                TryHandleBack();
        }

        public void ValidateOrThrow()
        {
            var targetHud = GetComponent<GameplayHudPresenter>();
            var targetPause = GetComponent<FriendlyPauseMenuController>();
            if (targetHud == null || targetPause == null || targetHud.SafeAreaFitter == null)
                throw new InvalidOperationException(
                    "Frontend routing must be saved on the HUD root with Pause and SafeArea dependencies.");
            if (GetComponents<FrontendFlowController>().Length != 1)
                throw new InvalidOperationException("The HUD must contain exactly one frontend routing owner.");
            if (GhostPreparationTimeoutSeconds < 5f || GameplayHeaderGapCss < 8f)
                throw new InvalidOperationException("Frontend transition constants are outside the safe contract.");
            foreach (var key in new[]
                     {
                         UiTextKey.Home, UiTextKey.Appearance, UiTextKey.Arena, UiTextKey.Start,
                         UiTextKey.Selected, UiTextKey.PreparingMatch, UiTextKey.PreparationFailed,
                         UiTextKey.EndRunTitle, UiTextKey.EndRunConfirm
                     })
                if (string.IsNullOrWhiteSpace(UiTextCatalog.Get(UiTextCatalog.FallbackLocale, key)))
                    throw new InvalidOperationException("Frontend localization is incomplete for " + key + ".");
        }

        public static bool TryRequestHomeFromPause()
        {
            if (!HasActiveInstance) return false;
            Active.RequestHomeFromMatch();
            return true;
        }

        public static bool TryReturnHomeFromGhostResult()
        {
            if (!HasActiveInstance) return false;
            Active.ReturnHomeFromCompletedRun();
            return true;
        }

        public static bool TryReplayGhostBattleFromResult()
        {
            if (!HasActiveInstance) return false;
            Active.StartFreshMode(FrontendMatchMode.GhostBattle, "ghost-result-replay");
            return true;
        }

        public static float GameplayHomeWidthCss(bool compact, string locale)
        {
            var longQa = string.Equals(locale, UiTextCatalog.LongQaLocale,
                StringComparison.Ordinal);
            return longQa
                ? compact ? PhoneLongQaGameplayHomeWidthCss : WideLongQaGameplayHomeWidthCss
                : compact ? PhoneGameplayHomeWidthCss : WideGameplayHomeWidthCss;
        }

        public void RegisterCatalogPresentation(FrontendCatalogRoute catalog,
            IFrontendCatalogPresentation presentation)
        {
            if (presentation == null)
            {
                catalogPresentations.Remove(catalog);
                return;
            }
            catalogPresentations[catalog] = presentation;
        }

        public void SetSelectedMode(FrontendMatchMode mode)
        {
            if (route != FrontendRoute.Home && initialized) return;
            selectedMode = mode;
            SetRouteNotice(null);
            ConfigureHomeNavigation();
        }

        public void OpenAppearance()
        {
            OpenCatalog(FrontendCatalogRoute.Appearance);
        }

        public void OpenArena()
        {
            OpenCatalog(FrontendCatalogRoute.Arena);
        }

        public void CloseCatalog()
        {
            if (route != FrontendRoute.Appearance && route != FrontendRoute.Arena) return;
            var closingRoute = route;
            activeCatalog?.Hide();
            activeCatalog = null;
            SetRoute(FrontendRoute.Home, "catalog-close");
            ApplyRoutePresentation();
            Select(closingRoute == FrontendRoute.Appearance
                ? appearanceButton.Button
                : arenaButton.Button);
        }

        public void BeginStartRequest()
        {
            if (route != FrontendRoute.Home || homeSettingsOpen || (savedHome.HasFocusedName &&
                (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space)))) return;

            if (savedHome.GetComponent<ApprovedHomePresentation>() != null) savedHome.ConfirmName();
            var cityMaps = GetComponent<CityMaps.CityMapCatalogController>();
            if (cityMaps != null && cityMaps.TryStartDefaultMap()) return;

            SetRouteNotice(null);
            capturedStartMode = selectedMode;
            pendingRunId = nextRunId++;
            var generation = ++transitionGeneration;
            SetRoute(FrontendRoute.PreparingMatch, "start-captured");
            ShowPreparation(false);
            ApplyRoutePresentation();
            Debug.Log($"PB FRONTEND start-captured generation={generation} run={pendingRunId} " +
                      $"mode={capturedStartMode}");

            if (session == null || ghostFlow == null)
            {
                ShowPreparationFailure("frontend-dependency-missing");
                return;
            }

            if (capturedStartMode == FrontendMatchMode.Solo)
            {
                ghostFlow.StartSolo();
                if (session.enabled && session.PresentationState == ArenaPresentationState.Playing)
                    EnterMatch(generation);
                else
                    ShowPreparationFailure("solo-start-rejected");
                return;
            }

            ghostFlow.StartGhostBattle();
            LoadingScreenPresentation.Show(localization?.ActiveLocale);
            StartCoroutine(WaitForGhostPreparation(generation));
        }

        public void ReportDefaultMapStartFailure(string detail)
        {
            if (route != FrontendRoute.Home) return;
            SetRouteNotice(UiTextKey.ArenaUnavailable);
            Select(startButton.Button);
            Debug.LogWarning("PB FRONTEND Downtown default start unavailable: " + detail, this);
        }

        public void CancelPreparation()
        {
            if (route != FrontendRoute.PreparingMatch) return;
            LoadingScreenPresentation.Cancel();
            transitionGeneration++;
            pendingRunId = 0;
            ghostFlow?.CancelForFrontendNavigation();
            EnterHome(false);
        }

        public void RetryPreparation()
        {
            if (route != FrontendRoute.PreparationFailed) return;
            SetRoute(FrontendRoute.Home, "preparation-retry");
            ApplyRoutePresentation();
            BeginStartRequest();
        }

        public void RequestHomeFromMatch()
        {
            if (currentRunId <= 0 || session == null) return;
            if (route == FrontendRoute.ExitConfirmation) return;
            if (route != FrontendRoute.Match && route != FrontendRoute.PausedMatch)
            {
                if (session.PresentationState == ArenaPresentationState.Result)
                {
                    ReturnHomeFromCompletedRun();
                    return;
                }
                return;
            }

            exitSourceRoute = session.PresentationState == ArenaPresentationState.Playing
                ? FrontendRoute.Match
                : FrontendRoute.PausedMatch;
            if (exitSourceRoute == FrontendRoute.Match) session.Pause();
            if (hud.PausedPanel != null) hud.PausedPanel.SetActive(false);
            hud.MobileControls?.ResetInput();
            SetRoute(FrontendRoute.ExitConfirmation, "home-request");
            ApplyRoutePresentation();
            Select(exitCancelButton.Button);
        }

        public bool RestartCurrentRun()
        {
            if (currentRunId <= 0 || session == null ||
                route == FrontendRoute.ExitConfirmation || route == FrontendRoute.PreparingMatch)
                return false;
            selectedMode = capturedStartMode;
            transitionGeneration++;
            pendingRunId = 0;
            currentRunId = 0;
            ghostFlow?.CancelForFrontendNavigation();
            if (hud.PausedPanel != null) hud.PausedPanel.SetActive(false);
            SetRoute(FrontendRoute.Home, "restart-current-run");
            ApplyRoutePresentation();
            BeginStartRequest();
            return true;
        }

        private void StartFreshMode(FrontendMatchMode mode, string reason)
        {
            selectedMode = mode;
            capturedStartMode = mode;
            transitionGeneration++;
            pendingRunId = 0;
            currentRunId = 0;
            ghostFlow?.CancelForFrontendNavigation();
            if (hud.PausedPanel != null) hud.PausedPanel.SetActive(false);
            SetRoute(FrontendRoute.Home, reason);
            ApplyRoutePresentation();
            BeginStartRequest();
        }

        public void CancelExitConfirmation()
        {
            if (route != FrontendRoute.ExitConfirmation) return;
            var destination = exitSourceRoute;
            SetRoute(destination, "exit-cancelled");
            ApplyRoutePresentation();
            if (destination == FrontendRoute.Match && session != null)
            {
                session.Resume();
                UpdateGameplayHomeVisibility();
                Select(cornerHud != null ? cornerHud.HomeButton : gameplayHomeButton.Button);
            }
            else if (destination == FrontendRoute.PausedMatch)
            {
                if (hud.PausedPanel != null) hud.PausedPanel.SetActive(true);
                Select(hud.ResumeButton);
            }
        }

        public void ConfirmExitToHome()
        {
            if (route != FrontendRoute.ExitConfirmation) return;
            exitCancelButton.Button.interactable = false;
            exitConfirmButton.Button.interactable = false;
            transitionGeneration++;
            pendingRunId = 0;
            currentRunId = 0;
            ghostFlow?.CancelForFrontendNavigation();
            EnterHome(false);
        }

        public void ReturnHomeFromCompletedRun()
        {
            if (!HasActiveInstance || Active != this) return;
            transitionGeneration++;
            pendingRunId = 0;
            currentRunId = 0;
            EnterHome(false);
        }

        public void OpenHomeSettings()
        {
            if (route != FrontendRoute.Home || homeSettingsOpen) return;
            homeSettingsOpen = true;
            homeContentGroup.alpha = 1f;
            homeContentGroup.interactable = homeContentGroup.blocksRaycasts = false;
            homeSettingsCaptureRoutine = StartCoroutine(ShowHomeSettingsAfterFrame());
        }

        internal void SetApprovedHomeBackdrop(Sprite sprite)
        {
            if (sprite == null || fullScreenBackdrop == null) return;
            var modalBackdrop = hud.GetComponent<ApprovedModalBackdrop>();
            if (modalBackdrop == null) modalBackdrop = hud.gameObject.AddComponent<ApprovedModalBackdrop>();
            modalBackdrop.Bind(this, hud);
            homeSettingsBaseBackdropSprite = sprite;
            if (homeSettingsOpen) return;
            fullScreenBackdrop.sprite = sprite;
            var aspect = fullScreenBackdrop.GetComponent<AspectRatioFitter>();
            if (aspect != null) aspect.aspectRatio = sprite.rect.width / sprite.rect.height;
        }

        private IEnumerator ShowHomeSettingsAfterFrame()
        {
            yield return new WaitForEndOfFrame();
            if (!homeSettingsOpen) yield break;

            var approved = savedHome.GetComponent<ApprovedHomePresentation>() != null;
            if (!approved) CaptureHomeSettingsBackdrop();
            fullScreenBackdrop.material = approved ? null : homeSettingsBlurMaterial;
            homeLayer.gameObject.SetActive(false);
            var modalDim = hud.PausedPanel.GetComponent<Image>();
            homeSettingsPreviousDim = modalDim.color;
            modalDim.color = approved ? Color.clear : new Color(0f, 0f, 0f, .32f);
            hud.PausedPanel.transform.SetAsLastSibling();
            hud.PausedPanel.SetActive(true);
            hud.GetComponent<FriendlyPauseMenuController>().ShowHomeSettings(CloseHomeSettings);
            homeSettingsModalShown = true;
            homeSettingsCaptureRoutine = null;
        }

        public void CloseHomeSettings()
        {
            if (!homeSettingsOpen) return;
            homeSettingsOpen = false;
            if (homeSettingsCaptureRoutine != null) StopCoroutine(homeSettingsCaptureRoutine);
            homeSettingsCaptureRoutine = null;
            if (homeSettingsModalShown)
            {
                hud.PausedPanel.GetComponent<Image>().color = homeSettingsPreviousDim;
                hud.PausedPanel.SetActive(false);
                homeSettingsModalShown = false;
            }
            fullScreenBackdrop.material = null;
            ReleaseHomeSettingsCapture();
            homeLayer.gameObject.SetActive(true);
            ApplyRoutePresentation();
            Select(savedHome.SettingsButton);
        }

        private void CaptureHomeSettingsBackdrop()
        {
            ReleaseHomeSettingsCapture();
            homeSettingsCaptureTexture = ScreenCapture.CaptureScreenshotAsTexture();
            if (homeSettingsCaptureTexture == null)
                throw new InvalidOperationException("Home Settings backdrop capture failed.");

            homeSettingsCaptureSprite = Sprite.Create(homeSettingsCaptureTexture,
                new Rect(0f, 0f, homeSettingsCaptureTexture.width, homeSettingsCaptureTexture.height),
                new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            fullScreenBackdrop.sprite = homeSettingsCaptureSprite;
        }

        internal Texture2D CaptureApprovedHomeForModal()
        {
            var canvas = hud.GetComponentInParent<Canvas>();
            if (canvas == null) canvas = hud.GetComponent<Canvas>();
            if (canvas == null) throw new InvalidOperationException("Approved Home has no Canvas.");
            var oldMode = canvas.renderMode;
            var oldCamera = canvas.worldCamera;
            var oldDistance = canvas.planeDistance;
            var oldHomeActive = homeLayer.gameObject.activeSelf;
            var oldModalActive = hud.PausedPanel.activeSelf;
            var oldSprite = fullScreenBackdrop.sprite;
            var oldMaterial = fullScreenBackdrop.material;
            var transforms = canvas.GetComponentsInChildren<Transform>(true);
            var layers = transforms.Select(item => item.gameObject.layer).ToArray();
            var cameraObject = new GameObject("Approved Home snapshot camera", typeof(Camera));
            cameraObject.hideFlags = HideFlags.HideAndDontSave;
            var camera = cameraObject.GetComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = Screen.height * .5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << 31;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 10;
            try
            {
                homeLayer.gameObject.SetActive(true);
                hud.PausedPanel.SetActive(false);
                fullScreenBackdrop.sprite = homeSettingsBaseBackdropSprite;
                fullScreenBackdrop.material = null;
                for (var i = 0; i < transforms.Length; i++) transforms[i].gameObject.layer = 31;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1;
                Canvas.ForceUpdateCanvases();
                return ApprovedModalBackdrop.Capture(camera);
            }
            finally
            {
                canvas.renderMode = oldMode;
                canvas.worldCamera = oldCamera;
                canvas.planeDistance = oldDistance;
                for (var i = 0; i < transforms.Length; i++)
                    if (transforms[i] != null) transforms[i].gameObject.layer = layers[i];
                fullScreenBackdrop.sprite = oldSprite;
                fullScreenBackdrop.material = oldMaterial;
                homeLayer.gameObject.SetActive(oldHomeActive);
                hud.PausedPanel.SetActive(oldModalActive);
                Canvas.ForceUpdateCanvases();
                Destroy(cameraObject);
            }
        }

        private void ReleaseHomeSettingsCapture()
        {
            if (fullScreenBackdrop != null)
                fullScreenBackdrop.sprite = homeSettingsBaseBackdropSprite;
            if (homeSettingsCaptureSprite != null) Destroy(homeSettingsCaptureSprite);
            if (homeSettingsCaptureTexture != null) Destroy(homeSettingsCaptureTexture);
            homeSettingsCaptureSprite = null;
            homeSettingsCaptureTexture = null;
        }

        public bool TryHandleBack()
        {
            var standings = GetComponentInChildren<MatchAwarenessHud>(true);
            if (standings != null && standings.FullOpen) { standings.CloseStandings(); return true; }
            if (homeSettingsOpen) { CloseHomeSettings(); return true; }
            if (route == FrontendRoute.Home && savedHome.HandleBack()) return true;
            switch (route)
            {
                case FrontendRoute.Tutorial:
                    EnterHome(false);
                    return true;
                case FrontendRoute.ExitConfirmation:
                    CancelExitConfirmation();
                    return true;
                case FrontendRoute.PreparingMatch:
                    CancelPreparation();
                    return true;
                case FrontendRoute.PreparationFailed:
                    EnterHome(false);
                    return true;
                case FrontendRoute.Appearance:
                case FrontendRoute.Arena:
                    CloseCatalog();
                    return true;
                case FrontendRoute.Home when !string.IsNullOrEmpty(routeNotice.text):
                    SetRouteNotice(null);
                    return true;
                default:
                    return false;
            }
        }

        private IEnumerator WaitForGhostPreparation(int generation)
        {
            var deadline = Time.realtimeSinceStartup + GhostPreparationTimeoutSeconds;
            while (generation == transitionGeneration && route == FrontendRoute.PreparingMatch &&
                   ghostFlow != null && ghostFlow.IsPreparing && Time.realtimeSinceStartup < deadline)
                yield return null;

            if (generation != transitionGeneration || route != FrontendRoute.PreparingMatch) yield break;
            if (ghostFlow != null && ghostFlow.IsPreparing)
            {
                ghostFlow.CancelForFrontendNavigation();
                ShowPreparationFailure("ghost-preparation-timeout");
                yield break;
            }
            if (ghostFlow != null && ghostFlow.MatchRunning && session != null && session.enabled &&
                session.PresentationState == ArenaPresentationState.Playing)
            {
                EnterMatch(generation);
                yield break;
            }
            ShowPreparationFailure("ghost-preparation-rejected");
        }

        private void EnterMatch(int generation)
        {
            if (generation != transitionGeneration || route != FrontendRoute.PreparingMatch) return;
            LoadingScreenPresentation.MatchReady();
            if (!FirstMatchTutorialPresentation.Completed)
            {
                if (tutorial == null) { ShowPreparationFailure("tutorial-view-missing"); return; }
                session.SetTutorialBlocked(true);
                hud.MobileControls?.SetGameplayActive(false);
                hud.MobileControls?.ResetInput();
                hud.SetGameplayHudSuppressed(true);
                SetRoute(FrontendRoute.Tutorial, "first-match-tutorial");
                ApplyRoutePresentation();
                tutorial.Show(() =>
                {
                    if (generation != transitionGeneration || route != FrontendRoute.Tutorial) return;
                    SetRoute(FrontendRoute.PreparingMatch, "tutorial-completed");
                    session.SetTutorialBlocked(false);
                    EnterMatch(generation);
                });
                return;
            }
            currentRunId = pendingRunId;
            pendingRunId = 0;
            SetRoute(FrontendRoute.Match, "match-ready");
            hud.SetGameplayHudSuppressed(false);
            hud.SetGameplayNavigationVisible(true);
            hud.MobileControls?.ResetInput();
            ApplyRoutePresentation();
            hud.ApplyResponsiveMetrics(Screen.width, Screen.height);
            Debug.Log($"PB FRONTEND match-ready generation={generation} run={currentRunId} " +
                      $"mode={capturedStartMode}");
        }

        private void EnterHome(bool boot)
        {
            tutorial?.Hide();
            transitionGeneration++;
            pendingRunId = 0;
            activeCatalog?.Hide();
            activeCatalog = null;
            ghostFlow?.CancelForFrontendNavigation();
            if (session != null)
            {
                if (session.enabled && session.PresentationState == ArenaPresentationState.Playing)
                    session.Pause();
                session.enabled = false;
                session.SetTutorialBlocked(false);
            }
            hud.MobileControls?.SetGameplayActive(false);
            hud.MobileControls?.ResetInput();
            hud.SetMatchContext(false, string.Empty, string.Empty);
            hud.SetGameplayNavigationVisible(false);
            hud.SetGameplayHudSuppressed(true);
            if (hud.PausedPanel != null) hud.PausedPanel.SetActive(false);
            if (hud.ResultPanel != null) hud.ResultPanel.SetActive(false);
            exitCancelButton.Button.interactable = true;
            exitConfirmButton.Button.interactable = true;
            SetRoute(FrontendRoute.Home, boot ? "boot-home" : "home");
            ApplyRoutePresentation();
            ApplyResponsiveLayout(true);
            // Pointer-first boot has no artificial focus ring; Tab establishes keyboard focus.
            Select(boot ? null : startButton.Button);
        }

        private void ShowPreparationFailure(string reason)
        {
            if (route != FrontendRoute.PreparingMatch) return;
            LoadingScreenPresentation.Cancel();
            transitionGeneration++;
            pendingRunId = 0;
            ghostFlow?.CancelForFrontendNavigation();
            SetRoute(FrontendRoute.PreparationFailed, reason);
            ShowPreparation(true);
            ApplyRoutePresentation();
            Select(preparationRetryButton.Button);
        }

        private void OpenCatalog(FrontendCatalogRoute catalog)
        {
            if (route != FrontendRoute.Home) return;
            if (!catalogPresentations.TryGetValue(catalog, out var presentation) ||
                presentation == null || !presentation.IsAvailable)
            {
                SetRouteNotice(catalog == FrontendCatalogRoute.Appearance
                    ? UiTextKey.AppearanceUnavailable
                    : UiTextKey.ArenaUnavailable);
                Select(catalog == FrontendCatalogRoute.Appearance
                    ? appearanceButton.Button
                    : arenaButton.Button);
                return;
            }

            activeCatalog = presentation;
            SetRoute(catalog == FrontendCatalogRoute.Appearance
                ? FrontendRoute.Appearance
                : FrontendRoute.Arena, "catalog-open");
            ApplyRoutePresentation();
            presentation.Show(CloseCatalog);
            Select(presentation.InitialSelection);
        }

        private void SynchronizeMatchPresentationState()
        {
            if (currentRunId <= 0 || session == null || route == FrontendRoute.ExitConfirmation) return;
            if (route == FrontendRoute.Match && session.PresentationState == ArenaPresentationState.Paused)
            {
                SetRoute(FrontendRoute.PausedMatch, "pause");
                ApplyRoutePresentation();
            }
            else if (route == FrontendRoute.PausedMatch &&
                     session.PresentationState == ArenaPresentationState.Playing)
            {
                SetRoute(FrontendRoute.Match, "resume");
                ApplyRoutePresentation();
            }
        }

        private void SetRoute(FrontendRoute destination, string reason)
        {
            if (route == destination) return;
            var source = route;
            route = destination;
            Debug.Log($"PB FRONTEND route={source}->{destination} reason={reason} " +
                      $"generation={transitionGeneration} run={currentRunId}");
        }

        private void ApplyRoutePresentation()
        {
            if (homeLayer == null) return;
            var homeContext = route == FrontendRoute.Home || route == FrontendRoute.Appearance ||
                              route == FrontendRoute.Arena || route == FrontendRoute.PreparingMatch ||
                              route == FrontendRoute.PreparationFailed;
            fullScreenBackdrop.gameObject.SetActive(homeContext);
            fullScreenExitGutterDim.gameObject.SetActive(route == FrontendRoute.ExitConfirmation);
            homeLayer.gameObject.SetActive(homeContext);
            homeContentGroup.alpha = 1f;
            homeContentGroup.interactable = route == FrontendRoute.Home && !homeSettingsOpen;
            homeContentGroup.blocksRaycasts = route == FrontendRoute.Home && !homeSettingsOpen;
            if (route == FrontendRoute.Home) savedHome.RefreshSummaries();
            preparationLayer.gameObject.SetActive(route == FrontendRoute.PreparingMatch ||
                                                  route == FrontendRoute.PreparationFailed);
            exitLayer.gameObject.SetActive(route == FrontendRoute.ExitConfirmation);
            hud.SetGameplayNavigationVisible(currentRunId > 0 &&
                                             (route == FrontendRoute.Match ||
                                              route == FrontendRoute.PausedMatch ||
                                              route == FrontendRoute.ExitConfirmation));
            UpdateGameplayHomeVisibility();
        }

        private void UpdateGameplayHomeVisibility()
        {
            if (gameplayHomeButton == null) return;
            var visible = currentRunId > 0 && route == FrontendRoute.Match && session != null &&
                          session.enabled && session.PresentationState == ArenaPresentationState.Playing;
            gameplayHomeButton.Button.gameObject.SetActive(visible && cornerHud == null);
            cornerHud?.RefreshRoutePresentation();
        }

        private void ShowPreparation(bool failed)
        {
            preparationTitle.text = Text(failed ? UiTextKey.PreparationFailed : UiTextKey.PreparingMatch);
            preparationBody.text = Text(failed
                ? UiTextKey.PreparationFailedBody
                : capturedStartMode == FrontendMatchMode.Solo
                    ? UiTextKey.PreparingSolo
                    : UiTextKey.PreparingGhost);
            preparationCancelButton.Button.gameObject.SetActive(!failed);
            preparationRetryButton.Button.gameObject.SetActive(failed);
            preparationHomeButton.Button.gameObject.SetActive(failed);
            if (failed)
                ConfigurePair(preparationRetryButton.Button, preparationHomeButton.Button);
            else
                ConfigureSelf(preparationCancelButton.Button);
        }

        private void SetRouteNotice(UiTextKey? key)
        {
            routeNoticeKey = key;
            routeNoticeExpiresAt = key.HasValue ? Time.unscaledTimeAsDouble + 3d : 0d;
            routeNotice.text = key.HasValue ? Text(key.Value) : string.Empty;
        }

        /// <summary>Home-owned transient notice channel shared with voluntary reward states.</summary>
        public void PostRouteNotice(UiTextKey key)
        {
            if (route != FrontendRoute.Home) return;
            SetRouteNotice(key);
        }

        private void RefreshLocalizedUi()
        {
            if (savedHome == null) return;
            savedHome.Refresh();
            if (routeNoticeKey.HasValue) routeNotice.text = Text(routeNoticeKey.Value);
            preparationCancelButton.Label.text = Text(UiTextKey.Cancel);
            preparationRetryButton.Label.text = Text(UiTextKey.Retry);
            preparationHomeButton.Label.text = Text(UiTextKey.BackToHome);
            exitTitle.text = Text(UiTextKey.EndRunTitle);
            exitBody.text = Text(UiTextKey.EndRunBody);
            exitCancelButton.Label.text = Text(UiTextKey.Cancel);
            exitConfirmButton.Label.text = Text(UiTextKey.EndRunConfirm);
            gameplayHomeButton.Label.text = Text(UiTextKey.Home);
            if (route == FrontendRoute.PreparingMatch) ShowPreparation(false);
            if (route == FrontendRoute.PreparationFailed) ShowPreparation(true);

            ApplyFont(exitTitle, UiFontRole.Display);
            ApplyFont(preparationTitle, UiFontRole.Display);
            foreach (var label in new[]
                     {
                         preparationBody, exitBody
                     })
                ApplyFont(label, UiFontRole.Body);
            foreach (var label in runtimeFeedback.Select(item => item.GetComponentInChildren<Text>(true)))
                ApplyFont(label, UiFontRole.Strong);
            ApplyResponsiveLayout(true);
        }

        private string Text(UiTextKey key)
        {
            return localization == null
                ? UiTextCatalog.Get(UiTextCatalog.FallbackLocale, key)
                : localization.Get(key);
        }

        private void ApplyFont(Text label, UiFontRole role)
        {
            if (label == null) return;
            if (localization != null)
                localization.ApplyLocalizedFont(label, role);
            else
                label.font = role == UiFontRole.Display ? displayFont : role == UiFontRole.Body ? bodyFont : strongFont;
        }

        private void CacheVisualResources()
        {
            roundedSprite = FindSprite("WarmBody") ?? hud.ScoreCapsule.GetComponent<Image>().sprite;
            outlineSprite = FindSprite("WarmOutline") ?? roundedSprite;
            highlightSprite = FindSprite("WarmHighlight") ?? roundedSprite;
            displayFont = hud.UiLocalization.RussianDisplayFont;
            strongFont = hud.ScoreValue == null ? displayFont : hud.ScoreValue.font;
            bodyFont = hud.UiLocalization.RussianBodyFont;
            if (roundedSprite == null || outlineSprite == null || displayFont == null || strongFont == null ||
                bodyFont == null)
                throw new InvalidOperationException("Frontend visual resources could not be resolved from the saved HUD.");
        }

        private Sprite FindSprite(string objectName)
        {
            return GetComponentsInChildren<Image>(true)
                .FirstOrDefault(image => string.Equals(image.name, objectName, StringComparison.Ordinal) &&
                                         image.sprite != null)?.sprite;
        }

        private void BuildRuntimeHierarchy()
        {
            // The content is safe-area constrained, while these flat siblings cover the physical
            // viewport gutters so notches and browser safe-area bands never reveal undimmed gameplay.
            fullScreenBackdrop = CreateImage("FrontendFullScreenBackdrop", hud.Canvas.transform,
                null, BackdropColor, false);
            Stretch(fullScreenBackdrop.rectTransform);
            fullScreenBackdrop.transform.SetSiblingIndex(safeAreaRoot.GetSiblingIndex());
            fullScreenExitGutterDim = CreateImage("FrontendFullScreenExitGutterDim", hud.Canvas.transform,
                null, DimColor, false);
            Stretch(fullScreenExitGutterDim.rectTransform);
            fullScreenExitGutterDim.transform.SetSiblingIndex(safeAreaRoot.GetSiblingIndex());
            // Resources keeps this runtime-only shader in Player builds as well as the Editor.
            var blurShader = Resources.Load<Shader>("ApprovedUI/PB_HomeSettingsBlur");
            if (blurShader == null)
                throw new InvalidOperationException("Home Settings blur shader is missing.");
            homeSettingsBlurMaterial = new Material(blurShader) { name = "HomeSettingsLiveBlurMaterial" };
            homeSettingsBlurMaterial.SetFloat("_BlurRadius", 6f);

            savedHome = GetComponentInChildren<HomeSurfaceView>(true);
            if (savedHome == null)
                throw new InvalidOperationException("Saved Home surface is missing. Bake the HUD prefab before running.");
            fullScreenBackdrop.sprite = ApprovedUiLayout.Load("ReadyHome/background-desktop-ru");
            homeSettingsBaseBackdropSprite = fullScreenBackdrop.sprite;
            fullScreenBackdrop.color = Color.white;

            var backdropAspect = fullScreenBackdrop.gameObject.AddComponent<AspectRatioFitter>();
            backdropAspect.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            backdropAspect.aspectRatio = 1672f / 941f;
            homeLayer = (RectTransform)savedHome.transform;
            homeContentGroup = savedHome.ContentGroup;


            startButton = BindHomeButton(savedHome.StartButton);
            appearanceButton = BindHomeButton(savedHome.AppearanceButton);
            arenaButton = BindHomeButton(savedHome.ArenaButton);
            routeNotice = savedHome.Notice;

            preparationLayer = CreateRect("FrontendPreparationLayer", homeLayer);
            Stretch(preparationLayer);
            var preparationDim = CreateImage("PreparationDim", preparationLayer, null, DimColor, true);
            Stretch(preparationDim.rectTransform);
            preparationCard = CreatePanel("FrontendPreparationCard", preparationLayer, PaperColor);
            preparationTitle = CreateText("FrontendPreparationTitle", preparationCard, displayFont, 28,
                InkColor, TextAnchor.MiddleCenter);
            preparationBody = CreateText("FrontendPreparationBody", preparationCard, bodyFont, 18,
                InkColor, TextAnchor.MiddleCenter);
            preparationCancelButton = CreateButton("FrontendPreparationCancelButton", preparationCard,
                PrimaryColor, InkColor);
            preparationRetryButton = CreateButton("FrontendPreparationRetryButton", preparationCard,
                PrimaryColor, InkColor);
            preparationHomeButton = CreateButton("FrontendPreparationHomeButton", preparationCard,
                PaperMutedColor, InkColor);

            exitLayer = CreateRect("FrontendExitLayer", safeAreaRoot);
            Stretch(exitLayer);
            var exitDim = CreateImage("ExitDim", exitLayer, null, DimColor, true);
            Stretch(exitDim.rectTransform);
            exitCard = CreatePanel("FrontendExitCard", exitLayer, BackdropAccent);
            exitTitle = CreateText("FrontendExitTitle", exitCard, displayFont, 30, InkColor,
                TextAnchor.MiddleLeft);
            exitBody = CreateText("FrontendExitBody", exitCard, bodyFont, 20,
                InkColor, TextAnchor.MiddleLeft);
            exitCancelButton = CreateButton("FrontendExitCancelButton", exitCard, PrimaryColor, InkColor);
            exitConfirmButton = CreateButton("FrontendExitConfirmButton", exitCard, DangerColor, InkColor);
            exitCard.gameObject.AddComponent<ApprovedExitPresentation>().Initialize(
                exitCard, exitTitle, exitBody, exitCancelButton.Button, exitConfirmButton.Button);

            gameplayHomeButton = CreateButton("FrontendGameplayHomeButton", safeAreaRoot, PaperColor, InkColor);



            startButton.Button.onClick.AddListener(BeginStartRequest);
            appearanceButton.Button.onClick.AddListener(OpenAppearance);
            arenaButton.Button.onClick.AddListener(OpenArena);
            preparationCancelButton.Button.onClick.AddListener(CancelPreparation);
            preparationRetryButton.Button.onClick.AddListener(RetryPreparation);
            preparationHomeButton.Button.onClick.AddListener(() => EnterHome(false));
            exitCancelButton.Button.onClick.AddListener(CancelExitConfirmation);
            exitConfirmButton.Button.onClick.AddListener(ConfirmExitToHome);
            gameplayHomeButton.Button.onClick.AddListener(RequestHomeFromMatch);

            ConfigureHomeNavigation();
            ConfigurePair(exitCancelButton.Button, exitConfirmButton.Button);
            preparationLayer.gameObject.SetActive(false);
            exitLayer.gameObject.SetActive(false);
            gameplayHomeButton.Button.gameObject.SetActive(false);
            homeLayer.gameObject.SetActive(false);
            fullScreenBackdrop.gameObject.SetActive(false);
            fullScreenExitGutterDim.gameObject.SetActive(false);
        }

        private RuntimeButtonVisual BindHomeButton(Button button)
        {
            return new RuntimeButtonVisual
            {
                Button = button, Rect = (RectTransform)button.transform,
                Body = button.targetGraphic as Image,
                Feedback = button.GetComponent<FriendlyPauseSelectableFeedback>()
            };
        }

        private void RegisterRuntimeAccessibility()
        {
            if (hud.UiAccessibility == null) return;
            var combined = hud.UiAccessibility.FocusFeedback
                .Where(item => item != null)
                .Concat(runtimeFeedback)
                .Concat(savedHome.GetComponentsInChildren<FriendlyPauseSelectableFeedback>(true))
                .Distinct()
                .ToArray();
            hud.UiAccessibility.Configure(combined, hud.UiAccessibility.ReducedMotion);
        }

        private RuntimeButtonVisual CreateButton(string name, Transform parent, Color bodyColor,
            Color labelColor)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(Button));
            root.layer = gameObject.layer;
            var rect = (RectTransform)root.transform;
            rect.SetParent(parent, false);
            var shadow = CreateImage("WarmShadow", rect, roundedSprite,
                new Color32(30, 20, 16, 82), false);
            Stretch(shadow.rectTransform);
            shadow.rectTransform.anchoredPosition = new Vector2(0f, -4f);
            var body = CreateImage("WarmBody", rect, roundedSprite, bodyColor, true);
            Stretch(body.rectTransform);
            var highlight = CreateImage("WarmHighlight", rect, highlightSprite,
                new Color32(255, 255, 255, 42), false);
            Stretch(highlight.rectTransform);
            var structuralOutline = CreateImage("WarmOutline", rect, outlineSprite,
                new Color32(68, 53, 44, 178), false);
            Stretch(structuralOutline.rectTransform);
            var label = CreateText("Label", rect, strongFont, 18, labelColor, TextAnchor.MiddleCenter);
            Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(12f, 6f);
            label.rectTransform.offsetMax = new Vector2(-12f, -6f);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 10;
            label.resizeTextMaxSize = 18;

            var button = root.GetComponent<Button>();
            var kind = bodyColor == DangerColor
                ? ApprovedActionKind.Danger
                : bodyColor == PaperColor || bodyColor == PaperMutedColor
                    ? ApprovedActionKind.Secondary
                    : ApprovedActionKind.Primary;
            var approvedFace = ApprovedWindowChrome.SkinButton(button, kind);
            var feedback = root.AddComponent<FriendlyPauseSelectableFeedback>();
            feedback.Configure(rect, null, approvedFace, 1.06f,
                structuralOutline, shadow, 0.90f);
            runtimeFeedback.Add(feedback);
            return new RuntimeButtonVisual
            {
                Button = button,
                Rect = rect,
                Label = label,
                Body = approvedFace,
                StructuralOutline = structuralOutline,
                Shadow = shadow,
                Feedback = feedback
            };
        }

        private RectTransform CreatePanel(string name, Transform parent, Color color)
        {
            var image = CreateImage(name, parent, ApprovedWindowChrome.PanelSprite,
                Color.white, false);
            ApprovedWindowChrome.SkinPanel(image);
            return image.rectTransform;
        }

        private Image CreateImage(string name, Transform parent, Sprite sprite, Color color, bool raycast)
        {
            var target = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            target.layer = gameObject.layer;
            var rect = (RectTransform)target.transform;
            rect.SetParent(parent, false);
            var image = target.GetComponent<Image>();
            image.sprite = sprite;
            image.type = sprite != null && sprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private Text CreateText(string name, Transform parent, Font font, int size, Color color,
            TextAnchor alignment)
        {
            var target = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            target.layer = gameObject.layer;
            var rect = (RectTransform)target.transform;
            rect.SetParent(parent, false);
            var label = target.GetComponent<Text>();
            label.font = ApprovedWindowChrome.LegacyFont;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.raycastTarget = false;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = Mathf.Min(12, size);
            label.resizeTextMaxSize = size;
            return label;
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            var target = new GameObject(name, typeof(RectTransform));
            target.layer = parent.gameObject.layer;
            var rect = (RectTransform)target.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private void ApplyResponsiveLayout(bool force)
        {
            if (safeAreaRoot == null || homeLayer == null) return;
            var screenSize = new Vector2Int(Screen.width, Screen.height);
            var safeArea = hud.SafeAreaFitter == null
                ? new Rect(0f, 0f, Screen.width, Screen.height)
                : hud.SafeAreaFitter.AppliedSafeArea;
            if (safeArea.width <= 0f || safeArea.height <= 0f)
                safeArea = new Rect(0f, 0f, Screen.width, Screen.height);
            var devicePixelRatio = GameplayHudPresenter.BrowserDevicePixelRatio();
            var mobileLayout = session != null && session.UsingMobileControls;
            if (!force && screenSize == lastScreenSize && safeArea == lastSafeArea &&
                Mathf.Approximately(devicePixelRatio, lastDevicePixelRatio) &&
                mobileLayout == lastMobileLayout) return;

            lastScreenSize = screenSize;
            lastSafeArea = safeArea;
            lastDevicePixelRatio = devicePixelRatio;
            lastMobileLayout = mobileLayout;
            var cssWidth = safeArea.width / devicePixelRatio;
            var cssHeight = safeArea.height / devicePixelRatio;
            var cssCanvasScale = GameplayHudPresenter.ExpectedCanvasScale(Screen.width, Screen.height) /
                                 devicePixelRatio;
            var logicalPerCss = 1f / Mathf.Max(0.0001f, cssCanvasScale);
            var landscape = cssWidth > cssHeight;
            var tabletPortrait = !landscape && cssWidth >= 700f && cssHeight >= 900f;
            var compact = !landscape && !tabletPortrait;
            var sideMargin = compact ? 16f : 24f;
            var contentWidth = Mathf.Max(240f, Mathf.Min(tabletPortrait ? 720f : landscape ? 920f : 560f,
                cssWidth - sideMargin * 2f));

            savedHome.ApplyLayout(cssWidth, cssHeight, logicalPerCss);
            var modalWidth = Mathf.Min(compact ? cssWidth - 24f : 660f, cssWidth - sideMargin * 2f);
            var preparationHeight = compact ? 360f : 300f;
            SetAnchored(preparationCard, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(modalWidth, preparationHeight), logicalPerCss);
            LayoutPreparationCard(modalWidth, preparationHeight, compact, logicalPerCss);

            var exitStacked = compact || tabletPortrait;
            var exitHeight = exitStacked ? 420f : 330f;
            SetAnchored(exitCard, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, compact ? -30f : 0f),
                new Vector2(modalWidth, exitHeight), logicalPerCss);
            LayoutExitCard(modalWidth, exitHeight, exitStacked, logicalPerCss);

            var barHeight = compact ? 64f : tabletPortrait ? 74f : 84f;
            var homeWidth = GameplayHomeWidthCss(compact, localization?.ActiveLocale);
            SetAnchored(gameplayHomeButton.Rect, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(sideMargin, -sideMargin), new Vector2(homeWidth, barHeight), logicalPerCss);

            foreach (var visual in RuntimeButtons())
            {
                var horizontalPaddingCss = visual == gameplayHomeButton ? 8f : 16f;
                var verticalPaddingCss = visual == gameplayHomeButton ? 8f : 10f;
                visual.Label.rectTransform.offsetMin = new Vector2(
                    horizontalPaddingCss * logicalPerCss, verticalPaddingCss * logicalPerCss);
                visual.Label.rectTransform.offsetMax = new Vector2(
                    -horizontalPaddingCss * logicalPerCss, -verticalPaddingCss * logicalPerCss);
                visual.Shadow.rectTransform.anchoredPosition = new Vector2(0f, -4f * logicalPerCss);
            }
            foreach (var feedback in runtimeFeedback)
                feedback.SetInteractionCanvasScale(cssCanvasScale);
            ApplyPhysicalTypography(logicalPerCss, compact, tabletPortrait);
            foreach (var feedback in runtimeFeedback)
            {
                if (feedback == exitCancelButton.Feedback || feedback == exitConfirmButton.Feedback) continue;
                foreach (var image in feedback.GetComponentsInChildren<Image>(true))
                    if (image.name == "WarmBody" || image.name == "WarmOutline" ||
                        image.name == "WarmShadow" || image.name == "WarmHighlight")
                        WarmPaperUiGeometry.ApplySlicedRadius(image,
                            WarmPaperUiGeometry.ActionRadiusPixels, cssCanvasScale);
            }
            foreach (var panel in new[] { preparationCard })
                WarmPaperUiGeometry.ApplySlicedRadius(panel == null ? null : panel.GetComponent<Image>(),
                    WarmPaperUiGeometry.CardRadiusPixels, cssCanvasScale);
            ConfigureHomeNavigation(landscape);
        }

        private void LayoutPreparationCard(float width, float height, bool compact, float logicalPerCss)
        {
            SetAnchored(preparationTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -28f), new Vector2(width - 48f, 58f), logicalPerCss);
            SetAnchored(preparationBody.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, compact ? 36f : 8f),
                new Vector2(width - 56f, compact ? 84f : 80f), logicalPerCss);
            if (compact)
            {
                SetAnchored(preparationCancelButton.Rect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 20f), new Vector2(width - 48f, 62f), logicalPerCss);
                SetAnchored(preparationRetryButton.Rect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 96f), new Vector2(width - 48f, 62f), logicalPerCss);
                SetAnchored(preparationHomeButton.Rect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 20f), new Vector2(width - 48f, 62f), logicalPerCss);
            }
            else
            {
                var actionWidth = (width - 68f) * 0.5f;
                SetAnchored(preparationCancelButton.Rect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 28f), new Vector2(Mathf.Min(320f, width - 48f), 62f), logicalPerCss);
                SetAnchored(preparationRetryButton.Rect, new Vector2(0.5f, 0f), new Vector2(1f, 0f),
                    new Vector2(-10f, 28f), new Vector2(actionWidth, 62f), logicalPerCss);
                SetAnchored(preparationHomeButton.Rect, new Vector2(0.5f, 0f), new Vector2(0f, 0f),
                    new Vector2(10f, 28f), new Vector2(actionWidth, 62f), logicalPerCss);
            }
        }

        private void LayoutExitCard(float width, float height, bool compact, float logicalPerCss)
        {
            SetAnchored(exitTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -34f), new Vector2(width - 72f, 64f), logicalPerCss);
            SetAnchored(exitBody.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -104f), new Vector2(width - 72f, compact ? 126f : 92f), logicalPerCss);
            if (compact)
            {
                SetAnchored(exitCancelButton.Rect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 104f), new Vector2(width - 48f, 62f), logicalPerCss);
                SetAnchored(exitConfirmButton.Rect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 28f), new Vector2(width - 48f, 62f), logicalPerCss);
            }
            else
            {
                var actionWidth = (width - 92f) * 0.5f;
                SetAnchored(exitCancelButton.Rect, new Vector2(0.5f, 0f), new Vector2(1f, 0f),
                    new Vector2(-10f, 34f), new Vector2(actionWidth, 66f), logicalPerCss);
                SetAnchored(exitConfirmButton.Rect, new Vector2(0.5f, 0f), new Vector2(0f, 0f),
                    new Vector2(10f, 34f), new Vector2(actionWidth, 66f), logicalPerCss);
            }
        }

        private void ApplyPhysicalTypography(float logicalPerCss, bool compact, bool tabletPortrait)
        {
            SetFontCss(preparationTitle, compact ? 25f : 30f, logicalPerCss, 20f);
            SetFontCss(preparationBody, compact ? 17f : 20f, logicalPerCss, 14f);
            SetFontCss(exitTitle, compact ? 26f : 31f, logicalPerCss, 20f);
            SetFontCss(exitBody, compact ? 17f : 20f, logicalPerCss, 14f);
            foreach (var visual in RuntimeButtons())
                SetFontCss(visual.Label, visual == gameplayHomeButton ? (compact ? 11f : 15f) :
                    compact ? 17f : 19f, logicalPerCss, 10f);
        }

        private IEnumerable<RuntimeButtonVisual> RuntimeButtons()
        {
            return new[]
            {
                preparationCancelButton, preparationRetryButton, preparationHomeButton,
                exitCancelButton, exitConfirmButton, gameplayHomeButton
            }.Where(visual => visual != null);
        }

        private static void SetFontCss(Text label, float cssSize, float logicalPerCss, float minimumCss)
        {
            if (label == null) return;
            label.fontSize = Mathf.Max(1, Mathf.RoundToInt(cssSize * logicalPerCss));
            label.resizeTextMinSize = Mathf.Max(1, Mathf.RoundToInt(minimumCss * logicalPerCss));
            label.resizeTextMaxSize = label.fontSize;
        }

        private void ConfigureHomeNavigation()
        {
            var safeArea = hud != null && hud.SafeAreaFitter != null
                ? hud.SafeAreaFitter.AppliedSafeArea
                : new Rect(0f, 0f, Screen.width, Screen.height);
            ConfigureHomeNavigation(safeArea.width > safeArea.height);
        }

        private void ConfigureHomeNavigation(bool landscape)
        {
            savedHome?.ConfigureNavigation();
        }

        private static void ConfigurePair(Selectable first, Selectable second)
        {
            ConfigureNavigation(first, second, second, second, second);
            ConfigureNavigation(second, first, first, first, first);
        }

        private static void ConfigureSelf(Selectable selectable)
        {
            ConfigureNavigation(selectable, selectable, selectable, selectable, selectable);
        }

        private static void ConfigureNavigation(Selectable selectable, Selectable up, Selectable down,
            Selectable left, Selectable right)
        {
            if (selectable == null) return;
            var navigation = selectable.navigation;
            navigation.mode = Navigation.Mode.Explicit;
            navigation.selectOnUp = up;
            navigation.selectOnDown = down;
            navigation.selectOnLeft = left;
            navigation.selectOnRight = right;
            selectable.navigation = navigation;
        }

        private static void Select(Selectable selectable)
        {
            if (selectable == null || EventSystem.current == null) return;
            EventSystem.current.SetSelectedGameObject(null);
            if (selectable.IsActive() && selectable.IsInteractable())
                EventSystem.current.SetSelectedGameObject(selectable.gameObject);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
        }

        private static void SetInset(RectTransform rect, float leftCss, float topCss, float rightCss,
            float bottomCss, float logicalPerCss)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(leftCss * logicalPerCss, bottomCss * logicalPerCss);
            rect.offsetMax = new Vector2(-rightCss * logicalPerCss, -topCss * logicalPerCss);
        }

        private static void SetAnchored(RectTransform rect, Vector2 anchor, Vector2 pivot,
            Vector2 positionCss, Vector2 sizeCss, float logicalPerCss)
        {
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = positionCss * logicalPerCss;
            rect.sizeDelta = sizeCss * logicalPerCss;
        }
    }
}
