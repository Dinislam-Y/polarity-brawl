using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    /// <summary>
    /// R6 forced-failure matrix for the platform lifecycle: once-only initialization,
    /// aggregate suspend reasons, the PlatformPause/HostGameplayActive split, and the
    /// public SendMessage entry points on a detached controller (no adapter, no scene).
    /// </summary>
    public sealed class PlatformLifecycleEditModeTests
    {
        [Test]
        public void Gate_InitializeIsOnceOnlyAndKeepsFirstProvider()
        {
            var gate = new PlatformLifecycleGate();
            Assert.That(gate.Snapshot.Initialized, Is.False);
            Assert.That(gate.Initialize(PlatformRuntimeProvider.YandexGames, "ru"), Is.True);
            Assert.That(gate.Snapshot.Provider, Is.EqualTo(PlatformRuntimeProvider.YandexGames));
            Assert.That(gate.Snapshot.RequestedLocale, Is.EqualTo("ru"));
            Assert.That(gate.Initialize(PlatformRuntimeProvider.BrowserFallback, "en"), Is.False,
                "A duplicate/late init must be ignored — no second provider.");
            Assert.That(gate.Snapshot.Provider, Is.EqualTo(PlatformRuntimeProvider.YandexGames));
        }

        [Test]
        public void Gate_GameReadyAndGameplayRequestedAreIdempotent()
        {
            var gate = new PlatformLifecycleGate();
            gate.Initialize(PlatformRuntimeProvider.BrowserFallback, "en");
            Assert.That(gate.MarkGameReady(), Is.True);
            Assert.That(gate.MarkGameReady(), Is.False);
            Assert.That(gate.SetGameplayRequested(true), Is.True);
            Assert.That(gate.SetGameplayRequested(true), Is.False,
                "Equivalent state must not re-publish.");
            var revision = gate.Snapshot.Revision;
            gate.SetGameplayRequested(true);
            Assert.That(gate.Snapshot.Revision, Is.EqualTo(revision));
        }

        [Test]
        public void Gate_SuspendReasonsAggregateUntilAllClear()
        {
            var gate = new PlatformLifecycleGate();
            gate.Initialize(PlatformRuntimeProvider.BrowserFallback, "en");
            gate.MarkGameReady();
            gate.SetGameplayRequested(true);
            Assert.That(gate.Snapshot.Suspended, Is.False);

            // Ad opens while the tab is hidden: clearing visibility alone must not resume.
            gate.SetSuspended(PlatformSuspendReason.BrowserHidden, true);
            gate.SetSuspended(PlatformSuspendReason.RewardedAdvertisement, true);
            Assert.That(gate.Snapshot.Suspended, Is.True);
            gate.SetSuspended(PlatformSuspendReason.BrowserHidden, false);
            Assert.That(gate.Snapshot.Suspended, Is.True,
                "Ad-during-hidden: an uncleared ad reason keeps the session suspended.");
            gate.SetSuspended(PlatformSuspendReason.RewardedAdvertisement, false);
            Assert.That(gate.Snapshot.Suspended, Is.False);

            Assert.That(gate.SetSuspended(PlatformSuspendReason.None, true), Is.False,
                "The None reason is not a real suspension.");
        }

        [Test]
        public void Gate_PlatformPauseDoesNotDriveHostGameplayProjection()
        {
            var gate = new PlatformLifecycleGate();
            gate.Initialize(PlatformRuntimeProvider.YandexGames, "ru");
            gate.MarkGameReady();
            gate.SetGameplayRequested(true);
            Assert.That(gate.Snapshot.HostGameplayActive, Is.True);

            // The SDK already stops its own gameplay marker before firing game_api_pause;
            // the host projection must not echo a second stop.
            gate.SetSuspended(PlatformSuspendReason.PlatformPause, true);
            Assert.That(gate.Snapshot.Suspended, Is.True);
            Assert.That(gate.Snapshot.HostGameplayActive, Is.True,
                "PlatformPause is excluded from the host gameplay projection.");

            // An independent Unity/browser reason alongside the SDK pause still projects a stop.
            gate.SetSuspended(PlatformSuspendReason.ApplicationUnfocused, true);
            Assert.That(gate.Snapshot.HostGameplayActive, Is.False);
            gate.SetSuspended(PlatformSuspendReason.ApplicationUnfocused, false);
            gate.SetSuspended(PlatformSuspendReason.PlatformPause, false);
            Assert.That(gate.Snapshot.HostGameplayActive, Is.True);
        }

        [Test]
        public void Locale_NormalizeSanitizesToCatalogLocales()
        {
            Assert.That(PlatformLocale.Normalize(null), Is.EqualTo(UiTextCatalog.FallbackLocale));
            Assert.That(PlatformLocale.Normalize(""), Is.EqualTo(UiTextCatalog.FallbackLocale));
            Assert.That(PlatformLocale.Normalize("   "), Is.EqualTo(UiTextCatalog.FallbackLocale));
            Assert.That(PlatformLocale.Normalize("RU"), Is.EqualTo("ru"));
            Assert.That(PlatformLocale.Normalize("ru_RU"), Is.EqualTo("ru-ru"));
            Assert.That(PlatformLocale.Normalize("en-US"), Is.EqualTo("en-us"));
            Assert.That(PlatformLocale.Normalize(new string('x', 40)),
                Is.EqualTo(UiTextCatalog.FallbackLocale));
            Assert.That(PlatformLocale.Normalize("e"), Is.EqualTo(UiTextCatalog.FallbackLocale));
            Assert.That(PlatformLocale.Normalize("en-"), Is.EqualTo(UiTextCatalog.FallbackLocale));
            Assert.That(PlatformLocale.BrowserFallbackLocale(), Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void Controller_MalformedInitFallsBackToBrowserProvider()
        {
            var go = new GameObject("PlatformRuntimeTest");
            try
            {
                var controller = go.AddComponent<PlatformRuntimeController>();
                // No Awake in EditMode: the gate is fresh and the adapter is absent, matching the
                // "SDK never answered" path the browser fallback exists for.
                controller.OnPlatformInitialized("{not json");
                Assert.That(controller.Current.Initialized, Is.True);
                Assert.That(controller.Current.Provider, Is.EqualTo(PlatformRuntimeProvider.BrowserFallback));

                var revision = controller.Current.Revision;
                controller.OnPlatformInitialized("{\"provider\":\"yandex\",\"locale\":\"ru\"}");
                Assert.That(controller.Current.Revision, Is.EqualTo(revision),
                    "A late init callback must be dropped once the gate is initialized.");
                Assert.That(controller.Current.Provider, Is.EqualTo(PlatformRuntimeProvider.BrowserFallback));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Controller_YandexInitCarriesLocaleAndResumeNeedsAllReasonsClear()
        {
            var go = new GameObject("PlatformRuntimeTest");
            try
            {
                var controller = go.AddComponent<PlatformRuntimeController>();
                var transitions = 0;
                controller.Changed += _ => transitions++;

                controller.OnPlatformInitialized("{\"provider\":\"yandex\",\"locale\":\"ru\"}");
                Assert.That(controller.Current.Provider, Is.EqualTo(PlatformRuntimeProvider.YandexGames));
                Assert.That(controller.Current.RequestedLocale, Is.EqualTo("ru"));

                controller.OnBrowserVisibilityChanged("hidden");
                controller.OnRewardedAdPauseChanged("1");
                Assert.That(controller.Current.Suspended, Is.True);
                controller.OnBrowserVisibilityChanged("visible");
                Assert.That(controller.Current.Suspended, Is.True,
                    "The rewarded-ad reason outlives the visibility change.");
                controller.OnRewardedAdPauseChanged("0");
                Assert.That(controller.Current.Suspended, Is.False);
                Assert.That(transitions, Is.GreaterThan(0));

                // No-op resends must not produce new transitions.
                var before = transitions;
                controller.OnBrowserVisibilityChanged("visible");
                controller.OnRewardedAdPauseChanged("0");
                Assert.That(transitions, Is.EqualTo(before),
                    "Equivalent resends must not churn lifecycle notifications.");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Controller_FocusAndAudioEntryPointsComposeIndependentReasons()
        {
            var go = new GameObject("PlatformRuntimeTest");
            try
            {
                var controller = go.AddComponent<PlatformRuntimeController>();
                controller.OnBrowserFocusChanged("0");
                controller.OnExternalAudioInterruptionChanged("interrupted");
                Assert.That(controller.Current.SuspendReasons,
                    Is.EqualTo(PlatformSuspendReason.BrowserUnfocused |
                               PlatformSuspendReason.ExternalAudioInterruption));
                controller.OnExternalAudioInterruptionChanged("0");
                Assert.That(controller.Current.Suspended, Is.True,
                    "Focus loss alone still suspends after the audio reason clears.");
                controller.OnBrowserFocusChanged("focused");
                Assert.That(controller.Current.Suspended, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Controller_ValidateOrThrowFailsClosedOnMissingBindings()
        {
            var go = new GameObject("PlatformRuntimeTest");
            try
            {
                var controller = go.AddComponent<PlatformRuntimeController>();
                Assert.That(() => controller.ValidateOrThrow(), Throws.InvalidOperationException,
                    "A controller without its saved bindings must fail closed.");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
