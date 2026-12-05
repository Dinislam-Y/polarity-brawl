using System;
using System.Globalization;
using System.Runtime.InteropServices;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public enum PlatformRuntimeProvider
    {
        BrowserFallback = 0,
        YandexGames = 1
    }

    [Flags]
    public enum PlatformSuspendReason
    {
        None = 0,
        ApplicationUnfocused = 1 << 0,
        ApplicationPaused = 1 << 1,
        BrowserUnfocused = 1 << 2,
        BrowserHidden = 1 << 3,
        PlatformPause = 1 << 4,
        ExternalAudioInterruption = 1 << 5,
        RewardedAdvertisement = 1 << 6
    }

    public readonly struct PlatformLifecycleSnapshot : IEquatable<PlatformLifecycleSnapshot>
    {
        public PlatformLifecycleSnapshot(int revision, bool initialized, bool gameReady,
            bool gameplayRequested, bool gameplayActive, PlatformRuntimeProvider provider,
            string requestedLocale, PlatformSuspendReason suspendReasons)
        {
            Revision = revision;
            Initialized = initialized;
            GameReady = gameReady;
            GameplayRequested = gameplayRequested;
            GameplayActive = gameplayActive;
            Provider = provider;
            RequestedLocale = requestedLocale;
            SuspendReasons = suspendReasons;
        }

        public int Revision { get; }
        public bool Initialized { get; }
        public bool GameReady { get; }
        public bool GameplayRequested { get; }
        public bool GameplayActive { get; }
        public PlatformRuntimeProvider Provider { get; }
        public string RequestedLocale { get; }
        public PlatformSuspendReason SuspendReasons { get; }
        public bool Suspended => SuspendReasons != PlatformSuspendReason.None;

        // Yandex owns the immediate stop/resume transition represented by PlatformPause.
        // The host projection still reflects every independent Unity/browser/audio reason so
        // a reason cleared during an SDK pause cannot leave the JavaScript runtime marker stale.
        public bool HostGameplayActive => Initialized && GameReady && GameplayRequested &&
                                          (SuspendReasons & ~PlatformSuspendReason.PlatformPause) ==
                                          PlatformSuspendReason.None;

        public bool Equals(PlatformLifecycleSnapshot other)
        {
            return Revision == other.Revision && Initialized == other.Initialized &&
                   GameReady == other.GameReady && GameplayRequested == other.GameplayRequested &&
                   GameplayActive == other.GameplayActive && Provider == other.Provider &&
                   string.Equals(RequestedLocale, other.RequestedLocale, StringComparison.Ordinal) &&
                   SuspendReasons == other.SuspendReasons;
        }

        public override bool Equals(object obj) => obj is PlatformLifecycleSnapshot other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Revision;
                hash = hash * 397 ^ Initialized.GetHashCode();
                hash = hash * 397 ^ GameReady.GetHashCode();
                hash = hash * 397 ^ GameplayRequested.GetHashCode();
                hash = hash * 397 ^ GameplayActive.GetHashCode();
                hash = hash * 397 ^ (int)Provider;
                hash = hash * 397 ^ (RequestedLocale?.GetHashCode() ?? 0);
                hash = hash * 397 ^ (int)SuspendReasons;
                return hash;
            }
        }
    }

    public static class PlatformLocale
    {
        public static string Normalize(string requestedLocale)
        {
            if (string.IsNullOrWhiteSpace(requestedLocale)) return UiTextCatalog.FallbackLocale;
            var normalized = requestedLocale.Trim().Replace('_', '-').ToLowerInvariant();
            if (normalized.Length > 24) return UiTextCatalog.FallbackLocale;
            var parts = normalized.Split('-');
            if (parts.Length == 0 || parts.Length > 3 || parts[0].Length < 2 || parts[0].Length > 3 ||
                !IsAsciiLetters(parts[0]))
                return UiTextCatalog.FallbackLocale;

            for (var index = 1; index < parts.Length; index++)
                if (parts[index].Length < 2 || parts[index].Length > 8 || !IsAsciiAlphaNumeric(parts[index]))
                    return UiTextCatalog.FallbackLocale;
            return normalized;
        }

        public static string BrowserFallbackLocale()
        {
            if (Application.platform == RuntimePlatform.Android || Application.platform == RuntimePlatform.IPhonePlayer)
                return Application.systemLanguage == SystemLanguage.Russian ? "ru" : "en";
            try
            {
                return Normalize(CultureInfo.CurrentUICulture.Name);
            }
            catch (Exception)
            {
                return UiTextCatalog.FallbackLocale;
            }
        }

        private static bool IsAsciiLetters(string value)
        {
            for (var index = 0; index < value.Length; index++)
                if (value[index] < 'a' || value[index] > 'z')
                    return false;
            return true;
        }

        private static bool IsAsciiAlphaNumeric(string value)
        {
            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                if ((character < 'a' || character > 'z') && (character < '0' || character > '9'))
                    return false;
            }
            return true;
        }
    }

    public sealed class PlatformLifecycleGate
    {
        private bool initialized;
        private bool gameReady;
        private bool gameplayRequested;
        private PlatformRuntimeProvider provider;
        private string requestedLocale = UiTextCatalog.FallbackLocale;
        private PlatformSuspendReason suspendReasons;
        private int revision;

        public PlatformLifecycleSnapshot Snapshot => new PlatformLifecycleSnapshot(
            revision,
            initialized,
            gameReady,
            gameplayRequested,
            initialized && gameReady && gameplayRequested && suspendReasons == PlatformSuspendReason.None,
            provider,
            requestedLocale,
            suspendReasons);

        public bool Initialize(PlatformRuntimeProvider runtimeProvider, string locale)
        {
            if (initialized) return false;
            initialized = true;
            provider = runtimeProvider;
            requestedLocale = PlatformLocale.Normalize(locale);
            revision++;
            return true;
        }

        public bool MarkGameReady()
        {
            if (gameReady) return false;
            gameReady = true;
            revision++;
            return true;
        }

        public bool SetGameplayRequested(bool requested)
        {
            if (gameplayRequested == requested) return false;
            gameplayRequested = requested;
            revision++;
            return true;
        }

        public bool SetSuspended(PlatformSuspendReason reason, bool suspended)
        {
            if (reason == PlatformSuspendReason.None) return false;
            var next = suspended ? suspendReasons | reason : suspendReasons & ~reason;
            if (next == suspendReasons) return false;
            suspendReasons = next;
            revision++;
            return true;
        }
    }

    public interface IPlatformRuntime
    {
        event Action<PlatformLifecycleSnapshot> Changed;
        PlatformLifecycleSnapshot Current { get; }
        string ActiveUiLocale { get; }
        void MarkGameReady();
        void SetGameplayActive(bool active);
        void SetExternalAudioInterrupted(bool interrupted);
    }

    internal interface IPlatformAdapter
    {
        bool Initialize(string receiverName);
        void MarkGameReady();
        void SetGameplayRequested(bool requested);
        void SetGameplayActive(bool active);
    }

    internal sealed class BrowserFallbackPlatformAdapter : IPlatformAdapter
    {
        public bool Initialize(string receiverName) => false;
        public void MarkGameReady() { }
        public void SetGameplayRequested(bool requested) { }
        public void SetGameplayActive(bool active) { }
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    internal sealed class WebGlYandexPlatformAdapter : IPlatformAdapter
    {
        public bool Initialize(string receiverName)
        {
            try
            {
                PB_Platform_Initialize(receiverName);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public void MarkGameReady()
        {
            try { PB_Platform_MarkReady(); }
            catch (Exception) { }
        }

        public void SetGameplayRequested(bool requested)
        {
            try { PB_Platform_SetGameplayRequested(requested ? 1 : 0); }
            catch (Exception) { }
        }

        public void SetGameplayActive(bool active)
        {
            try { PB_Platform_SetGameplayActive(active ? 1 : 0); }
            catch (Exception) { }
        }

        [DllImport("__Internal")]
        private static extern void PB_Platform_Initialize(string receiverName);

        [DllImport("__Internal")]
        private static extern void PB_Platform_MarkReady();

        [DllImport("__Internal")]
        private static extern void PB_Platform_SetGameplayRequested(int requested);

        [DllImport("__Internal")]
        private static extern void PB_Platform_SetGameplayActive(int active);
    }
#endif

    internal static class PlatformAdapterFactory
    {
        public static IPlatformAdapter Create()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new WebGlYandexPlatformAdapter();
#else
            return new BrowserFallbackPlatformAdapter();
#endif
        }
    }

    [DefaultExecutionOrder(-9000)]
    [DisallowMultipleComponent]
    public sealed partial class PlatformRuntimeController : MonoBehaviour, IPlatformRuntime
    {
        [Serializable]
        private sealed class InitializationMessage
        {
            public string provider;
            public string locale;
        }

        [SerializeField] private GameplayHudPresenter hud;
        [SerializeField] private UiLocalizationController localization;
        [SerializeField] private LocalSettingsController localSettings;

        private readonly PlatformLifecycleGate gate = new PlatformLifecycleGate();
        private IPlatformAdapter adapter;
        private PolarityArenaSession session;
        private bool started;
        private bool localeApplyPending;
        private bool suspensionApplied;
        private bool audioPauseBeforeSuspension;
        private bool gameplayPublished;

        public event Action<PlatformLifecycleSnapshot> Changed;

        public PlatformLifecycleSnapshot Current => gate.Snapshot;
        public string ActiveUiLocale => localization == null
            ? UiTextCatalog.FallbackLocale
            : localization.ActiveLocale;
        public int SuspensionTransitionCount { get; private set; }
        public int GameplayPublicationCount { get; private set; }
        public int LocaleApplyCount { get; private set; }

        private void Awake()
        {
            if (Application.isMobilePlatform && Application.platform != RuntimePlatform.WebGLPlayer)
            {
                Screen.autorotateToLandscapeLeft = false;
                Screen.autorotateToLandscapeRight = false;
                Screen.autorotateToPortraitUpsideDown = false;
                Screen.autorotateToPortrait = true;
                Screen.orientation = ScreenOrientation.Portrait;
            }
            EnsureBindings();
            adapter = PlatformAdapterFactory.Create();
            if (!adapter.Initialize(gameObject.name))
                CompleteInitialization(PlatformRuntimeProvider.BrowserFallback,
                    PlatformLocale.BrowserFallbackLocale());
        }

        private System.Collections.IEnumerator Start()
        {
            started = true;
            ApplyPendingLocale();
            // Wait for frontend Start/EnterHome, not just this early-execution component.
            yield return null;
            while (FrontendFlowController.HasActiveInstance &&
                   FrontendFlowController.Active.Route == FrontendRoute.Boot)
                yield return null;
            MarkGameReady();
        }

        private void OnDestroy()
        {
            adapter?.SetGameplayRequested(false);
            if (gameplayPublished) adapter?.SetGameplayActive(false);
            if (suspensionApplied && Application.isPlaying)
                AudioListener.pause = audioPauseBeforeSuspension;
            session?.SetPlatformSuspended(false);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            SetSuspendReason(PlatformSuspendReason.ApplicationUnfocused, !hasFocus);
        }

        private void OnApplicationPause(bool paused)
        {
            SetSuspendReason(PlatformSuspendReason.ApplicationPaused, paused);
        }

        public void Configure(GameplayHudPresenter targetHud, UiLocalizationController targetLocalization,
            LocalSettingsController targetLocalSettings)
        {
            hud = targetHud;
            localization = targetLocalization;
            localSettings = targetLocalSettings;
        }

        public void Bind(PolarityArenaSession targetSession)
        {
            if (session != null && session != targetSession && gate.Snapshot.Suspended)
                session.SetPlatformSuspended(false);
            session = targetSession;
            if (session != null) session.SetPlatformSuspended(gate.Snapshot.Suspended);
        }

        public void MarkGameReady()
        {
            var before = gate.Snapshot;
            if (!gate.MarkGameReady()) return;
            adapter?.MarkGameReady();
            ApplyLifecycleChange(before);
        }

        public void SetGameplayActive(bool active)
        {
            var before = gate.Snapshot;
            if (!gate.SetGameplayRequested(active)) return;
            adapter?.SetGameplayRequested(active);
            ApplyLifecycleChange(before);
        }

        public void SetExternalAudioInterrupted(bool interrupted)
        {
            SetSuspendReason(PlatformSuspendReason.ExternalAudioInterruption, interrupted);
        }

        // JavaScript SendMessage entry points. Payloads stay deliberately small and are sanitized in C#.
        public void OnPlatformInitialized(string json)
        {
            InitializationMessage message = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(json))
                    message = JsonUtility.FromJson<InitializationMessage>(json);
            }
            catch (Exception)
            {
                message = null;
            }

            var provider = string.Equals(message?.provider, "yandex", StringComparison.OrdinalIgnoreCase)
                ? PlatformRuntimeProvider.YandexGames
                : PlatformRuntimeProvider.BrowserFallback;
            CompleteInitialization(provider, message?.locale);
        }

        public void OnBrowserVisibilityChanged(string value)
        {
            SetSuspendReason(PlatformSuspendReason.BrowserHidden,
                !string.Equals(value, "visible", StringComparison.OrdinalIgnoreCase));
        }

        public void OnBrowserFocusChanged(string value)
        {
            var focused = string.Equals(value, "1", StringComparison.Ordinal) ||
                          string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(value, "focused", StringComparison.OrdinalIgnoreCase);
            SetSuspendReason(PlatformSuspendReason.BrowserUnfocused, !focused);
        }

        public void OnRewardedAdPauseChanged(string value)
        {
            SetSuspendReason(PlatformSuspendReason.RewardedAdvertisement, value == "1");
        }

        public void OnPlatformPauseRequested(string _)
        {
            SetSuspendReason(PlatformSuspendReason.PlatformPause, true);
        }

        public void OnPlatformResumeRequested(string _)
        {
            SetSuspendReason(PlatformSuspendReason.PlatformPause, false);
        }

        public void OnExternalAudioInterruptionChanged(string value)
        {
            var interrupted = string.Equals(value, "1", StringComparison.Ordinal) ||
                              string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(value, "interrupted", StringComparison.OrdinalIgnoreCase);
            SetExternalAudioInterrupted(interrupted);
        }

        public void ValidateOrThrow()
        {
            EnsureBindings();
            if (hud == null || localization == null || localSettings == null ||
                hud.gameObject != gameObject || localization.gameObject != gameObject ||
                localSettings.gameObject != gameObject)
                throw new InvalidOperationException(
                    "Platform runtime requires HUD, localization, and local settings on the same saved root.");
            if (gameObject.name.IndexOf('|') >= 0)
                throw new InvalidOperationException("Platform callback receiver name contains an unsupported separator.");
        }

        private void CompleteInitialization(PlatformRuntimeProvider provider, string locale)
        {
            var before = gate.Snapshot;
            if (!gate.Initialize(provider, locale)) return;
            localeApplyPending = true;
            if (started) ApplyPendingLocale();
            ApplyLifecycleChange(before);
        }

        private void ApplyPendingLocale()
        {
            if (!localeApplyPending || localization == null) return;
            localeApplyPending = false;
            localization.ApplyPlatformLocale(gate.Snapshot.RequestedLocale);
            LocaleApplyCount++;
        }

        private void SetSuspendReason(PlatformSuspendReason reason, bool suspended)
        {
            var before = gate.Snapshot;
            if (!gate.SetSuspended(reason, suspended)) return;
            ApplyLifecycleChange(before);
        }

        private void ApplyLifecycleChange(PlatformLifecycleSnapshot before)
        {
            var after = gate.Snapshot;
            if (before.Suspended != after.Suspended)
                ApplySuspension(after.Suspended);
            if (before.HostGameplayActive != after.HostGameplayActive)
            {
                adapter?.SetGameplayActive(after.HostGameplayActive);
                gameplayPublished = after.HostGameplayActive;
                GameplayPublicationCount++;
            }
            Changed?.Invoke(after);
        }

        private void ApplySuspension(bool suspended)
        {
            suspensionApplied = suspended;
            SuspensionTransitionCount++;
            if (Application.isPlaying)
            {
                if (suspended)
                {
                    audioPauseBeforeSuspension = AudioListener.pause;
                    AudioListener.pause = true;
                }
                else
                {
                    AudioListener.pause = audioPauseBeforeSuspension;
                }
            }
            session?.SetPlatformSuspended(suspended);
        }

        private void EnsureBindings()
        {
            if (hud == null) hud = GetComponent<GameplayHudPresenter>();
            if (localization == null) localization = GetComponent<UiLocalizationController>();
            if (localSettings == null) localSettings = GetComponent<LocalSettingsController>();
        }
    }
}
