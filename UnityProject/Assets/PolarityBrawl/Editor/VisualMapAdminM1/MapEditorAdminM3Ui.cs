using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static partial class MapEditorAdminM3Controller
    {
        static TMP_FontAsset m3Font;
        static readonly Dictionary<MapAdminM3Tool, Button> ToolButtons = new();

        public static void BuildUi(RectTransform canvasRoot, TMP_FontAsset approvedFont)
        {
            if (canvasRoot == null || approvedFont == null) return;
            m3Font = approvedFont;
            if (FindOptional<RectTransform>("M3 Toolbar") != null) return;

            var toolbar = Panel("M3 Toolbar", canvasRoot, new Color(.025f, .032f, .046f, .94f),
                new Vector2(.015f, .835f), new Vector2(.665f, .915f));
            string[] labels = { "ВЫБОР", "СТАВИТЬ", "ДВИГАТЬ", "ВРАЩАТЬ", "РАЗМЕР", "КОПИЯ", "УДАЛИТЬ", "СЕТКА", "ДОП." };
            string[] names = { "M3 Select", "M3 Place", "M3 Move", "M3 Rotate", "M3 Scale", "M3 Duplicate", "M3 Delete", "M3 Grid", "M3 Advanced" };
            float gap = .006f, width = (1f - gap * (labels.Length + 1)) / labels.Length;
            for (int i = 0; i < labels.Length; i++)
            {
                float x0 = gap + i * (width + gap);
                var button = Button(toolbar, labels[i], new Vector2(x0, .14f), new Vector2(x0 + width, .86f), new Color(.13f, .16f, .22f, 1));
                button.gameObject.name = names[i];
            }

            var inspector = Panel("M3 Inspector", canvasRoot, new Color(.025f, .032f, .046f, .93f),
                new Vector2(.675f, .605f), new Vector2(.985f, .91f));
            Text(inspector, "M3 · ПРЕДМЕТЫ И ГРУППЫ", 12, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                new Vector2(.04f, .88f), new Vector2(.96f, .98f), new Color(.18f, .92f, 1));
            selectionText = Text(inspector, "Нет выделения", 14, FontStyles.Bold, TextAlignmentOptions.TopLeft,
                new Vector2(.04f, .74f), new Vector2(.96f, .88f), Color.white);
            selectionText.gameObject.name = "M3 Selection Text";
            balanceText = Text(inspector, "", 11, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(.04f, .64f), new Vector2(.96f, .75f), new Color(.68f, .76f, .86f));
            balanceText.gameObject.name = "M3 Balance Text";
            statusText = Text(inspector, "Готово", 11, FontStyles.Normal, TextAlignmentOptions.TopLeft,
                new Vector2(.04f, .50f), new Vector2(.96f, .64f), new Color(.82f, .88f, .95f));
            statusText.gameObject.name = "M3 Status";

            Text(inspector, "X", 10, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(.04f,.38f),new Vector2(.09f,.48f),Color.white);
            posX = Input(inspector, "M3 Pos X", "X", new Vector2(.09f,.38f),new Vector2(.31f,.49f));
            Text(inspector, "Z", 10, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(.33f,.38f),new Vector2(.38f,.48f),Color.white);
            posZ = Input(inspector, "M3 Pos Z", "Z", new Vector2(.38f,.38f),new Vector2(.60f,.49f));
            Text(inspector, "Y°", 10, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(.62f,.38f),new Vector2(.70f,.48f),Color.white);
            rotY = Input(inspector, "M3 Rot Y", "0", new Vector2(.70f,.38f),new Vector2(.96f,.49f));

            Text(inspector, "×", 11, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(.04f,.24f),new Vector2(.09f,.35f),Color.white);
            scaleUniform = Input(inspector, "M3 Scale Uniform", "1.00", new Vector2(.09f,.24f),new Vector2(.31f,.35f));
            var numericApply = Button(inspector, "ПРИМЕНИТЬ", new Vector2(.33f,.24f),new Vector2(.60f,.35f), new Color(.08f,.42f,.48f,1));
            numericApply.gameObject.name = "M3 Apply Position";
            retryButton = Button(inspector, "ОБНОВИТЬ SAVE", new Vector2(.62f,.24f),new Vector2(.96f,.35f), new Color(.58f,.31f,.08f,1));
            retryButton.gameObject.name = "M3 Retry";
            retryButton.gameObject.SetActive(false);

            advancedPanel = Panel("M3 Advanced Panel", inspector, new Color(.055f,.067f,.087f,.85f),
                new Vector2(.04f,.04f),new Vector2(.96f,.21f)).gameObject;
            var adv = advancedPanel.GetComponent<RectTransform>();
            Text(adv, "Sx", 9, FontStyles.Bold, TextAlignmentOptions.Center,new Vector2(0,.10f),new Vector2(.08f,.90f),Color.white);
            scaleX = Input(adv, "M3 Scale X", "1",new Vector2(.08f,.10f),new Vector2(.27f,.90f));
            Text(adv, "Sy", 9, FontStyles.Bold, TextAlignmentOptions.Center,new Vector2(.28f,.10f),new Vector2(.36f,.90f),Color.white);
            scaleY = Input(adv, "M3 Scale Y", "1",new Vector2(.36f,.10f),new Vector2(.55f,.90f));
            Text(adv, "Sz", 9, FontStyles.Bold, TextAlignmentOptions.Center,new Vector2(.56f,.10f),new Vector2(.64f,.90f),Color.white);
            scaleZ = Input(adv, "M3 Scale Z", "1",new Vector2(.64f,.10f),new Vector2(.83f,.90f));
            var axisApply = Button(adv, "OK",new Vector2(.84f,.10f),new Vector2(.99f,.90f),new Color(.08f,.42f,.48f,1));
            axisApply.gameObject.name = "M3 Apply Axis Scale";

            var placement = Panel("M3 Placement Panel", canvasRoot, new Color(.025f,.032f,.046f,.91f),
                new Vector2(.34f,.315f),new Vector2(.665f,.375f));
            overlapText = Text(placement, "", 11, FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                new Vector2(.02f,.10f),new Vector2(.48f,.90f),new Color(.88f,.93f,.98f));
            overlapText.gameObject.name = "M3 Overlap Text";
            overrideButton = Button(placement, "РАЗРЕШИТЬ НАЛОЖЕНИЕ",new Vector2(.49f,.12f),new Vector2(.78f,.88f),new Color(.65f,.34f,.08f,1));
            overrideButton.gameObject.name = "M3 Override";
            cancelButton = Button(placement, "ОТМЕНА",new Vector2(.79f,.12f),new Vector2(.98f,.88f),new Color(.22f,.24f,.29f,1));
            cancelButton.gameObject.name = "M3 Cancel Preview";
            placement.gameObject.SetActive(false);
        }

        static void EnsureRuntimeUi()
        {
            if (GameObject.Find("M3 Toolbar") != null) return;
            var canvas = GameObject.Find("Visual Admin Canvas")?.GetComponent<Canvas>()
                ?? throw new InvalidOperationException("Visual Admin Canvas is missing for M3.");
            var font = Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable")
                ?? throw new InvalidOperationException("Approved UI font is missing.");
            BuildUi((RectTransform)canvas.transform, font);
        }

        static void BindUi()
        {
            m3Font ??= Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            ToolButtons.Clear();
            ToolButtons[MapAdminM3Tool.Select] = Find<Button>("M3 Select");
            ToolButtons[MapAdminM3Tool.Place] = Find<Button>("M3 Place");
            ToolButtons[MapAdminM3Tool.Move] = Find<Button>("M3 Move");
            ToolButtons[MapAdminM3Tool.Rotate] = Find<Button>("M3 Rotate");
            ToolButtons[MapAdminM3Tool.Scale] = Find<Button>("M3 Scale");

            ToolButtons[MapAdminM3Tool.Select].onClick.RemoveAllListeners();
            ToolButtons[MapAdminM3Tool.Select].onClick.AddListener(() => SetTool(MapAdminM3Tool.Select));
            ToolButtons[MapAdminM3Tool.Place].onClick.RemoveAllListeners();
            ToolButtons[MapAdminM3Tool.Place].onClick.AddListener(StartPlacement);
            ToolButtons[MapAdminM3Tool.Move].onClick.RemoveAllListeners();
            ToolButtons[MapAdminM3Tool.Move].onClick.AddListener(() => SetTool(MapAdminM3Tool.Move));
            ToolButtons[MapAdminM3Tool.Rotate].onClick.RemoveAllListeners();
            ToolButtons[MapAdminM3Tool.Rotate].onClick.AddListener(() => SetTool(MapAdminM3Tool.Rotate));
            ToolButtons[MapAdminM3Tool.Scale].onClick.RemoveAllListeners();
            ToolButtons[MapAdminM3Tool.Scale].onClick.AddListener(() => SetTool(MapAdminM3Tool.Scale));

            BindButton("M3 Duplicate", DuplicateSelection);
            BindButton("M3 Delete", DeleteSelection);
            gridButton = BindButton("M3 Grid", ToggleGrid);
            advancedButton = BindButton("M3 Advanced", ToggleAdvanced);
            overrideButton = BindButton("M3 Override", AllowOverlap);
            cancelButton = BindButton("M3 Cancel Preview", CancelPreview);
            retryButton = BindButton("M3 Retry", RetryConflict);
            BindButton("M3 Apply Position", ApplyPositionNumeric);
            BindButton("M3 Apply Axis Scale", ApplyAxisScaleNumeric);

            statusText = Find<TMP_Text>("M3 Status");
            selectionText = Find<TMP_Text>("M3 Selection Text");
            balanceText = Find<TMP_Text>("M3 Balance Text");
            overlapText = Find<TMP_Text>("M3 Overlap Text");
            posX = Find<TMP_InputField>("M3 Pos X");
            posZ = Find<TMP_InputField>("M3 Pos Z");
            rotY = Find<TMP_InputField>("M3 Rot Y");
            scaleUniform = Find<TMP_InputField>("M3 Scale Uniform");
            scaleX = Find<TMP_InputField>("M3 Scale X");
            scaleY = Find<TMP_InputField>("M3 Scale Y");
            scaleZ = Find<TMP_InputField>("M3 Scale Z");
            advancedPanel = GameObject.Find("M3 Advanced Panel");

            posX.onEndEdit.RemoveAllListeners();
            posZ.onEndEdit.RemoveAllListeners();
            rotY.onEndEdit.RemoveAllListeners();
            scaleUniform.onEndEdit.RemoveAllListeners();
            posX.onEndEdit.AddListener(_ => ApplyPositionNumeric());
            posZ.onEndEdit.AddListener(_ => ApplyPositionNumeric());
            rotY.onEndEdit.AddListener(_ => ApplyRotationNumeric());
            scaleUniform.onEndEdit.AddListener(_ => ApplyUniformScaleNumeric());

            topUndo = Find<Button>("M1 Undo");
            topRedo = Find<Button>("M1 Redo");
            topSave = Find<Button>("M1 Save");
            topUndo.onClick.RemoveAllListeners(); topUndo.onClick.AddListener(UndoAction);
            topRedo.onClick.RemoveAllListeners(); topRedo.onClick.AddListener(RedoAction);
            topSave.onClick.RemoveAllListeners(); topSave.onClick.AddListener(RequestSave);

            var oldSelected = GameObject.Find("Selected Card");
            if (oldSelected != null) oldSelected.SetActive(false);
            var oldHint = GameObject.Find("Hint");
            if (oldHint != null) oldHint.SetActive(false);
        }

        static Button BindButton(string name, Action action)
        {
            var button = Find<Button>(name);
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => action());
            return button;
        }

        static void RefreshUiState()
        {
            if (!bound || plan == null) return;
            foreach (var pair in ToolButtons)
            {
                var image = pair.Value.GetComponent<Image>();
                if (image != null) image.color = pair.Key == tool
                    ? new Color(.05f,.63f,.72f,1)
                    : new Color(.13f,.16f,.22f,1);
            }

            if (gridButton != null)
            {
                var text = gridButton.GetComponentInChildren<TMP_Text>();
                if (text != null) text.text = plan.grid ? "СЕТКА" : "СВОБ.";
            }
            if (advancedButton != null)
            {
                var text = advancedButton.GetComponentInChildren<TMP_Text>();
                if (text != null) text.text = plan.advanced ? "ДОП. ✓" : "ДОП.";
            }
            if (advancedPanel != null) advancedPanel.SetActive(plan.advanced);

            var placement = GameObject.Find("M3 Placement Panel");
            if (placement != null) placement.SetActive(preview != null);
            if (overrideButton != null) overrideButton.gameObject.SetActive(preview != null && previewOverlap && !overlapOverride);
            if (cancelButton != null) cancelButton.gameObject.SetActive(preview != null);
            if (overlapText != null && preview != null)
                overlapText.text = previewOverlap
                    ? overlapOverride ? "НАЛОЖЕНИЕ РАЗРЕШЕНО" : "ПЕРЕСЕЧЕНИЕ — НУЖНО ПОДТВЕРЖДЕНИЕ"
                    : plan.grid ? $"СЕТКА {plan.gridSize:0.##} м · МОЖНО СТАВИТЬ" : "СВОБОДНО · МОЖНО СТАВИТЬ";

            if (!MapEditorAdminM5Controller.Active)
            {
                if (topUndo != null) topUndo.interactable = historyCursor > 0;
                if (topRedo != null) topRedo.interactable = historyCursor < History.Count;
                if (topSave != null) topSave.interactable = plan.dirty && preview == null;
            }

            var result = MapEditorAdminM3State.LoadResult();
            if (retryButton != null) retryButton.gameObject.SetActive(result != null && result.status == "CONFLICT");
            RefreshNumericFields();
        }

        static void RefreshNumericFields()
        {
            if (plan == null || plan.selectedIds.Count == 0)
            {
                if (selectionText != null) selectionText.text = "Нет выделения";
                if (balanceText != null) balanceText.text = "";
                return;
            }

            var roots = plan.selectedIds.Select(FindLive).Where(x => x != null && x.activeSelf).ToArray();
            if (roots.Length == 0) return;
            var pivot = Pivot();
            if (selectionText != null)
                selectionText.text = roots.Length == 1
                    ? "ВЫБРАНО · " + WorkshopCatalogue.DisplayName(roots[0].name.Replace("[M3 Draft] ",""))
                    : $"ГРУППА · {roots.Length} объекта";

            SetField(posX, pivot.x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            SetField(posZ, pivot.z.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            SetField(rotY, roots[0].transform.rotation.eulerAngles.y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            if (scaleUniform != null && !scaleUniform.isFocused) scaleUniform.SetTextWithoutNotify("1.00");

            if (roots.Length == 1)
            {
                var s = roots[0].transform.localScale;
                SetField(scaleX, s.x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                SetField(scaleY, s.y.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                SetField(scaleZ, s.z.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            }
            if (balanceText != null)
            {
                var body = roots[0].GetComponentInChildren<RuntimeCollectibleBody>(true);
                var profile = body != null ? body.GetComponent<WorkshopObjectAuthoring>() : null;
                balanceText.text = profile != null
                    ? $"Масса {profile.mass:0.###} · награда {profile.valueHalfUnits / 2f:0.##}"
                    : "Группа/декор без отдельного баланса";
            }
        }

        static void SetField(TMP_InputField field, string value)
        {
            if (field != null && !field.isFocused) field.SetTextWithoutNotify(value);
        }

        internal static void SetStatus(string value)
        {
            if (statusText != null) statusText.text = value;
        }

        static RectTransform Panel(string name, RectTransform parent, Color color, Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>(); image.color = color; image.raycastTarget = false;
            return rect;
        }

        static TextMeshProUGUI Text(RectTransform parent, string value, float size, FontStyles style,
            TextAlignmentOptions alignment, Vector2 min, Vector2 max, Color color)
        {
            var go = new GameObject("Text " + value, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = new Vector2(4,2); rect.offsetMax = new Vector2(-4,-2);
            var text = go.GetComponent<TextMeshProUGUI>();
            text.font = m3Font; text.text = value; text.fontSize = size; text.fontStyle = style; text.alignment = alignment;
            text.color = color; text.raycastTarget = false; text.textWrappingMode = TextWrappingModes.Normal;
            return text;
        }

        static Button Button(RectTransform parent, string label, Vector2 min, Vector2 max, Color color)
        {
            var go = new GameObject("Button " + label, typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>(); image.color = color;
            var button = go.GetComponent<Button>();
            var colors = button.colors;
            colors.highlightedColor = Color.Lerp(color, Color.white, .14f);
            colors.pressedColor = Color.Lerp(color, Color.black, .18f);
            button.colors = colors;
            var text = Text(rect, label, 10, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Color.white);
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.enableAutoSizing = true; text.fontSizeMin = 7; text.fontSizeMax = 10;
            return button;
        }

        static TMP_InputField Input(RectTransform parent, string name, string placeholder, Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = rect.offsetMax = Vector2.zero;
            go.GetComponent<Image>().color = new Color(.08f,.10f,.14f,1);
            var area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            var areaRect = (RectTransform)area.transform; areaRect.SetParent(rect,false);
            areaRect.anchorMin = Vector2.zero; areaRect.anchorMax = Vector2.one;
            areaRect.offsetMin = new Vector2(7,2); areaRect.offsetMax = new Vector2(-7,-2);
            var text = Text(areaRect, "", 11, FontStyles.Normal, TextAlignmentOptions.MidlineLeft, Vector2.zero, Vector2.one, Color.white);
            text.gameObject.name = "Text";
            var ph = Text(areaRect, placeholder, 10, FontStyles.Normal, TextAlignmentOptions.MidlineLeft, Vector2.zero, Vector2.one, new Color(.5f,.58f,.68f));
            ph.gameObject.name = "Placeholder";
            var input = go.GetComponent<TMP_InputField>();
            input.textViewport = areaRect; input.textComponent = text; input.placeholder = ph;
            input.lineType = TMP_InputField.LineType.SingleLine;
            return input;
        }

        static T Find<T>(string name) where T : Component =>
            Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(x => x != null &&
                x.gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene() && x.name == name)
            ?? throw new InvalidOperationException(name + " is missing.");

        static T FindOptional<T>(string name) where T : Component =>
            Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(x => x != null &&
                x.gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene() && x.name == name);
    }
}
