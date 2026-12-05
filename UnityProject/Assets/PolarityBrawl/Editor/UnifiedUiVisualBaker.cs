using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PolarityBrawl.Editor
{
    /// <summary>Authors the owner-approved Warm Paper UI into the saved HUD prefab and RC scene.</summary>
    public static class UnifiedUiVisualBaker
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string WarmRoot = "Assets/PolarityBrawl/Art/Project/UI/WarmPaper/";
        private const string ComponentRoot = WarmRoot + "Components/";
        private const string IconRoot = WarmRoot + "Icons/";
        private const string BreeFontPath =
            "Assets/PolarityBrawl/Art/ThirdParty/GoogleFonts/BreeSerif/BreeSerif-Regular.ttf";
        private const string AtkinsonRegularPath =
            "Assets/PolarityBrawl/Art/Project/Fonts/AtkinsonHyperlegible-Regular.otf";
        private const string AtkinsonBoldPath =
            "Assets/PolarityBrawl/Art/Project/Fonts/AtkinsonHyperlegible-Bold.otf";

        private static readonly Color Parchment = Hex("#F4EFE6");
        private static readonly Color Oat = Hex("#E7DDCE");
        private static readonly Color Sand = Hex("#D7C5AF");
        private static readonly Color Cocoa = Hex("#44352C");
        private static readonly Color Terracotta = Hex("#C66B4E");
        private static readonly Color TerracottaInk = Hex("#A4432F");
        private static readonly Color Apricot = Hex("#E9A06F");
        private static readonly Color Sage = Hex("#7F936C");
        private static readonly Color SageInk = Hex("#536444");
        private static readonly Color StrongInk = Hex("#211713");
        private static readonly Color Butter = Hex("#E7BD62");
        private static readonly Color ShadowColor = Hex("#6E4A32");

        private sealed class Assets
        {
            internal Sprite rounded;
            internal Sprite outline;
            internal Sprite highlight;
            internal Sprite circle;
            internal Sprite circleOutline;
            internal Sprite track;
            internal Sprite iconBack;
            internal Sprite iconBolt;
            internal Sprite iconGhost;
            internal Sprite iconPause;
            internal Sprite iconPlay;
            internal Sprite iconPlayer;
            internal Font bree;
            internal Font atkinsonRegular;
            internal Font atkinsonBold;
        }

        [MenuItem("Polarity Brawl/UI/Bake Unified UI Visuals")]
        public static void Bake()
        {
            ResponsiveUiBaker.Bake();
            var assets = LoadAssets();
            BakeHudPrefab(assets);
            BakeGhostBattleScene(assets);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("PB WARM PAPER UI VISUAL BAKE PASS");
        }

        private static Assets LoadAssets()
        {
            var assets = new Assets
            {
                rounded = LoadSprite(ComponentRoot + "PB_UI_WarmRounded64.png"),
                outline = LoadSprite(ComponentRoot + "PB_UI_WarmOutline64.png"),
                highlight = LoadSprite(ComponentRoot + "PB_UI_WarmHighlight64.png"),
                circle = LoadSprite(ComponentRoot + "PB_UI_WarmCircle64.png"),
                circleOutline = LoadSprite(ComponentRoot + "PB_UI_WarmCircleOutline64.png"),
                track = LoadSprite(ComponentRoot + "PB_UI_WarmTrack64x16.png"),
                iconBack = LoadSprite(IconRoot + "PB_UI_IconBack64.png"),
                iconBolt = LoadSprite(IconRoot + "PB_UI_IconBolt64.png"),
                iconGhost = LoadSprite(IconRoot + "PB_UI_IconGhost64.png"),
                iconPause = LoadSprite(IconRoot + "PB_UI_IconPause64.png"),
                iconPlay = LoadSprite(IconRoot + "PB_UI_IconPlay64.png"),
                iconPlayer = LoadSprite(IconRoot + "PB_UI_IconPlayer64.png"),
                bree = AssetDatabase.LoadAssetAtPath<Font>(BreeFontPath),
                atkinsonRegular = AssetDatabase.LoadAssetAtPath<Font>(AtkinsonRegularPath),
                atkinsonBold = AssetDatabase.LoadAssetAtPath<Font>(AtkinsonBoldPath)
            };
            Require(assets.rounded != null && assets.outline != null && assets.highlight != null &&
                    assets.circle != null && assets.circleOutline != null &&
                    assets.track != null && assets.iconBack != null && assets.iconBolt != null &&
                    assets.iconGhost != null &&
                    assets.iconPause != null && assets.iconPlay != null && assets.iconPlayer != null &&
                    assets.bree != null && assets.atkinsonRegular != null && assets.atkinsonBold != null,
                "Warm Paper UI assets are incomplete.");
            return assets;
        }

        private static Sprite LoadSprite(string path)
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static void BakeHudPrefab(Assets assets)
        {
            var root = PrefabUtility.LoadPrefabContents(ResponsiveUiBaker.HudPrefabPath);
            try
            {
                var hud = RequireSingle(root.GetComponentsInChildren<GameplayHudPresenter>(true),
                    "gameplay HUD presenter");
                StyleModalBackdrop(FindImage(root.transform, "ResultPanel"));
                StyleCard(FindRect(root.transform, "ResultState"), assets, Parchment);
                StyleButton(hud.ReviewResultButton, assets, Oat, null);
                StyleButton(hud.ResultRestartButton, assets, Sage, assets.iconPlay);
                StyleButton(hud.ResultResumeButton, assets, Oat, assets.iconBack);

                StyleHudModule(root, hud, assets);
                StyleHudTypography(root, assets);

                var accessibility = root.GetComponent<UiAccessibilityController>();
                Require(accessibility != null, "HUD accessibility controller is missing.");
                var feedback = root.GetComponentsInChildren<FriendlyPauseSelectableFeedback>(true)
                    .OrderBy(item => HierarchyPath(item.transform), StringComparer.Ordinal)
                    .ToArray();
                accessibility.Configure(feedback);
                EditorUtility.SetDirty(accessibility);
                EditorUtility.SetDirty(hud);
                PrefabUtility.SaveAsPrefabAsset(root, ResponsiveUiBaker.HudPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void StyleHudModule(GameObject root, GameplayHudPresenter hud, Assets assets)
        {
            var appBar = FindRect(root.transform, "ScoreCapsule");
            var turbo = FindRect(root.transform, "TurboIndicatorRoot");
            var pause = FindButton(root.transform, "PauseButton");
            var levelBadge = hud.LevelBadge;
            Require(appBar != null && turbo != null && pause != null && levelBadge != null,
                "Top HUD hierarchy is incomplete.");

            turbo.SetParent(appBar, false);
            ((RectTransform)pause.transform).SetParent(appBar, false);
            StyleCard(appBar, assets, Parchment, 5f);
            ApplyAuthoredRadius(WarmPaperUiGeometry.AppBarRadiusPixels,
                appBar.GetComponent<Image>(), FindImage(appBar, "WarmCardHighlight"),
                FindImage(appBar, "WarmCardOutline"));
            StyleInsetPanel(levelBadge, assets, Oat);
            var progressTrack = FindDeep(appBar, "ProgressTrack");
            if (progressTrack != null) progressTrack.gameObject.SetActive(false);

            var scoreGroup = EnsureRect(appBar, "WarmScoreGroup");
            hud.ScoreLabel.transform.SetParent(scoreGroup, false);
            hud.ScoreValue.transform.SetParent(scoreGroup, false);
            var ghostGroup = EnsureRect(appBar, "WarmGhostGroup");
            var modeLabel = EnsureText(ghostGroup, "HudModeLabel", assets.atkinsonBold, 16,
                Cocoa, TextAnchor.MiddleLeft);
            var timerValue = EnsureText(ghostGroup, "HudTimerValue", assets.atkinsonBold, 20,
                TerracottaInk, TextAnchor.MiddleLeft);
            var ghostIcon = EnsureLayer(ghostGroup, "HudGhostIcon", assets.iconGhost, Cocoa, false);
            ghostIcon.type = Image.Type.Simple;
            ghostIcon.preserveAspect = true;

            var rivalsGroup = EnsureRect(appBar, "WarmRivalsGroup");
            var rivalsValue = EnsureText(rivalsGroup, "HudRivalsValue", assets.atkinsonBold, 18,
                TerracottaInk, TextAnchor.MiddleCenter);
            var playerIcon = EnsureLayer(rivalsGroup, "HudPlayerIcon", assets.iconPlayer, Cocoa, false);
            playerIcon.type = Image.Type.Simple;
            playerIcon.preserveAspect = true;

            var separators = new Image[5];
            for (var index = 0; index < separators.Length; index++)
            {
                separators[index] = EnsureLayer(appBar, "WarmSeparator" + (index + 1),
                    assets.rounded, new Color(Cocoa.r, Cocoa.g, Cocoa.b, 0.28f), false);
                separators[index].type = Image.Type.Sliced;
            }

            StyleSlicedImage(FindImage(turbo, "TurboTrack"), assets.track, Sand);
            ApplyAuthoredRadius(WarmPaperUiGeometry.TrackRadiusPixels,
                FindImage(turbo, "TurboTrack"));
            StyleFilledImage(FindImage(turbo, "TurboFill"), assets.track, Butter);
            var turboBolt = FindImage(turbo, "TurboBolt");
            if (turboBolt != null)
            {
                turboBolt.sprite = assets.iconBolt;
                turboBolt.type = Image.Type.Simple;
                turboBolt.preserveAspect = true;
                turboBolt.color = Butter;
                turboBolt.raycastTarget = false;
            }
            StylePauseButton(pause, assets);
            hud.ConfigureWarmAppBar(scoreGroup, ghostGroup, modeLabel, timerValue,
                rivalsGroup, rivalsValue, separators);
        }

        private static void StyleHudTypography(GameObject root, Assets assets)
        {
            ConfigureText(FindText(root.transform, "ScoreLabel"), assets.atkinsonBold, 16,
                Cocoa, TextAnchor.MiddleCenter);
            ConfigureText(FindText(root.transform, "ScoreValue"), assets.atkinsonBold, 22,
                Cocoa, TextAnchor.MiddleCenter);
            ConfigureText(FindText(root.transform, "LevelValue"), assets.atkinsonBold, 18,
                Cocoa, TextAnchor.MiddleCenter);
            ConfigureText(FindText(root.transform, "ResultTitle"), assets.bree, 34,
                Cocoa, TextAnchor.MiddleCenter);
        }

        private static void BakeGhostBattleScene(Assets assets)
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var root = scene.GetRootGameObjects()
                .Select(item => FindDeep(item.transform, "PB_UI_GhostBattle"))
                .FirstOrDefault(item => item != null);
            Require(root != null, "Ghost Battle UI root is missing from the RC scene.");

            var resultPanel = FindRect(root, "GhostResultPanel");
            var resultCard = FindRect(resultPanel, "ResultCard");
            var timerPanel = FindRect(root, "TimerPanel");
            Require(resultPanel != null && resultCard != null && timerPanel != null,
                "Ghost Battle result hierarchy is incomplete.");
            var safeAreaRoot = EnsureGhostSafeAreaRoot(root as RectTransform);
            timerPanel.SetParent(safeAreaRoot, false);

            StyleModalBackdrop(resultPanel.GetComponent<Image>());
            StyleCard(resultCard, assets, Parchment);
            timerPanel.gameObject.SetActive(false);
            resultCard.sizeDelta = new Vector2(332f, 468f);

            LayoutResultCard(resultCard, assets);
            StyleButton(FindButton(resultCard, "PlayAgainButton"), assets, Sage, assets.iconPlay);
            var homeButton = FindButton(resultCard, "HomeButton");
            Require(homeButton != null, "Ghost Battle result Home button is missing.");
            homeButton.name = "HomeButton";
            StyleButton(homeButton, assets, Oat, assets.iconBack);

            ConfigureNavigationPair(FindButton(resultCard, "PlayAgainButton"),
                homeButton);
            ConfigureNavigationPair(homeButton,
                FindButton(resultCard, "PlayAgainButton"));

            var flow = RequireSingle(scene.GetRootGameObjects()
                    .SelectMany(item => item.GetComponentsInChildren<GhostBattleFlowController>(true)),
                "Ghost Battle flow controller");
            var serializedFlow = new SerializedObject(flow);
            serializedFlow.FindProperty("tabletPortraitScale").floatValue = 0.82f;
            serializedFlow.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(flow);
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene), "Unable to save the Warm Paper Ghost Battle scene UI.");
        }

        private static void LayoutResultCard(RectTransform card, Assets assets)
        {
            var title = FindText(card, "ResultTitle");
            var summary = FindText(card, "ResultSummary");
            var best = FindText(card, "BestScore");
            SetTopRect(title == null ? null : (RectTransform)title.transform, 294f, 54f, 28f);
            SetTopRect(summary == null ? null : (RectTransform)summary.transform, 286f, 154f, 96f);
            SetTopRect(best == null ? null : (RectTransform)best.transform, 286f, 38f, 254f);
            SetTopRect(FindRect(card, "PlayAgainButton"), 298f, 62f, 310f);
            SetTopRect(FindRect(card, "HomeButton"), 298f, 62f, 382f);
            ConfigureText(title, assets.bree, 36, Cocoa, TextAnchor.MiddleCenter);
            ConfigureText(summary, assets.atkinsonRegular, 17, Cocoa, TextAnchor.MiddleCenter);
            ConfigureText(best, assets.atkinsonBold, 16, TerracottaInk, TextAnchor.MiddleCenter);
        }

        private static void StyleButton(Button button, Assets assets, Color fill, Sprite icon,
            bool settingsRow = false)
        {
            Require(button != null, "Warm Paper UI button is missing.");
            var buttonRect = button.transform as RectTransform;
            var visual = FindRect(button.transform, "Visual") ?? buttonRect;
            Require(buttonRect != null && visual != null, button.name + " has no RectTransform.");
            DisableLegacyButtonImages(button, visual);
            RemoveGraphicEffects(button.GetComponent<Image>());
            var hitArea = button.GetComponent<Image>() ?? button.gameObject.AddComponent<Image>();
            hitArea.sprite = null;
            hitArea.color = new Color(1f, 1f, 1f, 0.001f);
            hitArea.raycastTarget = true;

            var shadow = EnsureLayer(visual, "WarmShadow", assets.rounded,
                new Color(ShadowColor.r, ShadowColor.g, ShadowColor.b, 0.52f), true);
            ((RectTransform)shadow.transform).anchoredPosition = new Vector2(0f, -5f);
            var body = EnsureLayer(visual, "WarmBody", assets.rounded, fill, true);
            var highlight = EnsureLayer(visual, "WarmHighlight", assets.highlight, Parchment, true);
            var outline = EnsureLayer(visual, "WarmOutline", assets.outline, Cocoa, true);
            var radius = settingsRow
                ? WarmPaperUiGeometry.RowRadiusPixels
                : WarmPaperUiGeometry.ActionRadiusPixels;
            ApplyAuthoredRadius(radius, shadow, body, highlight, outline);
            shadow.transform.SetAsFirstSibling();
            body.transform.SetSiblingIndex(1);
            highlight.transform.SetSiblingIndex(2);
            outline.transform.SetSiblingIndex(3);
            highlight.color = new Color(Parchment.r, Parchment.g, Parchment.b, 0f);

            var semanticFill = Approximately(fill, Sage) || Approximately(fill, Terracotta);
            var buttonInk = semanticFill
                ? StrongInk
                : Cocoa;

            var warmIcon = EnsureLayer(visual, "WarmActionIcon", icon, buttonInk, false);
            warmIcon.gameObject.SetActive(icon != null);
            warmIcon.type = Image.Type.Simple;
            warmIcon.preserveAspect = true;
            SetLeftCenter((RectTransform)warmIcon.transform, settingsRow ? 18f : 20f,
                settingsRow ? 24f : 30f, settingsRow ? 24f : 30f);
            warmIcon.transform.SetAsLastSibling();

            foreach (var label in button.GetComponentsInChildren<Text>(true))
            {
                var isValue = label.name == "MuteValueLabel";
                var isName = label.name == "SoundLabel";
                ConfigureText(label, assets.atkinsonBold, settingsRow ? 16 : 20,
                    isValue ? SageInk : buttonInk,
                    isValue ? TextAnchor.MiddleRight : isName ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter);
                if (!settingsRow)
                    SetStretch((RectTransform)label.transform, icon == null ? 18f : 58f, 6f,
                        icon == null ? 18f : 58f, 6f);
                label.transform.SetAsLastSibling();
            }

            button.targetGraphic = body;
            button.transition = Selectable.Transition.None;
            var feedback = button.GetComponent<FriendlyPauseSelectableFeedback>() ??
                           button.gameObject.AddComponent<FriendlyPauseSelectableFeedback>();
            feedback.Configure(visual, highlight, body, 1.07f, outline, shadow,
                semanticFill ? 0.98f : settingsRow ? 0.92f : 0.9f);
            EditorUtility.SetDirty(feedback);
        }

        private static void StylePauseButton(Button pause, Assets assets)
        {
            var rect = pause.transform as RectTransform;
            Require(rect != null, "Pause button requires a RectTransform.");
            foreach (var image in pause.GetComponentsInChildren<Image>(true))
                if (image.transform != pause.transform && image.name != "PauseIcon" &&
                    !image.name.StartsWith("WarmPause", StringComparison.Ordinal))
                    image.enabled = false;
            var body = pause.GetComponent<Image>() ?? pause.gameObject.AddComponent<Image>();
            RemoveGraphicEffects(body);
            body.sprite = assets.circle;
            body.type = Image.Type.Simple;
            body.color = Parchment;
            body.raycastTarget = true;
            var shadow = EnsureLayer(rect, "WarmPauseShadow", assets.circle,
                new Color(ShadowColor.r, ShadowColor.g, ShadowColor.b, 0.52f), true);
            ((RectTransform)shadow.transform).anchoredPosition = new Vector2(0f, -4f);
            var hover = EnsureLayer(rect, "WarmPauseHover", assets.circle, Apricot, true);
            var outline = EnsureLayer(rect, "WarmPauseOutline", assets.circleOutline, Cocoa, true);
            shadow.transform.SetAsFirstSibling();
            hover.transform.SetSiblingIndex(1);
            outline.transform.SetSiblingIndex(2);
            hover.color = new Color(Apricot.r, Apricot.g, Apricot.b, 0f);
            var icon = FindImage(pause.transform, "PauseIcon");
            if (icon != null)
            {
                icon.enabled = true;
                icon.sprite = assets.iconPause;
                icon.type = Image.Type.Simple;
                icon.preserveAspect = true;
                icon.color = Cocoa;
                icon.raycastTarget = false;
                icon.transform.SetAsLastSibling();
            }
            pause.targetGraphic = body;
            pause.transition = Selectable.Transition.None;
            var feedback = pause.GetComponent<FriendlyPauseSelectableFeedback>() ??
                           pause.gameObject.AddComponent<FriendlyPauseSelectableFeedback>();
            feedback.Configure(rect, hover, body, 1.07f, outline, shadow);
            EditorUtility.SetDirty(feedback);
        }

        private static void DisableLegacyButtonImages(Button button, RectTransform visual)
        {
            foreach (var image in visual.GetComponentsInChildren<Image>(true))
            {
                if (image.transform == button.transform ||
                    image.name.StartsWith("Warm", StringComparison.Ordinal)) continue;
                image.enabled = false;
            }
            foreach (var shadow in button.GetComponentsInChildren<Shadow>(true).ToArray())
                UnityEngine.Object.DestroyImmediate(shadow);
            foreach (var outline in button.GetComponentsInChildren<Outline>(true).ToArray())
                UnityEngine.Object.DestroyImmediate(outline);
        }

        private static void StyleCard(RectTransform card, Assets assets, Color fill,
            float shadowOffset = 8f)
        {
            if (card == null) return;
            var image = card.GetComponent<Image>() ?? card.gameObject.AddComponent<Image>();
            RemoveGraphicEffects(image);
            StyleSlicedImage(image, assets.rounded, fill);
            image.raycastTarget = false;
            var shadow = image.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(ShadowColor.r, ShadowColor.g, ShadowColor.b, 0.38f);
            shadow.effectDistance = new Vector2(0f, -shadowOffset);
            shadow.useGraphicAlpha = true;
            var highlight = EnsureLayer(card, "WarmCardHighlight", assets.highlight,
                new Color(Parchment.r, Parchment.g, Parchment.b, 0.26f), true);
            var outline = EnsureLayer(card, "WarmCardOutline", assets.outline, Cocoa, true);
            ApplyAuthoredRadius(WarmPaperUiGeometry.CardRadiusPixels, image, highlight, outline);
            highlight.transform.SetAsFirstSibling();
            outline.transform.SetSiblingIndex(1);
        }

        private static void StyleInsetPanel(RectTransform panel, Assets assets, Color fill)
        {
            if (panel == null) return;
            var image = panel.GetComponent<Image>() ?? panel.gameObject.AddComponent<Image>();
            RemoveGraphicEffects(image);
            StyleSlicedImage(image, assets.rounded, fill);
            image.raycastTarget = false;
            var outline = EnsureLayer(panel, "WarmInsetOutline", assets.outline,
                new Color(Cocoa.r, Cocoa.g, Cocoa.b, 0.42f), true);
            ApplyAuthoredRadius(WarmPaperUiGeometry.RowRadiusPixels, image, outline);
            outline.transform.SetAsFirstSibling();
        }

        private static void StyleModalBackdrop(Image image)
        {
            if (image == null) return;
            image.sprite = null;
            image.color = new Color(Cocoa.r, Cocoa.g, Cocoa.b, 0.24f);
            image.raycastTarget = true;
        }

        private static void StyleSlicedImage(Image image, Sprite sprite, Color color)
        {
            if (image == null) return;
            image.enabled = true;
            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            image.color = color;
        }

        private static void ApplyAuthoredRadius(float radius, params Image[] images)
        {
            foreach (var image in images)
                WarmPaperUiGeometry.ApplySlicedRadius(image, radius, 1f);
        }

        private static void StyleFilledImage(Image image, Sprite sprite, Color color)
        {
            if (image == null) return;
            image.enabled = true;
            image.sprite = sprite;
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillOrigin = (int)Image.OriginHorizontal.Left;
            image.color = color;
        }

        private static void ConfigureText(Text label, Font font, int size, Color color,
            TextAnchor alignment)
        {
            if (label == null) return;
            label.font = font;
            label.fontStyle = FontStyle.Normal;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.raycastTarget = false;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = Mathf.Min(
                label.GetComponentInParent<Button>(true) == null ? 14 : 16, size);
            label.resizeTextMaxSize = size;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            foreach (var outline in label.GetComponents<Outline>().ToArray())
                UnityEngine.Object.DestroyImmediate(outline);
            foreach (var shadow in label.GetComponents<Shadow>().ToArray())
                UnityEngine.Object.DestroyImmediate(shadow);
        }

        private static RectTransform EnsureRect(RectTransform parent, string name)
        {
            var existing = FindDeep(parent, name) as RectTransform;
            if (existing != null) return existing;
            var gameObject = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)gameObject.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static Text EnsureText(RectTransform parent, string name, Font font, int size,
            Color color, TextAnchor alignment)
        {
            var existing = FindDeep(parent, name);
            Text text;
            if (existing == null)
            {
                var gameObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
                ((RectTransform)gameObject.transform).SetParent(parent, false);
                text = gameObject.GetComponent<Text>();
            }
            else text = existing.GetComponent<Text>();
            Require(text != null, name + " requires a Text component.");
            ConfigureText(text, font, size, color, alignment);
            return text;
        }

        private static Image EnsureLayer(RectTransform parent, string name, Sprite sprite,
            Color color, bool sliced)
        {
            Require(parent != null, name + " requires a parent.");
            var existing = FindDeep(parent, name);
            Image image;
            if (existing == null)
            {
                var gameObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                ((RectTransform)gameObject.transform).SetParent(parent, false);
                image = gameObject.GetComponent<Image>();
            }
            else image = existing.GetComponent<Image>();
            Require(image != null, name + " requires an Image component.");
            var rect = (RectTransform)image.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
            image.enabled = true;
            image.sprite = sprite;
            image.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static RectTransform EnsureGhostSafeAreaRoot(RectTransform parent)
        {
            Require(parent != null, "Ghost Battle UI requires a RectTransform root.");
            var safeAreaRoot = FindDeep(parent, "GhostSafeAreaRoot") as RectTransform;
            if (safeAreaRoot == null)
            {
                var safeAreaObject = new GameObject("GhostSafeAreaRoot", typeof(RectTransform),
                    typeof(SafeAreaFitter));
                safeAreaRoot = (RectTransform)safeAreaObject.transform;
                safeAreaRoot.SetParent(parent, false);
            }
            else if (safeAreaRoot.GetComponent<SafeAreaFitter>() == null)
            {
                safeAreaRoot.gameObject.AddComponent<SafeAreaFitter>();
            }
            safeAreaRoot.anchorMin = Vector2.zero;
            safeAreaRoot.anchorMax = Vector2.one;
            safeAreaRoot.offsetMin = Vector2.zero;
            safeAreaRoot.offsetMax = Vector2.zero;
            safeAreaRoot.SetAsLastSibling();
            return safeAreaRoot;
        }

        private static void ConfigureNavigationPair(Selectable selectable, Selectable other)
        {
            if (selectable == null || other == null) return;
            var navigation = selectable.navigation;
            navigation.mode = Navigation.Mode.Explicit;
            navigation.selectOnUp = other;
            navigation.selectOnDown = other;
            navigation.selectOnLeft = other;
            navigation.selectOnRight = other;
            selectable.navigation = navigation;
        }

        private static void RemoveGraphicEffects(Graphic graphic)
        {
            if (graphic == null) return;
            foreach (var shadow in graphic.GetComponents<Shadow>().ToArray())
                UnityEngine.Object.DestroyImmediate(shadow);
            foreach (var outline in graphic.GetComponents<Outline>().ToArray())
                UnityEngine.Object.DestroyImmediate(outline);
        }

        private static void SetLeftCenter(RectTransform rect, float left, float width, float height)
        {
            if (rect == null) return;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(left, 0f);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void SetTopRect(RectTransform rect, float width, float height, float top)
        {
            if (rect == null) return;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(0f, -top);
        }

        private static void SetStretch(RectTransform rect, float left, float bottom, float right, float top)
        {
            if (rect == null) return;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        private static RectTransform FindRect(Transform root, string name)
        {
            return FindDeep(root, name) as RectTransform;
        }

        private static Button FindButton(Transform root, string name)
        {
            var transform = FindDeep(root, name);
            return transform == null ? null : transform.GetComponent<Button>();
        }

        private static Text FindText(Transform root, string name)
        {
            var transform = FindDeep(root, name);
            return transform == null ? null : transform.GetComponent<Text>();
        }

        private static Image FindImage(Transform root, string name)
        {
            var transform = FindDeep(root, name);
            return transform == null ? null : transform.GetComponent<Image>();
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                if (string.Equals(transform.name, name, StringComparison.Ordinal)) return transform;
            return null;
        }

        private static T RequireSingle<T>(IEnumerable<T> values, string label)
        {
            var items = values.ToArray();
            Require(items.Length == 1, $"Expected exactly one {label}; found {items.Length}.");
            return items[0];
        }

        private static string HierarchyPath(Transform transform)
        {
            var names = new Stack<string>();
            for (var current = transform; current != null; current = current.parent) names.Push(current.name);
            return string.Join("/", names);
        }

        private static Color Hex(string value)
        {
            Require(ColorUtility.TryParseHtmlString(value, out var color), "Invalid UI color " + value);
            return color;
        }

        private static bool Approximately(Color left, Color right)
        {
            return Mathf.Abs(left.r - right.r) < 0.001f &&
                   Mathf.Abs(left.g - right.g) < 0.001f &&
                   Mathf.Abs(left.b - right.b) < 0.001f &&
                   Mathf.Abs(left.a - right.a) < 0.001f;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
