using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Editor
{
    /// <summary>One-shot authoring utility for the saved responsive/localized HUD contract.</summary>
    public static class ResponsiveUiBaker
    {
        public const string HudPrefabPath = "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
        private const string PlatformRuntimeScriptPath =
            "Assets/PolarityBrawl/Runtime/Gameplay/PlatformRuntimeController.cs";
        private const string RussianBodyFontPath =
            "Assets/PolarityBrawl/Art/ThirdParty/GoogleFonts/PTSans/PT_Sans-Web-Regular.ttf";
        private const string RussianStrongFontPath =
            "Assets/PolarityBrawl/Art/ThirdParty/GoogleFonts/PTSans/PT_Sans-Web-Bold.ttf";
        private const string RussianDisplayFontPath =
            "Assets/PolarityBrawl/Art/ThirdParty/GoogleFonts/PTSerif/PT_Serif-Web-Bold.ttf";

        private static readonly HashSet<string> DynamicTextNames = new HashSet<string>(new[]
        {
            "ScoreValue", "LevelValue", "ResultScoreValue", "ResultLevelValue", "HudModeLabel",
            "HudTimerValue", "HudRivalsValue"
        }, StringComparer.Ordinal);

        [MenuItem("Polarity Brawl/Release Candidate/Bake Responsive Localized UI")]
        public static void Bake()
        {
            AssetDatabase.ImportAsset(PlatformRuntimeScriptPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            foreach (var fontPath in new[]
                     {
                         RussianBodyFontPath, RussianStrongFontPath, RussianDisplayFontPath
                     })
                AssetDatabase.ImportAsset(fontPath,
                    ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var platformRuntimeScript = AssetDatabase.LoadAssetAtPath<MonoScript>(PlatformRuntimeScriptPath);
            Require(platformRuntimeScript != null &&
                    platformRuntimeScript.GetClass() == typeof(PlatformRuntimeController),
                "Platform runtime MonoScript must resolve to PlatformRuntimeController before baking the HUD.");
            var russianBodyFont = AssetDatabase.LoadAssetAtPath<Font>(RussianBodyFontPath);
            var russianStrongFont = AssetDatabase.LoadAssetAtPath<Font>(RussianStrongFontPath);
            var russianDisplayFont = AssetDatabase.LoadAssetAtPath<Font>(RussianDisplayFontPath);
            Require(russianBodyFont != null && russianStrongFont != null && russianDisplayFont != null,
                "Russian UI font family did not import completely.");

            var root = PrefabUtility.LoadPrefabContents(HudPrefabPath);
            try
            {
                var hud = RequireSingle(root.GetComponentsInChildren<GameplayHudPresenter>(true), "HUD presenter");
                var pauseMenu = RequireSingle(root.GetComponentsInChildren<FriendlyPauseMenuController>(true),
                    "friendly pause menu");
                var frontend = root.GetComponent<FrontendFlowController>() ??
                               root.AddComponent<FrontendFlowController>();
                var localSettings = root.GetComponent<LocalSettingsController>() ??
                                    root.AddComponent<LocalSettingsController>();
                var platformRuntime = root.GetComponent<PlatformRuntimeController>() ??
                                      root.AddComponent<PlatformRuntimeController>();
                var bindings = new List<UiTextBinding>();
                var unclassified = new List<string>();
                var allText = root.GetComponentsInChildren<Text>(true)
                    .OrderBy(label => HierarchyPath(label.transform), StringComparer.Ordinal)
                    .ToArray();

                foreach (var label in allText)
                {
                    label.raycastTarget = false;
                    if (TryResolveKey(label, out var key))
                    {
                        ConfigureLocalizedLabel(label);
                        bindings.Add(new UiTextBinding(key, label));
                    }
                    else if (DynamicTextNames.Contains(label.name))
                    {
                        ConfigureDynamicLabel(label);
                    }
                    else if (!string.IsNullOrWhiteSpace(label.text))
                    {
                        unclassified.Add(HierarchyPath(label.transform) + "='" + label.text + "'");
                    }
                }

                Require(unclassified.Count == 0,
                    "Every non-empty runtime Text must be localized or explicitly dynamic: " +
                    string.Join(" | ", unclassified));

                EnsureFocusFeedback(hud, root);
                var feedback = root.GetComponentsInChildren<FriendlyPauseSelectableFeedback>(true)
                    .OrderBy(item => HierarchyPath(item.transform), StringComparer.Ordinal)
                    .ToArray();

                var localization = root.GetComponent<UiLocalizationController>() ??
                                   root.AddComponent<UiLocalizationController>();
                var accessibility = root.GetComponent<UiAccessibilityController>() ??
                                    root.AddComponent<UiAccessibilityController>();
                localization.Configure(hud, bindings.ToArray(), UiTextCatalog.FallbackLocale,
                    russianBodyFont, russianStrongFont, russianDisplayFont);
                accessibility.Configure(feedback);
                pauseMenu.ConfigureUiInfrastructure(localization, localSettings);
                platformRuntime.Configure(hud, localization, localSettings);
                hud.ConfigureUiInfrastructure(localization, accessibility, platformRuntime);
                frontend.ValidateOrThrow();

                EditorUtility.SetDirty(localization);
                EditorUtility.SetDirty(accessibility);
                EditorUtility.SetDirty(localSettings);
                EditorUtility.SetDirty(platformRuntime);
                EditorUtility.SetDirty(pauseMenu);
                EditorUtility.SetDirty(hud);
                EditorUtility.SetDirty(frontend);
                PrefabUtility.SaveAsPrefabAsset(root, HudPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("PB RESPONSIVE LOCALIZED UI BAKE PASS");
        }

        private static void EnsureFocusFeedback(GameplayHudPresenter hud, GameObject root)
        {
            foreach (var button in new[]
                     {
                         hud.ReviewResultButton, hud.ResultRestartButton, hud.ResultResumeButton
                     })
            {
                Require(button != null, "Result/review button binding is missing.");
                var feedback = button.GetComponent<FriendlyPauseSelectableFeedback>() ??
                               button.gameObject.AddComponent<FriendlyPauseSelectableFeedback>();
                var visual = FindDescendant(button.transform, "Visual") as RectTransform ??
                             button.transform as RectTransform;
                var glow = FindGraphic(button.transform, "SelectionGlow");
                var body = FindGraphic(button.transform, "Body") ?? button.targetGraphic;
                feedback.Configure(visual, glow, body);
                EditorUtility.SetDirty(feedback);
            }

            foreach (var existing in root.GetComponentsInChildren<FriendlyPauseSelectableFeedback>(true))
                existing.SetReducedMotion(false);
        }

        private static void ConfigureLocalizedLabel(Text label)
        {
            var button = label.GetComponentInParent<Button>(true);
            var isScoreLabel = label.name == "ScoreLabel" || label.name == "ResultScoreLabel";
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = button != null ? 16 : isScoreLabel ? 14 : 16;
            label.resizeTextMaxSize = Mathf.Max(label.resizeTextMinSize, label.fontSize);
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.lineSpacing = button != null ? 0.9f : 1f;
        }

        private static void ConfigureDynamicLabel(Text label)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 18;
            label.resizeTextMaxSize = Mathf.Max(label.resizeTextMinSize, label.fontSize);
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
        }

        private static bool TryResolveKey(Text label, out UiTextKey key)
        {
            var button = label.GetComponentInParent<Button>(true);
            if (button != null)
            {
                switch (button.name)
                {
                    case "ReviewResultButton": key = UiTextKey.ReviewResult; return true;
                    case "PlayAgainButton": key = UiTextKey.PlayAgain; return true;
                    case "BackToArenaButton": key = UiTextKey.BackToArena; return true;
                }
            }

            switch (label.name)
            {
                case "ResultTitle": key = UiTextKey.RoundResult; return true;
                case "ScoreLabel":
                case "ResultScoreLabel": key = UiTextKey.Score; return true;
                default:
                    key = default;
                    return false;
            }
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            return root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(item => string.Equals(item.name, name, StringComparison.Ordinal));
        }

        private static Graphic FindGraphic(Transform root, string name)
        {
            var transform = FindDescendant(root, name);
            return transform == null ? null : transform.GetComponent<Graphic>();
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
            for (var current = transform; current != null; current = current.parent)
                names.Push(current.name);
            return string.Join("/", names);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
