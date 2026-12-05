using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Editor.Validation
{
    public static class ResponsiveUiValidator
    {
        private const string HudPrefabPath =
            "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
        private const string EvidenceRelativePath =
            "../../docs/release-candidate/evidence/responsive-ui/Responsive_UI_Validation.txt";

        [MenuItem("Polarity Brawl/Validation/Validate Responsive UI")]
        public static void Run()
        {
            ValidateAndWrite();
        }

        public static void ValidateAndWrite(ICollection<string> releaseEvidence = null)
        {
            var lines = new List<string>
            {
                "schema=pb-responsive-ui-v1",
                "status=RUNNING",
                "generatedUtc=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                "unityVersion=" + Application.unityVersion,
                "prefab=" + HudPrefabPath
            };
            WriteEvidence(lines);

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(HudPrefabPath);
                Require(root != null, "Gameplay HUD prefab could not be loaded.");
                var missingScripts = root.GetComponentsInChildren<Transform>(true)
                    .Select(item => new
                    {
                        path = HierarchyPath(item),
                        count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject)
                    })
                    .Where(item => item.count > 0)
                    .ToArray();
                Require(missingScripts.Length == 0,
                    "Gameplay HUD prefab contains missing scripts: " + string.Join(" | ",
                        missingScripts.Select(item => item.path + "=" + item.count)));

                var hud = RequireSingle(root.GetComponentsInChildren<GameplayHudPresenter>(true), "HUD presenter");
                var localization = RequireSingle(root.GetComponentsInChildren<UiLocalizationController>(true),
                    "UI localization controller");
                var accessibility = RequireSingle(root.GetComponentsInChildren<UiAccessibilityController>(true),
                    "UI accessibility controller");
                var pauseMenu = RequireSingle(root.GetComponentsInChildren<FriendlyPauseMenuController>(true),
                    "friendly pause menu");
                var localSettings = RequireSingle(root.GetComponentsInChildren<LocalSettingsController>(true),
                    "local settings controller");
                var platformRuntime = RequireSingle(root.GetComponentsInChildren<PlatformRuntimeController>(true),
                    "platform runtime controller");
                var frontend = RequireSingle(root.GetComponentsInChildren<FrontendFlowController>(true),
                    "frontend routing owner");

                hud.ValidateOrThrow();
                frontend.ValidateOrThrow();
                MobileControlSurface.ValidateResponsiveContractOrThrow();
                localSettings.ValidateOrThrow();
                platformRuntime.ValidateOrThrow();
                ValidateLocalizedTextInventory(hud, localization);
                ValidateLocaleContracts(hud, localization);
                ValidateAccessibility(hud, pauseMenu, accessibility);
                ValidateWarmPaperGeometry(root, hud, pauseMenu);

                lines.Add("fallbackLocale=" + UiTextCatalog.FallbackLocale);
                lines.Add("russianLocale=" + UiTextCatalog.RussianLocale);
                lines.Add("longQaLocale=" + UiTextCatalog.LongQaLocale);
                lines.Add("staticTextBindings=" + localization.StaticBindingCount);
                lines.Add("dynamicTextAuthorities=12");
                lines.Add("focusFeedbackBindings=" + accessibility.FocusFeedbackCount);
                lines.Add("platformRuntimeBindings=1");
                lines.Add("frontendRoutingOwners=1");
                lines.Add("frontendDefaultMode=Solo");
                lines.Add("touchJoystickProfiles=phone-portrait,tablet-portrait,touch-landscape");
                lines.Add("viewports=360x640,390x844,1080x1920,1920x1080,1440x900,1024x1366");
                lines.Add("fallbackScoreFixture=9,999,999");
                lines.Add("russianScoreFixture=" +
                          9999999.ToString("N0", UiTextCatalog.NumberCulture(UiTextCatalog.RussianLocale)));
                lines.Add("longQaScoreFixture=9.999.999");
                lines[1] = "status=PASS";

                releaseEvidence?.Add("responsiveUi.status=PASS");
                releaseEvidence?.Add("responsiveUi.staticBindings=" + localization.StaticBindingCount);
                releaseEvidence?.Add("responsiveUi.dynamicAuthorities=12");
                releaseEvidence?.Add("responsiveUi.focusBindings=" + accessibility.FocusFeedbackCount);
                releaseEvidence?.Add("responsiveUi.platformRuntimeBindings=1");
                releaseEvidence?.Add("responsiveUi.frontendRoutingOwners=1");
                Debug.Log("PB RESPONSIVE UI VALIDATION PASS\n" + string.Join("\n", lines));
            }
            catch (Exception exception)
            {
                lines[1] = "status=FAIL";
                lines.Add("fatal=" + exception.GetType().Name + ":" + ReceiptValue(exception.Message));
                throw;
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
                WriteEvidence(lines);
            }
        }

        private static void ValidateLocalizedTextInventory(GameplayHudPresenter hud,
            UiLocalizationController localization)
        {
            var dynamic = new HashSet<Text>(new[]
            {
                hud.ScoreValue,
                hud.LevelValue,
                hud.ResultScoreValue,
                hud.ResultLevelValue,
                hud.MasterVolumeValueText,
                hud.MuteValueText,
                hud.HudModeLabel,
                hud.HudTimerValue,
                hud.HudRivalsValue,
                hud.GetComponent<FriendlyPauseMenuController>().MatchContextTitle,
                hud.GetComponent<FriendlyPauseMenuController>().MatchContextTimer,
                hud.GetComponent<FriendlyPauseMenuController>().MatchContextStatus
            });
            Require(dynamic.All(item => item != null), "Gameplay HUD dynamic text bindings are incomplete.");

            var localizedTargets = new HashSet<Text>();
            foreach (var binding in localization.StaticBindings)
            {
                Require(binding.Target != null && localizedTargets.Add(binding.Target),
                    "Localized UI text targets must be non-null and unique.");
                Require(binding.Target.resizeTextForBestFit,
                    HierarchyPath(binding.Target.transform) + " does not use best-fit typography.");
                var minimum = binding.Target.GetComponentInParent<Button>(true) != null ? 16 :
                    binding.Target.name == "ScoreLabel" ? 12 : 14;
                Require(binding.Target.resizeTextMinSize >= minimum,
                    HierarchyPath(binding.Target.transform) +
                    $" has a {binding.Target.resizeTextMinSize}px minimum; expected at least {minimum}px.");
            }

            var userFacing = hud.Canvas.GetComponentsInChildren<Text>(true)
                .Where(label => !string.IsNullOrWhiteSpace(label.text))
                .ToArray();
            var uncovered = userFacing.Where(label => !dynamic.Contains(label) && !localizedTargets.Contains(label))
                .Select(label => HierarchyPath(label.transform) + "='" + label.text + "'")
                .ToArray();
            Require(uncovered.Length == 0,
                "Runtime UI contains non-addressable text: " + string.Join(" | ", uncovered));
            Require(userFacing.Length == dynamic.Count(item => !string.IsNullOrWhiteSpace(item.text)) +
                    localizedTargets.Count,
                "Every non-empty runtime UI text must have exactly one static or dynamic authority.");
        }

        private static void ValidateLocaleContracts(GameplayHudPresenter hud,
            UiLocalizationController localization)
        {
            localization.SetLocale(UiTextCatalog.FallbackLocale);
            Require(localization.ActiveLocale == UiTextCatalog.FallbackLocale,
                "English fallback locale did not activate.");
            Require(localization.FormatInteger(9999999) == "9,999,999",
                "English score grouping contract drifted.");
            Require(localization.FormatPercent01(1f) == "100%",
                "English volume percentage contract drifted.");

            localization.SetLocale(UiTextCatalog.RussianLocale);
            Require(localization.ActiveLocale == UiTextCatalog.RussianLocale,
                "Russian locale did not activate.");
            Require(localization.NumberCulture.Name == "ru-RU",
                "Russian number culture did not activate.");
            Require(localization.FormatInteger(9999999) ==
                    9999999.ToString("N0", CultureInfo.GetCultureInfo("ru-RU")),
                "Russian score grouping contract drifted.");
            Require(localization.StaticBindings.All(binding =>
                    string.Equals(binding.Target.text, localization.Get(binding.Key), StringComparison.Ordinal)),
                "Russian locale did not update every saved static binding.");
            Require(localization.Get(UiTextKey.Paused) == "ПАУЗА" &&
                    localization.Get(UiTextKey.ExitToMenu) == "ВЫЙТИ В МЕНЮ" &&
                    localization.Get(UiTextKey.GhostBattle) == "БИТВА ПРИЗРАКОВ" &&
                    localization.Get(UiTextKey.OfflineStatus) == "ОФЛАЙН",
                "Representative Russian interface strings drifted.");
            Require(hud.PauseTitleText.font == localization.RussianDisplayFont &&
                    hud.MainMenuHintText.font == localization.RussianBodyFont &&
                    hud.ScoreLabel.font == localization.RussianStrongFont &&
                    hud.MuteValueText.font == localization.RussianStrongFont,
                "Russian font roles were not applied to display, body, HUD, and dynamic setting text.");
            Require(string.Equals(hud.MuteValueText.text, localization.Get(UiTextKey.SoundOn),
                    StringComparison.Ordinal),
                "Russian locale did not update the dynamic sound setting.");

            localization.SetLocale(UiTextCatalog.LongQaLocale);
            Require(localization.ActiveLocale == UiTextCatalog.LongQaLocale,
                "Long-string QA locale did not activate.");
            Require(localization.FormatInteger(9999999) == "9.999.999",
                "QA locale did not exercise locale-specific number grouping.");
            Require(localization.StaticBindings.All(binding =>
                    string.Equals(binding.Target.text, localization.Get(binding.Key), StringComparison.Ordinal)),
                "QA locale did not update every saved static binding.");
            Require(localization.Get(UiTextKey.ExitToMenu).Length >
                    UiTextCatalog.Get(UiTextCatalog.FallbackLocale, UiTextKey.ExitToMenu).Length &&
                    localization.Get(UiTextKey.MainMenuHint).Length >
                    UiTextCatalog.Get(UiTextCatalog.FallbackLocale, UiTextKey.MainMenuHint).Length,
                "QA locale no longer expands representative action and body labels.");
            Require(string.Equals(hud.MuteValueText.text, localization.Get(UiTextKey.SoundOn),
                    StringComparison.Ordinal),
                "Long QA locale did not update the dynamic sound setting.");
            Require(hud.QualityButton == null && hud.QualityValueText == null &&
                    hud.SettingsPanel.GetComponentsInChildren<Transform>(true).All(item =>
                        !string.Equals(item.name, "QualityButton", StringComparison.Ordinal)),
                "The removed Quality/Performance setting is still present in the saved UI.");

            localization.SetLocale("zz-unsupported");
            Require(localization.ActiveLocale == UiTextCatalog.FallbackLocale,
                "Unsupported locale did not resolve deterministically to English.");
            hud.ApplySnapshot(hud.LastAppliedSnapshot);
        }

        private static void ValidateAccessibility(GameplayHudPresenter hud,
            FriendlyPauseMenuController pauseMenu, UiAccessibilityController accessibility)
        {
            var views = new[] { pauseMenu.PauseView, pauseMenu.SettingsView, pauseMenu.MainMenuView };
            foreach (var view in views)
            {
                Require(view != null, "Friendly menu view is missing.");
                var selectables = view.GetComponentsInChildren<Selectable>(true);
                Require(selectables.Length > 0, view.name + " has no selectable controls.");
                foreach (var selectable in selectables)
                {
                    var feedback = selectable.GetComponent<FriendlyPauseSelectableFeedback>();
                    Require(feedback != null && feedback.HasSelectionFeedback,
                        HierarchyPath(selectable.transform) + " has no ring-free selection feedback.");
                    if (selectable is Button)
                        Require(feedback.HasLayeredButtonFeedback,
                            HierarchyPath(selectable.transform) +
                            " is missing structural-outline or compressible-shadow feedback.");
                }
                ValidateReachableNavigation(view.name, selectables);
            }

            foreach (var button in new[]
                     {
                         hud.PauseButton, hud.ReviewResultButton, hud.ResultRestartButton,
                         hud.ResultResumeButton
                     })
            {
                var feedback = button == null
                    ? null
                    : button.GetComponent<FriendlyPauseSelectableFeedback>();
                Require(feedback != null && feedback.HasLayeredButtonFeedback,
                    (button == null ? "Missing HUD action" : button.name) +
                    " has incomplete layered interaction feedback.");
            }

            accessibility.SetReducedMotion(true);
            Require(accessibility.FocusFeedback.All(item => item != null && item.ReducedMotion &&
                                                       item.HasSelectionFeedback),
                "Reduced-motion mode removed selection feedback or failed to reach every feedback binding.");
            accessibility.SetReducedMotion(false);
            Require(accessibility.FocusFeedback.All(item => item != null && !item.ReducedMotion),
                "Reduced-motion presentation hook did not restore the standard profile.");
        }

        private static void ValidateWarmPaperGeometry(GameObject root, GameplayHudPresenter hud,
            FriendlyPauseMenuController pauseMenu)
        {
            ValidateRadius(hud.ScoreCapsule == null ? null : hud.ScoreCapsule.GetComponent<Image>(),
                WarmPaperUiGeometry.AppBarRadiusPixels, "HUD app bar");
            ValidateRadius(FindNamedImage(hud.ScoreCapsule, "WarmCardHighlight"),
                WarmPaperUiGeometry.AppBarRadiusPixels, "HUD app bar highlight");
            ValidateRadius(FindNamedImage(hud.ScoreCapsule, "WarmCardOutline"),
                WarmPaperUiGeometry.AppBarRadiusPixels, "HUD app bar outline");

            foreach (var button in root.GetComponentsInChildren<Button>(true))
            {
                var body = FindNamedImage(button.transform, "WarmBody");
                if (body == null) continue;
                var radius = button == pauseMenu.MuteButton
                    ? WarmPaperUiGeometry.RowRadiusPixels
                    : WarmPaperUiGeometry.ActionRadiusPixels;
                ValidateRadius(body, radius, HierarchyPath(button.transform) + "/WarmBody");
                ValidateRadius(FindNamedImage(button.transform, "WarmOutline"), radius,
                    HierarchyPath(button.transform) + "/WarmOutline");
                ValidateRadius(FindNamedImage(button.transform, "WarmShadow"), radius,
                    HierarchyPath(button.transform) + "/WarmShadow");
                ValidateRadius(FindNamedImage(button.transform, "WarmHighlight"), radius,
                    HierarchyPath(button.transform) + "/WarmHighlight");
            }

            foreach (var name in new[] { "PauseCard", "SettingsCard" })
            {
                var card = FindNamedTransform(root.transform, name);
                ValidateRadius(card == null ? null : card.GetComponent<Image>(),
                    WarmPaperUiGeometry.CardRadiusPixels, name);
                ValidateRadius(FindNamedImage(card, "WarmCardHighlight"),
                    WarmPaperUiGeometry.CardRadiusPixels, name + " highlight");
                ValidateRadius(FindNamedImage(card, "WarmCardOutline"),
                    WarmPaperUiGeometry.CardRadiusPixels, name + " outline");
            }
            foreach (var name in new[] { "MatchContext", "SettingsVolumeGroup" })
            {
                var panel = FindNamedTransform(root.transform, name);
                ValidateRadius(panel == null ? null : panel.GetComponent<Image>(),
                    WarmPaperUiGeometry.RowRadiusPixels, name);
                ValidateRadius(FindNamedImage(panel, "WarmInsetOutline"),
                    WarmPaperUiGeometry.RowRadiusPixels, name + " outline");
            }
        }

        private static void ValidateRadius(Image image, float expectedPixels, string description)
        {
            Require(image != null && image.type == Image.Type.Sliced,
                description + " must use a sliced Warm Paper image.");
            var authoredMultiplier = image.pixelsPerUnitMultiplier;
            WarmPaperUiGeometry.ApplySlicedRadius(image, expectedPixels, 1f);
            Require(Mathf.Abs(WarmPaperUiGeometry.EstimateVisualRadius(image, 1f) - expectedPixels) <= 0.25f,
                description + $" cannot resolve its {expectedPixels}px authored radius.");

            const float tabletCanvasScale = 1024f / 360f;
            WarmPaperUiGeometry.ApplySlicedRadius(image, expectedPixels, tabletCanvasScale);
            Require(Mathf.Abs(WarmPaperUiGeometry.EstimateVisualRadius(image, tabletCanvasScale) -
                              expectedPixels) <= 0.25f,
                description + $" does not preserve its {expectedPixels}px radius at tablet scale.");
            image.pixelsPerUnitMultiplier = authoredMultiplier;
        }

        private static Image FindNamedImage(Transform root, string objectName)
        {
            if (root == null) return null;
            return root.GetComponentsInChildren<Image>(true)
                .FirstOrDefault(image => string.Equals(image.name, objectName, StringComparison.Ordinal));
        }

        private static Transform FindNamedTransform(Transform root, string objectName)
        {
            if (root == null) return null;
            return root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(item => string.Equals(item.name, objectName, StringComparison.Ordinal));
        }

        private static void ValidateReachableNavigation(string viewName, IReadOnlyCollection<Selectable> selectables)
        {
            var expected = new HashSet<Selectable>(selectables);
            var visited = new HashSet<Selectable>();
            var queue = new Queue<Selectable>();
            queue.Enqueue(selectables.First());
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (current == null || !expected.Contains(current) || !visited.Add(current)) continue;
                var navigation = current.navigation;
                Require(navigation.mode == Navigation.Mode.Explicit,
                    HierarchyPath(current.transform) + " must use explicit navigation.");
                foreach (var next in new[]
                         {
                             navigation.selectOnUp, navigation.selectOnDown,
                             navigation.selectOnLeft, navigation.selectOnRight
                         })
                    if (next != null && expected.Contains(next) && !visited.Contains(next))
                        queue.Enqueue(next);
            }
            Require(visited.SetEquals(expected),
                viewName + " navigation does not reach: " +
                string.Join(", ", expected.Except(visited).Select(item => item.name)));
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

        private static string ReceiptValue(string value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? "empty"
                : value.Replace('\r', ' ').Replace('\n', ' ').Replace('=', ':');
        }

        private static void WriteEvidence(IEnumerable<string> lines)
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, EvidenceRelativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? throw new InvalidOperationException(
                "Responsive UI evidence directory is unavailable."));
            File.WriteAllLines(path, lines);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
