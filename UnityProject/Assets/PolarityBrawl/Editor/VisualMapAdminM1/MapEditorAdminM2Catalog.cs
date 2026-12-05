using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VisualElement = UnityEngine.UIElements.VisualElement;
using WheelEvent = UnityEngine.UIElements.WheelEvent;
using KeyDownEvent = UnityEngine.UIElements.KeyDownEvent;
using TrickleDown = UnityEngine.UIElements.TrickleDown;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static class MapEditorAdminM2Catalog
    {
        const int MaxCards = 60;
        static readonly Dictionary<RawImage, WorkshopCatalogueEntry> PreviewTargets = new();
        static WorkshopCatalogue catalogue;
        static TMP_FontAsset font;
        static TMP_InputField searchInput, categoryInput;
        static RectTransform categoryContent, cardContent, cardViewport;
        static ScrollRect cardScroll;
        static TMP_Text resultLabel, sourceName, sourceMeta, sourceIssue, mapSelectionLabel;
        static Button favouriteFilter, assignCategory, cardsLeft, cardsRight;
        static string category = "";
        static bool favouritesOnly;
        static WorkshopCatalogueEntry selected;
        static GameObject mapSelection;
        static bool bound;
        static EditorWindow gameViewWindow;
        static VisualElement gameViewRoot;

        public static string SelectedGuid => selected?.guid;
        public static string SelectedCategory => category;
        public static bool FavouritesOnly => favouritesOnly;
        public static int VisibleCount { get; private set; }
        public static int DebugScrollEventCount { get; private set; }
        public static Vector2 DebugLastScrollDelta { get; private set; }

        public static void PrepareCatalogue()
        {
            catalogue = WorkshopCatalogue.instance;
            if (catalogue.entries.Count == 0) catalogue.Rescan(false);
        }

        public static void BuildUi(RectTransform canvasRoot, TMP_FontAsset approvedFont)
        {
            font = approvedFont;
            PrepareCatalogue();

            var dock = Panel("M2 Catalogue Dock", canvasRoot, new Color(.025f, .032f, .046f, .96f),
                new Vector2(.015f, .015f), new Vector2(.985f, .305f));
            Text(dock, "КАТАЛОГ ОБЪЕКТОВ", 14, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                new Vector2(.015f,.84f), new Vector2(.19f,.98f), new Color(.18f,.92f,1));

            searchInput = Input(dock, "M2 Search", "Поиск: дом, дерево, машина…",
                new Vector2(.20f,.84f), new Vector2(.50f,.98f));
            var fav = Button(dock, "ИЗБР.", new Vector2(.51f,.84f), new Vector2(.63f,.98f),
                new Color(.14f,.17f,.23f,1)); fav.gameObject.name = "M2 Favourite Filter";
            favouriteFilter = fav;

            categoryInput = Input(dock, "M2 Category Name", "Новая категория",
                new Vector2(.64f,.84f), new Vector2(.78f,.98f));
            var add = Button(dock, "+ СОЗДАТЬ", new Vector2(.785f,.84f), new Vector2(.875f,.98f),
                new Color(.12f,.25f,.31f,1)); add.gameObject.name = "M2 Create Category";
            assignCategory = Button(dock, "НАЗНАЧИТЬ", new Vector2(.88f,.84f), new Vector2(.98f,.98f),
                new Color(.12f,.25f,.31f,1)); assignCategory.gameObject.name = "M2 Assign Category";

            var categoryViewport = Panel("M2 Categories Viewport", dock, new Color(0,0,0,.001f),
                new Vector2(.015f,.67f), new Vector2(.985f,.82f));
            categoryViewport.gameObject.AddComponent<RectMask2D>();
            categoryContent = ChildRect("M2 Categories Content", categoryViewport);
            categoryContent.anchorMin = new Vector2(0,0); categoryContent.anchorMax = new Vector2(0,1);
            categoryContent.pivot = new Vector2(0,.5f); categoryContent.anchoredPosition = Vector2.zero; categoryContent.sizeDelta = Vector2.zero;
            var catLayout = categoryContent.gameObject.AddComponent<HorizontalLayoutGroup>();
            catLayout.spacing = 6; catLayout.childControlWidth = false; catLayout.childControlHeight = false;
            catLayout.childAlignment = TextAnchor.MiddleLeft;
            catLayout.childForceExpandWidth = false; catLayout.padding = new RectOffset(0,0,1,1);
            var catFit = categoryContent.gameObject.AddComponent<ContentSizeFitter>();
            catFit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            var catScroll = categoryViewport.gameObject.AddComponent<ScrollRect>();
            catScroll.viewport = categoryViewport; catScroll.content = categoryContent; catScroll.horizontal = true; catScroll.vertical = false;
            catScroll.scrollSensitivity = 24;

            var leftCards = Button(dock, "<", new Vector2(.015f,.08f), new Vector2(.05f,.65f), new Color(.08f,.10f,.14f,.96f));
            leftCards.gameObject.name = "M2 Cards Left"; cardsLeft = leftCards;
            var rightCards = Button(dock, ">", new Vector2(.95f,.08f), new Vector2(.985f,.65f), new Color(.08f,.10f,.14f,.96f));
            rightCards.gameObject.name = "M2 Cards Right"; cardsRight = rightCards;

            var cardsViewport = Panel("M2 Cards Viewport", dock, new Color(.055f,.067f,.087f,.72f),
                new Vector2(.055f,.08f), new Vector2(.945f,.65f));
            cardViewport = cardsViewport;
            cardsViewport.gameObject.AddComponent<RectMask2D>();
            cardContent = ChildRect("M2 Cards Content", cardsViewport);
            cardContent.anchorMin = new Vector2(0,0); cardContent.anchorMax = new Vector2(0,1);
            cardContent.pivot = new Vector2(0,.5f); cardContent.anchoredPosition = Vector2.zero; cardContent.sizeDelta = Vector2.zero;
            var cardLayout = cardContent.gameObject.AddComponent<HorizontalLayoutGroup>();
            cardLayout.spacing = 8; cardLayout.childControlWidth = false; cardLayout.childControlHeight = false;
            cardLayout.childForceExpandWidth = false; cardLayout.childForceExpandHeight = false;
            cardLayout.padding = new RectOffset(8,8,6,6);
            var cardFit = cardContent.gameObject.AddComponent<ContentSizeFitter>();
            cardFit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = cardsViewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = cardsViewport; scroll.content = cardContent; scroll.horizontal = true; scroll.vertical = false;
            scroll.scrollSensitivity = 34; scroll.movementType = ScrollRect.MovementType.Clamped;
            cardScroll = scroll;

            resultLabel = Text(dock, "", 11, FontStyles.Normal, TextAlignmentOptions.MidlineLeft,
                new Vector2(.02f,.005f), new Vector2(.75f,.075f), new Color(.58f,.67f,.78f));
            resultLabel.gameObject.name = "M2 Result Count";

            var source = Panel("M2 Source Context", canvasRoot, new Color(.025f,.032f,.046f,.92f),
                new Vector2(.02f,.33f), new Vector2(.33f,.55f));
            Text(source, "ИСТОЧНИК ИЗ КАТАЛОГА", 12, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f,.78f), new Vector2(.95f,.96f), new Color(.18f,.92f,1));
            sourceName = Text(source, "Ничего не выбрано", 17, FontStyles.Bold, TextAlignmentOptions.TopLeft,
                new Vector2(.05f,.49f), new Vector2(.95f,.78f), Color.white); sourceName.gameObject.name = "M2 Source Name";
            sourceMeta = Text(source, "", 12, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(.05f,.25f), new Vector2(.95f,.5f), new Color(.72f,.78f,.86f)); sourceMeta.gameObject.name = "M2 Source Meta";
            sourceIssue = Text(source, "", 11, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(.05f,.05f), new Vector2(.95f,.25f), new Color(1,.72f,.30f)); sourceIssue.gameObject.name = "M2 Source Issue";

            mapSelectionLabel = Text(canvasRoot, "", 12, FontStyles.Bold, TextAlignmentOptions.Center,
                new Vector2(.36f,.315f), new Vector2(.69f,.355f), new Color(.9f,.94f,.98f));
            mapSelectionLabel.gameObject.name = "M2 Map Selection";

            searchInput.onValueChanged.AddListener(_ => RefreshCards());
            fav.onClick.AddListener(() => { favouritesOnly = !favouritesOnly; RefreshCards(); });
            add.onClick.AddListener(CreateCategory);
            assignCategory.onClick.AddListener(AssignSelectedToCategory);
            resultLabel.text = "Каталог загрузится при открытии";
            bound = false;
        }

        public static void Bind()
        {
            catalogue = WorkshopCatalogue.instance;
            font ??= Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            if (searchInput == null) searchInput = Find<TMP_InputField>("M2 Search");
            if (categoryInput == null) categoryInput = Find<TMP_InputField>("M2 Category Name");
            if (categoryContent == null) categoryContent = FindRect("M2 Categories Content");
            if (cardContent == null) cardContent = FindRect("M2 Cards Content");
            if (cardViewport == null) cardViewport = FindRect("M2 Cards Viewport");
            if (cardScroll == null) cardScroll = cardViewport.GetComponent<ScrollRect>();
            if (resultLabel == null) resultLabel = Find<TMP_Text>("M2 Result Count");
            if (sourceName == null) sourceName = Find<TMP_Text>("M2 Source Name");
            if (sourceMeta == null) sourceMeta = Find<TMP_Text>("M2 Source Meta");
            if (sourceIssue == null) sourceIssue = Find<TMP_Text>("M2 Source Issue");
            if (mapSelectionLabel == null) mapSelectionLabel = Find<TMP_Text>("M2 Map Selection");
            favouriteFilter = Find<Button>("M2 Favourite Filter");
            assignCategory = Find<Button>("M2 Assign Category");
            cardsLeft = FindOptional<Button>("M2 Cards Left");
            cardsRight = FindOptional<Button>("M2 Cards Right");
            var create = Find<Button>("M2 Create Category");
            searchInput.onValueChanged.RemoveAllListeners(); searchInput.onValueChanged.AddListener(_ => RefreshCards());
            favouriteFilter.onClick.RemoveAllListeners(); favouriteFilter.onClick.AddListener(() => { favouritesOnly = !favouritesOnly; RefreshCards(); });
            create.onClick.RemoveAllListeners(); create.onClick.AddListener(CreateCategory);
            assignCategory.onClick.RemoveAllListeners(); assignCategory.onClick.AddListener(AssignSelectedToCategory);
            if (cardsLeft != null)
            {
                cardsLeft.onClick.RemoveAllListeners();
                cardsLeft.onClick.AddListener(() => ScrollByNormalized(-.15f));
            }
            if (cardsRight != null)
            {
                cardsRight.onClick.RemoveAllListeners();
                cardsRight.onClick.AddListener(() => ScrollByNormalized(.15f));
            }
            BindGameViewWheel();
            RefreshCategories(); RefreshCards(); bound = true;
        }

        public static void Unbind()
        {
            bound = false; PreviewTargets.Clear();
            UnbindGameViewWheel();
            selected = null; mapSelection = null;
        }

        public static void Tick()
        {
            if (!bound) return;
            HandleCatalogueScroll();
            foreach (var pair in PreviewTargets.ToArray())
            {
                if (pair.Key == null) { PreviewTargets.Remove(pair.Key); continue; }
                var entry = pair.Value;
                string path = AssetDatabase.GUIDToAssetPath(entry.guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;
                var preview = AssetPreview.GetAssetPreview(prefab) ?? AssetPreview.GetMiniThumbnail(prefab);
                if (preview != null && pair.Key.texture != preview) pair.Key.texture = preview;
            }
        }

        static void BindGameViewWheel()
        {
            UnbindGameViewWheel();
            var type = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (type == null) return;
            gameViewWindow = Resources.FindObjectsOfTypeAll(type).Cast<EditorWindow>().FirstOrDefault();
            gameViewRoot = gameViewWindow?.rootVisualElement;
            gameViewRoot?.RegisterCallback<WheelEvent>(OnGameViewWheel, TrickleDown.TrickleDown);
            gameViewRoot?.RegisterCallback<KeyDownEvent>(OnGameViewKeyDown, TrickleDown.TrickleDown);
        }

        static void UnbindGameViewWheel()
        {
            if (gameViewRoot != null)
            {
                gameViewRoot.UnregisterCallback<WheelEvent>(OnGameViewWheel, TrickleDown.TrickleDown);
                gameViewRoot.UnregisterCallback<KeyDownEvent>(OnGameViewKeyDown, TrickleDown.TrickleDown);
            }
            gameViewRoot = null;
            gameViewWindow = null;
        }

        static void OnGameViewWheel(WheelEvent evt)
        {
            if (!bound || cardScroll == null || gameViewRoot == null) return;
            float height = gameViewRoot.contentRect.height;
            if (height <= 1) return;
            // UI Toolkit uses top-left Y. The custom catalogue occupies the lower ~30% of Game View.
            if (evt.mousePosition.y < height * .68f) return;
            float amount = Mathf.Abs(evt.delta.x) > Mathf.Abs(evt.delta.y) ? evt.delta.x : evt.delta.y;
            if (Mathf.Abs(amount) < .001f) return;
            ApplyHorizontalScroll(amount);
            evt.StopImmediatePropagation();
        }

        static void OnGameViewKeyDown(KeyDownEvent evt)
        {
            if (!bound) return;
            var selectedObject = EventSystem.current?.currentSelectedGameObject;
            var field = selectedObject != null
                ? selectedObject.GetComponent<TMP_InputField>() ?? selectedObject.GetComponentInParent<TMP_InputField>()
                : null;
            if (field == null || !field.isFocused || !field.interactable || field.readOnly) return;

            string text = field.text ?? string.Empty;
            int caret = Mathf.Clamp(field.caretPosition, 0, text.Length);
            bool changed = false;

            if (evt.keyCode == KeyCode.Backspace)
            {
                if (caret > 0)
                {
                    text = text.Remove(caret - 1, 1);
                    caret--;
                    changed = true;
                }
            }
            else if (evt.keyCode == KeyCode.Delete)
            {
                if (caret < text.Length)
                {
                    text = text.Remove(caret, 1);
                    changed = true;
                }
            }
            else if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
            {
                field.DeactivateInputField();
                evt.StopImmediatePropagation();
                return;
            }
            else if (!char.IsControl(evt.character))
            {
                text = text.Insert(caret, evt.character.ToString());
                caret++;
                changed = true;
            }

            if (!changed) return;
            field.SetTextWithoutNotify(text);
            field.caretPosition = caret;
            field.stringPosition = caret;
            field.onValueChanged.Invoke(text);
            evt.StopImmediatePropagation();
        }

        static void ScrollByNormalized(float delta)
        {
            if (cardScroll == null) return;
            cardScroll.horizontalNormalizedPosition = Mathf.Clamp01(
                cardScroll.horizontalNormalizedPosition + delta);
        }

        static void ApplyHorizontalScroll(float amount)
        {
            DebugScrollEventCount++;
            DebugLastScrollDelta = new Vector2(0, amount);
            float step = Mathf.Clamp(Mathf.Abs(amount) * .045f, .04f, .22f);
            cardScroll.horizontalNormalizedPosition = Mathf.Clamp01(
                cardScroll.horizontalNormalizedPosition + (amount > 0 ? step : -step));
        }

        static void HandleCatalogueScroll()
        {
            if (cardScroll == null || cardViewport == null) return;
            Vector2 mouse = UnityEngine.Input.mousePosition;
            if (!RectTransformUtility.RectangleContainsScreenPoint(cardViewport, mouse)) return;
            Vector2 delta = UnityEngine.Input.mouseScrollDelta;
            float amount = Mathf.Abs(delta.x) > Mathf.Abs(delta.y) ? delta.x : delta.y;
            if (Mathf.Abs(amount) < .001f) return;
            DebugScrollEventCount++;
            DebugLastScrollDelta = delta;
            float step = Mathf.Clamp(Mathf.Abs(amount) * .045f, .04f, .22f);
            cardScroll.horizontalNormalizedPosition = Mathf.Clamp01(
                cardScroll.horizontalNormalizedPosition + (amount < 0 ? step : -step));
        }

        public static GameObject FindMapTarget(Vector2 screen, Camera camera)
        {
            if (camera == null) return null;
            foreach (var hit in Physics.RaycastAll(camera.ScreenPointToRay(screen), 1000, ~0, QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance))
            {
                var root = WorkshopObjects.Root(hit.collider.gameObject);
                if (root == null) continue;
                if (root.GetComponent<RuntimeCollectibleBody>() != null || root.GetComponent<WorkshopObjectAuthoring>() != null) return root;
            }
            return null;
        }

        public static void SetMapSelection(GameObject go)
        {
            mapSelection = go;
            if (mapSelectionLabel == null) return;
            mapSelectionLabel.text = go == null ? "" : "НА КАРТЕ:  " + Friendly(WorkshopCatalogue.DisplayName(go.name), null);
        }

        static void RefreshCategories()
        {
            if (categoryContent == null || catalogue == null) return;
            foreach (Transform child in categoryContent) UnityEngine.Object.Destroy(child.gameObject);
            MakeCategory("Все", "");
            foreach (var cat in catalogue.categories) MakeCategory(cat, cat);
        }

        static void MakeCategory(string label, string value)
        {
            var button = Button(categoryContent, label.ToUpperInvariant(), Vector2.zero, Vector2.one,
                value == category ? new Color(.05f,.63f,.72f,1) : new Color(.13f,.16f,.22f,1));
            float width = Mathf.Clamp(label.Length * 9 + 28, 78, 150);
            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0, .5f);
            rect.sizeDelta = new Vector2(width, 34);
            var le = button.gameObject.AddComponent<LayoutElement>(); le.preferredWidth = width; le.preferredHeight = 34;
            button.onClick.AddListener(() => { category = value; RefreshCategories(); RefreshCards(); });
        }

        static IEnumerable<WorkshopCatalogueEntry> Filtered()
        {
            string q = searchInput != null ? searchInput.text?.Trim() : "";
            return catalogue.entries.Where(e => (string.IsNullOrEmpty(category) || e.category == category) && (!favouritesOnly || e.favourite) &&
                (string.IsNullOrEmpty(q) || Friendly(e.label,e).IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0 ||
                 (e.label??"").IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0 ||
                 (e.category??"").IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0 ||
                 (e.kind??"").IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0 ||
                 SearchKeywords(e).IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0));
        }

        static void RefreshCards()
        {
            if (cardContent == null || catalogue == null) return;
            PreviewTargets.Clear();
            foreach (Transform child in cardContent) UnityEngine.Object.Destroy(child.gameObject);
            var all = Filtered().OrderByDescending(e=>e.prepared).ThenBy(e=>Friendly(e.label,e),StringComparer.CurrentCultureIgnoreCase).ToArray();
            VisibleCount = all.Length;
            foreach (var entry in all.Take(MaxCards)) CreateCard(entry);
            resultLabel.text = all.Length == 0
                ? category == "Дороги"
                    ? "Готовых дорожных prefab-модулей пока нет · рисование дорог — этап M4"
                    : string.IsNullOrEmpty(searchInput?.text) ? "В этой категории пока нет объектов" : "По запросу ничего не найдено"
                : $"{all.Length} объектов" + (all.Length > MaxCards ? $" · показаны первые {MaxCards}, уточните поиск" : "");
            var txt = favouriteFilter.GetComponentInChildren<TMP_Text>();
            if (txt != null) txt.text = favouritesOnly ? "ИЗБР. ВКЛ" : "ИЗБР.";
            assignCategory.interactable = selected != null && !string.IsNullOrEmpty(category);
        }

        static void CreateCard(WorkshopCatalogueEntry entry)
        {
            var go = new GameObject("M2 Card "+entry.guid, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            var rect = (RectTransform)go.transform; rect.SetParent(cardContent,false); rect.sizeDelta = new Vector2(158,150);
            var le=go.GetComponent<LayoutElement>();le.preferredWidth=158;le.preferredHeight=150;
            var bg=go.GetComponent<Image>(); bg.color = selected==entry ? new Color(.06f,.58f,.68f,.96f) : new Color(.10f,.12f,.16f,.96f);
            var button=go.GetComponent<Button>(); button.onClick.AddListener(()=>SelectEntry(entry));

            var imageGo=new GameObject("Preview",typeof(RectTransform),typeof(RawImage));
            var ir=(RectTransform)imageGo.transform;ir.SetParent(rect,false);ir.anchorMin=new Vector2(.04f,.28f);ir.anchorMax=new Vector2(.96f,.96f);ir.offsetMin=ir.offsetMax=Vector2.zero;
            var raw=imageGo.GetComponent<RawImage>();raw.color=Color.white;raw.raycastTarget=false;PreviewTargets[raw]=entry;

            var cardLabel = Text(rect, Friendly(entry.label,entry), 12, FontStyles.Bold, TextAlignmentOptions.Center,
                new Vector2(.04f,.04f), new Vector2(.84f,.29f), Color.white);
            cardLabel.enableAutoSizing = true;
            cardLabel.fontSizeMin = 8;
            cardLabel.fontSizeMax = 12;
            cardLabel.overflowMode = TextOverflowModes.Ellipsis;
            cardLabel.textWrappingMode = TextWrappingModes.Normal;
            var star=Button(rect, entry.favourite?"ДА":"+", new Vector2(.84f,.03f), new Vector2(.98f,.22f), new Color(0,0,0,.35f));
            star.gameObject.name="M2 Favourite "+entry.guid;
            star.onClick.RemoveAllListeners(); star.onClick.AddListener(()=>{catalogue.ToggleFavourite(entry);RefreshCards();});

            if (!string.IsNullOrEmpty(entry.issue))
            {
                var issue=Text(rect, entry.issue.StartsWith("MISSING",StringComparison.OrdinalIgnoreCase)?"MISSING":"!", 11, FontStyles.Bold,
                    TextAlignmentOptions.Center,new Vector2(.04f,.78f),new Vector2(.42f,.94f),new Color(1,.74f,.25f));
                issue.gameObject.AddComponent<Outline>().effectColor=new Color(0,0,0,.7f);
                raw.color = new Color(1,1,1,.68f);
            }
        }

        static void SelectEntry(WorkshopCatalogueEntry entry)
        {
            selected = entry;
            sourceName.text = Friendly(entry.label,entry);
            string path=AssetDatabase.GUIDToAssetPath(entry.guid);
            sourceMeta.text = (entry.category??"Без категории")+"   ·   "+(entry.prepared?"ГОТОВ":"ТРЕБУЕТ ПОДГОТОВКИ")+"\n"+ShortPath(path);
            sourceIssue.text = string.IsNullOrEmpty(entry.issue) ? "Готово к выбору источника" : entry.issue;
            RefreshCards();
        }

        static void CreateCategory()
        {
            string name=categoryInput.text?.Trim();
            if (string.IsNullOrEmpty(name)) return;
            catalogue.AddCategory(name); category=name; categoryInput.text="";
            RefreshCategories(); RefreshCards();
        }

        static void AssignSelectedToCategory()
        {
            if (selected==null || string.IsNullOrEmpty(category)) return;
            catalogue.SetCategory(selected.guid,category);
            selected.category=category; RefreshCategories(); RefreshCards(); SelectEntry(selected);
        }

        static string Friendly(string raw, WorkshopCatalogueEntry entry)
        {
            raw = WorkshopCatalogue.DisplayName(raw);
            raw = Regex.Replace(raw, "([a-z0-9])([A-Z])", "$1 $2");
            raw = Regex.Replace(raw, @"\bTier\s*\d+\b", "", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"\b(Landmark|Curated|Ref|Q)\b", "", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"\bFirst Age\b", "I эпоха", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"\bSecond Age\b", "II эпоха", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"\bLevel\s*(\d+)\b", "ур. $1", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"\bHouse Small\b", "Малый дом", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"\bHouse Large\b", "Большой дом", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"\bHouses\b", "Дома", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"\bWatch Tower\b", "Сторожевая башня", RegexOptions.IgnoreCase);
            raw = Regex.Replace(raw, @"\s+", " ").Trim();
            string semanticKind = entry?.kind ?? entry?.category ?? "";
            string prefix=semanticKind switch {
                "Здания"=>"Здание", "Транспорт"=>"Транспорт", "Люди"=>"Человек", "Животные"=>"Животное",
                "Дороги"=>"Дорога", "Участки"=>"Участок", _=>null };
            bool alreadySemantic = semanticKind=="Здания" &&
                (raw.IndexOf("дом",StringComparison.CurrentCultureIgnoreCase)>=0 ||
                 raw.IndexOf("башн",StringComparison.CurrentCultureIgnoreCase)>=0 ||
                 raw.IndexOf("здани",StringComparison.CurrentCultureIgnoreCase)>=0);
            return string.IsNullOrEmpty(prefix)||alreadySemantic||raw.StartsWith(prefix,StringComparison.CurrentCultureIgnoreCase)?raw:prefix+" · "+raw;
        }

        static string SearchKeywords(WorkshopCatalogueEntry entry)
        {
            return (entry?.kind ?? entry?.category ?? "") switch {
                "Здания" => "здание дом домик house building tower",
                "Транспорт" => "транспорт машина автомобиль car vehicle truck",
                "Люди" => "люди человек персонаж human person",
                "Животные" => "животные животное animal horse",
                "Дороги" => "дорога улица road street",
                "Участки" => "участок квартал block lot",
                _ => ""
            };
        }

        static string ShortPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "Источник отсутствует";
            const string root="Assets/PolarityBrawl/";
            return path.StartsWith(root,StringComparison.Ordinal)?path.Substring(root.Length):path;
        }

        static RectTransform Panel(string name, RectTransform parent, Color color, Vector2 min, Vector2 max)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Image));var r=(RectTransform)go.transform;r.SetParent(parent,false);
            r.anchorMin=min;r.anchorMax=max;r.offsetMin=r.offsetMax=Vector2.zero;var img=go.GetComponent<Image>();img.color=color;img.raycastTarget=false;return r;
        }

        static RectTransform ChildRect(string name,RectTransform parent)
        {
            var go=new GameObject(name,typeof(RectTransform));var r=(RectTransform)go.transform;r.SetParent(parent,false);return r;
        }

        static TextMeshProUGUI Text(RectTransform parent,string value,float size,FontStyles style,TextAlignmentOptions alignment,Vector2 min,Vector2 max,Color color)
        {
            var go=new GameObject("Text "+value,typeof(RectTransform),typeof(TextMeshProUGUI));var r=(RectTransform)go.transform;r.SetParent(parent,false);
            r.anchorMin=min;r.anchorMax=max;r.offsetMin=new Vector2(4,2);r.offsetMax=new Vector2(-4,-2);
            var t=go.GetComponent<TextMeshProUGUI>();t.font=font;t.text=value;t.fontSize=size;t.fontStyle=style;t.alignment=alignment;t.color=color;t.raycastTarget=false;t.textWrappingMode=TMPro.TextWrappingModes.Normal;return t;
        }

        static Button Button(RectTransform parent,string label,Vector2 min,Vector2 max,Color color)
        {
            var go=new GameObject("Button "+label,typeof(RectTransform),typeof(Image),typeof(Button));var r=(RectTransform)go.transform;r.SetParent(parent,false);
            r.anchorMin=min;r.anchorMax=max;r.offsetMin=r.offsetMax=Vector2.zero;var img=go.GetComponent<Image>();img.color=color;
            var b=go.GetComponent<Button>();var cs=b.colors;cs.highlightedColor=Color.Lerp(color,Color.white,.14f);cs.pressedColor=Color.Lerp(color,Color.black,.18f);b.colors=cs;
            Text(r,label,11,FontStyles.Bold,TextAlignmentOptions.Center,Vector2.zero,Vector2.one,Color.white).textWrappingMode=TMPro.TextWrappingModes.NoWrap;return b;
        }

        static TMP_InputField Input(RectTransform parent,string name,string placeholder,Vector2 min,Vector2 max)
        {
            var root=new GameObject(name,typeof(RectTransform),typeof(Image),typeof(TMP_InputField));var r=(RectTransform)root.transform;r.SetParent(parent,false);
            r.anchorMin=min;r.anchorMax=max;r.offsetMin=r.offsetMax=Vector2.zero;root.GetComponent<Image>().color=new Color(.08f,.10f,.14f,1);
            var area=ChildRect("Text Area",r);area.anchorMin=Vector2.zero;area.anchorMax=Vector2.one;area.offsetMin=new Vector2(10,3);area.offsetMax=new Vector2(-10,-3);
            area.gameObject.AddComponent<RectMask2D>();
            var text=Text(area,"",13,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,Vector2.zero,Vector2.one,Color.white);text.gameObject.name="Text";
            var ph=Text(area,placeholder,12,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,Vector2.zero,Vector2.one,new Color(.55f,.62f,.72f));ph.gameObject.name="Placeholder";
            var input=root.GetComponent<TMP_InputField>();input.textViewport=area;input.textComponent=text;input.placeholder=ph;input.lineType=TMP_InputField.LineType.SingleLine;
            return input;
        }

        static T Find<T>(string name) where T:Component => Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(x=>x!=null&&x.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()&&x.name==name)
            ?? throw new InvalidOperationException(name+" is missing.");
        static T FindOptional<T>(string name) where T:Component => Resources.FindObjectsOfTypeAll<T>()
            .FirstOrDefault(x=>x!=null&&x.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()&&x.name==name);
        static RectTransform FindRect(string name)=>Resources.FindObjectsOfTypeAll<RectTransform>().FirstOrDefault(x=>x!=null&&x.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()&&x.name==name)
            ?? throw new InvalidOperationException(name+" is missing.");
    }
}
