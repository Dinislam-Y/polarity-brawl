using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class FriendlyPauseMenuController : MonoBehaviour
    {
        private const float NavigationPressThreshold = 0.5f;
        private const float NavigationReleaseThreshold = 0.2f;

        // Retained as a source-compatible migration alias. Runtime writes belong exclusively to
        // LocalSettingsService.SettingsKey.
        public const string MasterVolumePreferenceKey = LocalSettingsService.LegacyMasterVolumeKey;

        public static readonly Color32 PauseMenuForeground = new Color32(68, 53, 44, 255);
        public static readonly Color32 PauseMenuOutline = new Color32(68, 53, 44, 255);

        [Serializable]
        private sealed class TitleVisual
        {
            [SerializeField] internal RectTransform root;
            [SerializeField] internal Text label;
        }

        [Serializable]
        private sealed class ArcadeButtonVisual
        {
            [SerializeField] internal Button button;
            [SerializeField] internal RectTransform rect;
            [SerializeField] internal Text label;
        }

        [Header("Saved hierarchy")]
        [SerializeField] private GameObject pausedPanel;
        [SerializeField] private RectTransform contentRoot;
        [SerializeField] private GameObject pauseView;
        [SerializeField] private GameObject settingsView;
        [SerializeField] private GameObject mainMenuView;

        [Header("Pause view")]
        [SerializeField] private RectTransform pauseCard;
        [SerializeField] private TitleVisual pauseTitle;
        [SerializeField] private ArcadeButtonVisual resumeVisual;
        [SerializeField] private ArcadeButtonVisual settingsVisual;
        [SerializeField] private ArcadeButtonVisual restartVisual;
        [SerializeField] private ArcadeButtonVisual exitVisual;

        [Header("Settings view")]
        [SerializeField] private RectTransform settingsCard;
        [SerializeField] private TitleVisual settingsTitle;
        [SerializeField] private Text masterVolumeLabel;
        [SerializeField] private Text masterVolumeValue;
        [SerializeField] private Slider masterVolumeSlider;
        [SerializeField] private RectTransform masterVolumeSliderRect;
        [SerializeField] private RectTransform settingsVolumeGroup;
        [SerializeField] private Text muteSettingLabel;
        [SerializeField] private ArcadeButtonVisual muteVisual;
        [SerializeField] private ArcadeButtonVisual settingsBackVisual;

        [Header("Match context")]
        [SerializeField] private GameObject matchContextRoot;
        [SerializeField] private RectTransform matchContextRect;
        [SerializeField] private Text matchContextTitle;
        [SerializeField] private Text matchContextTimer;
        [SerializeField] private Text matchContextStatus;

        [Header("Main-menu view")]
        [SerializeField] private RectTransform mainMenuCard;
        [SerializeField] private TitleVisual mainMenuTitle;
        [SerializeField] private Text mainMenuGameTitle;
        [SerializeField] private Text mainMenuHint;
        [SerializeField] private ArcadeButtonVisual mainMenuPlayVisual;
        [SerializeField] private ArcadeButtonVisual mainMenuBackVisual;

        [Header("UI infrastructure")]
        [SerializeField] private UiLocalizationController localization;
        [SerializeField] private LocalSettingsController localSettings;

        private PolarityArenaSession session;
        private bool staticListenersBound;
        private ApprovedModalPresentation approvedPresentation;
        private bool settingsEventsBound;
        private bool navigationInputArmed;
        private Selectable navigationDefault;
        private bool matchContextAvailable;
        private Rect lastLayoutSafeArea;
        private int lastLayoutScreenWidth;
        private int lastLayoutScreenHeight;
        private float lastLayoutPixelScale;
        private bool hasLayoutSnapshot;

        public bool IsBuilt => IsReady;
        public bool IsReady => pausedPanel != null && contentRoot != null &&
            pauseView != null && settingsView != null && ResumeButton != null &&
            SettingsButton != null && ExitToMenuButton != null && MuteButton != null &&
            SettingsBackButton != null && masterVolumeSlider != null &&
            localization != null && localSettings != null;

        public Button ResumeButton => resumeVisual?.button;
        public Button SettingsButton => settingsVisual?.button;
        public Button RestartButton => restartVisual?.button;
        public Button ExitToMenuButton => exitVisual?.button;
        public Button MuteButton => muteVisual?.button;
        public Button QualityButton => null;
        public Button SettingsBackButton => settingsBackVisual?.button;
        public Button MainMenuPlayButton => mainMenuPlayVisual?.button;
        public Button MainMenuBackButton => mainMenuBackVisual?.button;
        public Slider MasterVolumeSlider => masterVolumeSlider;
        public Text MasterVolumeValueText => masterVolumeValue;
        public Text MuteValueText => muteVisual?.label;
        public Text QualityValueText => null;
        public Text MuteSettingLabel => muteSettingLabel;
        public Text QualitySettingLabel => null;
        public Text MatchContextTitle => matchContextTitle;
        public Text MatchContextTimer => matchContextTimer;
        public Text MatchContextStatus => matchContextStatus;
        public bool HasMatchContext => matchContextAvailable;
        public Text PauseTitleText => pauseTitle?.label;
        public Text SettingsTitleText => settingsTitle?.label;
        public Text MainMenuTitleText => mainMenuTitle?.label;
        public Text MainMenuGameTitleText => mainMenuGameTitle;
        public Text MainMenuHintText => mainMenuHint;
        public GameObject PauseView => pauseView;
        public GameObject SettingsView => settingsView;
        public GameObject MainMenuView => mainMenuView;
        public UiLocalizationController Localization => localization;
        public LocalSettingsController LocalSettings => localSettings;

        private void Awake()
        {
            EnsureLocalization();
            EnsureLocalSettings();
            BindSettingsEvents();
            BindStaticListeners();
            RefreshSettingsValues();
        }

        private void OnDestroy()
        {
            UnbindStaticListeners();
            UnbindSettingsEvents();
        }

        private void LateUpdate()
        {
            if (approvedPresentation != null) approvedPresentation.RefreshValues();
            if (!IsReady || !pausedPanel.activeInHierarchy || EventSystem.current == null ||
                EventSystem.current.currentSelectedGameObject != null)
                return;

            var navigationMagnitude = ReadNavigationMagnitude();
            if (!navigationInputArmed)
            {
                navigationInputArmed = navigationMagnitude <= NavigationReleaseThreshold;
                return;
            }

            if (navigationMagnitude < NavigationPressThreshold || navigationDefault == null ||
                !navigationDefault.IsActive() || !navigationDefault.IsInteractable())
                return;

            EventSystem.current.SetSelectedGameObject(navigationDefault.gameObject);
            navigationInputArmed = false;
        }

        public void Bind(PolarityArenaSession arenaSession)
        {
            session = arenaSession;
        }

        public void ConfigureUiInfrastructure(UiLocalizationController targetLocalization,
            LocalSettingsController targetSettings)
        {
            localization = targetLocalization;
            localSettings = targetSettings;
            ConfigureNavigation();
            RefreshLocalizedValues();
        }

        public void ConfigureSettingsControls(Button muteButton, RectTransform muteRect, Text muteLabel,
            Text muteNameLabel)
        {
            muteVisual = new ArcadeButtonVisual
            {
                button = muteButton,
                rect = muteRect,
                label = muteLabel
            };
            muteSettingLabel = muteNameLabel;
            ConfigureNavigation();
        }

        public void ConfigureWarmSettingsLayout(RectTransform volumeGroup)
        {
            settingsVolumeGroup = volumeGroup;
        }

        public void ConfigureMatchContext(GameObject contextRoot, RectTransform contextRect,
            Text contextTitle, Text contextTimer, Text contextStatus)
        {
            matchContextRoot = contextRoot;
            matchContextRect = contextRect;
            matchContextTitle = contextTitle;
            matchContextTimer = contextTimer;
            matchContextStatus = contextStatus;
            ApplyMatchContextVisibility();
        }

        public void SetMatchContext(bool available, string title, string status)
        {
            matchContextAvailable = available;
            if (matchContextTitle != null)
                matchContextTitle.text = available ? ExtractMatchMode(title) : string.Empty;
            if (matchContextTimer != null)
                matchContextTimer.text = available ? ExtractMatchTimer(title) : string.Empty;
            if (matchContextStatus != null) matchContextStatus.text = available ? status ?? string.Empty : string.Empty;
            ApplyMatchContextVisibility();
        }

        private Action homeSettingsReturn;

        public void ShowHomeSettings(Action returnHome)
        {
            homeSettingsReturn = returnHome;
            SetMatchContext(false, string.Empty, string.Empty);
            ShowSettingsMenu();
        }

        private void BackFromSettings()
        {
            if (homeSettingsReturn != null)
            {
                var callback = homeSettingsReturn;
                homeSettingsReturn = null;
                callback();
            }
            else ShowPauseMenu();
        }

        public void ShowPauseMenu()
        {
            homeSettingsReturn = null;
            if (!IsReady) return;
            pauseView.SetActive(true);
            settingsView.SetActive(false);
            if (mainMenuView != null) mainMenuView.SetActive(false);
            ApplyMatchContextVisibility();
            RefreshActiveLayout();
            PrepareUnselectedNavigation(resumeVisual.button);
        }

        public void ShowSettingsMenu()
        {
            if (!IsReady) return;
            pauseView.SetActive(false);
            settingsView.SetActive(true);
            if (mainMenuView != null) mainMenuView.SetActive(false);
            ApplyMatchContextVisibility();
            RefreshActiveLayout();
            PrepareUnselectedNavigation(masterVolumeSlider);
        }

        public void ShowMainMenu()
        {
            FrontendFlowController.TryRequestHomeFromPause();
        }

        public void RefreshLocalizedValues()
        {
            EnsureLocalization();
            EnsureLocalSettings();
            RefreshSettingsValues();
        }

        public bool TryHandleBack()
        {
            if (!IsReady || !pausedPanel.activeInHierarchy) return false;
            if (!settingsView.activeSelf) return false;
            BackFromSettings();
            return true;
        }

        public void ApplyLayout(Rect safeAreaPixels, int screenWidth, int screenHeight, float pixelScale)
        {
            if (!IsReady || screenWidth <= 0 || screenHeight <= 0) return;
            lastLayoutSafeArea = safeAreaPixels;
            lastLayoutScreenWidth = screenWidth; lastLayoutScreenHeight = screenHeight;
            lastLayoutPixelScale = pixelScale; hasLayoutSnapshot = true;
            var dpr = Mathf.Max(.0001f, GameplayHudPresenter.BrowserDevicePixelRatio());
            if (!ApprovedModalPresentation.TryApply(this, contentRoot, localization.ActiveLocale,
                screenWidth / dpr, screenHeight / dpr, dpr / Mathf.Max(.0001f, pixelScale), BackFromSettings))
                throw new InvalidOperationException("Approved modal layout is missing.");
            approvedPresentation = GetComponent<ApprovedModalPresentation>();
            ApprovedUiLayout.Stretch((RectTransform)pausedPanel.transform);
        }

        public void ValidateOrThrow()
        {
            EnsureLocalization(); EnsureLocalSettings();
            if (!IsReady || !contentRoot.IsChildOf(pausedPanel.transform))
                throw new InvalidOperationException("Approved menu live controls are incomplete.");
            localSettings.ValidateOrThrow();
            if (approvedPresentation != null) approvedPresentation.ValidateOrThrow();
        }

        private void OpenSettings()
        {
            ShowSettingsMenu();
        }

        private void OpenMainMenu()
        {
            if (FrontendFlowController.TryRequestHomeFromPause()) return;
            ShowMainMenu();
        }

        private void StartNewGame()
        {
            // Retry is a match-lifecycle transition: route it through the run owner so the old run
            // identity is abandoned and a fresh run starts. The raw session reset remains only as
            // the no-frontend fallback (world reset, no live run).
            if (FrontendFlowController.HasActiveInstance && FrontendFlowController.Active.RestartCurrentRun()) return;
            session?.RestartSession();
        }

        private void OnMasterVolumeChanged(float value)
        {
            EnsureLocalSettings();
            localSettings?.SetMasterVolume(value);
        }

        private void ToggleMute()
        {
            EnsureLocalSettings();
            if (localSettings != null) localSettings.SetMuted(!localSettings.Current.Muted);
        }

        private void RefreshSettingsValues()
        {
            if (localSettings == null) return;
            if (approvedPresentation != null)
            {
                approvedPresentation.RefreshValues();
                return;
            }
            var settings = localSettings.Current;
            if (masterVolumeSlider != null)
                masterVolumeSlider.SetValueWithoutNotify(settings.MasterVolume);
            if (masterVolumeValue != null)
                masterVolumeValue.text = localization == null
                    ? Mathf.RoundToInt(settings.MasterVolume * 100f) + "%"
                    : localization.FormatPercent01(settings.MasterVolume);
            if (muteVisual?.label != null)
                muteVisual.label.text = localization == null
                    ? (settings.Muted ? "MUTED" : "ON")
                    : localization.Get(settings.Muted ? UiTextKey.SoundMuted : UiTextKey.SoundOn);
        }

        private void BindStaticListeners()
        {
            if (staticListenersBound || !IsReady) return;
            settingsVisual.button.onClick.AddListener(OpenSettings);
            exitVisual.button.onClick.AddListener(OpenMainMenu);
            settingsBackVisual.button.onClick.AddListener(BackFromSettings);


            muteVisual.button.onClick.AddListener(ToggleMute);
            masterVolumeSlider.onValueChanged.AddListener(OnMasterVolumeChanged);
            ConfigureNavigation();
            staticListenersBound = true;
        }

        private void UnbindStaticListeners()
        {
            if (!staticListenersBound) return;
            settingsVisual.button.onClick.RemoveListener(OpenSettings);
            exitVisual.button.onClick.RemoveListener(OpenMainMenu);
            settingsBackVisual.button.onClick.RemoveListener(BackFromSettings);


            muteVisual.button.onClick.RemoveListener(ToggleMute);
            masterVolumeSlider.onValueChanged.RemoveListener(OnMasterVolumeChanged);
            staticListenersBound = false;
        }

        private void ConfigureNavigation()
        {
            if (approvedPresentation != null) approvedPresentation.ConfigureNavigation();
        }

        private void ValidateNavigationOrThrow() { }

        private static void ValidateVertical(Selectable selectable, Selectable up, Selectable down)
        {
            var navigation = selectable.navigation;
            if (navigation.mode != Navigation.Mode.Explicit || navigation.selectOnUp != up ||
                navigation.selectOnDown != down || navigation.selectOnLeft != null ||
                navigation.selectOnRight != null)
                throw new InvalidOperationException(selectable.name + " explicit navigation graph drifted.");
        }

        private static void ConfigureVertical(Selectable selectable, Selectable up, Selectable down)
        {
            var navigation = selectable.navigation;
            navigation.mode = Navigation.Mode.Explicit;
            navigation.selectOnUp = up;
            navigation.selectOnDown = down;
            // A horizontal Slider changes its value only when no selectable is assigned on the
            // corresponding horizontal edge. Pointing left/right back to the slider itself makes
            // Unity treat the input as navigation and silently prevents value changes.
            navigation.selectOnLeft = null;
            navigation.selectOnRight = null;
            selectable.navigation = navigation;
        }

        private void EnsureLocalization()
        {
            if (localization == null) localization = GetComponent<UiLocalizationController>();
        }

        private void EnsureLocalSettings()
        {
            if (localSettings == null) localSettings = GetComponent<LocalSettingsController>();
        }

        private void BindSettingsEvents()
        {
            if (settingsEventsBound || localSettings == null) return;
            localSettings.Changed += OnSettingsChanged;
            settingsEventsBound = true;
        }

        private void UnbindSettingsEvents()
        {
            if (!settingsEventsBound || localSettings == null) return;
            localSettings.Changed -= OnSettingsChanged;
            settingsEventsBound = false;
        }

        private void OnSettingsChanged(LocalSettingsSnapshot _)
        {
            RefreshSettingsValues();
        }

        private void RequireLocalized(Text label, UiTextKey key)
        {
            if (!localization.HasBinding(label, key))
                throw new InvalidOperationException($"Friendly UI text {label.name} is not locale-addressable as {key}.");
        }

        private void PrepareUnselectedNavigation(Selectable defaultSelection)
        {
            // Pointer users should see a neutral menu. Keyboard/gamepad focus is restored lazily
            // after a deliberate navigation move, once any held gameplay direction is released.
            navigationDefault = defaultSelection;
            navigationInputArmed = ReadNavigationMagnitude() <= NavigationReleaseThreshold;
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(null);
        }

        private void RefreshActiveLayout()
        {
            if (!hasLayoutSnapshot) return;
            ApplyLayout(lastLayoutSafeArea, lastLayoutScreenWidth, lastLayoutScreenHeight,
                lastLayoutPixelScale);
        }

        private static float ReadNavigationMagnitude()
        {
            return Mathf.Max(Mathf.Abs(Input.GetAxisRaw("Horizontal")),
                Mathf.Abs(Input.GetAxisRaw("Vertical")));
        }

        private static string ExtractMatchMode(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return string.Empty;
            var trimmed = title.Trim();
            var split = trimmed.LastIndexOf(' ');
            return split <= 0 ? trimmed : trimmed.Substring(0, split);
        }

        private static string ExtractMatchTimer(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return string.Empty;
            var trimmed = title.Trim();
            var split = trimmed.LastIndexOf(' ');
            return split < 0 || split >= trimmed.Length - 1 ? string.Empty : trimmed.Substring(split + 1);
        }

        private void ApplyMatchContextVisibility()
        {
            if (matchContextRoot != null) matchContextRoot.SetActive(false);
        }
    }
}
