using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using PolarityBrawl.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    public enum ArenaPresentationState
    {
        Playing = 0,
        Paused = 1,
        Result = 2
    }

    [DisallowMultipleComponent]
    public sealed class GameplayHudPresenter : MonoBehaviour
    {
        public const string UnicodeQaFixture = "Café • naïve • résumé!!?";
        public const float AuthoredLandscapeMatchWidthOrHeight = 0.5f;
        public const float RuntimeLandscapeMatchWidthOrHeight = 1f;
        public static readonly Vector2 ReferenceResolution = new Vector2(360f, 640f);
        public static readonly Vector2 AuthoredScoreCapsuleSize = new Vector2(150f, 64f);
        public static readonly Vector2 AuthoredPauseTargetSize = new Vector2(45f, 45f);
        public static readonly Vector2 CompactScoreCapsuleSize = new Vector2(208f, 84f);
        public static readonly Vector2 CompactStressScoreCapsuleSize = new Vector2(224f, 84f);
        public static readonly Vector2 CompactPauseTargetSize = new Vector2(48f, 48f);
        public const float TabletPortraitScoreScale = 0.84f;
        public static readonly Color32 CoralForeground = new Color32(35, 57, 66, 255);
        public static readonly Color32 TurboReadyColor = new Color32(255, 221, 82, 255);
        public static readonly Color32 TurboActiveColor = new Color32(246, 201, 90, 255);
        public static readonly Color32 TurboRechargeColor = new Color32(72, 183, 203, 255);
        public static readonly Color32 TurboExhaustedColor = new Color32(224, 91, 78, 255);

        [SerializeField] private Canvas canvas;
        [SerializeField] private CanvasScaler canvasScaler;
        [SerializeField] private SafeAreaFitter safeAreaFitter;
        [SerializeField] private RectTransform scoreCapsule;
        [SerializeField] private Text scoreLabel;
        [SerializeField] private Text scoreValue;
        [SerializeField] private Text levelValue;
        [SerializeField] private Image progressFill;
        [SerializeField] private Button pauseButton;
        [SerializeField] private GameObject pausedPanel;
        [SerializeField] private Button resumeButton;
        [SerializeField] private Button pausedRestartButton;
        [SerializeField] private Button reviewResultButton;
        [SerializeField] private GameObject resultPanel;
        [SerializeField] private Text resultScoreValue;
        [SerializeField] private Text resultLevelValue;
        [SerializeField] private Button resultRestartButton;
        [SerializeField] private Button resultResumeButton;
        [SerializeField] private GameObject unicodeQaProbe;
        [SerializeField] private TextMeshProUGUI unicodeQaText;
        [SerializeField] private MobileControlSurface mobileControls;
        [SerializeField] private RectTransform turboIndicatorRoot;
        [SerializeField] private CanvasGroup turboIndicatorCanvasGroup;
        [SerializeField] private Image turboTrack;
        [SerializeField] private Image turboFill;
        [SerializeField] private Image turboIcon;
        [Header("Warm Paper app bar")]
        [SerializeField] private RectTransform hudScoreGroup;
        [SerializeField] private RectTransform hudGhostGroup;
        [SerializeField] private Text hudModeLabel;
        [SerializeField] private Text hudTimerValue;
        [SerializeField] private RectTransform hudRivalsGroup;
        [SerializeField] private Text hudRivalsValue;
        [SerializeField] private Image[] hudSeparators = System.Array.Empty<Image>();
        [SerializeField] private FriendlyPauseMenuController friendlyPauseMenu;
        [SerializeField] private UiInteractionAudioPlayer uiInteractionAudio;
        [SerializeField] private UiLocalizationController uiLocalization;
        [SerializeField] private UiAccessibilityController uiAccessibility;
        [SerializeField] private PlatformRuntimeController platformRuntime;

        private PolarityArenaSession boundSession;
        private Vector2Int lastScreenSize;
        private Rect lastResponsiveSafeArea;
        private RectTransform levelBadge;
        private RectTransform scoreLabelRect;
        private RectTransform scoreValueRect;
        private RectTransform progressTrackRect;
        private Text resumeButtonLabel;
        private Text pausedRestartButtonLabel;
        private Text reviewResultButtonLabel;
        private Text resultRestartButtonLabel;
        private Text resultResumeButtonLabel;
        private ApprovedGenericResultPresentation approvedResultPresentation;
        private bool responsiveReferencesCached;
        private bool hasResponsiveLayout;
        private bool lastResponsiveStressLevel;
        private int lastResponsiveContentSignature = int.MinValue;
        private bool scoreHiddenForMainMenu;
        private bool gameplayHudSuppressed;
        private bool sourceCampaignPresentation;
        private bool gameplayNavigationVisible;
        private int bindOperationCount;
        private int responsiveLayoutApplyCount;
        private int renderedScore = int.MinValue;
        private int renderedLevel = int.MinValue;
        private bool hudMatchContextAvailable;
        private string renderedMatchTitle = string.Empty;
        private string renderedMatchStatus = string.Empty;
        private string renderedStandings = string.Empty;
        public Canvas Canvas => canvas;
        public bool SourceCampaignPresentation => sourceCampaignPresentation;
        public CanvasScaler CanvasScaler => canvasScaler;
        public SafeAreaFitter SafeAreaFitter => safeAreaFitter;
        public RectTransform ScoreCapsule => scoreCapsule;
        public Text ScoreLabel => scoreLabel;
        public Text ScoreValue => scoreValue;
        public Text LevelValue => levelValue;
        public RectTransform LevelBadge
        {
            get
            {
                CacheResponsiveReferences();
                return levelBadge;
            }
        }
        public Image ProgressFill => progressFill;
        public Button PauseButton => pauseButton;
        public GameObject PausedPanel => pausedPanel;
        public Button ResumeButton => resumeButton;
        public Button PausedRestartButton => pausedRestartButton;
        public Button SettingsButton => friendlyPauseMenu?.SettingsButton;
        public Button ExitToMenuButton => friendlyPauseMenu?.ExitToMenuButton;
        public Button MuteButton => friendlyPauseMenu?.MuteButton;
        public Button QualityButton => friendlyPauseMenu?.QualityButton;
        public Button SettingsBackButton => friendlyPauseMenu?.SettingsBackButton;
        public Button MainMenuPlayButton => friendlyPauseMenu?.MainMenuPlayButton;
        public Button MainMenuBackButton => friendlyPauseMenu?.MainMenuBackButton;
        public Slider MasterVolumeSlider => friendlyPauseMenu?.MasterVolumeSlider;
        public Text MasterVolumeValueText => friendlyPauseMenu?.MasterVolumeValueText;
        public Text MuteValueText => friendlyPauseMenu?.MuteValueText;
        public Text QualityValueText => friendlyPauseMenu?.QualityValueText;
        public Text PauseTitleText => friendlyPauseMenu?.PauseTitleText;
        public Text SettingsTitleText => friendlyPauseMenu?.SettingsTitleText;
        public Text MainMenuTitleText => friendlyPauseMenu?.MainMenuTitleText;
        public Text MainMenuGameTitleText => friendlyPauseMenu?.MainMenuGameTitleText;
        public Text MainMenuHintText => friendlyPauseMenu?.MainMenuHintText;
        public GameObject PauseMenuView => friendlyPauseMenu?.PauseView;
        public GameObject SettingsPanel => friendlyPauseMenu?.SettingsView;
        public GameObject MainMenuPanel => friendlyPauseMenu?.MainMenuView;
        public Button ReviewResultButton => reviewResultButton;
        public GameObject ResultPanel => resultPanel;
        public Text ResultScoreValue => resultScoreValue;
        public Text ResultLevelValue => resultLevelValue;
        public Button ResultRestartButton => resultRestartButton;
        public Button ResultResumeButton => resultResumeButton;
        public GameObject UnicodeQaProbe => unicodeQaProbe;
        public TextMeshProUGUI UnicodeQaText => unicodeQaText;
        public MobileControlSurface MobileControls => mobileControls;
        public RectTransform TurboIndicatorRoot => turboIndicatorRoot;
        public CanvasGroup TurboIndicatorCanvasGroup => turboIndicatorCanvasGroup;
        public Image TurboTrack => turboTrack;
        public Image TurboFill => turboFill;
        public Image TurboIcon => turboIcon;
        public RectTransform HudScoreGroup => hudScoreGroup;
        public RectTransform HudGhostGroup => hudGhostGroup;
        public Text HudModeLabel => hudModeLabel;
        public Text HudTimerValue => hudTimerValue;
        public RectTransform HudRivalsGroup => hudRivalsGroup;
        public Text HudRivalsValue => hudRivalsValue;
        public System.Collections.Generic.IReadOnlyList<Image> HudSeparators =>
            hudSeparators ?? System.Array.Empty<Image>();
        public UiInteractionAudioPlayer UiInteractionAudio => uiInteractionAudio;
        public UiLocalizationController UiLocalization => uiLocalization;
        public UiAccessibilityController UiAccessibility => uiAccessibility;
        public LocalSettingsController LocalSettings => friendlyPauseMenu?.LocalSettings;
        public PlatformRuntimeController PlatformRuntime => platformRuntime;
        public PolarityArenaSession BoundSession => boundSession;
        public TurboReservePhase TurboPhase { get; private set; } = TurboReservePhase.Ready;
        public float TurboFillAmount => turboFill == null ? 0f : turboFill.fillAmount;
        public ArenaPresentationState State { get; private set; }
        public int BindOperationCount => bindOperationCount;
        public int ListenerSlotCount => boundSession == null ? 0 : 6;
        public GameplaySnapshot LastAppliedSnapshot { get; private set; }
        public int LastAppliedSnapshotRevision { get; private set; } = -1;
        public int LastAppliedSnapshotFrame { get; private set; } = -1;
        public int SnapshotApplyCount { get; private set; }
        public int ResponsiveLayoutApplyCount => responsiveLayoutApplyCount;
        public float ProgressFillAmount => progressFill == null ? 0f : progressFill.fillAmount;

        private void Awake()
        {
            EnsureUiInteractionAudio();
            EnsureFriendlyPauseMenu();
            EnsureUiInfrastructure();
            EnsurePlatformRuntime();
            CacheResponsiveReferences();
            EnsureApprovedResultPresentation();
            ConfigureResultNavigation();
            SetTurboState(1f, TurboReservePhase.Ready);
            ApplyResponsiveMetrics(Screen.width, Screen.height);
        }

        private void Update()
        {
            UpdateHudVisibilityForMenu();
            var size = new Vector2Int(Screen.width, Screen.height);
            var safeArea = safeAreaFitter == null ? new Rect(0f, 0f, size.x, size.y) : safeAreaFitter.AppliedSafeArea;
            if (size == lastScreenSize && safeArea == lastResponsiveSafeArea) return;
            ApplyResponsiveMetrics(size.x, size.y);
        }

        public void Configure(
            Canvas targetCanvas,
            SafeAreaFitter fitter,
            RectTransform capsule,
            Text label,
            Text score,
            Text level,
            Image progress,
            Button pause,
            GameObject pausePanel,
            Button resume,
            Button pauseRestart,
            Button showResult,
            GameObject results,
            Text resultScore,
            Text resultLevel,
            Button playAgain,
            Button backToArena,
            GameObject unicodeProbe = null,
            TextMeshProUGUI unicodeText = null,
            MobileControlSurface mobileControlSurface = null,
            RectTransform turboRoot = null,
            CanvasGroup turboCanvasGroup = null,
            Image turboTrackImage = null,
            Image turboFillImage = null,
            Image turboIconImage = null)
        {
            canvas = targetCanvas;
            canvasScaler = canvas != null ? canvas.GetComponent<CanvasScaler>() : null;
            safeAreaFitter = fitter;
            scoreCapsule = capsule;
            scoreLabel = label;
            scoreValue = score;
            levelValue = level;
            progressFill = progress;
            pauseButton = pause;
            pausedPanel = pausePanel;
            resumeButton = resume;
            pausedRestartButton = pauseRestart;
            reviewResultButton = showResult;
            resultPanel = results;
            resultScoreValue = resultScore;
            resultLevelValue = resultLevel;
            resultRestartButton = playAgain;
            resultResumeButton = backToArena;
            unicodeQaProbe = unicodeProbe;
            unicodeQaText = unicodeText;
            mobileControls = mobileControlSurface;
            turboIndicatorRoot = turboRoot;
            turboIndicatorCanvasGroup = turboCanvasGroup;
            turboTrack = turboTrackImage;
            turboFill = turboFillImage;
            turboIcon = turboIconImage;
            responsiveReferencesCached = false;
            hasResponsiveLayout = false;
            renderedScore = int.MinValue;
            renderedLevel = int.MinValue;
            EnsureUiInteractionAudio();
            EnsureFriendlyPauseMenu();
            EnsureUiInfrastructure();
            CacheResponsiveReferences();
        }

        public void ConfigureUiInfrastructure(UiLocalizationController localization,
            UiAccessibilityController accessibility, PlatformRuntimeController runtime)
        {
            uiLocalization = localization;
            uiAccessibility = accessibility;
            platformRuntime = runtime;
            ConfigureResultNavigation();
            hasResponsiveLayout = false;
            lastResponsiveContentSignature = int.MinValue;
        }

        public void ConfigureWarmAppBar(RectTransform scoreGroup, RectTransform ghostGroup,
            Text modeLabel, Text timerValue, RectTransform rivalsGroup, Text rivalsValue,
            Image[] separators)
        {
            hudScoreGroup = scoreGroup;
            hudGhostGroup = ghostGroup;
            hudModeLabel = modeLabel;
            hudTimerValue = timerValue;
            hudRivalsGroup = rivalsGroup;
            hudRivalsValue = rivalsValue;
            hudSeparators = separators ?? System.Array.Empty<Image>();
            if (hudModeLabel != null)
                hudModeLabel.text = uiLocalization == null
                    ? UiTextCatalog.Get(UiTextCatalog.FallbackLocale, UiTextKey.GhostBattle)
                    : uiLocalization.Get(UiTextKey.GhostBattle);
            responsiveReferencesCached = false;
            hasResponsiveLayout = false;
            lastResponsiveContentSignature = int.MinValue;
        }

        public void SetMatchContext(bool available, string title, string status)
        {
            EnsureFriendlyPauseMenu();
            var safeTitle = title ?? string.Empty;
            var safeStatus = status ?? string.Empty;
            var availabilityChanged = hudMatchContextAvailable != available ||
                                      friendlyPauseMenu != null &&
                                      friendlyPauseMenu.HasMatchContext != available;
            var titleChanged = !string.Equals(renderedMatchTitle, safeTitle,
                System.StringComparison.Ordinal);
            var statusChanged = !string.Equals(renderedMatchStatus, safeStatus,
                System.StringComparison.Ordinal);
            if (availabilityChanged || titleChanged || statusChanged)
                friendlyPauseMenu?.SetMatchContext(available, safeTitle, safeStatus);
            hudMatchContextAvailable = available;
            renderedMatchTitle = safeTitle;
            renderedMatchStatus = safeStatus;
            if (hudModeLabel != null && (availabilityChanged || titleChanged))
                hudModeLabel.text = available
                    ? (uiLocalization == null
                        ? UiTextCatalog.Get(UiTextCatalog.FallbackLocale, UiTextKey.GhostBattle)
                        : uiLocalization.Get(UiTextKey.GhostBattle))
                    : string.Empty;
            if (hudTimerValue != null && (availabilityChanged || titleChanged))
                hudTimerValue.text = available ? ExtractTimer(safeTitle) : string.Empty;
            if (hudRivalsValue != null && !available &&
                (availabilityChanged || !string.IsNullOrEmpty(renderedStandings)))
            {
                renderedStandings = string.Empty;
                hudRivalsValue.text = string.Empty;
            }
            if (!availabilityChanged) return;
            hasResponsiveLayout = false;
            ApplyResponsiveMetrics(Screen.width, Screen.height);
        }

        public void SetGhostBattleContext(bool available, string title, string status,
            string playerValue, int rivalCount)
        {
            SetGhostBattleContext(available, title, status,
                (string.IsNullOrWhiteSpace(playerValue) ? "0" : playerValue.Trim()) + "/" +
                Mathf.Max(0, rivalCount).ToString(CultureInfo.InvariantCulture));
        }

        public void SetGhostBattleContext(bool available, string title, string status,
            string standingsValue)
        {
            SetMatchContext(available, title, status);
            var safeStandings = available && !string.IsNullOrWhiteSpace(standingsValue)
                ? standingsValue.Trim()
                : string.Empty;
            if (string.Equals(renderedStandings, safeStandings,
                    System.StringComparison.Ordinal))
                return;
            renderedStandings = safeStandings;
            if (hudRivalsValue != null)
            {
                var compact = Screen.width / Mathf.Max(1f, BrowserDevicePixelRatio()) < 700f;
                hudRivalsValue.text = compact && safeStandings.Length > 0
                    ? CompactRivalsLabel() + "  " + safeStandings
                    : safeStandings;
            }
        }

        public void SetGameplayHudSuppressed(bool suppressed)
        {
            if (gameplayHudSuppressed == suppressed)
            {
                if (sourceCampaignPresentation) UpdateHudVisibilityForMenu();
                return;
            }
            gameplayHudSuppressed = suppressed;
            UpdateHudVisibilityForMenu();
        }

        public void SetSourceCampaignPresentation(bool active)
        {
            sourceCampaignPresentation = active;
            SetGameplayHudSuppressed(active);
            SetState(State);
        }

        public void SetGameplayNavigationVisible(bool visible)
        {
            if (gameplayNavigationVisible == visible) return;
            gameplayNavigationVisible = visible;
            hasResponsiveLayout = false;
            lastResponsiveContentSignature = int.MinValue;
        }

        public void Bind(PolarityArenaSession session)
        {
            EnsureFriendlyPauseMenu();
            EnsurePlatformRuntime();
            if (boundSession != null)
            {
                pauseButton.onClick.RemoveListener(boundSession.Pause);
                resumeButton.onClick.RemoveListener(boundSession.Resume);
                pausedRestartButton?.onClick.RemoveListener(boundSession.RestartSession);
                pausedRestartButton?.onClick.RemoveListener(RestartBoundSession);
                reviewResultButton.onClick.RemoveListener(boundSession.ShowResultForReview);
                resultRestartButton.onClick.RemoveListener(boundSession.RestartSession);
                resultRestartButton.onClick.RemoveListener(RestartBoundSession);
                resultResumeButton.onClick.RemoveListener(boundSession.Resume);
            }

            boundSession = session;
            var growthFeedback = GetComponent<GameplayGrowthFeedback>();
            if (growthFeedback == null) growthFeedback = gameObject.AddComponent<GameplayGrowthFeedback>();
            growthFeedback.Bind(this, session);
            if (friendlyPauseMenu != null) friendlyPauseMenu.Bind(session);
            if (platformRuntime != null) platformRuntime.Bind(session);
            bindOperationCount++;
            if (boundSession == null) return;
            pauseButton.onClick.AddListener(boundSession.Pause);
            resumeButton.onClick.AddListener(boundSession.Resume);
            pausedRestartButton?.onClick.AddListener(RestartBoundSession);
            reviewResultButton.onClick.AddListener(boundSession.ShowResultForReview);
            resultRestartButton.onClick.AddListener(RestartBoundSession);
            resultResumeButton.onClick.AddListener(boundSession.Resume);
        }

        public void ApplySnapshot(GameplaySnapshot snapshot, int revision = -1, int publishedFrame = -1)
        {
            LastAppliedSnapshot = snapshot;
            LastAppliedSnapshotRevision = revision;
            LastAppliedSnapshotFrame = publishedFrame;
            SnapshotApplyCount++;
            if (renderedScore != snapshot.displayScore)
            {
                renderedScore = snapshot.displayScore;
                var formattedScore = FormatInteger(snapshot.displayScore);
                scoreValue.text = formattedScore;
                resultScoreValue.text = formattedScore;
            }
            if (renderedLevel != snapshot.level)
            {
                renderedLevel = snapshot.level;
                levelValue.text = FormatLevelShort(snapshot.level);
                resultLevelValue.text = FormatLevelLong(snapshot.level);
            }
            progressFill.fillAmount = Mathf.Clamp01(snapshot.levelProgress01);
            ApplyResponsiveMetrics(lastScreenSize.x > 0 ? lastScreenSize.x : Screen.width,
                lastScreenSize.y > 0 ? lastScreenSize.y : Screen.height);
        }

        private void RestartBoundSession()
        {
            var frontend = GetComponent<FrontendFlowController>();
            if (frontend != null && frontend.RestartCurrentRun()) return;
            boundSession?.RestartSession();
        }

        public void SetState(ArenaPresentationState state)
        {
            EnsureFriendlyPauseMenu();
            EnsurePlatformRuntime();
            State = state;
            platformRuntime?.SetGameplayActive(state == ArenaPresentationState.Playing);
            if (sourceCampaignPresentation)
            {
                pausedPanel.SetActive(false);
                resultPanel.SetActive(false);
                pauseButton.gameObject.SetActive(false);
                mobileControls?.SetGameplayActive(state == ArenaPresentationState.Playing &&
                    (boundSession == null || !boundSession.PlatformSuspended));
                return;
            }
            if (state == ArenaPresentationState.Result)
            {
                EnsureApprovedResultPresentation();
                approvedResultPresentation?.CaptureBackdrop();
            }
            pausedPanel.SetActive(state == ArenaPresentationState.Paused);
            resultPanel.SetActive(state == ArenaPresentationState.Result);
            pauseButton.gameObject.SetActive(state == ArenaPresentationState.Playing);
            if (mobileControls != null)
                mobileControls.SetGameplayActive(state == ArenaPresentationState.Playing &&
                    (boundSession == null || !boundSession.PlatformSuspended));
            if (state == ArenaPresentationState.Paused && friendlyPauseMenu != null)
            {
                ApplyResponsiveMetrics(Screen.width, Screen.height);
                friendlyPauseMenu.ShowPauseMenu();
            }
            else if (state == ArenaPresentationState.Result && EventSystem.current != null &&
                     resultRestartButton != null)
            {
                EventSystem.current.SetSelectedGameObject(resultRestartButton.gameObject);
            }
            else if (state == ArenaPresentationState.Playing && EventSystem.current != null)
            {
                var selected = EventSystem.current.currentSelectedGameObject;
                if (selected != null && ((resultPanel != null && selected.transform.IsChildOf(resultPanel.transform)) ||
                                         (pausedPanel != null && selected.transform.IsChildOf(pausedPanel.transform))))
                    EventSystem.current.SetSelectedGameObject(null);
            }
            UpdateHudVisibilityForMenu();
            UpdateTurboVisibility();
        }

        public bool TryHandlePauseBack()
        {
            var standings = GetComponentInChildren<MatchAwarenessHud>(true);
            if (standings != null && standings.FullOpen) { standings.CloseStandings(); return true; }
            var frontend = GetComponent<FrontendFlowController>();
            if (frontend != null && frontend.TryHandleBack()) return true;
            return friendlyPauseMenu != null && friendlyPauseMenu.TryHandleBack();
        }

        public void SetUiLocale(string requestedLocale)
        {
            EnsureUiInfrastructure();
            if (uiLocalization == null)
                throw new System.InvalidOperationException("Gameplay HUD has no saved UI localizer.");
            uiLocalization.SetLocale(requestedLocale);
        }

        public void SetReducedMotion(bool reducedMotion)
        {
            EnsureUiInfrastructure();
            if (uiAccessibility == null)
                throw new System.InvalidOperationException("Gameplay HUD has no saved accessibility controller.");
            uiAccessibility.SetReducedMotion(reducedMotion);
        }

        public void RefreshLocalizedText()
        {
            if (uiLocalization == null) return;
            if (hudModeLabel != null)
                hudModeLabel.text = hudMatchContextAvailable
                    ? uiLocalization.Get(UiTextKey.GhostBattle)
                    : string.Empty;
            if (renderedScore != int.MinValue)
            {
                var formattedScore = uiLocalization.FormatInteger(renderedScore);
                if (scoreValue != null) scoreValue.text = formattedScore;
                if (resultScoreValue != null) resultScoreValue.text = formattedScore;
            }
            if (renderedLevel != int.MinValue)
            {
                if (levelValue != null) levelValue.text = uiLocalization.FormatLevelShort(renderedLevel);
                if (resultLevelValue != null) resultLevelValue.text = uiLocalization.FormatLevelLong(renderedLevel);
            }
            hasResponsiveLayout = false;
            lastResponsiveContentSignature = int.MinValue;
            if (scoreCapsule != null)
                ApplyResponsiveMetrics(lastScreenSize.x > 0 ? lastScreenSize.x : Screen.width,
                    lastScreenSize.y > 0 ? lastScreenSize.y : Screen.height);
        }

        public void SetTurboState(float charge01, TurboReservePhase phase)
        {
            TurboPhase = phase;
            if (turboFill == null || turboIcon == null) return;

            turboFill.fillAmount = Mathf.Clamp01(charge01);
            Color color;
            float alpha;
            switch (phase)
            {
                case TurboReservePhase.Boosting:
                    color = TurboActiveColor;
                    alpha = 1f;
                    break;
                case TurboReservePhase.Exhausted:
                case TurboReservePhase.AwaitingRelease:
                    color = TurboExhaustedColor;
                    alpha = 1f;
                    break;
                case TurboReservePhase.RechargeDelay:
                case TurboReservePhase.Recharging:
                    color = TurboRechargeColor;
                    alpha = 0.90f;
                    break;
                default:
                    color = TurboReadyColor;
                    alpha = 0.92f;
                    break;
            }

            turboFill.color = color;
            turboIcon.color = color;
            if (turboIndicatorCanvasGroup != null) turboIndicatorCanvasGroup.alpha = alpha;
            UpdateTurboVisibility();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public void ApplyQaLayoutFixture(int displayedScore, string levelText, float progress01)
        {
            if (displayedScore < 0) throw new System.ArgumentOutOfRangeException(nameof(displayedScore));
            if (string.IsNullOrWhiteSpace(levelText)) throw new System.ArgumentException("Level fixture text is required.", nameof(levelText));
            scoreValue.text = FormatInteger(displayedScore);
            levelValue.text = levelText;
            progressFill.fillAmount = Mathf.Clamp01(progress01);
            resultScoreValue.text = scoreValue.text;
            var levelToken = levelText.Trim();
            if (levelToken.StartsWith("LVL ", System.StringComparison.OrdinalIgnoreCase))
                levelToken = levelToken.Substring(4);
            else
                levelToken = levelToken.TrimStart('L', 'l');
            resultLevelValue.text = uiLocalization == null
                ? "LEVEL " + levelToken
                : uiLocalization.FormatLevelLongText(levelToken);
            renderedScore = int.MinValue;
            renderedLevel = int.MinValue;
            hasResponsiveLayout = false;
            ApplyResponsiveMetrics(lastScreenSize.x > 0 ? lastScreenSize.x : Screen.width,
                lastScreenSize.y > 0 ? lastScreenSize.y : Screen.height);
        }

        public void SetUnicodeQaProbeActive(bool active)
        {
            if (unicodeQaProbe == null || unicodeQaText == null)
                throw new System.InvalidOperationException("Saved Unicode QA probe references are incomplete.");
            unicodeQaText.text = UnicodeQaFixture;
            unicodeQaProbe.SetActive(active);
        }
#endif

        public void ValidateOrThrow()
        {
            EnsureUiInteractionAudio();
            EnsureFriendlyPauseMenu();
            EnsureUiInfrastructure();
            EnsurePlatformRuntime();
            if (uiInteractionAudio == null)
                throw new System.InvalidOperationException("Gameplay HUD requires the saved UI interaction audio player.");
            uiInteractionAudio.ValidateOrThrow();
            if (friendlyPauseMenu == null)
                throw new System.InvalidOperationException("Gameplay HUD requires the saved friendly pause-menu hierarchy.");
            friendlyPauseMenu.ValidateOrThrow();
            if (uiLocalization == null || uiAccessibility == null)
                throw new System.InvalidOperationException(
                    "Gameplay HUD requires saved localization and accessibility controllers.");
            uiLocalization.ValidateOrThrow();
            uiAccessibility.ValidateOrThrow();
            if (platformRuntime == null)
                throw new System.InvalidOperationException("Gameplay HUD requires the saved platform runtime.");
            platformRuntime.ValidateOrThrow();
            if (canvas == null || canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                throw new System.InvalidOperationException("Gameplay HUD requires a saved ScreenSpaceOverlay Canvas.");
            if (canvasScaler == null || canvasScaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize ||
                canvasScaler.screenMatchMode != CanvasScaler.ScreenMatchMode.MatchWidthOrHeight ||
                Vector2.Distance(canvasScaler.referenceResolution, ReferenceResolution) > 0.001f)
                throw new System.InvalidOperationException(
                    "Gameplay HUD requires a saved 360x640 ScaleWithScreenSize CanvasScaler.");
            if (safeAreaFitter == null || scoreCapsule == null || scoreLabel == null || scoreValue == null || levelValue == null || progressFill == null)
                throw new System.InvalidOperationException("Gameplay HUD primary references are incomplete.");
            if (pauseButton == null || resumeButton == null || reviewResultButton == null || resultRestartButton == null || resultResumeButton == null)
                throw new System.InvalidOperationException("Gameplay HUD action references are incomplete.");
            if (pausedPanel == null || resultPanel == null || resultScoreValue == null || resultLevelValue == null)
                throw new System.InvalidOperationException("Gameplay HUD state panels are incomplete.");
            if (unicodeQaProbe == null || unicodeQaText == null || unicodeQaText.font == null)
                throw new System.InvalidOperationException("Gameplay HUD saved TMP Unicode QA probe is incomplete.");
            if (mobileControls == null)
                throw new System.InvalidOperationException("Gameplay HUD saved mobile controls are incomplete.");
            if (turboIndicatorRoot == null || turboIndicatorCanvasGroup == null || turboTrack == null ||
                turboFill == null || turboIcon == null)
                throw new System.InvalidOperationException("Gameplay HUD saved turbo indicator references are incomplete.");
            if (hudScoreGroup == null || hudGhostGroup == null || hudModeLabel == null ||
                hudTimerValue == null || hudRivalsGroup == null || hudRivalsValue == null ||
                hudSeparators == null || hudSeparators.Length != 5 || hudSeparators.Any(item => item == null))
                throw new System.InvalidOperationException("Warm Paper single-row app-bar references are incomplete.");
            if (turboIndicatorRoot.parent != scoreCapsule)
                throw new System.InvalidOperationException(
                    "Turbo indicator must be saved inside the unified score module.");
            if (pauseButton.transform.parent != scoreCapsule || hudScoreGroup.parent != scoreCapsule ||
                hudGhostGroup.parent != scoreCapsule || hudRivalsGroup.parent != scoreCapsule)
                throw new System.InvalidOperationException(
                    "Level, score, turbo, match, rivals, and Pause must share one top app-bar hierarchy.");
            if (scoreCapsule.GetComponentsInChildren<Transform>(true).Any(item =>
                    item.name.IndexOf("wifi", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    item.name.IndexOf("network", System.StringComparison.OrdinalIgnoreCase) >= 0))
                throw new System.InvalidOperationException(
                    "The approved app bar must not contain Wi-Fi or network-status UI.");
            if (turboTrack.raycastTarget || turboFill.raycastTarget || turboIcon.raycastTarget ||
                turboFill.type != Image.Type.Filled || turboFill.fillMethod != Image.FillMethod.Horizontal)
                throw new System.InvalidOperationException("Turbo indicator must be a non-raycast horizontal fill.");
            if (turboTrack.sprite == null || turboFill.sprite == null || turboIcon.sprite == null)
                throw new System.InvalidOperationException("Turbo indicator project-owned sprites are incomplete.");
            mobileControls.ValidateOrThrow();
            var pauseRect = (RectTransform)pauseButton.transform;
            // Corner HUD counter-scales the capsule to keep physical targets constant.
            // Include the child/ancestor scales below the Canvas before applying its scale;
            // logical size alone would incorrectly reject the 44 px target at small viewports.
            var inheritedScale = Vector3.one;
            for (var node = pauseRect.transform; node != null && node != canvas.transform; node = node.parent)
                inheritedScale = Vector3.Scale(inheritedScale, node.localScale);
            var viewportScale = canvas.scaleFactor /
                                Mathf.Max(1f, BrowserDevicePixelRatio());
            var pauseWidthPixels = Mathf.Max(Mathf.Abs(pauseRect.rect.width),
                                       Mathf.Abs(pauseRect.sizeDelta.x)) * Mathf.Abs(inheritedScale.x) * viewportScale;
            var pauseHeightPixels = Mathf.Max(Mathf.Abs(pauseRect.rect.height),
                                        Mathf.Abs(pauseRect.sizeDelta.y)) * Mathf.Abs(inheritedScale.y) * viewportScale;
            if (pauseWidthPixels + 0.001f < 44f || pauseHeightPixels + 0.001f < 44f)
                throw new System.InvalidOperationException("Pause target must be at least 44x44 CSS pixels.");
            var scorePlate = scoreCapsule.GetComponent<Image>();
            var badge = LevelBadge;
            var levelPlate = badge == null ? null : badge.GetComponent<Image>();
            var pausePlate = pauseButton.GetComponent<Image>();
            if (scorePlate == null || scorePlate.sprite == null || scorePlate.type != Image.Type.Sliced ||
                levelPlate == null || levelPlate.sprite == null || pausePlate == null || pausePlate.sprite == null)
                throw new System.InvalidOperationException("Gameplay HUD Warm Paper plate bindings are incomplete.");
            ValidateResultNavigationOrThrow();
            ValidateFocusFeedbackOrThrow(reviewResultButton, resultRestartButton, resultResumeButton);
        }

        public void ApplyResponsiveMetrics(int width, int height)
        {
            if (scoreCapsule == null) return;
            EnsureFriendlyPauseMenu();
            var safeArea = safeAreaFitter == null ? new Rect(0f, 0f, width, height) : safeAreaFitter.AppliedSafeArea;
            if (safeArea.width <= 0f || safeArea.height <= 0f) safeArea = new Rect(0f, 0f, width, height);
            var stressLevel = levelValue != null && levelValue.text.Length > 2;
            var scoreTextLength = scoreValue == null || scoreValue.text == null ? 0 : scoreValue.text.Length;
            var levelTextLength = levelValue == null || levelValue.text == null ? 0 : levelValue.text.Length;
            var contentSignature = scoreTextLength * 397 ^ levelTextLength ^
                                   (hudMatchContextAvailable ? 0x4000 : 0) ^
                                   (gameplayNavigationVisible ? 0x8000 : 0);
            var screenSize = new Vector2Int(width, height);
            UpdateHudVisibilityForMenu();
            if (hasResponsiveLayout && screenSize == lastScreenSize && safeArea == lastResponsiveSafeArea &&
                stressLevel == lastResponsiveStressLevel && contentSignature == lastResponsiveContentSignature)
                return;

            CacheResponsiveReferences();
            if (canvasScaler == null && canvas != null) canvasScaler = canvas.GetComponent<CanvasScaler>();
            if (canvasScaler != null)
            {
                canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                canvasScaler.referenceResolution = ReferenceResolution;
                canvasScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                // Runtime landscape matches height so modal typography and action
                // targets retain their accepted density. The prefab's balanced
                // authored default separately keeps a non-Play Game view compact.
                canvasScaler.matchWidthOrHeight = width > height ? RuntimeLandscapeMatchWidthOrHeight : 0f;
            }
            var devicePixelRatio = BrowserDevicePixelRatio();
            var cssWidth = width / devicePixelRatio;
            var cssHeight = height / devicePixelRatio;
            var cssSafeArea = new Rect(safeArea.x / devicePixelRatio, safeArea.y / devicePixelRatio,
                safeArea.width / devicePixelRatio, safeArea.height / devicePixelRatio);
            var landscape = cssWidth > cssHeight;
            var tabletPortrait = !landscape && cssWidth >= 700f && cssHeight >= 900f;
            var pixelScale = ExpectedCanvasScale(width, height);
            // Awake validation runs before CanvasScaler.Update. Synchronize the
            // canvas with the scale used to lay out physical hit targets now.
            if (canvas != null) canvas.scaleFactor = pixelScale;
            var cssCanvasScale = pixelScale / devicePixelRatio;
            var minimumActionLogical = landscape
                ? Mathf.Ceil(44f / Mathf.Max(0.0001f, cssCanvasScale))
                : 48f;
            var readableLabelLogical = landscape
                ? Mathf.CeilToInt(12f / Mathf.Max(0.0001f, cssCanvasScale))
                : 14;
            ApplyWarmAppBarLayout(cssSafeArea, cssCanvasScale, landscape, tabletPortrait,
                stressLevel, scoreTextLength, levelTextLength);
            ApplyModalActionMetrics(landscape, Mathf.Max(52f, minimumActionLogical), readableLabelLogical,
                cssCanvasScale);
            EnsureApprovedResultPresentation();
            approvedResultPresentation?.Apply(cssSafeArea.width, cssSafeArea.height,
                1f / Mathf.Max(.0001f, cssCanvasScale));
            if (mobileControls != null) mobileControls.ApplyLayout(width, height, safeArea);
            ApplyModalCoverage(pausedPanel, safeArea, width, height, pixelScale);
            ApplyModalCoverage(resultPanel, safeArea, width, height, pixelScale);
            if (friendlyPauseMenu != null)
                friendlyPauseMenu.ApplyLayout(safeArea, width, height, pixelScale);
            UpdateHudVisibilityForMenu();
            lastResponsiveSafeArea = safeArea;
            lastScreenSize = screenSize;
            lastResponsiveStressLevel = stressLevel;
            lastResponsiveContentSignature = contentSignature;
            hasResponsiveLayout = true;
            responsiveLayoutApplyCount++;
        }

        internal GameplayCornerHud CornerHud { get; set; }

        private void ApplyWarmAppBarLayout(Rect safeArea, float pixelScale,
            bool landscape, bool tabletPortrait, bool stressLevel, int scoreTextLength,
            int levelTextLength)
        {
            if (CornerHud != null)
            {
                CornerHud.ApplyLayout();
                return;
            }
            var scale = Mathf.Max(0.0001f, pixelScale);
            var mobilePortrait = !landscape && !tabletPortrait;
            var matchVisible = hudMatchContextAvailable && hudGhostGroup != null && hudRivalsGroup != null;
            var marginPixels = mobilePortrait ? 16f : 24f;
            var barHeightPixels = mobilePortrait && matchVisible
                ? 124f
                : landscape ? 84f : tabletPortrait ? 74f : 64f;
            var routeButtonWidthPixels = FrontendFlowController.GameplayHomeWidthCss(
                mobilePortrait, uiLocalization?.ActiveLocale);
            var stackGameplayRoute = mobilePortrait && gameplayNavigationVisible;
            var leadingRoutePixels = gameplayNavigationVisible && !stackGameplayRoute
                ? routeButtonWidthPixels + FrontendFlowController.GameplayHeaderGapCss
                : 0f;
            var barWidthPixels = Mathf.Max(180f,
                safeArea.width - marginPixels * 2f - leadingRoutePixels);
            var barWidth = barWidthPixels / scale;
            var barHeight = barHeightPixels / scale;
            var innerPadding = 8f / scale;
            var pauseSizePixels = landscape ? 62f : tabletPortrait ? 52f : 48f;
            var pauseSize = Mathf.Max(44f / scale, pauseSizePixels / scale);

            scoreCapsule.anchorMin = scoreCapsule.anchorMax = new Vector2(0.5f, 1f);
            scoreCapsule.pivot = new Vector2(0.5f, 1f);
            scoreCapsule.sizeDelta = new Vector2(barWidth, barHeight);
            var barCenterPixels = marginPixels + leadingRoutePixels + barWidthPixels * 0.5f;
            var barTopPixels = marginPixels + (stackGameplayRoute
                ? 64f + FrontendFlowController.GameplayHeaderGapCss
                : 0f);
            scoreCapsule.anchoredPosition = new Vector2(
                (barCenterPixels - safeArea.width * 0.5f) / scale,
                -barTopPixels / scale);
            scoreCapsule.localScale = Vector3.one;
            WarmPaperUiGeometry.ApplySlicedRadius(scoreCapsule.GetComponent<Image>(),
                WarmPaperUiGeometry.AppBarRadiusPixels, scale);
            WarmPaperUiGeometry.ApplySlicedRadius(FindImage(scoreCapsule, "WarmCardHighlight"),
                WarmPaperUiGeometry.AppBarRadiusPixels, scale);
            WarmPaperUiGeometry.ApplySlicedRadius(FindImage(scoreCapsule, "WarmCardOutline"),
                WarmPaperUiGeometry.AppBarRadiusPixels, scale);

            var contentWidth = Mathf.Max(1f, barWidth - innerPadding * 2f - pauseSize);
            if (levelValue != null && renderedLevel != int.MinValue)
                levelValue.text = FormatLevelShort(renderedLevel);
            if (mobilePortrait && matchVisible)
            {
                ApplyMobilePortraitMatchAppBar(barWidth, scale, pauseSize);
                FinalizeAppBarVisuals(scale);
                return;
            }
            var weights = matchVisible
                ? mobilePortrait
                    ? new[] { 0.08f, 0.10f, 0.16f, 0.20f, 0.46f }
                    : new[] { 0.09f, 0.12f, 0.20f, 0.24f, 0.35f }
                : new[] { 0.15f, 0.22f, 0.63f };
            var x = innerPadding;
            var boundaryIndex = 0;

            var levelWidth = contentWidth * weights[0];
            var levelInset = 5f / scale;
            var badgeExtra = Mathf.Clamp((levelTextLength - 2) * 5f / scale, 0f, 18f / scale);
            SetTopLeftRect(levelBadge, x + levelInset, 7f / scale,
                Mathf.Max(1f, levelWidth - levelInset * 2f + badgeExtra), barHeight - 14f / scale);
            WarmPaperUiGeometry.ApplySlicedRadius(levelBadge == null ? null : levelBadge.GetComponent<Image>(),
                WarmPaperUiGeometry.RowRadiusPixels, scale);
            WarmPaperUiGeometry.ApplySlicedRadius(FindImage(levelBadge, "WarmInsetOutline"),
                WarmPaperUiGeometry.RowRadiusPixels, scale);
            SetTextPhysical(levelValue, mobilePortrait ? 15f : 18f, scale,
                mobilePortrait ? 14f : 18f);
            x += levelWidth;
            PlaceSeparator(boundaryIndex++, x, barHeight, scale, true);

            var scoreWidth = contentWidth * weights[1];
            SetTopLeftRect(hudScoreGroup, x, 0f, scoreWidth, barHeight);
            if (scoreLabel != null) scoreLabel.gameObject.SetActive(true);
            var scoreInset = 7f / scale;
            if (mobilePortrait)
            {
                SetTopLeftRect(scoreLabelRect, scoreInset, 3f / scale,
                    Mathf.Max(1f, scoreWidth - scoreInset * 2f), 21f / scale);
                SetTopLeftRect(scoreValueRect, scoreInset, 22f / scale,
                    Mathf.Max(1f, scoreWidth - scoreInset * 2f), barHeight - 25f / scale);
                if (scoreLabel != null) scoreLabel.alignment = TextAnchor.MiddleCenter;
                if (scoreValue != null) scoreValue.alignment = TextAnchor.MiddleCenter;
            }
            else
            {
                SetTopLeftRect(scoreLabelRect, scoreInset, 5f / scale,
                    Mathf.Max(1f, scoreWidth - scoreInset * 2f), 24f / scale);
                SetTopLeftRect(scoreValueRect, scoreInset, 29f / scale,
                    Mathf.Max(1f, scoreWidth - scoreInset * 2f), barHeight - 33f / scale);
                if (scoreLabel != null) scoreLabel.alignment = TextAnchor.MiddleCenter;
                if (scoreValue != null) scoreValue.alignment = TextAnchor.MiddleCenter;
            }
            SetTextPhysical(scoreLabel, mobilePortrait ? 12f : 16f, scale,
                mobilePortrait ? 12f : 16f);
            SetTextPhysical(scoreValue,
                mobilePortrait ? 17f : stressLevel || scoreTextLength > 7 ? 20f : 22f,
                scale, mobilePortrait ? 15f : 20f);
            x += scoreWidth;
            PlaceSeparator(boundaryIndex++, x, barHeight, scale, true);

            var turboWeightIndex = 2;
            var turboWidth = contentWidth * weights[turboWeightIndex];
            SetTopLeftRect(turboIndicatorRoot, x, 0f, turboWidth, barHeight);
            if (turboIndicatorRoot != null) turboIndicatorRoot.localScale = Vector3.one;
            var boltPixels = mobilePortrait ? 14f : 22f;
            var boltSize = boltPixels / scale;
            var turboInset = (mobilePortrait ? 4f : 8f) / scale;
            var turboGap = (mobilePortrait ? 3f : 6f) / scale;
            var turboTrackHeight = Mathf.Max(5f / scale, (mobilePortrait ? 8f : 10f) / scale);
            if (turboIcon != null)
                SetTopLeftRect((RectTransform)turboIcon.transform, turboInset,
                    (barHeight - boltSize) * 0.5f, boltSize, boltSize);
            if (turboTrack != null)
            {
                SetTopLeftRect((RectTransform)turboTrack.transform,
                    turboInset + boltSize + turboGap,
                    (barHeight - turboTrackHeight) * 0.5f,
                    Mathf.Max(1f, turboWidth - turboInset * 2f - boltSize - turboGap),
                    turboTrackHeight);
                WarmPaperUiGeometry.ApplySlicedRadius(turboTrack,
                    WarmPaperUiGeometry.TrackRadiusPixels, scale);
            }
            if (turboFill != null)
            {
                var fillRect = (RectTransform)turboFill.transform;
                fillRect.anchorMin = Vector2.zero;
                fillRect.anchorMax = Vector2.one;
                fillRect.offsetMin = Vector2.zero;
                fillRect.offsetMax = Vector2.zero;
            }
            x += turboWidth;
            PlaceSeparator(boundaryIndex++, x, barHeight, scale, true);

            if (hudGhostGroup != null) hudGhostGroup.gameObject.SetActive(matchVisible);
            if (hudRivalsGroup != null) hudRivalsGroup.gameObject.SetActive(matchVisible);
            if (matchVisible)
            {
                var ghostWidth = contentWidth * weights[3];
                SetTopLeftRect(hudGhostGroup, x, 0f, ghostWidth, barHeight);
                var ghostIcon = FindImage(hudGhostGroup, "HudGhostIcon");
                var iconSize = (mobilePortrait ? 18f : 20f) / scale;
                var ghostInset = 7f / scale;
                if (ghostIcon != null) ghostIcon.gameObject.SetActive(!mobilePortrait);
                if (ghostIcon != null && !mobilePortrait)
                    SetTopLeftRect((RectTransform)ghostIcon.transform, ghostInset,
                        (barHeight - iconSize) * 0.5f, iconSize, iconSize);
                var textLeft = mobilePortrait ? ghostInset : ghostInset + iconSize + 5f / scale;
                if (hudModeLabel != null) hudModeLabel.gameObject.SetActive(true);
                if (mobilePortrait)
                {
                    SetTopLeftRect((RectTransform)hudModeLabel.transform, textLeft, 3f / scale,
                        Mathf.Max(1f, ghostWidth - textLeft - ghostInset), 21f / scale);
                    SetTopLeftRect((RectTransform)hudTimerValue.transform, textLeft, 22f / scale,
                        Mathf.Max(1f, ghostWidth - textLeft - ghostInset), barHeight - 25f / scale);
                    hudModeLabel.alignment = TextAnchor.MiddleCenter;
                    hudTimerValue.alignment = TextAnchor.MiddleCenter;
                }
                else
                {
                    SetTopLeftRect((RectTransform)hudModeLabel.transform, textLeft, 5f / scale,
                        Mathf.Max(1f, ghostWidth - textLeft - ghostInset), 24f / scale);
                    SetTopLeftRect((RectTransform)hudTimerValue.transform, textLeft, 29f / scale,
                        Mathf.Max(1f, ghostWidth - textLeft - ghostInset), barHeight - 33f / scale);
                    hudModeLabel.alignment = TextAnchor.MiddleLeft;
                    hudTimerValue.alignment = TextAnchor.MiddleLeft;
                }
                SetTextPhysical(hudModeLabel, mobilePortrait ? 11f : 16f, scale,
                    mobilePortrait ? 11f : 16f);
                SetTextPhysical(hudTimerValue, mobilePortrait ? 15f : 20f, scale,
                    mobilePortrait ? 14f : 20f);
                x += ghostWidth;
                PlaceSeparator(boundaryIndex++, x, barHeight, scale, true);

                var rivalsWidth = contentWidth * weights[4];
                SetTopLeftRect(hudRivalsGroup, x, 0f, rivalsWidth, barHeight);
                var playerIcon = FindImage(hudRivalsGroup, "HudPlayerIcon");
                var playerSize = (mobilePortrait ? 17f : 20f) / scale;
                var rivalsInset = (mobilePortrait ? 3f : 7f) / scale;
                if (hudRivalsValue != null)
                {
                    if (playerIcon != null) playerIcon.gameObject.SetActive(!mobilePortrait);
                    var standingsTextLeft = mobilePortrait
                        ? rivalsInset
                        : rivalsInset + playerSize + 5f / scale;
                    if (playerIcon != null && !mobilePortrait)
                        SetTopLeftRect((RectTransform)playerIcon.transform, rivalsInset,
                            (barHeight - playerSize) * 0.5f, playerSize, playerSize);
                    SetTopLeftRect((RectTransform)hudRivalsValue.transform, standingsTextLeft, 0f,
                        Mathf.Max(1f, rivalsWidth - standingsTextLeft - rivalsInset), barHeight);
                    hudRivalsValue.alignment = TextAnchor.MiddleCenter;
                }
                SetTextPhysical(hudRivalsValue, mobilePortrait ? 14f : 16f, scale,
                    mobilePortrait ? 14f : 12f);
                x += rivalsWidth;
                PlaceSeparator(boundaryIndex++, x, barHeight, scale, true);
            }

            if (hudSeparators != null)
                for (var index = boundaryIndex; index < hudSeparators.Length; index++)
                    if (hudSeparators[index] != null) hudSeparators[index].gameObject.SetActive(false);

            LayoutPauseButton(barWidth - innerPadding - pauseSize,
                (barHeight - pauseSize) * 0.5f, pauseSize, scale);
            FinalizeAppBarVisuals(scale);
        }

        private void ApplyMobilePortraitMatchAppBar(float barWidth, float scale, float pauseSize)
        {
            var logicalPerPixel = 1f / scale;
            hudGhostGroup.gameObject.SetActive(true);
            hudRivalsGroup.gameObject.SetActive(true);
            var inset = 8f * logicalPerPixel;
            var rowHeight = 52f * logicalPerPixel;
            var firstRowTop = inset;
            var secondRowTop = 64f * logicalPerPixel;
            var pausePixels = pauseSize * scale;
            var topContentPixels = Mathf.Max(1f, barWidth * scale - 16f - pausePixels);
            var levelPixels = Mathf.Clamp(topContentPixels * 0.18f, 44f, 52f);
            var scorePixels = Mathf.Clamp(topContentPixels * 0.33f, 76f, 96f);
            var turboPixels = Mathf.Max(1f, topContentPixels - levelPixels - scorePixels);
            var levelWidth = levelPixels * logicalPerPixel;
            var scoreWidth = scorePixels * logicalPerPixel;
            var turboWidth = turboPixels * logicalPerPixel;

            var x = inset;
            var badgeInset = 4f * logicalPerPixel;
            SetTopLeftRect(levelBadge, x + badgeInset, firstRowTop + badgeInset,
                Mathf.Max(1f, levelWidth - badgeInset * 2f), rowHeight - badgeInset * 2f);
            WarmPaperUiGeometry.ApplySlicedRadius(levelBadge == null ? null : levelBadge.GetComponent<Image>(),
                WarmPaperUiGeometry.RowRadiusPixels, scale);
            WarmPaperUiGeometry.ApplySlicedRadius(FindImage(levelBadge, "WarmInsetOutline"),
                WarmPaperUiGeometry.RowRadiusPixels, scale);
            SetTextPhysical(levelValue, 15f, scale, 14f);
            x += levelWidth;
            PlaceSeparatorRect(0, x, firstRowTop + 8f * logicalPerPixel,
                rowHeight - 16f * logicalPerPixel, scale);

            SetTopLeftRect(hudScoreGroup, x, firstRowTop, scoreWidth, rowHeight);
            if (scoreLabel != null) scoreLabel.gameObject.SetActive(true);
            var scoreInset = 8f * logicalPerPixel;
            SetTopLeftRect(scoreLabelRect, scoreInset, 2f * logicalPerPixel,
                Mathf.Max(1f, scoreWidth - scoreInset * 2f), 18f * logicalPerPixel);
            SetTopLeftRect(scoreValueRect, scoreInset, 19f * logicalPerPixel,
                Mathf.Max(1f, scoreWidth - scoreInset * 2f), rowHeight - 21f * logicalPerPixel);
            if (scoreLabel != null) scoreLabel.alignment = TextAnchor.MiddleCenter;
            if (scoreValue != null) scoreValue.alignment = TextAnchor.MiddleCenter;
            SetTextPhysical(scoreLabel, 11f, scale, 10f);
            SetTextPhysical(scoreValue, 17f, scale, 15f);
            x += scoreWidth;
            PlaceSeparatorRect(1, x, firstRowTop + 8f * logicalPerPixel,
                rowHeight - 16f * logicalPerPixel, scale);

            SetTopLeftRect(turboIndicatorRoot, x, firstRowTop, turboWidth, rowHeight);
            if (turboIndicatorRoot != null) turboIndicatorRoot.localScale = Vector3.one;
            var boltSize = 14f * logicalPerPixel;
            var turboInset = 6f * logicalPerPixel;
            var turboGap = 4f * logicalPerPixel;
            var turboTrackHeight = 8f * logicalPerPixel;
            if (turboIcon != null)
                SetTopLeftRect((RectTransform)turboIcon.transform, turboInset,
                    (rowHeight - boltSize) * 0.5f, boltSize, boltSize);
            if (turboTrack != null)
            {
                SetTopLeftRect((RectTransform)turboTrack.transform,
                    turboInset + boltSize + turboGap,
                    (rowHeight - turboTrackHeight) * 0.5f,
                    Mathf.Max(1f, turboWidth - turboInset * 2f - boltSize - turboGap),
                    turboTrackHeight);
                WarmPaperUiGeometry.ApplySlicedRadius(turboTrack,
                    WarmPaperUiGeometry.TrackRadiusPixels, scale);
            }
            if (turboFill != null)
            {
                var fillRect = (RectTransform)turboFill.transform;
                fillRect.anchorMin = Vector2.zero;
                fillRect.anchorMax = Vector2.one;
                fillRect.offsetMin = Vector2.zero;
                fillRect.offsetMax = Vector2.zero;
            }
            PlaceSeparatorRect(2, barWidth - inset - pauseSize,
                firstRowTop + 8f * logicalPerPixel,
                rowHeight - 16f * logicalPerPixel, scale);
            LayoutPauseButton(barWidth - inset - pauseSize, firstRowTop, pauseSize, scale);

            var secondContentWidth = Mathf.Max(1f, barWidth - inset * 2f);
            var ghostWidth = Mathf.Clamp(secondContentWidth * 0.31f,
                92f * logicalPerPixel, 112f * logicalPerPixel);
            var rivalsWidth = Mathf.Max(1f, secondContentWidth - ghostWidth);
            SetTopLeftRect(hudGhostGroup, inset, secondRowTop, ghostWidth, rowHeight);
            var ghostIcon = FindImage(hudGhostGroup, "HudGhostIcon");
            if (ghostIcon != null) ghostIcon.gameObject.SetActive(false);
            if (hudModeLabel != null) hudModeLabel.gameObject.SetActive(true);
            var ghostTextInset = 8f * logicalPerPixel;
            SetTopLeftRect((RectTransform)hudModeLabel.transform, ghostTextInset,
                2f * logicalPerPixel,
                Mathf.Max(1f, ghostWidth - ghostTextInset * 2f), 18f * logicalPerPixel);
            SetTopLeftRect((RectTransform)hudTimerValue.transform, ghostTextInset,
                19f * logicalPerPixel,
                Mathf.Max(1f, ghostWidth - ghostTextInset * 2f), rowHeight - 21f * logicalPerPixel);
            hudModeLabel.alignment = TextAnchor.MiddleCenter;
            hudTimerValue.alignment = TextAnchor.MiddleCenter;
            SetTextPhysical(hudModeLabel, 10f, scale, 9f);
            SetTextPhysical(hudTimerValue, 16f, scale, 14f);

            SetTopLeftRect(hudRivalsGroup, inset + ghostWidth, secondRowTop,
                rivalsWidth, rowHeight);
            var playerIcon = FindImage(hudRivalsGroup, "HudPlayerIcon");
            if (playerIcon != null) playerIcon.gameObject.SetActive(false);
            var rivalsInset = 8f * logicalPerPixel;
            SetTopLeftRect((RectTransform)hudRivalsValue.transform, rivalsInset, 0f,
                Mathf.Max(1f, rivalsWidth - rivalsInset * 2f), rowHeight);
            hudRivalsValue.alignment = TextAnchor.MiddleCenter;
            hudRivalsValue.text = CompactRivalsLabel() + "  " + renderedStandings;
            SetTextPhysical(hudRivalsValue, 14f, scale, 12f);
            PlaceSeparatorRect(3, inset + ghostWidth,
                secondRowTop + 8f * logicalPerPixel,
                rowHeight - 16f * logicalPerPixel, scale);

            if (hudSeparators != null)
                for (var index = 4; index < hudSeparators.Length; index++)
                    if (hudSeparators[index] != null) hudSeparators[index].gameObject.SetActive(false);
        }

        internal void LayoutPauseButton(float left, float top, float size, float scale)
        {
            if (pauseButton == null) return;
            var pauseRect = (RectTransform)pauseButton.transform;
            pauseRect.gameObject.SetActive(State == ArenaPresentationState.Playing);
            SetTopLeftRect(pauseRect, left, top, size, size);
            pauseRect.localScale = Vector3.one;
            var pauseIcon = FindImage(pauseRect, "PauseIcon");
            if (pauseIcon != null)
            {
                var pauseIconSize = size * 0.42f;
                SetTopLeftRect((RectTransform)pauseIcon.transform,
                    (size - pauseIconSize) * 0.5f,
                    (size - pauseIconSize) * 0.5f,
                    pauseIconSize, pauseIconSize);
            }
            var pauseShadow = FindImage(pauseRect, "WarmPauseShadow");
            if (pauseShadow != null)
                ((RectTransform)pauseShadow.transform).anchoredPosition =
                    new Vector2(0f, -4f / scale);
            pauseButton.GetComponent<FriendlyPauseSelectableFeedback>()
                ?.SetInteractionCanvasScale(scale);
        }

        private void FinalizeAppBarVisuals(float scale)
        {
            var appBarShadow = scoreCapsule.GetComponents<Shadow>()
                .FirstOrDefault(component => component.GetType() == typeof(Shadow));
            if (appBarShadow != null)
                appBarShadow.effectDistance = new Vector2(0f, -5f / scale);
            if (progressTrackRect != null) progressTrackRect.gameObject.SetActive(false);
        }

        private void PlaceSeparatorRect(int index, float left, float top, float height, float scale)
        {
            if (hudSeparators == null || index < 0 || index >= hudSeparators.Length ||
                hudSeparators[index] == null) return;
            var separator = hudSeparators[index];
            separator.gameObject.SetActive(true);
            SetTopLeftRect((RectTransform)separator.transform, left, top,
                Mathf.Max(0.5f, 1f / scale), Mathf.Max(1f, height));
        }

        private void PlaceSeparator(int index, float left, float barHeight, float scale, bool active)
        {
            if (hudSeparators == null || index < 0 || index >= hudSeparators.Length ||
                hudSeparators[index] == null) return;
            var separator = hudSeparators[index];
            separator.gameObject.SetActive(active);
            if (!active) return;
            SetTopLeftRect((RectTransform)separator.transform, left, 10f / scale,
                Mathf.Max(0.5f, 1f / scale), Mathf.Max(1f, barHeight - 20f / scale));
        }

        private static void SetTextPhysical(Text label, float physicalPixels, float scale,
            float minimumPhysicalPixels = -1f)
        {
            if (label == null) return;
            var size = Mathf.Max(1, Mathf.RoundToInt(physicalPixels / Mathf.Max(0.0001f, scale)));
            label.fontSize = size;
            if (!label.resizeTextForBestFit) return;
            label.resizeTextMinSize = minimumPhysicalPixels < 0f
                ? Mathf.Min(label.resizeTextMinSize, size)
                : Mathf.Clamp(Mathf.RoundToInt(minimumPhysicalPixels /
                                               Mathf.Max(0.0001f, scale)), 1, size);
            label.resizeTextMaxSize = size;
        }

        private static void SetHorizontalMetrics(RectTransform target, float anchoredX, float sizeDeltaX)
        {
            if (target == null) return;
            target.anchoredPosition = new Vector2(anchoredX, target.anchoredPosition.y);
            target.sizeDelta = new Vector2(sizeDeltaX, target.sizeDelta.y);
        }

        private string CompactRivalsLabel()
        {
            return uiLocalization == null
                ? UiTextCatalog.Get(UiTextCatalog.FallbackLocale, UiTextKey.Rivals)
                : uiLocalization.Get(UiTextKey.Rivals);
        }

        private static void SetTopLeftRect(RectTransform target, float left, float top,
            float width, float height)
        {
            if (target == null) return;
            target.anchorMin = target.anchorMax = new Vector2(0f, 1f);
            target.pivot = new Vector2(0f, 1f);
            target.sizeDelta = new Vector2(width, height);
            target.anchoredPosition = new Vector2(left, -top);
        }

        private void UpdateTurboVisibility()
        {
            if (turboIndicatorRoot != null)
                turboIndicatorRoot.gameObject.SetActive(CornerHud == null && State == ArenaPresentationState.Playing);
        }

        private void ApplyModalActionMetrics(bool landscape, float actionHeight, int readableLabelLogical,
            float canvasScale)
        {
            var height = landscape ? actionHeight : 52f;
            SetActionRect(resumeButton, height, landscape ? -51f + height + 12f : 13f);
            SetActionRect(pausedRestartButton, height, -51f);
            SetActionRect(reviewResultButton, height, landscape ? -51f - height - 12f : -115f);
            var halfSeparation = (height + 12f) * 0.5f;
            SetActionRect(resultRestartButton, height, landscape ? -87f + halfSeparation : -55f);
            SetActionRect(resultResumeButton, height, landscape ? -87f - halfSeparation : -119f);

            var labelSize = landscape ? Mathf.Max(18, readableLabelLogical) : 18;
            SetLabelFontSize(resumeButtonLabel, labelSize);
            SetLabelFontSize(pausedRestartButtonLabel, labelSize);
            SetLabelFontSize(reviewResultButtonLabel, labelSize);
            SetLabelFontSize(resultRestartButtonLabel, labelSize);
            SetLabelFontSize(resultResumeButtonLabel, labelSize);
            foreach (var button in new[]
                     {
                         resumeButton,
                         pausedRestartButton,
                         reviewResultButton,
                         resultRestartButton,
                         resultResumeButton
                     })
                WarmPaperUiGeometry.ApplyButtonRadius(button,
                    WarmPaperUiGeometry.ActionRadiusPixels, canvasScale);
        }

        private void CacheResponsiveReferences()
        {
            if (responsiveReferencesCached) return;
            levelBadge = levelValue == null ? null : levelValue.transform.parent as RectTransform;
            scoreLabelRect = scoreLabel == null ? null : scoreLabel.transform as RectTransform;
            scoreValueRect = scoreValue == null ? null : scoreValue.transform as RectTransform;
            progressTrackRect = progressFill == null || progressFill.transform.parent == null
                ? null
                : progressFill.transform.parent as RectTransform;
            resumeButtonLabel = FindButtonLabel(resumeButton);
            pausedRestartButtonLabel = FindButtonLabel(pausedRestartButton);
            reviewResultButtonLabel = FindButtonLabel(reviewResultButton);
            resultRestartButtonLabel = FindButtonLabel(resultRestartButton);
            resultResumeButtonLabel = FindButtonLabel(resultResumeButton);
            responsiveReferencesCached = true;
        }

        private static Text FindButtonLabel(Button button)
        {
            return button == null ? null : button.GetComponentInChildren<Text>(true);
        }

        private static void SetLabelFontSize(Text label, int fontSize)
        {
            if (label != null) label.fontSize = fontSize;
        }

        private static void SetActionRect(Button button, float height, float anchoredY)
        {
            if (button == null) return;
            var rect = (RectTransform)button.transform;
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, anchoredY);
        }

        private void EnsureApprovedResultPresentation()
        {
            if (resultPanel == null) return;
            if (approvedResultPresentation == null)
                approvedResultPresentation = resultPanel.GetComponent<ApprovedGenericResultPresentation>();
            if (approvedResultPresentation == null)
                approvedResultPresentation = resultPanel.AddComponent<ApprovedGenericResultPresentation>();
            approvedResultPresentation.Initialize(this);
        }

        private void EnsureFriendlyPauseMenu()
        {
            if (friendlyPauseMenu == null)
                friendlyPauseMenu = GetComponent<FriendlyPauseMenuController>();
            if (friendlyPauseMenu == null || !friendlyPauseMenu.IsReady) return;
            resumeButton = friendlyPauseMenu.ResumeButton;
            pausedRestartButton = friendlyPauseMenu.RestartButton;
        }

        private void EnsureUiInteractionAudio()
        {
            if (uiInteractionAudio == null)
                uiInteractionAudio = GetComponent<UiInteractionAudioPlayer>();
        }

        private void EnsureUiInfrastructure()
        {
            if (uiLocalization == null) uiLocalization = GetComponent<UiLocalizationController>();
            if (uiAccessibility == null) uiAccessibility = GetComponent<UiAccessibilityController>();
        }

        private void EnsurePlatformRuntime()
        {
            if (platformRuntime == null) platformRuntime = GetComponent<PlatformRuntimeController>();
        }

        private string FormatInteger(long value)
        {
            EnsureUiInfrastructure();
            return uiLocalization == null
                ? value.ToString("N0", CultureInfo.InvariantCulture)
                : uiLocalization.FormatInteger(value);
        }

        private string FormatLevelShort(long level)
        {
            EnsureUiInfrastructure();
            return uiLocalization == null
                ? "L" + level.ToString(CultureInfo.InvariantCulture)
                : uiLocalization.FormatLevelShort(level);
        }

        private string FormatLevelLong(long level)
        {
            EnsureUiInfrastructure();
            return uiLocalization == null
                ? "LEVEL " + level.ToString(CultureInfo.InvariantCulture)
                : uiLocalization.FormatLevelLong(level);
        }

        private static string ExtractTimer(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return string.Empty;
            var trimmed = title.Trim();
            var split = trimmed.LastIndexOf(' ');
            return split < 0 || split >= trimmed.Length - 1 ? trimmed : trimmed.Substring(split + 1);
        }

        private static Image FindImage(Transform root, string objectName)
        {
            if (root == null) return null;
            foreach (var image in root.GetComponentsInChildren<Image>(true))
                if (string.Equals(image.name, objectName, System.StringComparison.Ordinal)) return image;
            return null;
        }

        private void UpdateHudVisibilityForMenu()
        {
            // Main Menu is a destination, not another pause card. Keep gameplay readouts out of the
            // scrim so the player cannot mistake it for the pause state.
            var mainMenuVisible = friendlyPauseMenu != null && friendlyPauseMenu.MainMenuView != null &&
                                  friendlyPauseMenu.MainMenuView.activeInHierarchy;
            var shouldHide = mainMenuVisible || gameplayHudSuppressed;
            if (scoreCapsule != null && shouldHide && scoreCapsule.gameObject.activeSelf)
            {
                scoreCapsule.gameObject.SetActive(false);
                scoreHiddenForMainMenu = true;
            }
            else if (scoreCapsule != null && !shouldHide && scoreHiddenForMainMenu)
            {
                scoreCapsule.gameObject.SetActive(true);
                scoreHiddenForMainMenu = false;
            }
        }

        private void ConfigureResultNavigation()
        {
            if (resultRestartButton == null || resultResumeButton == null) return;
            ConfigureNavigationPair(resultRestartButton, resultResumeButton);
            ConfigureNavigationPair(resultResumeButton, resultRestartButton);
        }

        private static void ConfigureNavigationPair(Selectable selectable, Selectable other)
        {
            var navigation = selectable.navigation;
            navigation.mode = Navigation.Mode.Explicit;
            navigation.selectOnUp = other;
            navigation.selectOnDown = other;
            navigation.selectOnLeft = other;
            navigation.selectOnRight = other;
            selectable.navigation = navigation;
        }

        private void ValidateResultNavigationOrThrow()
        {
            ValidateNavigationPair(resultRestartButton, resultResumeButton);
            ValidateNavigationPair(resultResumeButton, resultRestartButton);
        }

        private static void ValidateNavigationPair(Selectable selectable, Selectable other)
        {
            var navigation = selectable.navigation;
            if (navigation.mode != Navigation.Mode.Explicit || navigation.selectOnUp != other ||
                navigation.selectOnDown != other || navigation.selectOnLeft != other ||
                navigation.selectOnRight != other)
                throw new System.InvalidOperationException(selectable.name + " result navigation graph drifted.");
        }

        private static void ValidateFocusFeedbackOrThrow(params Button[] buttons)
        {
            foreach (var button in buttons)
            {
                if (button == null) continue;
                var feedback = button.GetComponent<FriendlyPauseSelectableFeedback>();
                if (feedback == null || !feedback.HasSelectionFeedback)
                    throw new System.InvalidOperationException(button.name + " requires ring-free selection feedback.");
            }
        }

        public static float ExpectedCanvasScale(int width, int height)
        {
            if (width <= 0 || height <= 0) return 1f;
            return width > height ? height / ReferenceResolution.y : width / ReferenceResolution.x;
        }

        public static float BrowserDevicePixelRatio()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                var ratio = (float)PB_Platform_GetDevicePixelRatio();
                return float.IsNaN(ratio) || float.IsInfinity(ratio) ? 1f : Mathf.Clamp(ratio, 1f, 4f);
            }
            catch (System.Exception)
            {
                return 1f;
            }
#else
            return 1f;
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern double PB_Platform_GetDevicePixelRatio();
#endif

        public static float ExpectedAuthoredCanvasScale(int width, int height)
        {
            if (width <= 0 || height <= 0) return 1f;
            var widthScale = width / ReferenceResolution.x;
            if (width <= height) return widthScale;
            var heightScale = height / ReferenceResolution.y;
            // CanvasScaler interpolates logarithmically; 0.5 is the exact
            // geometric mean of width and height scales.
            return Mathf.Sqrt(widthScale * heightScale);
        }

        private static void ApplyModalCoverage(GameObject panel, Rect safeArea, int width, int height, float pixelScale)
        {
            if (panel == null) return;
            var rect = panel.transform as RectTransform;
            if (rect == null) return;
            var scale = Mathf.Max(0.0001f, pixelScale);
            rect.offsetMin = new Vector2(-safeArea.xMin / scale, -safeArea.yMin / scale);
            rect.offsetMax = new Vector2((width - safeArea.xMax) / scale, (height - safeArea.yMax) / scale);
        }
    }
}
