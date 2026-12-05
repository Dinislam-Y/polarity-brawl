using System;
using System.Collections.Generic;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime.Appearance
{
    /// <summary>
    /// Appearance catalog presentation. Owns only its own modal surface: route lifetime stays in
    /// FrontendFlowController, and the selection is persisted solely through PlayerProfileService.
    /// Reward-locked cards expose their state honestly; the unlock transaction itself belongs to
    /// the rewarded slice and is never invoked here.
    /// </summary>
    [DefaultExecutionOrder(2000)]
    [DisallowMultipleComponent]
    public sealed class AppearanceCatalogController : MonoBehaviour, IFrontendCatalogPresentation
    {
        private static readonly Color Paper = new Color32(255, 255, 255, 255);
        private static readonly Color Ink = new Color32(9, 10, 71, 255);
        private static readonly Color MutedInk = new Color32(82, 94, 128, 255);
        private static readonly Color LockedFill = new Color32(229, 233, 240, 255);
        private static readonly Color SelectedEdge = new Color32(12, 181, 234, 255);

        private FrontendFlowController frontend;
        private GameplayHudPresenter hud;
        private UiLocalizationController localization;
        private RectTransform safeArea;
        private RectTransform root;
        private RectTransform panel;
        private RectTransform categoryRow;
        private RectTransform viewport;
        private RectTransform content;
        private ScrollRect scroll;
        private Text title;
        private Text subtitle;
        private Text status;
        private Button closeButton;
        private Text closeLabel;
        private readonly List<Card> cards = new List<Card>();
        private readonly List<CategoryChip> chips = new List<CategoryChip>();
        private readonly List<Text> labels = new List<Text>();
        private Sprite roundedSprite;
        private Texture2D roundedTexture;
        private Font bodyFont;
        private Action requestClose;
        private string activeCategory;
        private bool lockedNotice;
        private bool unlockRequestInFlight;
        private bool initialized;
        private bool visible;
        private Image appearanceChip;
        private Image appearanceChipInner;
        private Vector2 lastSafeAreaSize;
        private float lastLogicalPerCss;
#if UNITY_EDITOR
        private Vector2Int editorPreviewViewport;
        public RectTransform EditorPreviewRoot => root;
#endif

        public bool IsAvailable => initialized;
        public bool IsVisible => visible;
        internal RectTransform CatalogRoot => root;
        public Selectable InitialSelection
        {
            get
            {
                foreach (var card in cards)
                    if (card.Button.interactable && IsSelected(card.Appearance)) return card.Button;
                foreach (var card in cards)
                    if (card.Button.interactable) return card.Button;
                return closeButton;
            }
        }

        private bool Russian => localization != null &&
            localization.ActiveLocale.StartsWith("ru", StringComparison.OrdinalIgnoreCase);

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
                if (flow == null || flow.GetComponent<AppearanceCatalogController>() != null) continue;
                flow.gameObject.AddComponent<AppearanceCatalogController>();
            }
        }

        private void Start()
        {
            // Run after the frontend (-2000) and ghost flow (1000), before the first input Update.
            InitializePresentation();
        }

        private bool InitializePresentation()
        {
            if (initialized) return true;
            frontend = GetComponent<FrontendFlowController>();
            hud = GetComponent<GameplayHudPresenter>();
            if (frontend == null || !frontend.enabled || hud == null || hud.SafeAreaFitter == null)
                return false;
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
            frontend.RegisterCatalogPresentation(FrontendCatalogRoute.Appearance, this);
            if (localization != null) localization.LocaleChanged += RefreshText;
            PlayerProfileService.Changed += OnProfileChanged;
            RefreshText();
            root.gameObject.SetActive(false);
            return true;
        }

#if UNITY_EDITOR
        /// <summary>Temporary Editor-only presentation evidence; does not run or simulate a match.</summary>
        public void ShowForEditorPreview()
        {
            if (Application.isPlaying)
                throw new InvalidOperationException("Use the frontend Appearance route during play.");
            if (!InitializePresentation())
                throw new InvalidOperationException("The saved HUD is incomplete.");
            Show(null);
        }

        /// <summary>Use the explicitly sized offscreen canvas, independent of the Editor's Game view.</summary>
        public void ShowForEditorPreview(int width, int height)
        {
            if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
            editorPreviewViewport = new Vector2Int(width, height);
            ShowForEditorPreview();
        }
#endif

        private void OnDestroy()
        {
            if (localization != null) localization.LocaleChanged -= RefreshText;
            PlayerProfileService.Changed -= OnProfileChanged;
            if (frontend != null)
                frontend.RegisterCatalogPresentation(FrontendCatalogRoute.Appearance, null);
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

        private void OnProfileChanged(PlayerProfile _)
        {
            if (!initialized) return;
            RefreshText();
            if (visible) ApplyLayout();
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
            if (string.IsNullOrEmpty(activeCategory))
            {
                var selected = PlayerAppearanceCatalog.Resolve(
                    PlayerProfileService.Profile.selectedAppearance);
                activeCategory = selected.CategoryId;
            }
            root.gameObject.SetActive(true);
            root.SetAsLastSibling();
            RefreshText();
            ApplyLayout();
            scroll.verticalNormalizedPosition = 1f;
        }

        public void Hide()
        {
            visible = false;
            requestClose = null;
            if (root != null) root.gameObject.SetActive(false);
        }

        private void Close() => requestClose?.Invoke();

        private bool IsSelected(PlayerAppearanceCatalog.AppearanceDefinition definition) =>
            string.Equals(PlayerAppearanceCatalog
                    .Resolve(PlayerProfileService.Profile.selectedAppearance).Id,
                definition.Id, StringComparison.Ordinal);

        private void SelectAppearance(PlayerAppearanceCatalog.AppearanceDefinition definition)
        {
            if (!visible || frontend == null || frontend.Route != FrontendRoute.Appearance) return;
            if (definition == null) return;
            if (!PlayerAppearanceCatalog.IsUnlocked(definition, PlayerProfileService.Profile))
            {
                RequestAppearanceUnlock(definition);
                return;
            }
            PlayerProfileService.SetSelection(definition.Id, null);
            RefreshText();
            ApplyLayout();
        }

        /// <summary>
        /// Voluntary rewarded unlock for a reward-locked look. The grant is created only inside
        /// the provider's confirmed rewarded callback and lands in the profile through the
        /// publication merge; an unavailable/cancelled/failed request grants nothing.
        /// </summary>
        private async void RequestAppearanceUnlock(PlayerAppearanceCatalog.AppearanceDefinition definition)
        {
            if (unlockRequestInFlight) return;
            var services = PublicationServices.Instance;
            if (services == null || services.Current.status.ad != "available" ||
                services.Current.status.storage != "local")
            {
                lockedNotice = true;
                RefreshText();
                return;
            }
            unlockRequestInFlight = true;
            RefreshText();
            PublicationRewardResult result;
            try
            {
                result = await services.RequestRewardAsync(
                    PlayerAppearanceCatalog.GrantPlacement, definition.Id, true);
            }
            catch (Exception)
            {
                result = null;
            }
            unlockRequestInFlight = false;
            if (this == null || !initialized) return;
            lockedNotice = result == null || !result.Succeeded;
            RefreshText();
            if (visible) ApplyLayout();
        }

        private void SetCategory(string categoryId)
        {
            if (PlayerAppearanceCatalog.FindCategory(categoryId) == null) return;
            if (activeCategory == categoryId) return;
            activeCategory = categoryId;
            RefreshText();
            if (visible) ApplyLayout();
        }

        /// <summary>
        /// Small ring chip on the existing Home Appearance button. It mirrors the persisted
        /// selection without restructuring the approved Home layout.
        /// </summary>
        private void EnsureHomeChip()
        {
            var home = GetComponentInChildren<HomeSurfaceView>(true);
            if (home == null || home.AppearanceButton == null) return;
            var buttonRect = home.AppearanceButton.transform as RectTransform;
            if (buttonRect == null) return;
            if (appearanceChip == null)
            {
                var outer = Rect("AppearanceChip", buttonRect);
                appearanceChip = outer.gameObject.AddComponent<Image>();
                appearanceChip.sprite = roundedSprite;
                appearanceChip.type = Image.Type.Sliced;
                appearanceChip.raycastTarget = false;
                var innerRect = Rect("AppearanceChipInner", outer);
                appearanceChipInner = innerRect.gameObject.AddComponent<Image>();
                appearanceChipInner.sprite = roundedSprite;
                appearanceChipInner.type = Image.Type.Sliced;
                appearanceChipInner.color = Paper;
                appearanceChipInner.raycastTarget = false;
            }
            var height = Mathf.Max(1f, buttonRect.rect.height);
            var size = Mathf.Clamp(height * 0.44f, 14f, 52f);
            var rect = appearanceChip.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0.5f);
            rect.sizeDelta = new Vector2(size, size);
            rect.anchoredPosition = new Vector2(-height * 0.2f, 0f);
            rect.localScale = Vector3.one;
            Stretch(appearanceChipInner.rectTransform, size * 0.26f);
            appearanceChip.color = PlayerAppearanceCatalog
                .Resolve(PlayerProfileService.Profile.selectedAppearance).RimColor;
        }

        private void BuildPresentation()
        {
            root = Rect("AppearanceCatalog", safeArea);
            Stretch(root);
            Panel("Dim", root, new Color32(12, 22, 54, 178), false, true);
            var panelImage = Panel("AppearancePicker", root, Paper, true, true);
            ApprovedWindowChrome.SkinPanel(panelImage, true);
            panel = panelImage.rectTransform;
            title = Label("Title", panel, 30, Ink);
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            title.verticalOverflow = VerticalWrapMode.Overflow;
            subtitle = Label("Subtitle", panel, 15, MutedInk);
            categoryRow = Rect("Categories", panel);
            Stretch(categoryRow);
            foreach (var category in PlayerAppearanceCatalog.Categories)
            {
                var chip = new CategoryChip { Category = category };
                chip.Button = ActionButton("Category_" + category.Id, categoryRow, Paper, Ink,
                    out chip.Label, ApprovedActionKind.Secondary);
                var id = category.Id;
                chip.Button.onClick.AddListener(() => SetCategory(id));
                chips.Add(chip);
            }
            status = Label("Status", panel, 13, MutedInk);
            closeButton = ActionButton("Close", panel, Paper, Ink, out closeLabel,
                ApprovedActionKind.Secondary);
            closeButton.onClick.AddListener(Close);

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
            foreach (var definition in PlayerAppearanceCatalog.Appearances)
            {
                var card = new Card { Appearance = definition };
                card.Root = Panel("Card_" + definition.Id, content, Paper, true, true).rectTransform;
                var cardImage = card.Root.GetComponent<Image>();
                cardImage.sprite = ApprovedWindowChrome.SecondarySprite;
                cardImage.type = Image.Type.Sliced;
                cardImage.color = Color.white;
                card.RingOuter = Panel("RingOuter", card.Root, definition.RimColor, true)
                    .rectTransform;
                card.RingInner = Panel("RingInner", card.RingOuter, Paper, true).rectTransform;
                card.Title = Label("AppearanceName", card.Root, 22, Ink);
                card.State = Label("AppearanceState", card.Root, 13, MutedInk);
                card.Button = ActionButton("Select", card.Root, definition.RimColor, Ink,
                    out card.ButtonLabel);
                var captured = definition;
                card.Button.onClick.AddListener(() => SelectAppearance(captured));
                cards.Add(card);
            }
        }

        private void RefreshText()
        {
            if (title == null) return;
            var russian = Russian;
            foreach (var label in labels) label.font = bodyFont;
            title.text = russian ? "Выберите облик" : "Choose your look";
            subtitle.text = russian
                ? "Окраска кромки апертуры. Отмеченные наградой открываются за рекламу."
                : "Aperture rim tint. Reward-marked looks unlock through an ad.";
            closeLabel.text = russian ? "Назад" : "Back";
            var selected = PlayerAppearanceCatalog.Resolve(
                PlayerProfileService.Profile.selectedAppearance);
            EnsureHomeChip();
            status.text = lockedNotice
                ? (russian
                    ? "Этот облик открывается за рекламную награду. Свободные облики доступны всегда."
                    : "This look unlocks with a rewarded ad. Free looks always stay available.")
                : (russian
                    ? "Сейчас выбрано: " + selected.Name(true)
                    : "Currently selected: " + selected.Name(false));
            status.color = lockedNotice ? new Color32(196, 98, 60, 255) : MutedInk;
            lockedNotice = false;
            foreach (var chip in chips)
            {
                var activeCategoryChip = chip.Category.Id == activeCategory;
                chip.Label.text = chip.Category.Name(russian);
                ApprovedWindowChrome.ApplyButtonKind(chip.Button,
                    activeCategoryChip ? ApprovedActionKind.Selected : ApprovedActionKind.Secondary);
            }
            foreach (var card in cards)
            {
                var inCategory = card.Appearance.CategoryId == activeCategory;
                card.Root.gameObject.SetActive(inCategory);
                if (!inCategory) continue;
                var unlocked = PlayerAppearanceCatalog.IsUnlocked(card.Appearance,
                    PlayerProfileService.Profile);
                var isSelected = IsSelected(card.Appearance);
                card.Title.text = card.Appearance.Name(russian);
                card.State.text = isSelected
                    ? (russian ? "Выбрано" : "Selected")
                    : unlocked
                        ? (russian ? "Доступно" : "Available")
                        : (russian ? "За награду" : "Reward-locked");
                card.State.color = isSelected ? SelectedEdge
                    : unlocked ? MutedInk
                    : new Color32(196, 98, 60, 255);
                card.ButtonLabel.text = isSelected
                    ? (russian ? "Выбрано" : "Selected")
                    : unlocked
                        ? (russian ? "Выбрать" : "Select")
                        : (russian ? "Награда" : "Reward");
                card.Button.interactable = !unlockRequestInFlight;
                ApprovedWindowChrome.ApplyButtonKind(card.Button,
                    isSelected ? ApprovedActionKind.Selected
                        : unlocked ? ApprovedActionKind.Primary
                        : ApprovedActionKind.Disabled);
                var ringImage = card.RingOuter.GetComponent<Image>();
                ringImage.color = unlocked || isSelected
                    ? (Color)card.Appearance.RimColor
                    : (Color)LockedFill;
                var edgeImage = card.Root.GetComponent<Image>();
                edgeImage.color = Color.white;
            }
            ConfigureNavigation();
            if (visible) ApplyLayout();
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
            var compact = available.x < 740f;
            var margin = compact ? 12f : 24f;
            var width = Mathf.Max(240f, Mathf.Min(1120f, available.x - margin * 2f));
            var height = Mathf.Max(260f, Mathf.Min(compact ? 900f : 680f, available.y - margin * 2f));
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(width, height) * p;
            panel.anchoredPosition = Vector2.zero;
            var inset = compact ? 18f : 28f;
            SetBox(title.rectTransform, inset, 18, width - inset * 2, compact ? 44 : 56, p);
            SetBox(subtitle.rectTransform, inset, compact ? 62 : 76, width - inset * 2, 34, p);
            var chipTop = compact ? 100 : 114;
            var chipHeight = compact ? 34f : 40f;
            var chipGap = 8f;
            var chipWidth = (width - inset * 2 - chipGap * (chips.Count - 1)) /
                Mathf.Max(1, chips.Count);
            for (var i = 0; i < chips.Count; i++)
                SetBox(chips[i].Button.transform as RectTransform,
                    inset + i * (chipWidth + chipGap), chipTop, chipWidth, chipHeight, p);
            var listTop = chipTop + chipHeight + (compact ? 10f : 14f);
            SetBox(viewport, inset, listTop, width - inset * 2,
                height - listTop - (compact ? 118 : 128), p);
            SetBox(status.rectTransform, inset, height - 106, width - inset * 2, 36, p);
            SetBox(closeButton.transform as RectTransform, inset, height - 62, 136f, 48, p);

            var visibleCards = new List<Card>();
            foreach (var card in cards)
                if (card.Root.gameObject.activeSelf) visibleCards.Add(card);
            var gap = compact ? 10f : 16f;
            var cardCount = Mathf.Max(1, visibleCards.Count);
            var columns = compact ? 2 : Mathf.Min(cardCount, 5);
            var cardWidth = (width - inset * 2 - gap * (columns - 1)) / columns;
            var cardHeight = compact ? 150f : 196f;
            var rows = Mathf.CeilToInt(cardCount / (float)columns);
            content.sizeDelta = new Vector2(width - inset * 2,
                rows * cardHeight + (rows - 1) * gap) * p;
            for (var i = 0; i < visibleCards.Count; i++)
            {
                var card = visibleCards[i];
                var column = i % columns;
                var row = i / columns;
                SetBox(card.Root, column * (cardWidth + gap), row * (cardHeight + gap),
                    cardWidth, cardHeight, p);
                var ringSize = compact ? 52f : 72f;
                var ringX = (cardWidth - ringSize) * 0.5f;
                SetBox(card.RingOuter, ringX, 12, ringSize, ringSize, p);
                var inner = Mathf.Max(4f, ringSize * 0.22f);
                Stretch(card.RingInner, inner * p);
                SetBox(card.Title.rectTransform, 10, 12 + ringSize + 6, cardWidth - 20, 26, p);
                card.Title.alignment = TextAnchor.MiddleCenter;
                SetBox(card.State.rectTransform, 10, 12 + ringSize + 30, cardWidth - 20, 20, p);
                card.State.alignment = TextAnchor.MiddleCenter;
                SetBox(card.Button.transform as RectTransform, 12, cardHeight - 52,
                    cardWidth - 24, 40, p);
                SetFont(card.Title, compact ? 15 : 17, p);
                SetFont(card.State, compact ? 11 : 12, p);
                SetFont(card.ButtonLabel, compact ? 13 : 15, p);
                card.ButtonLabel.resizeTextForBestFit = true;
                card.ButtonLabel.resizeTextMinSize = Mathf.Max(1, Mathf.RoundToInt(10f * p));
                card.ButtonLabel.resizeTextMaxSize = card.ButtonLabel.fontSize;
                Stretch(card.ButtonLabel.rectTransform, 4 * p);
            }
            SetFont(title, compact ? 26 : 32, p);
            SetFont(subtitle, compact ? 12 : 15, p);
            SetFont(status, compact ? 12 : 14, p);
            SetFont(closeLabel, 15, p);
            foreach (var chip in chips)
            {
                SetFont(chip.Label, compact ? 13 : 15, p);
                chip.Label.resizeTextForBestFit = true;
                chip.Label.resizeTextMinSize = Mathf.Max(1, Mathf.RoundToInt(10f * p));
                chip.Label.resizeTextMaxSize = chip.Label.fontSize;
                Stretch(chip.Label.rectTransform, 6 * p);
            }
            scroll.scrollSensitivity = 28 * p;
            ConfigureNavigation();
        }

        private float LogicalPerCss() => GameplayHudPresenter.BrowserDevicePixelRatio() /
            Mathf.Max(0.01f, hud.Canvas.scaleFactor);

        private void ConfigureNavigation()
        {
            var available = new List<Selectable>();
            foreach (var chip in chips)
                if (chip.Button.interactable && chip.Button.gameObject.activeInHierarchy)
                    available.Add(chip.Button);
            foreach (var card in cards)
                if (card.Button.interactable && card.Root.gameObject.activeSelf)
                    available.Add(card.Button);
            if (closeButton.interactable) available.Add(closeButton);
            for (var i = 0; i < available.Count; i++)
            {
                var previous = available[(i + available.Count - 1) % available.Count];
                var next = available[(i + 1) % available.Count];
                available[i].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnUp = previous, selectOnLeft = previous,
                    selectOnDown = next, selectOnRight = next
                };
            }
        }

        private void KeepFocusedCardVisible()
        {
            var selection = EventSystem.current == null
                ? null
                : EventSystem.current.currentSelectedGameObject;
            if (selection == null || !Input.GetKey(KeyCode.UpArrow) && !Input.GetKey(KeyCode.DownArrow) &&
                !Input.GetKey(KeyCode.LeftArrow) && !Input.GetKey(KeyCode.RightArrow)) return;
            foreach (var card in cards)
            {
                if (selection != card.Button.gameObject || !card.Root.gameObject.activeSelf) continue;
                var top = -card.Root.anchoredPosition.y;
                var bottom = top + card.Root.rect.height;
                var visibleTop = content.anchoredPosition.y;
                var visibleBottom = visibleTop + viewport.rect.height;
                if (top < visibleTop) content.anchoredPosition = new Vector2(0, top);
                else if (bottom > visibleBottom)
                    content.anchoredPosition = new Vector2(0, bottom - viewport.rect.height);
                return;
            }
        }

        private void CreateRoundedSprite()
        {
            const int size = 64;
            const float radius = 30f;
            roundedTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "AppearanceCatalogRoundedShape",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var dx = Mathf.Max(radius - (x + 0.5f), x + 0.5f - (size - radius), 0f);
                var dy = Mathf.Max(radius - (y + 0.5f), y + 0.5f - (size - radius), 0f);
                var alpha = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color32(255, 255, 255,
                    (byte)Mathf.RoundToInt(alpha * 255));
            }
            roundedTexture.SetPixels32(pixels);
            roundedTexture.Apply(false, true);
            roundedSprite = Sprite.Create(roundedTexture, new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(radius, radius, radius, radius));
            roundedSprite.name = "AppearanceCatalogRoundedShape";
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var value = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            value.SetParent(parent, false);
            return value;
        }

        private Image Panel(string name, Transform parent, Color color, bool rounded,
            bool raycast = false)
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

        private static void SetBox(RectTransform rect, float x, float y, float width, float height,
            float p)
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

        private sealed class Card
        {
            public PlayerAppearanceCatalog.AppearanceDefinition Appearance;
            public RectTransform Root;
            public RectTransform RingOuter;
            public RectTransform RingInner;
            public Text Title;
            public Text State;
            public Button Button;
            public Text ButtonLabel;
        }

        private sealed class CategoryChip
        {
            public PlayerAppearanceCatalog.CategoryDefinition Category;
            public Button Button;
            public Text Label;
        }
    }
}
