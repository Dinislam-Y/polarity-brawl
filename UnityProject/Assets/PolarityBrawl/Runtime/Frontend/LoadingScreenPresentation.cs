using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Runtime
{
    /// <summary>Saved loading view; progress comes from the active operation and actual readiness.</summary>
    public sealed class LoadingScreenPresentation : MonoBehaviour
    {
        [SerializeField] private Canvas canvas;
        [SerializeField] private RectTransform viewRoot;
        [SerializeField] private UnityEngine.UI.Image background;
        [SerializeField] private Sprite phoneBackground, tabletBackground, desktopBackground;
        [SerializeField] private UnityEngine.UI.Image logo, card, track, fill;
        [SerializeField] private TMP_Text title, percentage;
        [SerializeField] private bool loadInitialScene;
        private const string InitialScene = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private static LoadingScreenPresentation active;
        private AsyncOperation operation;
        private string destination, locale;
        private bool ready, retiring;
        private float target;
        private double shownAtRealtime;
        public float Progress { get; private set; }
        public string Stage { get; private set; } = "requested";
        public static LoadingScreenPresentation Active => active;
        /// <summary>Realtime seconds from view creation to the last ready signal (boot or map load).</summary>
        public static double LastReadyElapsedSeconds { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic() { active = null; LastReadyElapsedSeconds = 0d; }

        private void Awake()
        {
            if (active != null && active != this) { Destroy(gameObject); return; }
            active = this;
            DontDestroyOnLoad(gameObject);
            shownAtRealtime = Time.realtimeSinceStartupAsDouble;
            // Profile locale is canonical once loaded; the legacy key still covers a
            // not-yet-migrated first boot before the profile store runs.
            var savedLocale = PlayerProfileService.Profile.locale;
            locale = savedLocale == "ru" || savedLocale == "en" ? savedLocale :
                PlayerPrefs.GetString(UiLocalizationController.SavedLocaleKey,
                    Application.systemLanguage == SystemLanguage.Russian ? "ru" : "en");
            if (loadInitialScene) StartCoroutine(LoadInitial());
        }

        public static LoadingScreenPresentation Show(string language, string targetScene = null)
        {
            if (active == null)
            {
                var prefab = Resources.Load<GameObject>("EntryUI/PB_UI_LoadingScreen");
                if (prefab == null) throw new System.InvalidOperationException("Saved loading prefab is missing.");
                active = Instantiate(prefab).GetComponent<LoadingScreenPresentation>();
            }
            active.StopAllCoroutines();
            active.locale = language;
            active.destination = targetScene;
            active.operation = null;
            active.target = 0;
            active.shownAtRealtime = Time.realtimeSinceStartupAsDouble;
            active.Progress = 0;
            active.Stage = targetScene == null ? "preparing-match" : "requested";
            active.ready = active.retiring = false;
            active.Refresh();
            return active;
        }

        public static void Track(AsyncOperation value)
        {
            if (active == null) return;
            active.operation = value;
            active.Stage = "loading-scene";
        }

        public static void SceneReady(string path)
        {
            if (active != null && active.destination == path) active.MarkReady();
        }

        public static void MatchReady()
        {
            if (active != null && string.IsNullOrEmpty(active.destination)) active.MarkReady();
        }

        public static void Cancel()
        {
            if (active != null) { var previous = active; active = null; Destroy(previous.gameObject); }
        }

        private IEnumerator LoadInitial()
        {
            destination = InitialScene;
            Refresh();
            yield return null; // Submit the initial view before starting the real disk operation.
            AsyncOperation load = null;
            try { load = SceneManager.LoadSceneAsync(InitialScene, LoadSceneMode.Single); }
            catch (System.Exception error) { Debug.LogException(error); }
            if (load == null) { Stage = "failed"; yield break; }
            operation = load;
            Stage = "loading-scene";
        }

        private void Update()
        {
            if (!ready && operation != null)
            {
                target = Mathf.Max(target, operation.isDone ? .95f : operation.progress);
                if (operation.isDone) Stage = "initializing-frontend";
            }
            // Displayed fill only chases the real measured target; the ready handoff never
            // waits for it, so a fast local load is not artificially delayed.
            Progress = SmoothAdvance(Progress, target, Time.unscaledDeltaTime);
            var current = FrontendFlowController.Active;
            if (current != null && current.GetComponent<GameplayHudPresenter>().UiLocalization != null)
                locale = current.GetComponent<GameplayHudPresenter>().UiLocalization.ActiveLocale;
            Refresh();
        }

        // Pure follower toward the measured target: monotonic, bounded, never invents
        // progress and never delays the real ready handoff. The per-update advance is
        // capped so a long hitch frame (e.g. scene activation) cannot jump the bar.
        private const float MaxAdvancePerUpdate = .12f;
        internal static float SmoothAdvance(float current, float target, float dt)
        {
            if (current >= target || dt <= 0f) return current;
            var step = Mathf.Max((target - current) * 8f, .35f) * dt;
            return Mathf.Min(target, current + Mathf.Min(step, MaxAdvancePerUpdate));
        }

        private void MarkReady()
        {
            ready = true; Progress = 1; Stage = "ready";
            LastReadyElapsedSeconds = Time.realtimeSinceStartupAsDouble - shownAtRealtime;
            Debug.Log($"PB LOADING ready elapsed={LastReadyElapsedSeconds:F3}s " +
                      $"destination={destination ?? "preparing-match"}", this);
            Refresh();
            if (!retiring) { retiring = true; StartCoroutine(Retire()); }
        }

        private IEnumerator Retire()
        {
            // Handoff at the rendered frame boundary, not after a timed progress animation.
            yield return new WaitForEndOfFrame();
            if (ready) { if (active == this) active = null; Destroy(gameObject); }
        }

        private void Refresh()
        {
            var size = EntryScreenLayout.Prepare(canvas, viewRoot);
            var area = EntryScreenLayout.SafeArea(size);
            var desktop = size.x > size.y;
            var tablet = !desktop && size.x >= 700;
            background.sprite = desktop ? desktopBackground : tablet ? tabletBackground : phoneBackground;
            EntryScreenLayout.Cover(background, size);
            var width = area.width * (desktop ? .39f : tablet ? .62f : .75f);
            var height = Mathf.Max(desktop ? 150 : tablet ? 210 : 118, area.height * (desktop ? .23f : tablet ? .19f : .15f));
            height = Mathf.Min(height, area.height * .3f);
            var x = area.x + (area.width - width) / 2;
            var y = Mathf.Min(area.y + area.height * (desktop ? .64f : tablet ? .69f : .54f), area.yMax - height - 12);
            EntryScreenLayout.Place(card.rectTransform, x, y, width, height);
            var logoWidth = area.width * (desktop ? .43f : tablet ? .78f : .84f);
            var logoHeight = logoWidth * logo.sprite.rect.height / logo.sprite.rect.width;
            EntryScreenLayout.Place(logo.rectTransform, area.x + (area.width - logoWidth) / 2,
                area.y + area.height * (tablet ? .08f : .09f), logoWidth, logoHeight);
            var font = desktop ? 32f : tablet ? 40f : 23f;
            EntryScreenLayout.Place(title.rectTransform, width * .05f, height * .075f, width * .9f, height * .28f);
            EntryScreenLayout.Place(track.rectTransform, width * .08f, height * .42f, width * .84f, height * .23f);
            EntryScreenLayout.Place(fill.rectTransform, 0, 0, track.rectTransform.rect.width * Progress, track.rectTransform.rect.height);
            fill.enabled = Progress > 0;
            EntryScreenLayout.Place(percentage.rectTransform, width * .05f, height * .69f, width * .9f, height * .24f);
            var russian = locale != null && locale.StartsWith("ru", System.StringComparison.OrdinalIgnoreCase);
            EntryScreenLayout.Label(title, Stage == "failed" ? (russian ? "Не удалось загрузить" : "Loading failed") :
                russian ? "Загрузка..." : "Loading...", font, EntryScreenLayout.Ink);
            EntryScreenLayout.Label(percentage, Mathf.FloorToInt(Progress * 100) + "%", font, EntryScreenLayout.Ink);
        }

        private void OnDestroy() { if (active == this) active = null; }
    }
}
