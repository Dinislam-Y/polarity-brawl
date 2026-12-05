using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>Independent Arena presentation; the existing frontend retains route and match ownership.</summary>
    [DefaultExecutionOrder(2000)]
    [DisallowMultipleComponent]
    public sealed class CityMapCatalogController : MonoBehaviour, IFrontendCatalogPresentation
    {
        private static readonly Color Navy = new Color32(9, 10, 71, 255);
        private static readonly Color Paper = new Color32(255, 255, 255, 255);
        private static readonly Color Ink = new Color32(9, 10, 71, 255);
        private static readonly Color MutedInk = new Color32(82, 94, 128, 255);
        private static readonly Color Mint = new Color32(214, 244, 255, 255);
        private static readonly Color SoftWhite = new Color32(82, 94, 128, 255);
        private static readonly Color DevelopmentFill = new Color32(229, 233, 240, 255);
        private static PendingHome pendingHome;
        private static bool sceneChangePending;
        private static bool sourceLoadPending;
        private static bool explicitMapSelection;
        private static double loadBeganRealtime;
        /// <summary>Seconds from the accepted map load request until the restored Home ran.</summary>
        public static double LastMapLoadSeconds { get; private set; }

        private FrontendFlowController frontend;
        private GameplayHudPresenter hud;
        private UiLocalizationController localization;
        private RectTransform safeArea;
        private RectTransform root;
        private RectTransform panel;
        private RectTransform viewport;
        private RectTransform content;
        private ScrollRect scroll;
        private Text title;
        private Text subtitle;
        private Text status;
        private Button closeButton;
        private Text closeLabel;
        private Button originalButton;
        private Text originalLabel;
        private readonly List<Card> cards = new List<Card>();
        private readonly List<Text> labels = new List<Text>();
        private Sprite roundedSprite;
        private Texture2D roundedTexture;
        private Font bodyFont;
        private Action requestClose;
        private bool initialized;
        private bool visible;
        private bool loading;
        private bool loadFailed;
        private Vector2 lastSafeAreaSize;
        private float lastLogicalPerCss;
#if UNITY_EDITOR
        private Vector2Int editorPreviewViewport;
        private HashSet<string> editorPreviewAvailableScenes;
        /// <summary>PlayMode seam: simulates a scene missing from the player. Never compiled into builds.</summary>
        internal static Func<string, bool> SceneAvailabilityForTests;
        /// <summary>
        /// PlayMode seam: restores fresh-boot navigation state between cases. The statics are
        /// session-scoped in production and only clear on domain reload, which tests never do.
        /// </summary>
        internal static void ResetNavigationStateForTests()
        {
            pendingHome = null;
            sceneChangePending = false;
            sourceLoadPending = false;
            explicitMapSelection = false;
        }
        public RectTransform EditorPreviewRoot => root;
#endif

        public bool IsAvailable => initialized;
        public bool IsVisible => visible;
        public bool IsLoading => loading;
        public Selectable InitialSelection
        {
            get
            {
                foreach (var card in cards)
                    if (card.Button.interactable && IsSelected(card.Map.ScenePath)) return card.Button;
                foreach (var card in cards)
                    if (card.Button.interactable) return card.Button;
                return closeButton;
            }
        }

        private bool Russian => localization != null &&
            localization.ActiveLocale.StartsWith("ru", StringComparison.OrdinalIgnoreCase);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            pendingHome = null;
            sceneChangePending = false;
            sourceLoadPending = false;
            explicitMapSelection = false;
            loadBeganRealtime = 0d;
            LastMapLoadSeconds = 0d;
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterSceneBootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void BootstrapInitialScene() => EnsureCatalog(SceneManager.GetActiveScene());

        private static void OnSceneLoaded(Scene scene, LoadSceneMode _) => EnsureCatalog(scene);

        private static void EnsureCatalog(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || !CityMapSceneCatalog.IsCatalogScene(scene.path)) return;
            foreach (var sceneRoot in scene.GetRootGameObjects())
            {
                var flow = sceneRoot.GetComponentInChildren<FrontendFlowController>(true);
                if (flow == null || flow.GetComponent<CityMapCatalogController>() != null) continue;
                flow.gameObject.AddComponent<CityMapCatalogController>();
            }
        }

        private void Start()
        {
            // Run after the frontend (-2000) and ghost flow (1000), before the first input Update.
            if (!InitializePresentation()) return;
            RestorePendingHome();
            LoadingScreenPresentation.SceneReady(gameObject.scene.path);
        }

        private bool InitializePresentation()
        {
            if (initialized) return true;
            frontend = GetComponent<FrontendFlowController>();
            hud = GetComponent<GameplayHudPresenter>();
            if (frontend == null || !frontend.enabled || hud == null || hud.SafeAreaFitter == null) return false;
            localization = hud.UiLocalization;
            safeArea = hud.SafeAreaFitter.transform as RectTransform;
            if (safeArea == null) return false;
            bodyFont = Resources.Load<Font>("ApprovedUIFont/PTSansBold");
            if (bodyFont == null)
            {
                var existingText = hud.GetComponentInChildren<Text>(true);
                bodyFont = existingText != null ? existingText.font : null;
            }
            if (bodyFont == null) bodyFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            CreateRoundedSprite();
            BuildPresentation();
            initialized = true;
            frontend.RegisterCatalogPresentation(FrontendCatalogRoute.Arena, this);
            if (localization != null) localization.LocaleChanged += RefreshText;
            RefreshText();
            root.gameObject.SetActive(false);
            return true;
        }

#if UNITY_EDITOR
        /// <summary>Temporary Editor-only presentation evidence; does not run or simulate a match.</summary>
        public void ShowForEditorPreview()
        {
            if (Application.isPlaying) throw new InvalidOperationException("Use the frontend Arena route during play.");
            if (!InitializePresentation()) throw new InvalidOperationException("The saved HUD is incomplete.");
            Show(null);
        }

        /// <summary>Use the explicitly sized offscreen canvas, independent of the Editor's Game view.</summary>
        public void ShowForEditorPreview(int width, int height)
        {
            if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
            editorPreviewViewport = new Vector2Int(width, height);
            ShowForEditorPreview();
        }

        /// <summary>
        /// The capture helper supplies enabled, existing saved scenes. This is authoring availability only;
        /// a real player always checks its own streamed scene list.
        /// </summary>
        public void ShowForEditorPreview(int width, int height, IEnumerable<string> availableSavedScenes)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Editor preview context cannot override a player.");
            if (availableSavedScenes == null) throw new ArgumentNullException(nameof(availableSavedScenes));
            editorPreviewAvailableScenes = new HashSet<string>(availableSavedScenes, StringComparer.Ordinal);
            ShowForEditorPreview(width, height);
        }
#endif

        private void OnDestroy()
        {
            if (localization != null) localization.LocaleChanged -= RefreshText;
            if (frontend != null) frontend.RegisterCatalogPresentation(FrontendCatalogRoute.Arena, null);
            DisposePresentationObject(root == null ? null : root.gameObject);
            DisposePresentationObject(roundedSprite);
            DisposePresentationObject(roundedTexture);
        }

        private static void DisposePresentationObject(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }

        private void Update()
        {
            if (!initialized || !visible) return;
            var p = LogicalPerCss();
            if (safeArea.rect.size != lastSafeAreaSize || !Mathf.Approximately(p, lastLogicalPerCss))
                ApplyLayout();
            KeepFocusedCardVisible();
        }

        public void Show(Action close)
        {
            if (!initialized) return;
            requestClose = close;
            visible = true;
            loadFailed = false;
            foreach (var card in cards) EnsureCardPreview(card);
            root.gameObject.SetActive(true);
            root.SetAsLastSibling();
            RefreshText();
            ApplyLayout();
            scroll.verticalNormalizedPosition = 1f;
        }

        public void Hide()
        {
            // Scene loading cannot be cancelled. Keep the input shield until the scene is replaced.
            if (loading) return;
            visible = false;
            requestClose = null;
            if (root != null) root.gameObject.SetActive(false);
        }

        private void Close()
        {
            if (!loading) requestClose?.Invoke();
        }

        public bool TryStartDefaultMap()
        {
            if (!initialized || frontend == null || frontend.Route != FrontendRoute.Home) return false;
            // A disabled MonoBehaviour can still receive an already queued UnityEvent. Consume
            // repeated Start clicks while this controller owns the atomic scene transition.
            if (loading || sceneChangePending) return true;
            var defaultPath = PreferredStartScenePath();
            if (explicitMapSelection || IsSelected(defaultPath)) return false;

            BeginSceneLoad(defaultPath, true, false);
            return true;
        }

        /// <summary>
        /// Fresh Start honors the persisted map selection when it still resolves to a playable
        /// city; otherwise the context default (Downtown in release, Grand Districts in debug).
        /// </summary>
        private static string PreferredStartScenePath()
        {
            var stored = PlayerProfileService.Profile.selectedArena;
            var definition = string.IsNullOrEmpty(stored) ? null : CityMapSceneCatalog.FindById(stored);
            var path = definition?.ScenePath;
            return path != null && CityMapSceneCatalog.IsPlayableScene(path)
                ? path
                : CityMapSceneCatalog.DefaultStartScenePath;
        }

        private void SelectMap(string path)
        {
            if (!visible || loading || sceneChangePending || frontend.Route != FrontendRoute.Arena) return;
            // Reject unfinished/unknown destinations even if a caller bypasses the disabled card.
            if (!CityMapSceneCatalog.IsPlayableScene(path)) return;
            var definition = CityMapSceneCatalog.FindByScenePath(path);
            if (definition != null) PlayerProfileService.SetSelection(null, definition.Id);
            if (IsSelected(path))
            {
                explicitMapSelection = true;
                Close();
                return;
            }

            BeginSceneLoad(path, false, true);
        }

        private void BeginSceneLoad(string path, bool startMatchAfterRestore, bool isExplicitSelection)
        {
            if (!CityMapSceneCatalog.IsPlayableScene(path) || !CanStreamScene(path))
            {
                var detail = "City map is not included in the current player: " + path;
                if (startMatchAfterRestore) frontend.ReportDefaultMapStartFailure(detail);
                else ShowLoadFailure(detail);
                return;
            }

            try
            {
                pendingHome = CaptureHome(path, startMatchAfterRestore, isExplicitSelection);
            }
            catch (Exception exception)
            {
                if (startMatchAfterRestore) frontend.ReportDefaultMapStartFailure(exception.Message);
                else ShowLoadFailure(exception.Message);
                return;
            }
            loading = true;
            sceneChangePending = true;
            loadFailed = false;
            loadBeganRealtime = Time.realtimeSinceStartupAsDouble;
            Debug.Log($"PB CITY MAP load-begin destination={path} autoStart={startMatchAfterRestore} " +
                      $"explicitSelection={isExplicitSelection}", this);
            hud.MobileControls?.ResetInput();
            // Prevent Escape/Space from starting a different frontend transition during the atomic load.
            frontend.enabled = false;
            LoadingScreenPresentation.Show(localization?.ActiveLocale, path);
            RefreshText();
            EventSystem.current?.SetSelectedGameObject(null);
            StartCoroutine(LoadScene(path));
        }

        public bool StartSourceCampaignLevel(string levelId)
        {
            if (loading || sceneChangePending || sourceLoadPending || !SourceCampaign.SourceCampaignCatalog.Unlocked(levelId)) return false;
            var path = SourceCampaign.SourceCampaignCatalog.ScenePath(levelId);
            if (!CanStreamScene(path) || !CanStreamScene(CityMapSceneCatalog.DowntownScenePath)) return false;
            frontend.SetSelectedMode(FrontendMatchMode.Solo);
            var current = UnityEngine.Object.FindFirstObjectByType<SourceCampaign.SourceCampaignSceneSession>();
            if (current != null && current.Session != null && current.LevelId == levelId)
            {
                explicitMapSelection = true;
                Close();
                frontend.BeginStartRequest();
                return true;
            }
            PendingHome home;
            try { home = CaptureHome(CityMapSceneCatalog.DowntownScenePath, true, true); }
            catch (Exception exception) { ShowLoadFailure(exception.Message); return false; }
            loading = sceneChangePending = sourceLoadPending = true;
            loadBeganRealtime = Time.realtimeSinceStartupAsDouble;
            hud.MobileControls?.ResetInput();
            frontend.enabled = false;
            LoadingScreenPresentation.Show(localization?.ActiveLocale, path);
            EventSystem.current?.SetSelectedGameObject(null);
            var bridge = new GameObject("SourceCampaignSceneLoad").AddComponent<SourceLoadBridge>();
            UnityEngine.Object.DontDestroyOnLoad(bridge.gameObject);
            bridge.Begin(path, home);
            return true;
        }

        // Only transient navigation state survives the Single load. World content is a saved additive scene.
        private sealed class SourceLoadBridge : MonoBehaviour
        {
            public void Begin(string sourcePath, PendingHome home) => StartCoroutine(Load(sourcePath, home));
            private IEnumerator Load(string sourcePath, PendingHome home)
            {
                yield return null;
                var nativeLoad = TryLoad(CityMapSceneCatalog.DowntownScenePath, LoadSceneMode.Single);
                if (nativeLoad == null) { Fail("Native Downtown load could not start."); yield break; }
                LoadingScreenPresentation.Track(nativeLoad);
                while (!nativeLoad.isDone) yield return null;
                // Let the unchanged native frontend finish its Home bootstrap before registration.
                yield return null;
                yield return null;
                var layerLoad = TryLoad(sourcePath, LoadSceneMode.Additive);
                if (layerLoad == null) { Fail("Source content load could not start."); yield break; }
                LoadingScreenPresentation.Track(layerLoad);
                while (!layerLoad.isDone) yield return null;
                yield return null;
                var nativeScene = SceneManager.GetSceneByPath(CityMapSceneCatalog.DowntownScenePath);
                var layer = SceneManager.GetSceneByPath(sourcePath);
                var destination = nativeScene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<CityMapCatalogController>(true)).FirstOrDefault();
                var source = layer.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<SourceCampaign.SourceCampaignSceneSession>(true)).FirstOrDefault();
                var failed = false;
                try
                {
                    if (destination == null || source == null) throw new InvalidOperationException("Saved source/native bindings are missing.");
                    source.Install();
                    pendingHome = home;
                    sourceLoadPending = false;
                    destination.RestorePendingHome();
                    LoadingScreenPresentation.SceneReady(sourcePath);
                }
                catch (Exception exception) { failed = true; Fail(exception.Message); }
                if (failed) yield break;
                UnityEngine.Object.Destroy(gameObject);
            }
            private AsyncOperation TryLoad(string path, LoadSceneMode mode)
            {
                try { return SceneManager.LoadSceneAsync(path, mode); }
                catch (Exception exception) { Debug.LogWarning("PB SOURCE load failed: " + exception.Message); return null; }
            }
            private void Fail(string detail)
            {
                sourceLoadPending = false;
                sceneChangePending = false;
                var destination = UnityEngine.Object.FindFirstObjectByType<CityMapCatalogController>();
                if (destination != null) destination.ShowLoadFailure(detail);
                else { pendingHome = null; LoadingScreenPresentation.Cancel(); Debug.LogWarning("PB SOURCE load failed: " + detail); }
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        private IEnumerator LoadScene(string path)
        {
            // Show the loading state even when local disk loading completes immediately; never wait on scaled time.
            yield return null;
            AsyncOperation operation = null;
            try
            {
                operation = SceneManager.LoadSceneAsync(path, LoadSceneMode.Single);
            }
            catch (Exception exception)
            {
                ShowLoadFailure(exception.Message);
            }
            if (operation == null)
            {
                if (loading) ShowLoadFailure("SceneManager did not create a load operation.");
                yield break;
            }
            LoadingScreenPresentation.Track(operation);
            while (!operation.isDone) yield return null;
            // Successful Single loads destroy this component. If it survived, retain a usable original Home.
            if (this != null && !string.Equals(gameObject.scene.path, path, StringComparison.Ordinal))
                ShowLoadFailure("Scene operation completed without changing the active arena.");
        }

        private PendingHome CaptureHome(string destination, bool startMatchAfterRestore, bool isExplicitSelection)
        {
            var state = new PendingHome
            {
                Destination = destination,
                Mode = frontend.SelectedMode,
                StartMatchAfterRestore = startMatchAfterRestore,
                ExplicitMapSelection = isExplicitSelection
            };
            foreach (var component in frontend.GetComponents<MonoBehaviour>())
            {
                if (!(component is ICityMapHomeStateParticipant participant)) continue;
                var key = participant.CityMapStateKey;
                if (string.IsNullOrWhiteSpace(key) || state.ParticipantState.ContainsKey(key))
                    throw new InvalidOperationException("City map Home state keys must be unique and nonempty.");
                state.ParticipantState.Add(key, participant.CaptureCityMapHomeState());
            }
            return state;
        }

        private void RestorePendingHome()
        {
            var state = pendingHome;
            pendingHome = null;
            sceneChangePending = false;
            if (state == null || !string.Equals(state.Destination, gameObject.scene.path, StringComparison.Ordinal)) return;
            explicitMapSelection = state.ExplicitMapSelection;
            LastMapLoadSeconds = Time.realtimeSinceStartupAsDouble - loadBeganRealtime;
            Debug.Log($"PB CITY MAP load-restored scene={gameObject.scene.path} " +
                      $"autoStart={state.StartMatchAfterRestore} explicitSelection={explicitMapSelection} " +
                      $"elapsed={LastMapLoadSeconds:F3}s", this);
            frontend.SetSelectedMode(state.Mode);
            foreach (var component in frontend.GetComponents<MonoBehaviour>())
            {
                if (!(component is ICityMapHomeStateParticipant participant) ||
                    !state.ParticipantState.TryGetValue(participant.CityMapStateKey, out var value)) continue;
                try
                {
                    participant.RestoreCityMapHomeState(value);
                }
                catch (Exception exception)
                {
                    Debug.LogError("PB CITY MAP Home state restoration failed: " + exception.Message, this);
                }
            }
            if (state.StartMatchAfterRestore) frontend.BeginStartRequest();
        }

        private void ShowLoadFailure(string detail)
        {
            LoadingScreenPresentation.Cancel();
            pendingHome = null;
            sceneChangePending = false;
            loading = false;
            loadFailed = true;
            if (frontend != null) frontend.enabled = true;
            RefreshText();
            EventSystem.current?.SetSelectedGameObject(closeButton.gameObject);
            Debug.LogWarning("PB CITY MAP selection retained the current arena: " + detail, this);
        }

        private bool IsSelected(string path) => string.Equals(gameObject.scene.path, path, StringComparison.Ordinal) &&
            UnityEngine.Object.FindFirstObjectByType<SourceCampaign.SourceCampaignSceneSession>() == null;

        private void BuildPresentation()
        {
            root = Rect("CityMapCatalog", safeArea);
            Stretch(root);
            Panel("Dim", root, new Color32(12, 22, 54, 178), false, true);
            var panelImage = Panel("DistrictPicker", root, Paper, true, true);
            ApprovedWindowChrome.SkinPanel(panelImage, true);
            panel = panelImage.rectTransform;
            title = Label("Title", panel, 30, Ink);
            // The header owns a complete single-line region; avoid legacy Text dropping a whole line
            // because of subpixel ascender rounding. ApplyLayout reserves more than the real line height.
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            title.verticalOverflow = VerticalWrapMode.Overflow;
            subtitle = Label("Subtitle", panel, 15, SoftWhite);
            status = Label("Status", panel, 13, SoftWhite);
            closeButton = ActionButton("Close", panel, Paper, Ink, out closeLabel,
                ApprovedActionKind.Secondary);
            closeButton.onClick.AddListener(Close);
            originalButton = ActionButton("OriginalArena", panel, Paper,
                Ink, out originalLabel, ApprovedActionKind.Secondary);
            originalButton.onClick.AddListener(() => SelectMap(CityMapSceneCatalog.OriginalScenePath));

            viewport = Panel("CardViewport", panel, Color.clear, false, true).rectTransform;
            viewport.gameObject.AddComponent<RectMask2D>();
            content = Rect("Cards", viewport);
            content.anchorMin = content.anchorMax = new Vector2(0f, 1f);
            content.pivot = new Vector2(0f, 1f);
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;
            scroll.inertia = true;
            foreach (var definition in CityMapSceneCatalog.Maps.Concat(SourceCampaign.SourceCampaignCatalog.Cards))
            {
                if (!CityMapSceneCatalog.IsCardOffered(definition)) continue;
                var card = new Card { Map = definition };
                card.Root = Panel("Card_" + definition.Id, content, Paper, true, true).rectTransform;
                var cardImage = card.Root.GetComponent<Image>();
                cardImage.sprite = ApprovedWindowChrome.SecondarySprite;
                cardImage.type = Image.Type.Sliced;
                cardImage.color = Color.white;
                card.Accent = Panel("Accent", card.Root, definition.Accent, true).rectTransform;
                card.Preview = Panel("Preview", card.Root, new Color32(199, 217, 210, 255), false).rectTransform;
                card.Preview.gameObject.AddComponent<RectMask2D>();
                // Preview pixels load lazily on the first catalog open; scene Start stays lean.
                card.Title = Label("DistrictName", card.Root, 24, Ink);
                card.Description = Label("DistrictDescription", card.Root, 15, MutedInk);
                card.Button = ActionButton("Select", card.Root, definition.Accent, Ink, out card.ButtonLabel);
                var path = definition.ScenePath;
                if (SourceCampaign.SourceCampaignCatalog.IsScene(path))
                {
                    var id = definition.Id;
                    card.Button.onClick.AddListener(() => StartSourceCampaignLevel(id));
                }
                else card.Button.onClick.AddListener(() => SelectMap(path));
                cards.Add(card);
            }
        }

        private void RefreshText()
        {
            if (title == null) return;
            var russian = Russian;
            foreach (var label in labels) label.font = bodyFont;
            title.text = russian ? "Выберите район" : "Choose your district";
            subtitle.text = russian ? "Все четыре района открыты." :
                "All four districts are open.";
            closeLabel.text = russian ? "Назад" : "Back";
            originalLabel.text = russian ? "Исходная арена" : "Original arena";
            closeButton.interactable = !loading;
            // The original arena is a support/menu scene; release exposes no start action for it.
            originalButton.gameObject.SetActive(
                CityMapSceneCatalog.IsPlayableScene(CityMapSceneCatalog.OriginalScenePath));
            originalButton.interactable = !loading &&
                IsSceneAvailableForPresentation(CityMapSceneCatalog.OriginalScenePath);
            ApprovedWindowChrome.ApplyButtonKind(closeButton,
                closeButton.interactable ? ApprovedActionKind.Secondary : ApprovedActionKind.Disabled);
            ApprovedWindowChrome.ApplyButtonKind(originalButton,
                originalButton.interactable ? ApprovedActionKind.Secondary : ApprovedActionKind.Disabled);
            status.text = loading ? (russian ? "Открываем район…" : "Opening district…") :
                loadFailed ? (russian ? "Не удалось открыть район. Выберите другой или вернитесь назад." :
                    "This district could not open. Try another or go back.") :
                russian ? "Выберите карту и начните игру из главного меню." : "Choose a map, then start from Home.";
            status.color = loadFailed ? new Color32(255, 183, 164, 255) : SoftWhite;
            foreach (var card in cards)
            {
                var inDevelopment = !card.Map.IsPlayable;
                var selected = !inDevelopment && IsSelected(card.Map.ScenePath);
                var available = IsSceneAvailableForPresentation(card.Map.ScenePath);
                card.Title.text = card.Map.Name(russian);
                card.Description.text = card.Map.Description(russian);
                card.ButtonLabel.text = inDevelopment ? (russian ? "В разработке" : "In development") :
                    selected ? (russian ? "Выбрано" : "Selected") :
                    available ? (russian ? "Выбрать" : "Select") : (russian ? "Пока недоступно" : "Not available yet");
                var campaignUnlocked = !SourceCampaign.SourceCampaignCatalog.IsScene(card.Map.ScenePath) ||
                    SourceCampaign.SourceCampaignCatalog.Unlocked(card.Map.Id);
                card.Button.interactable = available && !loading && campaignUnlocked;
                if (!campaignUnlocked) card.ButtonLabel.text = russian ? "Закрыто" : "LOCKED";
                var actionKind = inDevelopment || !available
                    ? ApprovedActionKind.Disabled
                    : selected ? ApprovedActionKind.Selected : ApprovedActionKind.Primary;
                ApprovedWindowChrome.ApplyButtonKind(card.Button, actionKind);
                card.ButtonLabel.fontStyle = FontStyle.Normal;
                if (inDevelopment)
                    card.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                card.Accent.GetComponent<Image>().color = inDevelopment
                    ? DevelopmentFill
                    : selected ? new Color32(12, 181, 234, 255) : card.Map.Accent;
                if (card.SchematicLabel != null) card.SchematicLabel.text = russian ? "Схема района" : "District sketch";
            }
            ConfigureNavigation();
            if (visible) ApplyLayout();
        }

        private bool IsSceneAvailableForPresentation(string scenePath)
        {
            if (!CityMapSceneCatalog.IsPlayableScene(scenePath)) return false;
#if UNITY_EDITOR
            if (!Application.isPlaying && editorPreviewAvailableScenes != null)
                return editorPreviewAvailableScenes.Contains(scenePath);
#endif
            return CanStreamScene(scenePath);
        }

        private static bool CanStreamScene(string path)
        {
#if UNITY_EDITOR
            if (SceneAvailabilityForTests != null) return SceneAvailabilityForTests(path);
#endif
            return Application.CanStreamedLevelBeLoaded(path);
        }

        private void ApplyLayout()
        {
            Canvas.ForceUpdateCanvases();
            var p = LogicalPerCss();
            lastLogicalPerCss = p;
            lastSafeAreaSize = safeArea.rect.size;
            var available = lastSafeAreaSize / p;
#if UNITY_EDITOR
            if (!Application.isPlaying && editorPreviewViewport.x > 0 && editorPreviewViewport.y > 0)
                available = editorPreviewViewport;
#endif
            var compact = available.x < 740f || cards.Count > 4;
            var margin = compact ? 12f : 24f;
            var width = Mathf.Max(240f, Mathf.Min(1120f, available.x - margin * 2f));
            var height = Mathf.Max(260f, Mathf.Min(compact ? 900f : 680f, available.y - margin * 2f));
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(width, height) * p;
            panel.anchoredPosition = Vector2.zero;
            var inset = compact ? 18f : 28f;
            SetBox(title.rectTransform, inset, 18, width - inset * 2, compact ? 44 : 56, p);
            // The availability summary wraps to two lines at the phone viewport.
            SetBox(subtitle.rectTransform, inset, compact ? 64 : 78, width - inset * 2, 34, p);
            SetBox(viewport, inset, compact ? 108 : 124, width - inset * 2,
                height - (compact ? 224 : 240), p);
            SetBox(status.rectTransform, inset, height - 108, width - inset * 2, 36, p);
            var buttonGap = 10f;
            var footerWidth = width - inset * 2;
            var backWidth = compact ? 104f : 136f;
            SetBox(closeButton.transform as RectTransform, inset, height - 62, backWidth, 48, p);
            SetBox(originalButton.transform as RectTransform, inset + backWidth + buttonGap, height - 62,
                footerWidth - backWidth - buttonGap, 48, p);
            var gap = compact ? 12f : 18f;
            var cardCount = Mathf.Max(1, cards.Count);
            var cardWidth = compact ? width - inset * 2 : (width - inset * 2 - gap * (cardCount - 1)) / cardCount;
            var cardHeight = compact ? 174f : 422f;
            content.sizeDelta = new Vector2(width - inset * 2, compact ? cardHeight * cardCount + gap * (cardCount - 1) : cardHeight) * p;
            for (var i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                SetBox(card.Root, compact ? 0 : i * (cardWidth + gap), compact ? i * (cardHeight + gap) : 0,
                    cardWidth, cardHeight, p);
                SetBox(card.Accent, 12, 12, compact ? 5 : cardWidth - 24, compact ? cardHeight - 24 : 5, p);
                if (compact)
                {
                    var previewWidth = Mathf.Clamp(cardWidth * 0.34f, 78f, 150f);
                    SetBox(card.Preview, 24, 14, previewWidth, cardHeight - 28, p);
                    var textX = previewWidth + 38;
                    var textWidth = cardWidth - textX - 14;
                    SetBox(card.Title.rectTransform, textX, 12, textWidth, 56, p);
                    SetBox(card.Description.rectTransform, textX, 70, textWidth, 42, p);
                    SetBox(card.Button.transform as RectTransform, textX, 118, textWidth, 44, p);
                }
                else
                {
                    SetBox(card.Preview, 14, 29, cardWidth - 28, 206, p);
                    SetBox(card.Title.rectTransform, 18, 248, cardWidth - 36, 58, p);
                    SetBox(card.Description.rectTransform, 18, 304, cardWidth - 36, 50, p);
                    SetBox(card.Button.transform as RectTransform, 18, 362, cardWidth - 36, 48, p);
                }
                SetFont(card.Title, compact ? 19 : 23, p);
                SetFont(card.Description, compact ? 13 : 15, p);
                SetFont(card.ButtonLabel, compact ? 14 : 16, p);
                card.ButtonLabel.resizeTextForBestFit = true;
                card.ButtonLabel.resizeTextMinSize = Mathf.Max(1, Mathf.RoundToInt(11f * p));
                card.ButtonLabel.resizeTextMaxSize = card.ButtonLabel.fontSize;
                // Insets are CSS pixels just like the button size, not fixed logical canvas units.
                Stretch(card.ButtonLabel.rectTransform, 5 * p);
                if (card.SchematicLabel != null)
                {
                    Stretch(card.SchematicLabel.rectTransform, 5 * p);
                    SetFont(card.SchematicLabel, 9, p);
                }
                if (card.PreviewImage != null && card.Map.Id != "grand-districts") CropPreview(card.PreviewImage);
            }
            SetFont(title, compact ? 27 : 34, p);
            SetFont(subtitle, compact ? 13 : 16, p);
            SetFont(status, compact ? 12 : 14, p);
            SetFont(closeLabel, 15, p);
            SetFont(originalLabel, compact ? 13 : 15, p);
            closeLabel.resizeTextForBestFit = true;
            closeLabel.resizeTextMinSize = Mathf.Max(1, Mathf.RoundToInt(11f * p));
            closeLabel.resizeTextMaxSize = closeLabel.fontSize;
            originalLabel.resizeTextForBestFit = true;
            originalLabel.resizeTextMinSize = Mathf.Max(1, Mathf.RoundToInt(10f * p));
            originalLabel.resizeTextMaxSize = originalLabel.fontSize;
            Stretch(closeLabel.rectTransform, 5 * p);
            Stretch(originalLabel.rectTransform, 5 * p);
            scroll.scrollSensitivity = 28 * p;
            ConfigureNavigation();
        }

        private float LogicalPerCss() => GameplayHudPresenter.BrowserDevicePixelRatio() /
            Mathf.Max(0.01f, hud.Canvas.scaleFactor);

        private void ConfigureNavigation()
        {
            var available = new List<Selectable>();
            foreach (var card in cards) if (card.Button.interactable) available.Add(card.Button);
            if (closeButton.interactable) available.Add(closeButton);
            if (originalButton.interactable) available.Add(originalButton);
            for (var i = 0; i < available.Count; i++)
            {
                var previous = available[(i + available.Count - 1) % available.Count];
                var next = available[(i + 1) % available.Count];
                available[i].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnUp = previous, selectOnLeft = previous, selectOnDown = next, selectOnRight = next
                };
            }
        }

        private void KeepFocusedCardVisible()
        {
            var selection = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            if (selection == null || !Input.GetKey(KeyCode.UpArrow) && !Input.GetKey(KeyCode.DownArrow) &&
                !Input.GetKey(KeyCode.LeftArrow) && !Input.GetKey(KeyCode.RightArrow)) return;
            foreach (var card in cards)
            {
                if (selection != card.Button.gameObject) continue;
                var top = -card.Root.anchoredPosition.y;
                var bottom = top + card.Root.rect.height;
                var visibleTop = content.anchoredPosition.y;
                var visibleBottom = visibleTop + viewport.rect.height;
                if (top < visibleTop) content.anchoredPosition = new Vector2(0, top);
                else if (bottom > visibleBottom) content.anchoredPosition = new Vector2(0, bottom - viewport.rect.height);
                return;
            }
        }

        /// <summary>Deferred card art: loads the preview texture (or schematic fallback) once per card.</summary>
        private void EnsureCardPreview(Card card)
        {
            if (card.PreviewImage != null || card.SchematicLabel != null) return;
            var texture = Resources.Load<Texture2D>(card.Map.PreviewResourcePath);
            if (texture != null)
            {
                var imageRoot = Rect("MapImage", card.Preview);
                Stretch(imageRoot);
                card.PreviewImage = imageRoot.gameObject.AddComponent<RawImage>();
                card.PreviewImage.texture = texture;
                card.PreviewImage.raycastTarget = false;
                if (card.Map.Id == "grand-districts")
                {
                    var fit = imageRoot.gameObject.AddComponent<UnityEngine.UI.AspectRatioFitter>();
                    fit.aspectMode = UnityEngine.UI.AspectRatioFitter.AspectMode.FitInParent;
                    fit.aspectRatio = (float)texture.width / texture.height;
                }
            }
            else
            {
                BuildSchematic(card.Preview, card.Map);
                card.SchematicLabel = Label("SchematicCaption", card.Preview, 10, Ink);
                card.SchematicLabel.alignment = TextAnchor.LowerRight;
            }
        }

        private static void CropPreview(RawImage image)
        {
            var texture = image.texture;
            var imageAspect = image.rectTransform.rect.width / Mathf.Max(1, image.rectTransform.rect.height);
            var sourceAspect = (float)texture.width / texture.height;
            if (sourceAspect > imageAspect)
            {
                var width = imageAspect / sourceAspect;
                image.uvRect = new Rect((1 - width) * 0.5f, 0, width, 1);
            }
            else
            {
                var height = sourceAspect / imageAspect;
                image.uvRect = new Rect(0, (1 - height) * 0.5f, 1, height);
            }
        }

        private void BuildSchematic(RectTransform parent, CityMapSceneCatalog.MapDefinition map)
        {
            var road = new Color32(76, 102, 109, 255);
            var paving = new Color32(230, 222, 194, 255);
            if (map.Id == "harbor")
            {
                Sketch(parent, "Water", 0.68f, 0, 0.32f, 1, new Color32(66, 145, 167, 255));
                Sketch(parent, "Boulevard", 0.50f, 0, 0.13f, 1, road);
                for (var i = 0; i < 3; i++)
                {
                    Sketch(parent, "Dock", 0.60f, 0.17f + i * 0.25f, 0.26f, 0.11f, paving);
                    Sketch(parent, "Warehouse", 0.08f, 0.10f + i * 0.27f, 0.31f, 0.17f,
                        i == 1 ? map.Accent : new Color32(214, 144, 98, 255));
                }
            }
            else if (map.Id == "gardens")
            {
                Sketch(parent, "Park", 0, 0, 1, 1, new Color32(163, 195, 139, 255));
                Sketch(parent, "PathNorthSouth", 0.44f, 0, 0.12f, 1, paving);
                Sketch(parent, "PathEastWest", 0, 0.45f, 1, 0.12f, paving);
                for (var i = 0; i < 8; i++)
                {
                    var angle = i * Mathf.PI * 0.25f;
                    Sketch(parent, "Tree", 0.43f + Mathf.Cos(angle) * 0.30f,
                        0.44f + Mathf.Sin(angle) * 0.30f, 0.13f, 0.13f,
                        new Color32(83, 143, 98, 255), true);
                }
                Sketch(parent, "Fairground", 0.39f, 0.38f, 0.23f, 0.24f, new Color32(228, 171, 110, 255), true);
            }
            else
            {
                Sketch(parent, "Avenue", 0, 0.44f, 1, 0.15f, road);
                Sketch(parent, "CrossStreet", 0.43f, 0, 0.14f, 1, road);
                for (var row = 0; row < 2; row++)
                for (var column = 0; column < 2; column++)
                {
                    var x = 0.09f + column * 0.52f;
                    var y = 0.10f + row * 0.56f;
                    Sketch(parent, "BlockShadow", x + 0.02f, y - 0.025f, 0.27f, 0.24f, road);
                    Sketch(parent, "CityBlock", x, y, 0.27f, 0.24f,
                        row == column ? map.Accent : new Color32(123, 167, 180, 255));
                    Sketch(parent, "Roof", x + 0.025f, y + 0.05f, 0.22f, 0.15f, Paper);
                }
            }
        }

        private void Sketch(RectTransform parent, string name, float x, float y, float w, float h,
            Color color, bool rounded = false)
        {
            var item = Panel(name, parent, color, rounded).rectTransform;
            item.anchorMin = new Vector2(x, y);
            item.anchorMax = new Vector2(x + w, y + h);
            item.offsetMin = item.offsetMax = Vector2.zero;
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var value = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            value.SetParent(parent, false);
            return value;
        }

        private Image Panel(string name, Transform parent, Color color, bool rounded, bool raycast = false)
        {
            var rect = Rect(name, parent);
            Stretch(rect);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            if (rounded)
            {
                image.sprite = roundedSprite;
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 1.5f;
            }
            return image;
        }

        private Text Label(string name, Transform parent, int size, Color color)
        {
            var label = Rect(name, parent).gameObject.AddComponent<Text>();
            label.font = bodyFont;
            label.fontSize = size;
            label.color = color;
            label.alignment = TextAnchor.MiddleLeft;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.raycastTarget = false;
            label.supportRichText = false;
            labels.Add(label);
            return label;
        }

        private Button ActionButton(string name, Transform parent, Color fill, Color ink,
            out Text label, ApprovedActionKind kind = ApprovedActionKind.Primary)
        {
            var background = Panel(name, parent, fill, true, true);
            var button = background.gameObject.AddComponent<Button>();
            label = Label(name + "Label", background.transform, 16, ink);
            label.alignment = TextAnchor.MiddleCenter;
            Stretch(label.rectTransform, 8);
            ApprovedWindowChrome.SkinButton(button, kind);
            return button;
        }

        private static void SetBox(RectTransform rect, float x, float y, float width, float height, float p)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y) * p;
            rect.sizeDelta = new Vector2(width, height) * p;
        }

        private static void Stretch(RectTransform rect, float inset = 0)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.one * inset;
            rect.offsetMax = -Vector2.one * inset;
        }

        private static void SetFont(Text label, float size, float p)
        {
            label.fontSize = Mathf.Max(1, Mathf.RoundToInt(size * p));
            label.resizeTextForBestFit = false;
        }

        private void CreateRoundedSprite()
        {
            const int size = 64;
            const float radius = 16f;
            roundedTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { name = "CityCatalogRoundedShape", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var dx = Mathf.Max(radius - (x + 0.5f), x + 0.5f - (size - radius), 0f);
                var dy = Mathf.Max(radius - (y + 0.5f), y + 0.5f - (size - radius), 0f);
                var alpha = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255));
            }
            roundedTexture.SetPixels32(pixels);
            roundedTexture.Apply(false, true);
            roundedSprite = Sprite.Create(roundedTexture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f),
                100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
            roundedSprite.name = "CityCatalogRoundedShape";
        }

        private sealed class Card
        {
            public CityMapSceneCatalog.MapDefinition Map;
            public RectTransform Root;
            public RectTransform Accent;
            public RectTransform Preview;
            public RawImage PreviewImage;
            public Text SchematicLabel;
            public Text Title;
            public Text Description;
            public Button Button;
            public Text ButtonLabel;
        }

        private sealed class PendingHome
        {
            public string Destination;
            public FrontendMatchMode Mode;
            public bool StartMatchAfterRestore;
            public bool ExplicitMapSelection;
            public readonly Dictionary<string, string> ParticipantState = new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
