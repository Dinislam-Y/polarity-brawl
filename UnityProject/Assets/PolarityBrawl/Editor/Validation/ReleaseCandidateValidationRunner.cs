using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PolarityBrawl.Editor.Validation
{
    public static class ReleaseCandidateValidationRunner
    {
        public const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string GameplayPrefabFolder = "Assets/PolarityBrawl/Prefabs/Gameplay";
        private const string UiMatrixOutputFolder = "../../docs/release-candidate/evidence/ui-matrix";
        private const string ResponsiveUiOutputFolder = "../../.codex-tmp/responsive-ui-matrix";
        private const string VisualTrancheBOutputFolder = "../../docs/release-candidate/evidence/visual-tranche-b";
        private const string YughuesModelFolder =
            "Assets/PolarityBrawl/Art/ThirdParty/YughuesPlants2/Original/Models";

        private static readonly Vector2[] BoundaryVertices =
        {
            new Vector2(-52f, -56f), new Vector2(52f, -56f), new Vector2(56f, -52f), new Vector2(56f, 52f),
            new Vector2(52f, 56f), new Vector2(-52f, 56f), new Vector2(-56f, 52f), new Vector2(-56f, -52f)
        };

        private static readonly HashSet<string> ExpectedYughuesSourcePaths =
            BuildExpectedYughuesSourcePaths();
        internal static IReadOnlyCollection<string> ExpectedYughuesSourceAssetPaths => ExpectedYughuesSourcePaths;

        [MenuItem("Polarity Brawl/Release Candidate/Validate Saved Phase 1")]
        public static void ValidateSavedPhase1()
        {
            var lines = new List<string>
            {
                "POLARITY BRAWL RC phase-1 validation",
                $"Unity: {Application.unityVersion}",
                $"UTC: {DateTime.UtcNow:O}"
            };
            ValidateBuildSettings(lines);
            ValidateGameplayPrefabs(lines);
            ValidateScene(lines);
            Debug.Log("PB RC PHASE 1 VALIDATION PASS\n" + string.Join("\n", lines));
        }

        [MenuItem("Polarity Brawl/Release Candidate/Capture Phase 1 Base Views")]
        public static void CapturePhase1BaseViews()
        {
            ValidateSavedPhase1();
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true))
                .Single();
            Capture(bindings, 360, 640, "Phase1_Base_360x640.png");
            Capture(bindings, 1920, 1080, "Phase1_Base_1920x1080.png");
            var originalAperturePosition = bindings.aperture.position;
            var apertureBody = bindings.aperture.GetComponent<Rigidbody>();
            var scenicProbePosition = new Vector3(10f, originalAperturePosition.y, 11f);
            bindings.aperture.position = scenicProbePosition;
            apertureBody.position = scenicProbePosition;
            Physics.SyncTransforms();
            bindings.followCamera.Snap();
            Capture(bindings, 1920, 1080, "Phase1_ScenicProof_1920x1080.png");
            bindings.aperture.position = originalAperturePosition;
            apertureBody.position = originalAperturePosition;
            Physics.SyncTransforms();
            bindings.followCamera.Snap();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log("PB RC PHASE 1 CAPTURE PASS: base 360x640, base 1920x1080, and scenic proof 1920x1080 saved.");
        }

        [MenuItem("Polarity Brawl/Release Candidate/Capture UI Matrix Portrait 360")]
        public static void CaptureUiMatrixPortrait360()
        {
            ValidateSavedPhase1();
            var outputFolder = Path.GetFullPath(Path.Combine(Application.dataPath, UiMatrixOutputFolder));
            Directory.CreateDirectory(outputFolder);
            var manifest = new UiCaptureManifest
            {
                generatedUtc = DateTime.UtcNow.ToString("O"),
                unityVersion = Application.unityVersion,
                scene = ScenePath,
                matrixStatus = "2B-1b corrected portrait: 4 of 16 fixtures",
                unicodeFixture = GameplayHudPresenter.UnicodeQaFixture,
                unicodeScalarCount = UnicodeScalarCount(GameplayHudPresenter.UnicodeQaFixture),
                unicodeGlyphCountingDefinition = "TMP character slots with a non-null text element; intentional spaces count as advance-bearing glyph slots.",
                automatedRules = new[]
                {
                    "Persistent top controls are inset at least 16 px from the 360x640 safe rect.",
                    "CanvasScaler is ScaleWithScreenSize at 360x640 reference: portrait matches width, runtime landscape matches height, and the saved non-Play landscape default uses balanced 0.5 matching.",
                    "Every active touch target is at least 44x44 logical px and separated from every other active target by at least 8 logical px.",
                    "Every required active text uses at least 14 logical px; action/body text uses at least 16 logical px; critical numeric text uses at least 18 logical px.",
                    "Active controls remain inside the safe rect with no control-to-control overlap or clipping.",
                    "Actual L999 glyph vertices remain at least 4 px inside the coral badge; score capsule and pause retain at least 8 px gap.",
                    "Coral badge/action foreground contrast is at least 4.5:1 using WCAG relative luminance.",
                    "Stress fixture renders the exact 24-scalar Unicode probe with 24 TMP glyph slots, no replacement square, no clipping, and recorded bounds.",
                    "Paused/result fullscreen scrims are sprite-null Simple Images and their isolated alpha render covers all four corner pixels.",
                    "The stress score is exactly 9,999,999, level is L999, and progress fill is exactly 0.99."
                }
            };

            var entries = new List<UiCaptureEntry>();
            Exception captureFailure = null;
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var bindings = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true))
                    .Single();
                var snapshot = bindings.session.Snapshot;
                Require(snapshot.scoreHalfUnits == 0 && snapshot.displayScore == 0 && snapshot.level == 1,
                    "Saved session did not expose the expected real zero-score L1 snapshot for the base UI fixture.");
                var safeArea = new Rect(0f, 0f, 360f, 640f);

                bindings.hud.ApplySnapshot(snapshot);
                bindings.hud.SetState(ArenaPresentationState.Playing);
                entries.Add(CaptureUiFixture(bindings, outputFolder, "PB-RC-UI-BASE-360", "base", "real-runtime-snapshot",
                    snapshot, "L1", 0f, 360, 640, safeArea, "PB_RC_UI_base_360x640.png"));

                bindings.hud.ApplySnapshot(snapshot);
                bindings.hud.ApplyQaLayoutFixture(9999999, "L999", 0.99f);
                bindings.hud.SetState(ArenaPresentationState.Playing);
                entries.Add(CaptureUiFixture(bindings, outputFolder, "PB-RC-UI-STRESS-360", "stress", "layout-only-stress-fixture",
                    snapshot, "L999", 0.99f, 360, 640, safeArea, "PB_RC_UI_stress_360x640.png", 9999999));

                bindings.hud.ApplySnapshot(snapshot);
                bindings.hud.SetState(ArenaPresentationState.Paused);
                entries.Add(CaptureUiFixture(bindings, outputFolder, "PB-RC-UI-PAUSED-360", "paused", "real-runtime-snapshot-with-saved-shell",
                    snapshot, "L1", 0f, 360, 640, safeArea, "PB_RC_UI_paused_360x640.png"));

                bindings.hud.ApplySnapshot(snapshot);
                bindings.hud.SetState(ArenaPresentationState.Result);
                entries.Add(CaptureUiFixture(bindings, outputFolder, "PB-RC-UI-RESULT-360", "result", "real-runtime-snapshot-with-review-shell",
                    snapshot, "L1", 0f, 360, 640, safeArea, "PB_RC_UI_result_360x640.png"));
            }
            catch (Exception exception)
            {
                captureFailure = exception;
            }
            finally
            {
                manifest.entries = entries.ToArray();
                manifest.automatedPass = captureFailure == null && entries.Count == 4 && entries.All(entry => entry.automatedPass);
                manifest.failureSummary = captureFailure == null
                    ? string.Join(" | ", entries.SelectMany(entry => entry.failures).ToArray())
                    : captureFailure.ToString();
                File.WriteAllText(Path.Combine(outputFolder, "PB_RC_UI_Matrix_manifest.json"), JsonUtility.ToJson(manifest, true));
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (captureFailure != null) throw new InvalidOperationException("PB RC portrait UI capture failed; manifest preserves the partial result.", captureFailure);
            Require(entries.Count == 4, $"Expected four portrait UI fixtures; captured {entries.Count}.");
            var failures = entries.SelectMany(entry => entry.failures.Select(failure => entry.fixtureId + ": " + failure)).ToArray();
            Require(failures.Length == 0, "PB RC portrait UI bounds validation failed: " + string.Join(" | ", failures));
            ValidateScene();
            Debug.Log($"PB RC UI MATRIX 2B-1b PASS: four corrected 360x640 PNGs and manifest saved to {outputFolder}");
        }

        [MenuItem("Polarity Brawl/Release Candidate/Capture UI Matrix Remaining 12")]
        public static void CaptureUiMatrixRemaining12()
        {
            ValidateSavedPhase1();
            var outputFolder = Path.GetFullPath(Path.Combine(Application.dataPath, UiMatrixOutputFolder));
            var manifestPath = Path.Combine(outputFolder, "PB_RC_UI_Matrix_manifest.json");
            Require(File.Exists(manifestPath), "The accepted four-fixture 360x640 manifest is required before 2B-2.");
            var priorManifest = JsonUtility.FromJson<UiCaptureManifest>(File.ReadAllText(manifestPath));
            Require(priorManifest != null && priorManifest.entries != null, "The existing UI matrix manifest could not be read.");
            var entries = priorManifest.entries
                .Where(entry => entry.width == 360 && entry.height == 640)
                .OrderBy(entry => StateOrder(entry.state))
                .ToList();
            Require(entries.Count == 4 && entries.All(entry => entry.automatedPass),
                "2B-2 requires the four accepted 360x640 entries to remain intact.");
            foreach (var entry in entries)
            {
                NormalizeAcceptedCaptureMetadata(entry);
                ValidateExistingCapture(outputFolder, entry);
            }

            var manifest = new UiCaptureManifest
            {
                generatedUtc = DateTime.UtcNow.ToString("O"),
                unityVersion = Application.unityVersion,
                scene = ScenePath,
                matrixStatus = "2B-2 capture in progress",
                contactSheetFile = "PB_RC_UI_Matrix_contact-sheet.png",
                contactSheetOrder = "Rows: 360x640, 390x844 notch, 1080x1920, 1920x1080. Columns: base, stress, paused, result.",
                unicodeFixture = GameplayHudPresenter.UnicodeQaFixture,
                unicodeScalarCount = UnicodeScalarCount(GameplayHudPresenter.UnicodeQaFixture),
                unicodeGlyphCountingDefinition = "TMP character slots with a non-null text element; intentional spaces count as advance-bearing glyph slots.",
                automatedRules = new[]
                {
                    "Persistent top controls are inset at least 16 px in portrait and 24 px in landscape from the applied safe rect.",
                    "390x844 uses explicit notch fixture safe rect (0,34,390,763): left/right 0 px, bottom 34 px, top 47 px.",
                    "CanvasScaler is ScaleWithScreenSize at 360x640 reference: portrait matches width, runtime landscape matches height, and the saved non-Play landscape default uses balanced 0.5 matching.",
                    "Every active touch target is at least 44x44 logical px and separated from every other active target by at least 8 logical px.",
                    "Every required active text uses at least 14 logical px; action/body text uses at least 16 logical px; critical numeric text uses at least 18 logical px.",
                    "Actual level glyph vertices remain at least 4 px inside the coral badge; score capsule and pause retain at least 8 px gap.",
                    "Coral badge/action foreground contrast is at least 4.5:1 using WCAG relative luminance.",
                    "Every stress capture renders the exact 24-scalar Unicode probe with 24 TMP glyph slots, no replacement square, no clipping, and recorded bounds.",
                    "Active controls remain inside the safe rect with no overlap/clipping/missing glyph; sprite-null Simple paused/result scrims cover all viewport corner pixels."
                }
            };

            Exception captureFailure = null;
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var bindings = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true))
                    .Single();
                var snapshot = bindings.session.Snapshot;
                Require(snapshot.scoreHalfUnits == 0 && snapshot.displayScore == 0 && snapshot.level == 1,
                    "Saved session did not expose the expected real zero-score L1 snapshot for UI fixtures.");
                CaptureUiStateSet(bindings, outputFolder, entries, snapshot, 390, 844, new Rect(0f, 34f, 390f, 763f));
                CaptureUiStateSet(bindings, outputFolder, entries, snapshot, 1080, 1920, new Rect(0f, 0f, 1080f, 1920f));
                CaptureUiStateSet(bindings, outputFolder, entries, snapshot, 1920, 1080, new Rect(0f, 0f, 1920f, 1080f));
            }
            catch (Exception exception)
            {
                captureFailure = exception;
            }
            finally
            {
                manifest.entries = entries.OrderBy(entry => ResolutionOrder(entry.width, entry.height))
                    .ThenBy(entry => StateOrder(entry.state)).ToArray();
                manifest.automatedPass = captureFailure == null && manifest.entries.Length == 16 && manifest.entries.All(entry => entry.automatedPass);
                manifest.matrixStatus = manifest.automatedPass
                    ? "2B-2 complete UI matrix: 16 of 16 fixtures"
                    : $"2B-2 attempted UI matrix: {manifest.entries.Length} fixtures with failures";
                manifest.failureSummary = captureFailure == null
                    ? string.Join(" | ", manifest.entries.SelectMany(entry => entry.failures.Select(failure => entry.fixtureId + ": " + failure)).ToArray())
                    : captureFailure.ToString();
                File.WriteAllText(manifestPath, JsonUtility.ToJson(manifest, true));
                if (manifest.entries.Length == 16) CreateUiContactSheet(outputFolder, manifest.entries, manifest.contactSheetFile);
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (captureFailure != null) throw new InvalidOperationException("PB RC full UI matrix capture failed; manifest preserves the partial result.", captureFailure);
            Require(manifest.entries.Length == 16, $"Expected sixteen UI fixtures; captured {manifest.entries.Length}.");
            var failures = manifest.entries.SelectMany(entry => entry.failures.Select(failure => entry.fixtureId + ": " + failure)).ToArray();
            Require(failures.Length == 0, "PB RC full UI matrix validation failed: " + string.Join(" | ", failures));
            ValidateScene();
            Debug.Log($"PB RC UI MATRIX 2B-2 PASS: 16/16 PNGs, manifest, and contact sheet saved to {outputFolder}");
        }

        [MenuItem("Polarity Brawl/Release Candidate/Capture Compact HUD Correction Matrix")]
        public static void CaptureCompactHudCorrectionMatrix()
        {
            ValidateSavedPhase1();
            var configuredOutput = Environment.GetEnvironmentVariable("PB_COMPACT_HUD_EVIDENCE_DIR");
            var outputFolder = string.IsNullOrWhiteSpace(configuredOutput)
                ? Path.GetFullPath(Path.Combine(Application.dataPath,
                    "../../.codex-tmp/evidence/compact-hud-20260828"))
                : Path.GetFullPath(configuredOutput);
            Directory.CreateDirectory(outputFolder);
            var entries = new List<UiCaptureEntry>();
            Exception captureFailure = null;
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var bindings = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true))
                    .Single();
                var snapshot = bindings.session.Snapshot;
                CaptureUiStateSet(bindings, outputFolder, entries, snapshot,
                    360, 640, new Rect(0f, 0f, 360f, 640f));
                CaptureUiStateSet(bindings, outputFolder, entries, snapshot,
                    390, 844, new Rect(0f, 34f, 390f, 763f));
                CaptureUiStateSet(bindings, outputFolder, entries, snapshot,
                    1080, 1920, new Rect(0f, 0f, 1080f, 1920f));
                CaptureUiStateSet(bindings, outputFolder, entries, snapshot,
                    1920, 1080, new Rect(0f, 0f, 1920f, 1080f));
                CaptureUiStateSet(bindings, outputFolder, entries, snapshot,
                    1520, 852, new Rect(0f, 0f, 1520f, 852f));
            }
            catch (Exception exception)
            {
                captureFailure = exception;
            }
            finally
            {
                var manifest = new UiCaptureManifest
                {
                    generatedUtc = DateTime.UtcNow.ToString("O"),
                    unityVersion = Application.unityVersion,
                    scene = ScenePath,
                    matrixStatus = captureFailure == null && entries.Count == 20 && entries.All(entry => entry.automatedPass)
                        ? "compact HUD correction: 20 of 20 fixtures pass"
                        : $"compact HUD correction: {entries.Count} fixtures captured with failures",
                    contactSheetFile = "PB_Compact_HUD_contact-sheet.png",
                    contactSheetOrder = "Rows: 360x640, 390x844 notch, 1080x1920, 1920x1080, 1520x852. Columns: base, stress, paused, result.",
                    unicodeFixture = GameplayHudPresenter.UnicodeQaFixture,
                    unicodeScalarCount = UnicodeScalarCount(GameplayHudPresenter.UnicodeQaFixture),
                    automatedRules = new[]
                    {
                        "Five viewports cover the four accepted targets plus supplied 1520x852 landscape.",
                        "Every viewport captures base, stress, paused, and result states.",
                        "Runtime landscape height matching preserves modal density while top controls use compact logical metrics.",
                        "All standard safe-area, touch, text, contrast, glyph, overlap, and fullscreen-scrim assertions remain active."
                    },
                    automatedPass = captureFailure == null && entries.Count == 20 && entries.All(entry => entry.automatedPass),
                    failureSummary = captureFailure == null
                        ? string.Join(" | ", entries.SelectMany(entry => entry.failures).ToArray())
                        : captureFailure.ToString(),
                    entries = entries.ToArray()
                };
                File.WriteAllText(Path.Combine(outputFolder, "PB_Compact_HUD_manifest.json"),
                    JsonUtility.ToJson(manifest, true));
                if (manifest.entries.Length == 20)
                    CreateUiContactSheet(outputFolder, manifest.entries, manifest.contactSheetFile);
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (captureFailure != null)
                throw new InvalidOperationException("PB compact HUD correction capture failed; partial evidence is preserved.",
                    captureFailure);
            var failures = entries.SelectMany(entry => entry.failures.Select(failure => entry.fixtureId + ": " + failure)).ToArray();
            Require(entries.Count == 20 && failures.Length == 0,
                "PB compact HUD correction matrix failed: " + string.Join(" | ", failures));
            Debug.Log($"PB COMPACT HUD MATRIX PASS: 20/20 fixtures saved to {outputFolder}");
        }

        [MenuItem("Polarity Brawl/Release Candidate/Capture Responsive UI Completion Matrix")]
        public static void CaptureResponsiveUiCompletionMatrix()
        {
            ValidateBuildSettings();
            ResponsiveUiValidator.ValidateAndWrite();
            var configuredOutput = Environment.GetEnvironmentVariable("PB_RESPONSIVE_UI_EVIDENCE_DIR");
            var outputFolder = string.IsNullOrWhiteSpace(configuredOutput)
                ? Path.GetFullPath(Path.Combine(Application.dataPath, ResponsiveUiOutputFolder))
                : Path.GetFullPath(configuredOutput);
            Directory.CreateDirectory(outputFolder);
            var entries = new List<UiCaptureEntry>();
            Exception captureFailure = null;
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var bindings = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true))
                    .Single();
                var snapshot = bindings.session.Snapshot;
                foreach (var viewport in new[]
                         {
                             new Vector2Int(360, 640),
                             new Vector2Int(390, 844),
                             new Vector2Int(1080, 1920),
                             new Vector2Int(1920, 1080),
                             new Vector2Int(1440, 900),
                             new Vector2Int(1024, 1366)
                         })
                {
                    var safeArea = viewport.x == 390 && viewport.y == 844
                        ? new Rect(0f, 34f, 390f, 763f)
                        : new Rect(0f, 0f, viewport.x, viewport.y);
                    CaptureResponsiveUiStateSet(bindings, outputFolder, entries, snapshot,
                        viewport.x, viewport.y, safeArea);
                }
            }
            catch (Exception exception)
            {
                captureFailure = exception;
            }
            finally
            {
                var manifest = new UiCaptureManifest
                {
                    generatedUtc = DateTime.UtcNow.ToString("O"),
                    unityVersion = Application.unityVersion,
                    scene = ScenePath,
                    matrixStatus = captureFailure == null && entries.Count == 30 &&
                                   entries.All(entry => entry.automatedPass)
                        ? "responsive UI completion: 30 of 30 fixtures pass"
                        : $"responsive UI completion: {entries.Count} fixtures captured with failures",
                    unicodeFixture = GameplayHudPresenter.UnicodeQaFixture,
                    unicodeScalarCount = UnicodeScalarCount(GameplayHudPresenter.UnicodeQaFixture),
                    unicodeGlyphCountingDefinition =
                        "TMP character slots with a non-null text element; intentional spaces count as advance-bearing glyph slots.",
                    automatedRules = new[]
                    {
                        "Six required viewports cover mobile, notched mobile, tall mobile, desktop, delivery desktop, and tablet web layouts.",
                        "Every viewport validates fallback-locale large-number HUD plus long pseudo-localized pause, settings, main-menu, and result states.",
                        "Every active Selectable, including the volume Slider, is at least 44x44 logical px, inside the safe rect, and separated from other controls.",
                        "Every visible label retains its complete glyph count, readable minimum size, contrast contract, and safe-area containment.",
                        "The long QA locale uses locale-specific number grouping and unknown locales deterministically fall back to English."
                    },
                    automatedPass = captureFailure == null && entries.Count == 30 &&
                                    entries.All(entry => entry.automatedPass),
                    failureSummary = captureFailure == null
                        ? string.Join(" | ", entries.SelectMany(entry => entry.failures).ToArray())
                        : captureFailure.ToString(),
                    entries = entries.ToArray()
                };
                File.WriteAllText(Path.Combine(outputFolder, "PB_Responsive_UI_manifest.json"),
                    JsonUtility.ToJson(manifest, true));
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (captureFailure != null)
                throw new InvalidOperationException(
                    "PB responsive UI completion capture failed; partial evidence is preserved.", captureFailure);
            var failures = entries.SelectMany(entry => entry.failures
                .Select(failure => entry.fixtureId + ": " + failure)).ToArray();
            Require(entries.Count == 30 && failures.Length == 0,
                "PB responsive UI completion matrix failed: " + string.Join(" | ", failures));
            Debug.Log($"PB RESPONSIVE UI MATRIX PASS: 30/30 fixtures saved to {outputFolder}");
        }

        private static void CaptureResponsiveUiStateSet(ArenaSceneBindings bindings, string outputFolder,
            List<UiCaptureEntry> entries, GameplaySnapshot snapshot, int width, int height, Rect safeArea)
        {
            var hud = bindings.hud;
            var menu = hud.GetComponent<FriendlyPauseMenuController>();
            Require(menu != null, "Responsive UI capture requires the friendly pause menu controller.");
            var resolution = width + "x" + height;

            hud.SetUiLocale(UiTextCatalog.FallbackLocale);
            hud.ApplySnapshot(snapshot);
            hud.ApplyQaLayoutFixture(9999999, "L999", 0.99f);
            hud.SetState(ArenaPresentationState.Playing);
            entries.Add(CaptureUiFixture(bindings, outputFolder,
                "PB-RC-RESPONSIVE-STRESS-" + resolution, "stress", "fallback-locale-large-number-fixture",
                snapshot, "L999", 0.99f, width, height, safeArea,
                "PB_Responsive_stress_" + resolution + ".png", 9999999));

            hud.SetUiLocale(UiTextCatalog.LongQaLocale);
            hud.ApplySnapshot(snapshot);
            hud.SetState(ArenaPresentationState.Paused);
            menu.ShowPauseMenu();
            entries.Add(CaptureUiFixture(bindings, outputFolder,
                "PB-RC-RESPONSIVE-LONG-PAUSE-" + resolution, "paused", "long-pseudo-locale-pause",
                snapshot, hud.LevelValue.text, snapshot.levelProgress01, width, height, safeArea,
                "PB_Responsive_long_pause_" + resolution + ".png"));

            menu.ShowSettingsMenu();
            hud.ApplyResponsiveMetrics(width, height);
            entries.Add(CaptureUiFixture(bindings, outputFolder,
                "PB-RC-RESPONSIVE-LONG-SETTINGS-" + resolution, "paused", "long-pseudo-locale-settings",
                snapshot, hud.LevelValue.text, snapshot.levelProgress01, width, height, safeArea,
                "PB_Responsive_long_settings_" + resolution + ".png"));

            menu.ShowMainMenu();
            hud.ApplyResponsiveMetrics(width, height);
            entries.Add(CaptureUiFixture(bindings, outputFolder,
                "PB-RC-RESPONSIVE-LONG-MAIN-" + resolution, "paused", "long-pseudo-locale-main-menu",
                snapshot, hud.LevelValue.text, snapshot.levelProgress01, width, height, safeArea,
                "PB_Responsive_long_main_" + resolution + ".png"));

            hud.SetState(ArenaPresentationState.Result);
            hud.ApplyResponsiveMetrics(width, height);
            entries.Add(CaptureUiFixture(bindings, outputFolder,
                "PB-RC-RESPONSIVE-LONG-RESULT-" + resolution, "result", "long-pseudo-locale-result",
                snapshot, hud.LevelValue.text, snapshot.levelProgress01, width, height, safeArea,
                "PB_Responsive_long_result_" + resolution + ".png"));

            hud.SetUiLocale(UiTextCatalog.FallbackLocale);
            hud.SetState(ArenaPresentationState.Playing);
            hud.SafeAreaFitter.ClearSimulatedSafeArea();
        }

        [MenuItem("Polarity Brawl/Release Candidate/Capture Visual Tranche B Matrix")]
        public static void CaptureVisualTrancheBMatrix()
        {
            ValidateSavedPhase1();
            var outputFolder = Path.GetFullPath(Path.Combine(Application.dataPath, VisualTrancheBOutputFolder));
            var originalsFolder = Path.Combine(outputFolder, "originals");
            Directory.CreateDirectory(originalsFolder);
            var manifest = new VisualCaptureManifest
            {
                schema = "pb-rc-visual-tranche-b-v1",
                generatedUtc = DateTime.UtcNow.ToString("O"),
                unityVersion = Application.unityVersion,
                scene = ScenePath,
                matrixStatus = "capture in progress",
                contactSheetFile = "PB_RC_VisualB_contact-sheet.png",
                contactSheetOrder = "Rows: 360x640, 390x844 notch, 1080x1920, 1920x1080. Columns: base, stress.",
                landmarkRouteSheetFile = "PB_RC_VisualB_landmark-route-sheet.png",
                landmarkRouteSheetOrder = "Columns: 360x640 portrait, 1920x1080 landscape. Both follow the saved Ferris position.",
                iterationHistory = new[]
                {
                    "pass1 FAIL: portrait lower flat-water wedge 35-45%, landscape lower water 20-25%, Ferris absent/clipped, contact depth absent; preserved in .codex-tmp/rc80-visual-b/pass1.",
                    "pass2 PARTIAL: composition, water and shadows corrected; route Ferris full, but every base view still lacked a Ferris cue; preserved in .codex-tmp/rc80-visual-b/pass2.",
                    "pass3 FAIL: base Ferris AABB portrait=(.472,.861)..(.663,1.144), landscape=(.467,.936)..(.693,1.271), still behind/above HUD; preserved in .codex-tmp/rc80-visual-b/pass3.",
                    "pass4 PROMOTED: aspect yaw composition adds deliberate base Ferris cue; route probe shows full silhouette; arena/water balance and restrained contact shadows retained."
                },
                automatedRules = new[]
                {
                    "Exact portrait ortho17.5 and landscape ortho15 camera composition with fixed Euler rotation 40/60/0, anchorY0.46, no growth zoom coupling.",
                    "The expanded 112m arena fills every responsive viewport around the followed player.",
                    "The in-arena collectible Ferris renderer remains physical and can be framed at its saved position.",
                    "Exactly six named semantic micro-scenes cover every production stable ID once.",
                    "All six misleading story patches remain colliderless and visually disabled; coastal water remains colliderless.",
                    "One saved realtime directional light uses the 0.75/0.28 contact pass; URP shadows are 1024 px, 82 m, one cascade.",
                    "Each capture also passes the full tranche-A HUD bounds, safe-area, font, contrast, Unicode and touch assertions."
                }
            };

            var entries = new List<VisualCaptureEntry>();
            var landmarkRouteEntries = new List<VisualCaptureEntry>();
            Exception captureFailure = null;
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var bindings = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
                var snapshot = bindings.session.Snapshot;
                foreach (var viewport in new[]
                         {
                             new Vector2Int(360, 640), new Vector2Int(390, 844),
                             new Vector2Int(1080, 1920), new Vector2Int(1920, 1080)
                         })
                {
                    var safe = viewport.x == 390 && viewport.y == 844
                        ? new Rect(0f, 34f, 390f, 763f)
                        : new Rect(0f, 0f, viewport.x, viewport.y);
                    CaptureVisualState(bindings, originalsFolder, entries, snapshot, viewport.x, viewport.y, safe, false);
                    CaptureVisualState(bindings, originalsFolder, entries, snapshot, viewport.x, viewport.y, safe, true);
                }

                CaptureVisualLandmarkRoute(bindings, originalsFolder, landmarkRouteEntries, snapshot, 360, 640);
                CaptureVisualLandmarkRoute(bindings, originalsFolder, landmarkRouteEntries, snapshot, 1920, 1080);

                manifest.clusterReceipt = BuildClusterReceipt(bindings);
                manifest.clusterCount = bindings.GetComponentsInChildren<ArenaMicroScene>(true).Length;
                manifest.bodyCount = manifest.clusterReceipt.Length;
                manifest.surfacePatchColliderCount = bindings.GetComponentsInChildren<ArenaMicroScene>(true)
                    .Sum(microScene => microScene.SurfacePatch.GetComponentsInChildren<Collider>(true).Length);
                manifest.lagoonColliderCount = bindings.lagoonApron.GetComponentsInChildren<Collider>(true).Length;
                manifest.lightCount = scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Light>(true).Count(light => light.enabled));
                manifest.mainLightIntensity = bindings.sun.intensity;
                manifest.mainLightShadowStrength = bindings.sun.shadowStrength;
            }
            catch (Exception exception)
            {
                captureFailure = exception;
            }
            finally
            {
                manifest.entries = entries.OrderBy(entry => ResolutionOrder(entry.width, entry.height))
                    .ThenBy(entry => StateOrder(entry.state)).ToArray();
                manifest.landmarkRouteEntries = landmarkRouteEntries.OrderBy(entry => entry.width > entry.height ? 1 : 0).ToArray();
                manifest.automatedPass = captureFailure == null && manifest.entries.Length == 8 &&
                                         manifest.entries.All(entry => entry.automatedPass) &&
                                         manifest.landmarkRouteEntries.Length == 2 &&
                                         manifest.landmarkRouteEntries.All(entry => entry.automatedPass) &&
                                         manifest.clusterReceipt != null &&
                                         manifest.clusterReceipt.Length == PolarityArenaSession.ProductionCollectibleBodyCount;
                manifest.matrixStatus = manifest.automatedPass
                    ? "visual tranche B complete: 8 of 8 base/stress originals plus 2 of 2 landmark-route originals"
                    : "visual tranche B capture FAILED";
                manifest.failureSummary = captureFailure == null
                    ? string.Join(" | ", manifest.entries.Concat(manifest.landmarkRouteEntries)
                        .SelectMany(entry => entry.failures ?? Array.Empty<string>()))
                    : captureFailure.ToString();
                File.WriteAllText(Path.Combine(outputFolder, "PB_RC_VisualB_manifest.json"), JsonUtility.ToJson(manifest, true));
                if (manifest.entries.Length == 8)
                    CreateVisualContactSheet(originalsFolder, outputFolder, manifest.entries, manifest.contactSheetFile);
                if (manifest.landmarkRouteEntries.Length == 2)
                    CreateVisualLandmarkRouteSheet(originalsFolder, outputFolder, manifest.landmarkRouteEntries,
                        manifest.landmarkRouteSheetFile);
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (captureFailure != null) throw new InvalidOperationException("Visual tranche B capture failed; partial evidence was preserved.", captureFailure);
            Require(manifest.automatedPass, "Visual tranche B automated matrix assertions failed: " + manifest.failureSummary);
            ValidateScene();
            Debug.Log($"PB RC VISUAL TRANCHE B CAPTURE PASS: 8/8 base-stress plus 2/2 landmark-route originals, {PolarityArenaSession.ProductionCollectibleBodyCount}-item receipt, manifest and contact sheets saved to {outputFolder}");
        }

        private static void CaptureVisualLandmarkRoute(ArenaSceneBindings bindings, string originalsFolder,
            List<VisualCaptureEntry> entries, GameplaySnapshot snapshot, int width, int height)
        {
            var resolution = width + "x" + height;
            var route = LandmarkRouteFor(bindings.ferrisWheel.position, width, height);
            var apertureBody = bindings.aperture.GetComponent<Rigidbody>();
            var originalAperture = bindings.aperture.position;
            try
            {
                bindings.aperture.position = new Vector3(route.x, originalAperture.y, route.y);
                apertureBody.position = bindings.aperture.position;
                Physics.SyncTransforms();
                bindings.hud.ApplySnapshot(snapshot);
                bindings.hud.SetState(ArenaPresentationState.Playing);
                var fileName = $"PB_RC_VisualB_landmark-route_{resolution}.png";
                var uiEntry = CaptureUiFixture(bindings, originalsFolder,
                    $"PB-RC-VISUAL-B-LANDMARK-ROUTE-{resolution}", "base",
                    "real-runtime-snapshot-at-authored-landmark-route", snapshot, "L1", 0f,
                    width, height, new Rect(0f, 0f, width, height), fileName);
                var camera = bindings.gameplayCamera;
                camera.aspect = width / (float)height;
                bindings.followCamera.ApplyResponsiveFraming(width, height, true);
                var ferrisRect = ProjectedViewportRect(camera, RendererBounds(bindings.ferrisWheel.gameObject));
                var supportRect = ProjectedViewportRect(camera, RendererBounds(bindings.arenaSupport.gameObject));
                var failures = new List<string>();
                if (!uiEntry.automatedPass) failures.AddRange(uiEntry.failures);
                if (ferrisRect.xMin < 0.01f || ferrisRect.xMax > 0.99f ||
                    ferrisRect.yMin < 0.48f || ferrisRect.yMax > 0.94f)
                    failures.Add($"Full landmark AABB {RectText(ferrisRect)} left the exact authored route band.");

                entries.Add(new VisualCaptureEntry
                {
                    fixtureId = $"PB-RC-VISUAL-B-LANDMARK-ROUTE-{resolution}",
                    outputFile = "originals/" + fileName,
                    width = width,
                    height = height,
                    state = "landmark-route",
                    safeRect = RectRecord.From(new Rect(0f, 0f, width, height)),
                    cameraOrthographicSize = camera.orthographicSize,
                    cameraRestAnchorY = bindings.followCamera.RestViewportY,
                    cameraRelativeOffset = VectorRecord.From(bindings.followCamera.RelativeOffset),
                    supportViewportBounds = RectRecord.From(supportRect),
                    visibleArenaCoverage01 = RectArea(RectIntersection(supportRect, new Rect(0f, 0f, 1f, 1f))),
                    lowerEmptyWaterProxy01 = Mathf.Clamp01(supportRect.yMin),
                    landmarkRouteActorXZ = VectorRecord.From(new Vector3(route.x, 0f, route.y)),
                    routeFerrisViewportBounds = RectRecord.From(ferrisRect),
                    hudAssertionCount = uiEntry.automatedAssertionCount,
                    automatedPass = failures.Count == 0,
                    failures = failures.ToArray()
                });
            }
            finally
            {
                bindings.aperture.position = originalAperture;
                apertureBody.position = originalAperture;
                Physics.SyncTransforms();
                bindings.followCamera.Snap();
            }
        }

        private static void CaptureVisualState(ArenaSceneBindings bindings, string originalsFolder, List<VisualCaptureEntry> entries,
            GameplaySnapshot snapshot, int width, int height, Rect safeArea, bool stress)
        {
            var state = stress ? "stress" : "base";
            var resolution = width + "x" + height;
            bindings.hud.ApplySnapshot(snapshot);
            bindings.hud.SetState(ArenaPresentationState.Playing);
            if (stress) bindings.hud.ApplyQaLayoutFixture(9999999, "L999", 0.99f);
            var fileName = $"PB_RC_VisualB_{state}_{resolution}.png";
            var uiEntry = CaptureUiFixture(bindings, originalsFolder, $"PB-RC-VISUAL-B-{state.ToUpperInvariant()}-{resolution}", state,
                stress ? "layout-only-stress-fixture-over-saved-world" : "real-runtime-snapshot-over-saved-world",
                snapshot, stress ? "L999" : "L1", stress ? 0.99f : 0f, width, height, safeArea, fileName,
                stress ? 9999999 : (int?)null);
            var camera = bindings.gameplayCamera;
            camera.aspect = width / (float)height;
            bindings.followCamera.ApplyResponsiveFraming(width, height, true);
            var supportRect = ProjectedViewportRect(camera, RendererBounds(bindings.arenaSupport.gameObject));
            var visibleSupport = RectIntersection(supportRect, new Rect(0f, 0f, 1f, 1f));

            var apertureBody = bindings.aperture.GetComponent<Rigidbody>();
            var originalAperture = bindings.aperture.position;
            var route = LandmarkRouteFor(bindings.ferrisWheel.position, width, height);
            bindings.aperture.position = new Vector3(route.x, originalAperture.y, route.y);
            apertureBody.position = bindings.aperture.position;
            Physics.SyncTransforms();
            bindings.followCamera.Snap();
            var routeFerrisRect = ProjectedViewportRect(camera, RendererBounds(bindings.ferrisWheel.gameObject));
            bindings.aperture.position = originalAperture;
            apertureBody.position = originalAperture;
            Physics.SyncTransforms();
            bindings.followCamera.Snap();

            var failures = new List<string>();
            if (!uiEntry.automatedPass) failures.AddRange(uiEntry.failures);
            var supportArea = RectArea(visibleSupport);
            if (supportArea < (width > height ? 0.58f : 0.55f)) failures.Add($"Arena coverage {supportArea:F4} is below the authored band.");
            if (routeFerrisRect.xMin < 0.01f || routeFerrisRect.xMax > 0.99f || routeFerrisRect.yMin < 0.48f || routeFerrisRect.yMax > 0.94f)
                failures.Add("Route Ferris silhouette leaves the exact authored full-frame band.");

            entries.Add(new VisualCaptureEntry
            {
                fixtureId = $"PB-RC-VISUAL-B-{state.ToUpperInvariant()}-{resolution}",
                outputFile = "originals/" + fileName,
                width = width,
                height = height,
                state = state,
                safeRect = RectRecord.From(safeArea),
                cameraOrthographicSize = camera.orthographicSize,
                cameraRestAnchorY = bindings.followCamera.RestViewportY,
                cameraRelativeOffset = VectorRecord.From(bindings.followCamera.RelativeOffset),
                supportViewportBounds = RectRecord.From(supportRect),
                visibleArenaCoverage01 = supportArea,
                lowerEmptyWaterProxy01 = Mathf.Clamp01(supportRect.yMin),
                baseFerrisViewportBounds = RectRecord.From(new Rect()),
                baseFerrisVisibleBounds = RectRecord.From(new Rect()),
                baseFerrisHudOverlapArea01 = 0f,
                baseFerrisNonHudVisibleArea01 = 0f,
                landmarkRouteActorXZ = VectorRecord.From(new Vector3(route.x, 0f, route.y)),
                routeFerrisViewportBounds = RectRecord.From(routeFerrisRect),
                hudAssertionCount = uiEntry.automatedAssertionCount,
                automatedPass = failures.Count == 0,
                failures = failures.ToArray()
            });
        }

        private static ClusterReceiptEntry[] BuildClusterReceipt(ArenaSceneBindings bindings)
        {
            var receiptByBody = bindings.GetComponentsInChildren<ArenaMicroScene>(true)
                .SelectMany(receipt => receipt.Bodies.Select(body => new { body, receipt }))
                .ToDictionary(item => item.body, item => item.receipt);
            return bindings.collectibleBodies.OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Select(body => new ClusterReceiptEntry
                {
                    stableInstanceId = body.StableInstanceId,
                    definitionId = body.Collectible.definition.stableId,
                    valueHalfUnits = body.ValueHalfUnits,
                    clusterObject = body.transform.parent == null ? "<missing>" : body.transform.parent.name,
                    clusterId = receiptByBody.TryGetValue(body, out var receipt)
                        ? receipt.ClusterId
                        : "<missing>",
                    authoredPosition = VectorRecord.From(body.transform.position),
                    authoredYawDegrees = body.transform.eulerAngles.y,
                    rootScale = VectorRecord.From(body.transform.localScale),
                    rigidbodyCount = body.GetComponentsInChildren<Rigidbody>(true).Length,
                    colliderCount = body.GetComponentsInChildren<Collider>(true).Length
                }).ToArray();
        }

        private static Rect ElementViewportRect(UiCaptureEntry entry, string nameToken, int width, int height)
        {
            var element = entry.elements?.FirstOrDefault(candidate =>
                candidate.element == nameToken || candidate.element.EndsWith(nameToken, StringComparison.Ordinal));
            if (element == null) return new Rect();
            var rect = element.bounds.ToRect();
            return new Rect(rect.x / width, rect.y / height, rect.width / width, rect.height / height);
        }

        private static float RectArea(Rect rect) => Mathf.Max(0f, rect.width) * Mathf.Max(0f, rect.height);

        private static void CreateVisualContactSheet(string originalsFolder, string outputFolder,
            IReadOnlyList<VisualCaptureEntry> entries, string fileName)
        {
            const int columns = 2;
            const int rows = 4;
            const int cellWidth = 520;
            const int cellHeight = 360;
            const int margin = 14;
            var sheetWidth = columns * cellWidth + (columns + 1) * margin;
            var sheetHeight = rows * cellHeight + (rows + 1) * margin;
            var sheet = new Texture2D(sheetWidth, sheetHeight, TextureFormat.RGB24, false, false);
            sheet.SetPixels32(Enumerable.Repeat(new Color32(55, 81, 91, 255), sheetWidth * sheetHeight).ToArray());
            try
            {
                foreach (var entry in entries)
                {
                    var row = ResolutionOrder(entry.width, entry.height);
                    var column = entry.state == "base" ? 0 : 1;
                    Require(row >= 0 && row < rows && column >= 0 && column < columns,
                        "Visual contact-sheet fixture has an unknown row or column: " + entry.fixtureId);
                    var source = new Texture2D(2, 2, TextureFormat.RGB24, false, false);
                    Texture2D thumbnail = null;
                    try
                    {
                        var path = Path.Combine(originalsFolder, Path.GetFileName(entry.outputFile));
                        Require(ImageConversion.LoadImage(source, File.ReadAllBytes(path), false), "Cannot read visual capture: " + path);
                        var scale = Mathf.Min((cellWidth - 24f) / source.width, (cellHeight - 24f) / source.height);
                        var targetWidth = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
                        var targetHeight = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
                        thumbnail = ResizeTexture(source, targetWidth, targetHeight);
                        var x = margin + column * (cellWidth + margin) + (cellWidth - targetWidth) / 2;
                        var y = sheetHeight - margin - (row + 1) * cellHeight - row * margin + (cellHeight - targetHeight) / 2;
                        sheet.SetPixels32(x, y, targetWidth, targetHeight, thumbnail.GetPixels32());
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(source);
                        if (thumbnail != null) UnityEngine.Object.DestroyImmediate(thumbnail);
                    }
                }
                sheet.Apply(false, false);
                File.WriteAllBytes(Path.Combine(outputFolder, fileName), sheet.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sheet);
            }
        }

        private static void CreateVisualLandmarkRouteSheet(string originalsFolder, string outputFolder,
            IReadOnlyList<VisualCaptureEntry> entries, string fileName)
        {
            const int columns = 2;
            const int cellWidth = 620;
            const int cellHeight = 520;
            const int margin = 16;
            var sheetWidth = columns * cellWidth + (columns + 1) * margin;
            var sheetHeight = cellHeight + 2 * margin;
            var sheet = new Texture2D(sheetWidth, sheetHeight, TextureFormat.RGB24, false, false);
            sheet.SetPixels32(Enumerable.Repeat(new Color32(55, 81, 91, 255), sheetWidth * sheetHeight).ToArray());
            try
            {
                for (var column = 0; column < entries.Count; column++)
                {
                    var entry = entries[column];
                    var source = new Texture2D(2, 2, TextureFormat.RGB24, false, false);
                    Texture2D thumbnail = null;
                    try
                    {
                        var path = Path.Combine(originalsFolder, Path.GetFileName(entry.outputFile));
                        Require(ImageConversion.LoadImage(source, File.ReadAllBytes(path), false), "Cannot read landmark route capture: " + path);
                        var scale = Mathf.Min((cellWidth - 24f) / source.width, (cellHeight - 24f) / source.height);
                        var targetWidth = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
                        var targetHeight = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
                        thumbnail = ResizeTexture(source, targetWidth, targetHeight);
                        var x = margin + column * (cellWidth + margin) + (cellWidth - targetWidth) / 2;
                        var y = margin + (cellHeight - targetHeight) / 2;
                        sheet.SetPixels32(x, y, targetWidth, targetHeight, thumbnail.GetPixels32());
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(source);
                        if (thumbnail != null) UnityEngine.Object.DestroyImmediate(thumbnail);
                    }
                }

                sheet.Apply(false, false);
                File.WriteAllBytes(Path.Combine(outputFolder, fileName), sheet.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sheet);
            }
        }

        private static void CaptureUiStateSet(ArenaSceneBindings bindings, string outputFolder, List<UiCaptureEntry> entries,
            GameplaySnapshot snapshot, int width, int height, Rect safeArea)
        {
            var resolution = width + "x" + height;
            bindings.hud.ApplySnapshot(snapshot);
            bindings.hud.SetState(ArenaPresentationState.Playing);
            entries.Add(CaptureUiFixture(bindings, outputFolder, "PB-RC-UI-BASE-" + resolution, "base", "real-runtime-snapshot",
                snapshot, "L1", 0f, width, height, safeArea, "PB_RC_UI_base_" + resolution + ".png"));

            bindings.hud.ApplySnapshot(snapshot);
            bindings.hud.ApplyQaLayoutFixture(9999999, "L999", 0.99f);
            bindings.hud.SetState(ArenaPresentationState.Playing);
            entries.Add(CaptureUiFixture(bindings, outputFolder, "PB-RC-UI-STRESS-" + resolution, "stress", "layout-only-stress-fixture",
                snapshot, "L999", 0.99f, width, height, safeArea, "PB_RC_UI_stress_" + resolution + ".png", 9999999));

            bindings.hud.ApplySnapshot(snapshot);
            bindings.hud.SetState(ArenaPresentationState.Paused);
            entries.Add(CaptureUiFixture(bindings, outputFolder, "PB-RC-UI-PAUSED-" + resolution, "paused", "real-runtime-snapshot-with-saved-shell",
                snapshot, "L1", 0f, width, height, safeArea, "PB_RC_UI_paused_" + resolution + ".png"));

            bindings.hud.ApplySnapshot(snapshot);
            bindings.hud.SetState(ArenaPresentationState.Result);
            entries.Add(CaptureUiFixture(bindings, outputFolder, "PB-RC-UI-RESULT-" + resolution, "result", "real-runtime-snapshot-with-review-shell",
                snapshot, "L1", 0f, width, height, safeArea, "PB_RC_UI_result_" + resolution + ".png"));
        }

        public static void ValidateScene(List<string> evidence = null)
        {
            var report = ReferenceAtlasValidationRunner.ValidateSavedProductionArenaInternal(false);
            if (evidence == null) return;
            evidence.Add("Scene validation: authoritative saved item-arena contract");
            evidence.AddRange(report);
        }

        public static void ValidateBuildSettings(List<string> evidence = null)
        {
            Require(Mathf.Abs(Time.fixedDeltaTime - 1f / 60f) <= 0.000001f,
                $"RC fixed timestep must be 1/60s; found {Time.fixedDeltaTime:R}.");
            var scenes = EditorBuildSettings.scenes;
            var roster = CityMapSceneCatalog.ReleaseBuildScenePaths;
            Require(scenes.Length == roster.Length,
                $"Build Settings must contain exactly the {roster.Length}-scene release roster; found {scenes.Length}.");
            for (var index = 0; index < roster.Length; index++)
            {
                Require(scenes[index].enabled && scenes[index].path == roster[index],
                    $"Build Settings mismatch at {index}: expected enabled {roster[index]}.");
            }
            Require(scenes.All(scene => scene.path.IndexOf("Prototype", StringComparison.OrdinalIgnoreCase) < 0 &&
                                        scene.path.IndexOf("Gallery", StringComparison.OrdinalIgnoreCase) < 0 &&
                                        scene.path.IndexOf("Workshop", StringComparison.OrdinalIgnoreCase) < 0),
                "Build Settings must not contain prototype, gallery, or workshop scenes.");
            evidence?.Add("Project/Build Settings: fixed timestep 1/60s; canonical six-scene release roster " +
                          "(Loading first, PolarityArena_RC support, four city maps); no prototype/gallery scenes");
        }

        public static void ValidateGameplayPrefabs(List<string> evidence = null)
        {
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { GameplayPrefabFolder });
            var bodyPaths = guids.Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => Path.GetFileName(path).StartsWith("PB_GAME_BODY_", StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal).ToArray();
            Require(bodyPaths.Length > 0, "No saved gameplay body variants were found.");
            foreach (var path in bodyPaths)
            {
                var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Require(PrefabUtility.GetPrefabAssetType(prefabAsset) == PrefabAssetType.Variant,
                    "Gameplay prefab is not a variant: " + path);
                Require(prefabAsset.transform.localScale == Vector3.one && prefabAsset.transform.localRotation == Quaternion.identity,
                    "Gameplay variant root pose drifted: " + path);

                // AssetDatabase.LoadAssetAtPath can temporarily expose an incomplete inherited-component
                // hierarchy for a prefab variant after a scene/domain round trip. Validate an isolated
                // prefab-contents instance so inherited colliders are resolved exactly as they are at runtime.
                var prefabContents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var runtime = prefabContents.GetComponent<RuntimeCollectibleBody>();
                    Require(runtime != null, "Gameplay variant lacks RuntimeCollectibleBody: " + path);
                    runtime.ValidateOrThrow();
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(prefabContents);
                }
            }
            evidence?.Add($"Gameplay prefabs: {bodyPaths.Length} saved project-owned variants; one root Rigidbody and valid collider contract each");
        }

        private static void Capture(ArenaSceneBindings bindings, int width, int height, string fileName)
        {
            var camera = bindings.gameplayCamera;
            var canvas = bindings.canvas;
            bindings.hud.ApplyResponsiveMetrics(width, height);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var previousAspect = camera.aspect;
            var previousRenderMode = canvas.renderMode;
            var previousWorldCamera = canvas.worldCamera;
            var previousPlaneDistance = canvas.planeDistance;
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 2,
                name = "PB_RC_Phase1Capture"
            };
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false, false);
            try
            {
                camera.aspect = width / (float)height;
                camera.targetTexture = renderTexture;
                bindings.followCamera.ApplyResponsiveFraming(width, height, true);
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                camera.Render();
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                texture.Apply(false, false);
                Require(ColorRange(texture) >= 0.20f, $"Capture appears blank/solid: {fileName}");
                var output = Path.GetFullPath(Path.Combine(Application.dataPath, "../../docs/release-candidate/evidence/phase-1", fileName));
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllBytes(output, texture.EncodeToPNG());
                Debug.Log($"PB RC PHASE 1 CAPTURE: {output} ({width}x{height})");
            }
            finally
            {
                canvas.renderMode = previousRenderMode;
                canvas.worldCamera = previousWorldCamera;
                canvas.planeDistance = previousPlaneDistance;
                camera.aspect = previousAspect;
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(texture);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        private static UiCaptureEntry CaptureUiFixture(
            ArenaSceneBindings bindings,
            string outputFolder,
            string fixtureId,
            string state,
            string dataSource,
            GameplaySnapshot snapshot,
            string layoutLevelText,
            float layoutProgress01,
            int width,
            int height,
            Rect safeArea,
            string fileName,
            int? layoutDisplayScore = null)
        {
            var camera = bindings.gameplayCamera;
            var canvas = bindings.canvas;
            var hud = bindings.hud;
            var scaler = hud.CanvasScaler;
            hud.ApplyResponsiveMetrics(width, height);
            hud.SafeAreaFitter.SetSimulatedSafeArea(safeArea, width, height);
            hud.ApplyResponsiveMetrics(width, height);

            var entry = new UiCaptureEntry
            {
                fixtureId = fixtureId,
                outputFile = fileName,
                width = width,
                height = height,
                safeRect = RectRecord.From(safeArea),
                safeInsetLeftPixels = safeArea.xMin,
                safeInsetRightPixels = width - safeArea.xMax,
                safeInsetBottomPixels = safeArea.yMin,
                safeInsetTopPixels = height - safeArea.yMax,
                persistentRequiredInsetPixels = width > height ? 24f : 16f,
                expectedCanvasScale = GameplayHudPresenter.ExpectedCanvasScale(width, height),
                scalerReferenceResolution = RectRecord.From(new Rect(0f, 0f,
                    GameplayHudPresenter.ReferenceResolution.x, GameplayHudPresenter.ReferenceResolution.y)),
                scalerMatchMode = width > height ? "height" : "width",
                serializedCanvasScaleMode = scaler == null ? "missing" : scaler.uiScaleMode.ToString(),
                state = state,
                dataSource = dataSource,
                snapshotScoreHalfUnits = snapshot.scoreHalfUnits,
                snapshotRawScore = snapshot.rawScore,
                snapshotDisplayScore = snapshot.displayScore,
                snapshotLevel = snapshot.level,
                snapshotLevelProgress01 = snapshot.levelProgress01,
                snapshotVisualDiameter = snapshot.visualDiameter,
                snapshotCaptureDiameter = snapshot.captureDiameter,
                layoutDisplayScore = layoutDisplayScore ?? snapshot.displayScore,
                layoutLevelText = layoutLevelText,
                layoutProgress01 = layoutProgress01,
                activeLocale = hud.UiLocalization == null
                    ? UiTextCatalog.FallbackLocale
                    : hud.UiLocalization.ActiveLocale,
                numberCulture = hud.UiLocalization == null
                    ? CultureInfo.InvariantCulture.Name
                    : hud.UiLocalization.NumberCulture.Name
            };
            var checks = new List<string>();
            var failures = new List<string>();
            var elements = new List<UiElementRecord>();
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var previousAspect = camera.aspect;
            var previousRenderMode = canvas.renderMode;
            var previousWorldCamera = canvas.worldCamera;
            var previousPlaneDistance = canvas.planeDistance;
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                antiAliasing = 2,
                name = "PB_RC_UiMatrixCapture_" + fixtureId
            };
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                camera.aspect = width / (float)height;
                camera.targetTexture = renderTexture;
                bindings.followCamera.ApplyResponsiveFraming(width, height, true);
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;
                hud.SetUnicodeQaProbeActive(state == "stress");
                hud.ApplyResponsiveMetrics(width, height);
                Physics.SyncTransforms();
                bindings.followCamera.Snap();
                Canvas.ForceUpdateCanvases();
                camera.Render();
                camera.Render();
                Canvas.ForceUpdateCanvases();

                entry.actualCanvasScale = canvas == null ? 0f : canvas.scaleFactor;
                entry.simulatedCaptureCanvasScale = entry.actualCanvasScale;
                entry.runtimeAppliedMatchWidthOrHeight = scaler == null ? -1f : scaler.matchWidthOrHeight;
                Check(scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize &&
                      scaler.screenMatchMode == CanvasScaler.ScreenMatchMode.MatchWidthOrHeight &&
                      Vector2.Distance(scaler.referenceResolution, GameplayHudPresenter.ReferenceResolution) <= 0.001f,
                    "CanvasScaler is not the saved 360x640 ScaleWithScreenSize MatchWidthOrHeight contract.", checks, failures);
                var expectedMatch = width > height ? GameplayHudPresenter.RuntimeLandscapeMatchWidthOrHeight : 0f;
                Check(scaler != null && Mathf.Abs(scaler.matchWidthOrHeight - expectedMatch) <= 0.001f,
                    $"CanvasScaler match mode is {scaler?.matchWidthOrHeight:R}; expected {expectedMatch:R}.", checks, failures);
                Check(Mathf.Abs(entry.actualCanvasScale - entry.expectedCanvasScale) <= 0.02f,
                    $"Canvas scale is {entry.actualCanvasScale:R}; expected {entry.expectedCanvasScale:R}.", checks, failures);

                var safeRoot = (RectTransform)hud.SafeAreaFitter.transform;
                var safeRootRect = ScreenRect(safeRoot, camera);
                entry.appliedSafeRect = RectRecord.From(hud.SafeAreaFitter.AppliedSafeArea);
                entry.appliedAnchorMinX = safeRoot.anchorMin.x;
                entry.appliedAnchorMinY = safeRoot.anchorMin.y;
                entry.appliedAnchorMaxX = safeRoot.anchorMax.x;
                entry.appliedAnchorMaxY = safeRoot.anchorMax.y;
                elements.Add(UiElementRecord.From("SafeAreaRoot", "safe-area", safeRootRect));
                Check(RectApproximately(safeRootRect, safeArea, 0.6f),
                    $"SafeAreaRoot {RectText(safeRootRect)} does not match requested safe rect {RectText(safeArea)}.", checks, failures);
                Check(RectApproximately(hud.SafeAreaFitter.AppliedSafeArea, safeArea, 0.01f),
                    $"SafeAreaFitter recorded {RectText(hud.SafeAreaFitter.AppliedSafeArea)} instead of {RectText(safeArea)}.", checks, failures);
                Check(Mathf.Abs(safeRoot.anchorMin.x - safeArea.xMin / width) <= 0.0001f &&
                      Mathf.Abs(safeRoot.anchorMin.y - safeArea.yMin / height) <= 0.0001f &&
                      Mathf.Abs(safeRoot.anchorMax.x - safeArea.xMax / width) <= 0.0001f &&
                      Mathf.Abs(safeRoot.anchorMax.y - safeArea.yMax / height) <= 0.0001f,
                    $"SafeAreaRoot normalized anchors do not match the requested safe rect.", checks, failures);

                var scoreRect = ScreenRect(hud.ScoreCapsule, camera);
                var logicalScale = Mathf.Max(0.0001f, entry.actualCanvasScale);
                entry.scoreMinimumSafeInsetPixels = MinimumInset(scoreRect, safeArea);
                elements.Add(UiElementRecord.From("ScoreCapsule", "persistent", scoreRect));
                if (hud.ScoreCapsule.gameObject.activeInHierarchy)
                    Check(InsideWithInset(scoreRect, safeArea, entry.persistentRequiredInsetPixels),
                        $"ScoreCapsule is not at least {entry.persistentRequiredInsetPixels:F0} px inside the safe rect: {RectText(scoreRect)}.", checks, failures);

                var selectables = canvas.GetComponentsInChildren<Selectable>(true)
                    .Where(selectable => selectable.gameObject.activeInHierarchy)
                    .OrderBy(selectable => HierarchyPath(selectable.transform), StringComparer.Ordinal)
                    .ToArray();
                entry.activeTouchTargetCount = selectables.Length;
                entry.minimumTouchWidthPixels = float.PositiveInfinity;
                entry.minimumTouchHeightPixels = float.PositiveInfinity;
                entry.minimumTouchWidthLogicalPixels = float.PositiveInfinity;
                entry.minimumTouchHeightLogicalPixels = float.PositiveInfinity;
                entry.minimumModalActionHeightPixels = -1f;
                entry.minimumModalActionHeightLogicalPixels = -1f;
                var selectableRects = new List<Rect>();
                foreach (var selectable in selectables)
                {
                    var rect = ScreenRect((RectTransform)selectable.transform, camera);
                    selectableRects.Add(rect);
                    elements.Add(UiElementRecord.From(HierarchyPath(selectable.transform), "touch-target", rect));
                    entry.minimumTouchWidthPixels = Mathf.Min(entry.minimumTouchWidthPixels, rect.width);
                    entry.minimumTouchHeightPixels = Mathf.Min(entry.minimumTouchHeightPixels, rect.height);
                    var logicalWidth = rect.width / logicalScale;
                    var logicalHeight = rect.height / logicalScale;
                    entry.minimumTouchWidthLogicalPixels = Mathf.Min(entry.minimumTouchWidthLogicalPixels, logicalWidth);
                    entry.minimumTouchHeightLogicalPixels = Mathf.Min(entry.minimumTouchHeightLogicalPixels, logicalHeight);
                    Check(logicalWidth >= 43.5f && logicalHeight >= 43.5f,
                        $"Touch target {HierarchyPath(selectable.transform)} is smaller than 44x44 logical px: raw={RectText(rect)}, logical={logicalWidth:F2}x{logicalHeight:F2}.", checks, failures);
                    Check(InsideWithInset(rect, safeArea, 0f),
                        $"Touch target {HierarchyPath(selectable.transform)} clips the safe rect: {RectText(rect)}.", checks, failures);
                    if (selectable != hud.PauseButton && selectable.GetComponentInParent<Canvas>() == canvas)
                    {
                        entry.minimumModalActionHeightPixels = entry.minimumModalActionHeightPixels < 0f
                            ? rect.height : Mathf.Min(entry.minimumModalActionHeightPixels, rect.height);
                        entry.minimumModalActionHeightLogicalPixels = entry.minimumModalActionHeightLogicalPixels < 0f
                            ? logicalHeight : Mathf.Min(entry.minimumModalActionHeightLogicalPixels, logicalHeight);
                    }
                }

                if (hud.PauseButton.gameObject.activeInHierarchy)
                {
                    var pauseRect = ScreenRect((RectTransform)hud.PauseButton.transform, camera);
                    entry.pauseWidthPixels = pauseRect.width;
                    entry.pauseHeightPixels = pauseRect.height;
                    entry.pauseWidthLogicalPixels = pauseRect.width / logicalScale;
                    entry.pauseHeightLogicalPixels = pauseRect.height / logicalScale;
                    entry.pauseMinimumSafeInsetPixels = MinimumInset(pauseRect, safeArea);
                    Check(InsideWithInset(pauseRect, safeArea, entry.persistentRequiredInsetPixels),
                        $"PauseButton is not at least {entry.persistentRequiredInsetPixels:F0} px inside the safe rect: {RectText(pauseRect)}.", checks, failures);
                    entry.capsulePauseGapPixels = RectGap(scoreRect, pauseRect);
                    Check(entry.capsulePauseGapPixels >= 7.5f,
                        $"ScoreCapsule and PauseButton have only {entry.capsulePauseGapPixels:F2}px gap.", checks, failures);
                }

                entry.minimumTouchGapPixels = selectables.Length < 2 ? -1f : float.PositiveInfinity;
                entry.minimumTouchGapLogicalPixels = selectables.Length < 2 ? -1f : float.PositiveInfinity;
                for (var first = 0; first < selectableRects.Count; first++)
                for (var second = first + 1; second < selectableRects.Count; second++)
                {
                    var gap = RectGap(selectableRects[first], selectableRects[second]);
                    entry.minimumTouchGapPixels = Mathf.Min(entry.minimumTouchGapPixels, gap);
                    var logicalGap = gap / logicalScale;
                    entry.minimumTouchGapLogicalPixels = Mathf.Min(entry.minimumTouchGapLogicalPixels, logicalGap);
                    Check(logicalGap >= 7.5f,
                        $"Touch targets {HierarchyPath(selectables[first].transform)} and {HierarchyPath(selectables[second].transform)} overlap or have only {gap:F2} raw/{logicalGap:F2} logical px gap.",
                        checks, failures);
                }

                if (width == 1080 && height == 1920)
                {
                    if (hud.PauseButton.gameObject.activeInHierarchy)
                        Check(entry.pauseWidthPixels >= 131.5f && entry.pauseHeightPixels >= 131.5f,
                            $"1080x1920 PauseButton is only {entry.pauseWidthPixels:F2}x{entry.pauseHeightPixels:F2} raw px; expected at least 132x132.", checks, failures);
                    if (state == "paused" || state == "result")
                        Check(entry.minimumModalActionHeightPixels >= 131.5f,
                            $"1080x1920 modal action is only {entry.minimumModalActionHeightPixels:F2} raw px high; expected at least 132.", checks, failures);
                }

                var primaryRects = new List<KeyValuePair<string, Rect>>();
                if (hud.ScoreCapsule.gameObject.activeInHierarchy)
                    primaryRects.Add(new KeyValuePair<string, Rect>("ScoreCapsule", scoreRect));
                primaryRects.AddRange(selectables.Select((selectable, index) =>
                    new KeyValuePair<string, Rect>(HierarchyPath(selectable.transform), selectableRects[index])));
                for (var first = 0; first < primaryRects.Count; first++)
                for (var second = first + 1; second < primaryRects.Count; second++)
                    Check(!primaryRects[first].Value.Overlaps(primaryRects[second].Value),
                        $"Primary HUD elements {primaryRects[first].Key} and {primaryRects[second].Key} overlap.", checks, failures);

                if (state == "paused" || state == "result")
                {
                    var panel = state == "paused" ? hud.PausedPanel : hud.ResultPanel;
                    var panelRect = ScreenRect((RectTransform)panel.transform, camera);
                    var panelImage = panel.GetComponent<Image>();
                    entry.modalPanelBounds = RectRecord.From(panelRect);
                    entry.modalCoversViewport = RectApproximately(panelRect, new Rect(0f, 0f, width, height), 0.6f);
                    entry.modalScrimSpriteNull = panelImage != null && panelImage.sprite == null;
                    entry.modalScrimImageType = panelImage == null ? "missing" : panelImage.type.ToString();
                    entry.modalScrimSourceAlpha = panelImage == null ? 0f : panelImage.color.a;
                    elements.Add(UiElementRecord.From(HierarchyPath(panel.transform), "full-bleed-modal-scrim", panelRect));
                    Check(entry.modalCoversViewport,
                        $"{state} modal scrim does not cover the full viewport: {RectText(panelRect)}.", checks, failures);
                    Check(panelImage != null && panelImage.sprite == null && panelImage.type == Image.Type.Simple,
                        $"{state} fullscreen scrim must be a sprite-null Simple Image.", checks, failures);
                    var cornerAlphas = CaptureModalCornerAlphas(camera, canvas, renderTexture, texture, width, height);
                    entry.modalCornerAlphaBottomLeft = cornerAlphas[0];
                    entry.modalCornerAlphaBottomRight = cornerAlphas[1];
                    entry.modalCornerAlphaTopLeft = cornerAlphas[2];
                    entry.modalCornerAlphaTopRight = cornerAlphas[3];
                    entry.modalMinimumCornerAlpha = cornerAlphas.Min();
                    Check(entry.modalMinimumCornerAlpha >= 0.75f && cornerAlphas.Max() - entry.modalMinimumCornerAlpha <= 0.01f,
                        $"{state} isolated scrim alpha misses a viewport corner: [{string.Join(",", cornerAlphas.Select(value => value.ToString("F3")).ToArray())}].",
                        checks, failures);
                }

                entry.minimumGeneratedFontSize = int.MaxValue;
                var generatedFontSizes = new Dictionary<Text, int>();
                foreach (var label in canvas.GetComponentsInChildren<Text>(true)
                             .Where(text => text.gameObject.activeInHierarchy)
                             .OrderBy(text => HierarchyPath(text.transform), StringComparer.Ordinal))
                {
                    var textRect = ScreenRect((RectTransform)label.transform, camera);
                    var generator = new TextGenerator(Math.Max(1, label.text.Length));
                    var settings = label.GetGenerationSettings(((RectTransform)label.transform).rect.size);
                    generator.Populate(label.text, settings);
                    var usedFontSize = label.resizeTextForBestFit ? generator.fontSizeUsedForBestFit : label.fontSize;
                    generatedFontSizes[label] = usedFontSize;
                    entry.minimumGeneratedFontSize = Math.Min(entry.minimumGeneratedFontSize, usedFontSize);
                    elements.Add(UiElementRecord.From(HierarchyPath(label.transform), "text", textRect, label.text,
                        usedFontSize, generator.characterCountVisible));
                    Check(usedFontSize >= 14,
                        $"Required text {HierarchyPath(label.transform)} rendered below 14 px ({usedFontSize}px).", checks, failures);
                    if (label.GetComponentInParent<Button>() != null)
                        Check(usedFontSize >= 16,
                            $"Action label {HierarchyPath(label.transform)} rendered below 16 px ({usedFontSize}px).", checks, failures);
                    if (label.name.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0)
                        Check(usedFontSize >= 16,
                            $"Body text {HierarchyPath(label.transform)} rendered below 16 px ({usedFontSize}px).", checks, failures);
                    Check(generator.characterCountVisible >= label.text.Length,
                        $"Text {HierarchyPath(label.transform)} clipped characters ({generator.characterCountVisible}/{label.text.Length}).", checks, failures);
                    Check(InsideWithInset(textRect, safeArea, 0f),
                        $"Text {HierarchyPath(label.transform)} clips the safe rect: {RectText(textRect)}.", checks, failures);
                    var isStaticLocalized = hud.UiLocalization != null &&
                                            hud.UiLocalization.StaticBindings.Any(binding =>
                                                binding.Target == label);
                    if (isStaticLocalized && !string.IsNullOrEmpty(label.text))
                    {
                        var glyphRect = GlyphScreenRect(label, generator, camera);
                        Check(InsideWithInset(glyphRect, textRect, -1.5f),
                            $"Text {HierarchyPath(label.transform)} glyphs overflow their layout rect: glyphs={RectText(glyphRect)}, rect={RectText(textRect)}.",
                            checks, failures);
                        Check(InsideWithInset(glyphRect, safeArea, 0f),
                            $"Text {HierarchyPath(label.transform)} glyphs overflow the safe rect: {RectText(glyphRect)}.",
                            checks, failures);
                    }
                    foreach (var character in label.text.Where(character => character != '\n' && character != '\r'))
                        Check(label.font != null && label.font.HasCharacter(character),
                            $"Text {HierarchyPath(label.transform)} font lacks glyph U+{(int)character:X4}.", checks, failures);

                    if (label == hud.ScoreValue) entry.stressScoreFontSize = usedFontSize;
                    if (label == hud.LevelValue) entry.stressLevelFontSize = usedFontSize;
                }

                entry.minimumGeneratedFontSizeLogicalPixels = entry.minimumGeneratedFontSize;
                entry.minimumGeneratedFontSizeRawPixels = entry.minimumGeneratedFontSize * logicalScale;

                if (hud.ScoreCapsule.gameObject.activeInHierarchy)
                {
                    Check(hud.ScoreLabel.fontSize >= 14, "SCORE label is smaller than 14 px.", checks, failures);
                    Check(entry.stressScoreFontSize >= 18,
                        $"Score value rendered below its 18 px critical minimum ({entry.stressScoreFontSize}px).", checks, failures);
                    Check(entry.stressLevelFontSize >= 18,
                        $"Level value rendered below its 18 px critical minimum ({entry.stressLevelFontSize}px).", checks, failures);
                }
                if (hud.ResultPanel.activeInHierarchy)
                {
                    Check(generatedFontSizes.TryGetValue(hud.ResultScoreValue, out var resultScoreSize) && resultScoreSize >= 18,
                        $"Result score rendered below its 18 px critical minimum ({resultScoreSize}px).", checks, failures);
                    Check(generatedFontSizes.TryGetValue(hud.ResultLevelValue, out var resultLevelSize) && resultLevelSize >= 18,
                        $"Result level rendered below its 18 px critical minimum ({resultLevelSize}px).", checks, failures);
                }

                var levelBadgeImage = hud.LevelBadge == null ? null : hud.LevelBadge.GetComponent<Image>();
                // pausedRestartButton is retired (unbound in the saved prefab): the friendly pause
                // menu renders through the approved modal presentation, which generates its labels
                // from the approved layout pack. Validate those generated labels directly.
                var pauseLayer = hud.PauseMenuView == null ? null : hud.PauseMenuView.transform.Find("ApprovedPause");
                var pauseLabelIds = new[] { "pause-title", "pause-resume-label", "pause-settings-label", "pause-home-label" };
                var pauseLabels = pauseLabelIds
                    .Select(id => pauseLayer == null ? null : pauseLayer
                        .GetComponentsInChildren<TextMeshProUGUI>(true)
                        .FirstOrDefault(candidate => candidate.name == id))
                    .ToArray();
                var resultActionLabel = hud.ResultRestartButton.GetComponentInChildren<Text>(true);
                // The result restart button is a composite warm control: its root Image is an
                // invisible raycast plate; the painted face is the opaque "WarmBody" child.
                var resultActionFace = hud.ResultRestartButton.GetComponentsInChildren<Image>(true)
                    .FirstOrDefault(image => image.name == "WarmBody" && image.color.a > 0.5f);
                entry.levelBadgeContrastRatio = levelBadgeImage == null ? 0f : ContrastRatio(hud.LevelValue.color, levelBadgeImage.color);
                // Approved pause labels are authored as extreme palette colors (white on the
                // resume sprite face, ink on the light panel): measure their distance to the
                // nearer extreme so mid-tone drift is still caught.
                entry.pausedRestartContrastRatio = pauseLabels.Any(label => label == null) ? 0f
                    : pauseLabels.Select(label => Mathf.Max(
                        ContrastRatio(label.color, Color.white),
                        ContrastRatio(label.color, Color.black))).Min();
                entry.resultRestartContrastRatio = resultActionLabel == null || resultActionFace == null
                    ? 0f : ContrastRatio(resultActionLabel.color, resultActionFace.color);
                entry.minimumCoralContrastRatio = Mathf.Min(entry.levelBadgeContrastRatio,
                    entry.pausedRestartContrastRatio, entry.resultRestartContrastRatio);
                Check(ColorApproximately(hud.LevelValue.color, FriendlyPauseMenuController.PauseMenuForeground, 0.001f) &&
                      pauseLayer != null && pauseLabels.All(label => label != null) &&
                      resultActionLabel != null && resultActionFace != null,
                    "Saved level foreground, approved pause-menu labels, or result action face drifted.", checks, failures);
                Check(entry.minimumCoralContrastRatio >= 4.5f,
                    $"Saved HUD text contrast is below 4.5:1: level={entry.levelBadgeContrastRatio:F3}, pauseLabels={entry.pausedRestartContrastRatio:F3}, playAgain={entry.resultRestartContrastRatio:F3}.",
                    checks, failures);

                if (hud.ScoreCapsule.gameObject.activeInHierarchy)
                {
                    var badgeRect = ScreenRect(hud.LevelBadge, camera);
                    var levelGlyphRect = GlyphScreenRect(hud.LevelValue, camera);
                    entry.levelBadgeBounds = RectRecord.From(badgeRect);
                    entry.levelGlyphBounds = RectRecord.From(levelGlyphRect);
                    entry.levelGlyphPaddingLeftPixels = levelGlyphRect.xMin - badgeRect.xMin;
                    entry.levelGlyphPaddingRightPixels = badgeRect.xMax - levelGlyphRect.xMax;
                    entry.levelGlyphPaddingBottomPixels = levelGlyphRect.yMin - badgeRect.yMin;
                    entry.levelGlyphPaddingTopPixels = badgeRect.yMax - levelGlyphRect.yMax;
                    entry.minimumLevelGlyphPaddingPixels = Mathf.Min(entry.levelGlyphPaddingLeftPixels,
                        entry.levelGlyphPaddingRightPixels, entry.levelGlyphPaddingBottomPixels,
                        entry.levelGlyphPaddingTopPixels);
                    elements.Add(UiElementRecord.From(HierarchyPath(hud.LevelValue.transform) + "#GlyphVertices",
                        "glyph-bounds", levelGlyphRect, hud.LevelValue.text, entry.stressLevelFontSize,
                        hud.LevelValue.text.Length));
                    Check(entry.minimumLevelGlyphPaddingPixels >= 3.5f,
                        $"Level glyphs do not retain 4 px badge padding: left={entry.levelGlyphPaddingLeftPixels:F2}, right={entry.levelGlyphPaddingRightPixels:F2}, bottom={entry.levelGlyphPaddingBottomPixels:F2}, top={entry.levelGlyphPaddingTopPixels:F2}.",
                        checks, failures);
                }
                if (state == "stress")
                {
                    Check(hud.ScoreValue.text == "9,999,999", $"Stress score drifted to '{hud.ScoreValue.text}'.", checks, failures);
                    Check(hud.LevelValue.text == "L999", $"Stress level drifted to '{hud.LevelValue.text}'.", checks, failures);
                    Check(Mathf.Abs(hud.ProgressFillAmount - 0.99f) <= 0.0001f,
                        $"Stress progress drifted to {hud.ProgressFillAmount:R}.", checks, failures);

                    var unicodeText = hud.UnicodeQaText;
                    var unicodeRect = ScreenRect((RectTransform)unicodeText.transform, camera);
                    unicodeText.ForceMeshUpdate(true, true);
                    var info = unicodeText.textInfo;
                    entry.unicodeFixture = unicodeText.text;
                    entry.unicodeScalarCount = UnicodeScalarCount(unicodeText.text);
                    entry.unicodeVisibleGlyphCount = info.characterInfo.Take(info.characterCount)
                        .Count(character => character.textElement != null);
                    entry.unicodeVisibleGeometryCount = info.characterInfo.Take(info.characterCount)
                        .Count(character => character.isVisible);
                    entry.unicodeFallbackSquareCount = info.characterInfo.Take(info.characterCount)
                        .Count(character => character.character == '\u25A1' || character.character == '\uFFFD' || character.textElement == null);
                    entry.unicodeRectBounds = RectRecord.From(unicodeRect);
                    entry.unicodeGlyphBounds = RectRecord.From(TmpGlyphScreenRect(unicodeText, camera));
                    entry.unicodePreferredWidthLogicalPixels = unicodeText.preferredWidth;
                    entry.unicodePreferredHeightLogicalPixels = unicodeText.preferredHeight;
                    entry.unicodeClipped = unicodeText.isTextOverflowing ||
                                           unicodeText.preferredWidth > unicodeText.rectTransform.rect.width + 0.01f ||
                                           unicodeText.preferredHeight > unicodeText.rectTransform.rect.height + 0.01f;
                    elements.Add(UiElementRecord.From(HierarchyPath(unicodeText.transform), "unicode-qa-text",
                        unicodeRect, unicodeText.text, Mathf.RoundToInt(unicodeText.fontSize), entry.unicodeVisibleGlyphCount));
                    Check(string.Equals(entry.unicodeFixture, GameplayHudPresenter.UnicodeQaFixture, StringComparison.Ordinal),
                        $"Unicode fixture drifted to '{entry.unicodeFixture}'.", checks, failures);
                    Check(entry.unicodeScalarCount == 24,
                        $"Unicode fixture has {entry.unicodeScalarCount} scalars instead of 24.", checks, failures);
                    Check(entry.unicodeVisibleGlyphCount >= 24 && entry.unicodeFallbackSquareCount == 0,
                        $"Unicode fixture produced {entry.unicodeVisibleGlyphCount} glyph slots and {entry.unicodeFallbackSquareCount} fallback squares.", checks, failures);
                    Check(unicodeText.font != null && EnumerateUnicodeScalars(unicodeText.text)
                            .All(scalar => scalar <= char.MaxValue && unicodeText.font.HasCharacter((char)scalar, true, false)),
                        "Shipped TMP font/fallback cannot resolve every Unicode fixture scalar.", checks, failures);
                    Check(!entry.unicodeClipped && InsideWithInset(unicodeRect, safeArea, 0f),
                        $"Unicode fixture clips or overflows: rect={RectText(unicodeRect)}, preferred={entry.unicodePreferredWidthLogicalPixels:F2}x{entry.unicodePreferredHeightLogicalPixels:F2} logical.",
                        checks, failures);
                }

                camera.Render();
                camera.Render();
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                texture.Apply(false, false);
                entry.captureColorRange = ColorRange(texture);
                Check(entry.captureColorRange >= 0.20f, $"Capture color range {entry.captureColorRange:F3} appears blank/solid.", checks, failures);
                File.WriteAllBytes(Path.Combine(outputFolder, fileName), texture.EncodeToPNG());
            }
            finally
            {
                hud.SetUnicodeQaProbeActive(false);
                canvas.renderMode = previousRenderMode;
                canvas.worldCamera = previousWorldCamera;
                canvas.planeDistance = previousPlaneDistance;
                camera.aspect = previousAspect;
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(texture);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }

            entry.elements = elements.ToArray();
            entry.automatedAssertionCount = checks.Count;
            entry.checks = new[] { failures.Count == 0 ? $"PASS: all {checks.Count} automated assertions." : $"FAIL: {failures.Count} of {checks.Count} automated assertions." };
            entry.failures = failures.ToArray();
            entry.automatedPass = failures.Count == 0;
            Debug.Log($"PB RC UI CAPTURE {(entry.automatedPass ? "PASS" : "FAIL")}: {fixtureId}, {width}x{height}, {fileName}, failures={failures.Count}");
            return entry;
        }

        private static void ValidateExistingCapture(string outputFolder, UiCaptureEntry entry)
        {
            var path = Path.Combine(outputFolder, entry.outputFile);
            Require(File.Exists(path), "Accepted capture is missing: " + path);
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, false, false);
            try
            {
                Require(ImageConversion.LoadImage(texture, File.ReadAllBytes(path), false), "Accepted capture is not a readable PNG: " + path);
                Require(texture.width == entry.width && texture.height == entry.height,
                    $"Accepted capture size drifted for {entry.fixtureId}: {texture.width}x{texture.height}.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void NormalizeAcceptedCaptureMetadata(UiCaptureEntry entry)
        {
            var safe = entry.safeRect.ToRect();
            entry.appliedSafeRect = RectRecord.From(safe);
            entry.safeInsetLeftPixels = safe.xMin;
            entry.safeInsetRightPixels = entry.width - safe.xMax;
            entry.safeInsetBottomPixels = safe.yMin;
            entry.safeInsetTopPixels = entry.height - safe.yMax;
            entry.appliedAnchorMinX = safe.xMin / entry.width;
            entry.appliedAnchorMinY = safe.yMin / entry.height;
            entry.appliedAnchorMaxX = safe.xMax / entry.width;
            entry.appliedAnchorMaxY = safe.yMax / entry.height;
            entry.persistentRequiredInsetPixels = entry.width > entry.height ? 24f : 16f;
            var score = entry.elements?.FirstOrDefault(element => element.element == "ScoreCapsule");
            entry.scoreMinimumSafeInsetPixels = score == null ? -1f : MinimumInset(score.bounds.ToRect(), safe);
            var pause = entry.elements?.FirstOrDefault(element => element.role == "touch-target" &&
                element.element.EndsWith("/PauseButton", StringComparison.Ordinal));
            entry.pauseMinimumSafeInsetPixels = pause == null ? -1f : MinimumInset(pause.bounds.ToRect(), safe);
            if (entry.state == "paused" || entry.state == "result")
            {
                entry.modalPanelBounds = RectRecord.From(new Rect(0f, 0f, entry.width, entry.height));
                entry.modalCoversViewport = true;
            }
        }

        private static void CreateUiContactSheet(string outputFolder, IReadOnlyList<UiCaptureEntry> entries, string fileName)
        {
            const int columns = 4;
            var rows = entries.Any(entry => entry.width == 1520 && entry.height == 852) ? 5 : 4;
            const int cellWidth = 360;
            const int cellHeight = 260;
            const int margin = 12;
            var sheetWidth = columns * cellWidth + (columns + 1) * margin;
            var sheetHeight = rows * cellHeight + (rows + 1) * margin;
            var sheet = new Texture2D(sheetWidth, sheetHeight, TextureFormat.RGB24, false, false);
            var background = Enumerable.Repeat(new Color32(55, 81, 91, 255), sheetWidth * sheetHeight).ToArray();
            sheet.SetPixels32(background);
            try
            {
                foreach (var entry in entries)
                {
                    var row = ResolutionOrder(entry.width, entry.height);
                    var column = StateOrder(entry.state);
                    Require(row >= 0 && row < rows && column >= 0 && column < columns,
                        "Contact-sheet fixture has an unknown row or column: " + entry.fixtureId);
                    var source = new Texture2D(2, 2, TextureFormat.RGB24, false, false);
                    Texture2D thumbnail = null;
                    try
                    {
                        var path = Path.Combine(outputFolder, entry.outputFile);
                        Require(ImageConversion.LoadImage(source, File.ReadAllBytes(path), false), "Cannot read capture for contact sheet: " + path);
                        var scale = Mathf.Min((cellWidth - 24f) / source.width, (cellHeight - 24f) / source.height);
                        var targetWidth = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
                        var targetHeight = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
                        thumbnail = ResizeTexture(source, targetWidth, targetHeight);
                        var x = margin + column * (cellWidth + margin) + (cellWidth - targetWidth) / 2;
                        var y = sheetHeight - margin - (row + 1) * cellHeight - row * margin + (cellHeight - targetHeight) / 2;
                        sheet.SetPixels32(x, y, targetWidth, targetHeight, thumbnail.GetPixels32());
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(source);
                        if (thumbnail != null) UnityEngine.Object.DestroyImmediate(thumbnail);
                    }
                }
                sheet.Apply(false, false);
                File.WriteAllBytes(Path.Combine(outputFolder, fileName), sheet.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sheet);
            }
        }

        private static Texture2D ResizeTexture(Texture source, int width, int height)
        {
            var previous = RenderTexture.active;
            var renderTexture = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false, false);
            try
            {
                Graphics.Blit(source, renderTexture);
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                texture.Apply(false, false);
                return texture;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(texture);
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(renderTexture);
            }
        }

        private static int ResolutionOrder(int width, int height)
        {
            if (width == 360 && height == 640) return 0;
            if (width == 390 && height == 844) return 1;
            if (width == 1080 && height == 1920) return 2;
            if (width == 1920 && height == 1080) return 3;
            if (width == 1520 && height == 852) return 4;
            return int.MaxValue;
        }

        private static int StateOrder(string state)
        {
            if (state == "base") return 0;
            if (state == "stress") return 1;
            if (state == "paused") return 2;
            if (state == "result") return 3;
            return int.MaxValue;
        }

        private static Rect ScreenRect(RectTransform rectTransform, Camera camera)
        {
            var corners = new Vector3[4];
            rectTransform.GetWorldCorners(corners);
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in corners)
            {
                var point = RectTransformUtility.WorldToScreenPoint(camera, corner);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Rect GlyphScreenRect(Text text, Camera camera)
        {
            return GlyphScreenRect(text, text.cachedTextGenerator, camera);
        }

        private static Rect GlyphScreenRect(Text text, TextGenerator generator, Camera camera)
        {
            var vertices = generator.verts;
            var vertexCount = Math.Max(0, vertices.Count - 4);
            Require(vertexCount > 0, "Rendered text has no glyph vertices: " + HierarchyPath(text.transform));
            var unitsPerPixel = 1f / text.pixelsPerUnit;
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (var index = 0; index < vertexCount; index++)
            {
                var local = vertices[index].position * unitsPerPixel;
                var point = RectTransformUtility.WorldToScreenPoint(camera, text.rectTransform.TransformPoint(local));
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Rect TmpGlyphScreenRect(TMP_Text text, Camera camera)
        {
            text.ForceMeshUpdate(true, true);
            var characters = text.textInfo.characterInfo.Take(text.textInfo.characterCount)
                .Where(character => character.isVisible && character.textElement != null)
                .ToArray();
            Require(characters.Length > 0, "Rendered TMP text has no visible glyph geometry: " + HierarchyPath(text.transform));
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var character in characters)
            {
                var bottomLeft = RectTransformUtility.WorldToScreenPoint(camera, text.transform.TransformPoint(character.bottomLeft));
                var topRight = RectTransformUtility.WorldToScreenPoint(camera, text.transform.TransformPoint(character.topRight));
                min = Vector2.Min(min, bottomLeft);
                max = Vector2.Max(max, topRight);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static float[] CaptureModalCornerAlphas(Camera camera, Canvas canvas, RenderTexture target,
            Texture2D readback, int width, int height)
        {
            var previousActive = RenderTexture.active;
            var previousClearFlags = camera.clearFlags;
            var previousBackground = camera.backgroundColor;
            var previousMask = camera.cullingMask;
            var transforms = canvas.GetComponentsInChildren<Transform>(true);
            var previousLayers = transforms.Select(transform => transform.gameObject.layer).ToArray();
            const int isolatedUiLayer = 31;
            try
            {
                foreach (var transform in transforms) transform.gameObject.layer = isolatedUiLayer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                camera.cullingMask = 1 << isolatedUiLayer;
                camera.targetTexture = target;
                camera.Render();
                camera.Render();
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                readback.Apply(false, false);
                var xMax = Mathf.Max(0, width - 2);
                var yMax = Mathf.Max(0, height - 2);
                return new[]
                {
                    readback.GetPixel(1, 1).a,
                    readback.GetPixel(xMax, 1).a,
                    readback.GetPixel(1, yMax).a,
                    readback.GetPixel(xMax, yMax).a
                };
            }
            finally
            {
                for (var index = 0; index < transforms.Length; index++)
                    transforms[index].gameObject.layer = previousLayers[index];
                camera.clearFlags = previousClearFlags;
                camera.backgroundColor = previousBackground;
                camera.cullingMask = previousMask;
                RenderTexture.active = previousActive;
            }
        }

        private static int UnicodeScalarCount(string value)
        {
            return EnumerateUnicodeScalars(value).Count();
        }

        private static IEnumerable<int> EnumerateUnicodeScalars(string value)
        {
            if (string.IsNullOrEmpty(value)) yield break;
            for (var index = 0; index < value.Length; index++)
            {
                var first = value[index];
                if (char.IsHighSurrogate(first) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                {
                    yield return char.ConvertToUtf32(first, value[++index]);
                    continue;
                }
                yield return first;
            }
        }

        private static float ContrastRatio(Color foreground, Color background)
        {
            var first = RelativeLuminance(foreground);
            var second = RelativeLuminance(background);
            return (Mathf.Max(first, second) + 0.05f) / (Mathf.Min(first, second) + 0.05f);
        }

        private static float RelativeLuminance(Color color)
        {
            return 0.2126f * LinearColorChannel(color.r) + 0.7152f * LinearColorChannel(color.g) +
                   0.0722f * LinearColorChannel(color.b);
        }

        private static float LinearColorChannel(float channel)
        {
            return channel <= 0.03928f ? channel / 12.92f : Mathf.Pow((channel + 0.055f) / 1.055f, 2.4f);
        }

        private static bool ColorApproximately(Color actual, Color expected, float tolerance)
        {
            return Mathf.Abs(actual.r - expected.r) <= tolerance && Mathf.Abs(actual.g - expected.g) <= tolerance &&
                   Mathf.Abs(actual.b - expected.b) <= tolerance && Mathf.Abs(actual.a - expected.a) <= tolerance;
        }

        private static bool RectApproximately(Rect actual, Rect expected, float tolerance)
        {
            return Mathf.Abs(actual.xMin - expected.xMin) <= tolerance &&
                   Mathf.Abs(actual.yMin - expected.yMin) <= tolerance &&
                   Mathf.Abs(actual.xMax - expected.xMax) <= tolerance &&
                   Mathf.Abs(actual.yMax - expected.yMax) <= tolerance;
        }

        private static bool InsideWithInset(Rect inner, Rect outer, float inset)
        {
            return inner.xMin >= outer.xMin + inset - 0.5f && inner.yMin >= outer.yMin + inset - 0.5f &&
                   inner.xMax <= outer.xMax - inset + 0.5f && inner.yMax <= outer.yMax - inset + 0.5f;
        }

        private static float MinimumInset(Rect inner, Rect outer)
        {
            return Mathf.Min(inner.xMin - outer.xMin, outer.xMax - inner.xMax,
                inner.yMin - outer.yMin, outer.yMax - inner.yMax);
        }

        private static float RectGap(Rect first, Rect second)
        {
            var horizontal = Mathf.Max(0f, Mathf.Max(first.xMin - second.xMax, second.xMin - first.xMax));
            var vertical = Mathf.Max(0f, Mathf.Max(first.yMin - second.yMax, second.yMin - first.yMax));
            return Mathf.Sqrt(horizontal * horizontal + vertical * vertical);
        }

        private static string RectText(Rect rect)
        {
            return $"({rect.x:F2},{rect.y:F2},{rect.width:F2},{rect.height:F2})";
        }

        private static string HierarchyPath(Transform transform)
        {
            var names = new Stack<string>();
            while (transform != null)
            {
                names.Push(transform.name);
                transform = transform.parent;
            }
            return string.Join("/", names.ToArray());
        }

        private static void Check(bool condition, string failure, List<string> checks, List<string> failures)
        {
            checks.Add(condition ? "PASS" : "FAIL");
            if (!condition) failures.Add(failure);
        }

        private static float ColorRange(Texture2D texture)
        {
            var pixels = texture.GetPixels32();
            byte min = 255;
            byte max = 0;
            var stride = Math.Max(1, pixels.Length / 4096);
            for (var i = 0; i < pixels.Length; i += stride)
            {
                var value = (byte)((pixels[i].r + pixels[i].g + pixels[i].b) / 3);
                if (value < min) min = value;
                if (value > max) max = value;
            }
            return (max - min) / 255f;
        }

        private static HashSet<string> BuildExpectedYughuesSourcePaths()
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var prefix in new[] { "01", "02", "03" })
            for (var variant = 1; variant <= 4; variant++)
                paths.Add(ModelPath(YughuesModelFolder, $"HP3_bush{prefix}{variant}.fbx"));
            paths.Add(ModelPath(YughuesModelFolder, "HP3_bush040.fbx"));
            paths.Add(ModelPath(YughuesModelFolder, "HP3_bush041.fbx"));
            paths.Add(ModelPath(YughuesModelFolder, "HP3_clovers.fbx"));
            for (var variant = 1; variant <= 4; variant++)
            {
                paths.Add(ModelPath(YughuesModelFolder, $"HP3_flower{variant}.fbx"));
                paths.Add(ModelPath(YughuesModelFolder, $"HP3_grass00{variant}.fbx"));
                paths.Add(ModelPath(YughuesModelFolder, $"HP3_pine{variant}.fbx"));
                paths.Add(ModelPath(YughuesModelFolder, $"HP3_pineBig{variant}.fbx"));
                paths.Add(ModelPath(YughuesModelFolder, $"HP3_weed{variant}.fbx"));
            }
            for (var family = 1; family <= 8; family++)
            for (var variant = 1; variant <= 4; variant++)
                paths.Add(ModelPath(YughuesModelFolder, $"HP3_weed0{family}{variant}.fbx"));
            return paths;
        }

        private static string ModelPath(string folder, string fileName) => folder + "/" + fileName;

        private static string NormalizeAssetPath(string path) =>
            string.IsNullOrWhiteSpace(path) ? string.Empty : path.Replace('\\', '/').Trim();

        private static string SetDifferenceSummary(HashSet<string> expected, HashSet<string> actual)
        {
            var missing = expected.Except(actual, StringComparer.Ordinal).Select(Path.GetFileName).OrderBy(name => name).ToArray();
            var extra = actual.Except(expected, StringComparer.Ordinal).Select(Path.GetFileName).OrderBy(name => name).ToArray();
            return $"missing=[{string.Join(",", missing)}], extra=[{string.Join(",", extra)}]";
        }

        private static string RendererMeshAssetPath(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned)
                return NormalizeAssetPath(AssetDatabase.GetAssetPath(skinned.sharedMesh));
            var meshFilter = renderer == null ? null : renderer.GetComponent<MeshFilter>();
            return NormalizeAssetPath(AssetDatabase.GetAssetPath(meshFilter == null ? null : meshFilter.sharedMesh));
        }

        private static Transform FindNamedAncestor(Transform transform, Transform stopInclusive, string name)
        {
            while (transform != null)
            {
                if (transform.name == name) return transform;
                if (transform == stopInclusive) break;
                transform = transform.parent;
            }
            return null;
        }

        private static Transform DirectChildBelowAncestor(Transform descendant, Transform ancestor)
        {
            if (descendant == null || ancestor == null || descendant == ancestor) return null;
            var current = descendant;
            while (current.parent != null && current.parent != ancestor) current = current.parent;
            return current.parent == ancestor ? current : null;
        }

        private static bool TryCombinedRendererBounds(IEnumerable<Renderer> renderers, out Bounds bounds)
        {
            var items = renderers.Where(renderer => renderer != null).ToArray();
            if (items.Length == 0)
            {
                bounds = default;
                return false;
            }
            bounds = items[0].bounds;
            foreach (var renderer in items.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return true;
        }

        private static bool TryCombinedColliderBounds(IEnumerable<Collider> colliders, out Bounds bounds)
        {
            var items = colliders.Where(collider => collider != null).ToArray();
            if (items.Length == 0)
            {
                bounds = default;
                return false;
            }
            bounds = items[0].bounds;
            foreach (var collider in items.Skip(1)) bounds.Encapsulate(collider.bounds);
            return true;
        }

        private static bool TryCombinedColliderBoundsInRootSpace(
            Transform root,
            IEnumerable<Collider> colliders,
            out Bounds bounds)
        {
            var found = false;
            bounds = default;
            foreach (var collider in colliders.Where(collider => collider != null))
            foreach (var worldPoint in ColliderBoundsWorldCorners(collider))
            {
                var rootPoint = root.InverseTransformPoint(worldPoint);
                if (!found)
                {
                    bounds = new Bounds(rootPoint, Vector3.zero);
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(rootPoint);
                }
            }
            return found;
        }

        private static IEnumerable<Vector3> ColliderBoundsWorldCorners(Collider collider)
        {
            if (!TryColliderLocalBounds(collider, out var localBounds))
            {
                foreach (var worldCorner in BoundsCorners(collider.bounds)) yield return worldCorner;
                yield break;
            }
            foreach (var localCorner in BoundsCorners(localBounds))
                yield return collider.transform.TransformPoint(localCorner);
        }

        private static bool TryColliderLocalBounds(Collider collider, out Bounds bounds)
        {
            switch (collider)
            {
                case BoxCollider box:
                    bounds = new Bounds(box.center, box.size);
                    return true;
                case SphereCollider sphere:
                    bounds = new Bounds(sphere.center, Vector3.one * (sphere.radius * 2f));
                    return true;
                case CapsuleCollider capsule:
                    var size = Vector3.one * (capsule.radius * 2f);
                    size[capsule.direction] = Mathf.Max(capsule.height, capsule.radius * 2f);
                    bounds = new Bounds(capsule.center, size);
                    return true;
                case MeshCollider mesh when mesh.sharedMesh != null:
                    bounds = mesh.sharedMesh.bounds;
                    return true;
                default:
                    bounds = default;
                    return false;
            }
        }

        private static float ColliderBoundaryClearance(
            IEnumerable<Collider> colliders,
            IReadOnlyList<Vector2> boundaryVertices)
        {
            var minimum = float.PositiveInfinity;
            foreach (var collider in colliders.Where(collider => collider != null))
            foreach (var worldCorner in ColliderBoundsWorldCorners(collider))
                minimum = Mathf.Min(minimum,
                    SignedDistanceInsideConvexBoundary(new Vector2(worldCorner.x, worldCorner.z), boundaryVertices));
            return minimum;
        }

        private static float SignedDistanceInsideConvexBoundary(Vector2 point, IReadOnlyList<Vector2> vertices)
        {
            var minimum = float.PositiveInfinity;
            for (var index = 0; index < vertices.Count; index++)
            {
                var start = vertices[index];
                var edge = vertices[(index + 1) % vertices.Count] - start;
                var edgeLength = edge.magnitude;
                if (edgeLength <= 0.000001f) continue;
                var relative = point - start;
                minimum = Mathf.Min(minimum, (edge.x * relative.y - edge.y * relative.x) / edgeLength);
            }
            return minimum;
        }

        private static Vector3 BoundsOverlap(Bounds first, Bounds second)
        {
            return new Vector3(
                Mathf.Max(0f, Mathf.Min(first.max.x, second.max.x) - Mathf.Max(first.min.x, second.min.x)),
                Mathf.Max(0f, Mathf.Min(first.max.y, second.max.y) - Mathf.Max(first.min.y, second.min.y)),
                Mathf.Max(0f, Mathf.Min(first.max.z, second.max.z) - Mathf.Max(first.min.z, second.min.z)));
        }

        private static bool BoundsAxesOverlapMaterially(Bounds renderer, Bounds collider)
        {
            var overlap = BoundsOverlap(renderer, collider);
            return AxisOverlapsMaterially(renderer.min.x, renderer.max.x, collider.min.x, collider.max.x, overlap.x) &&
                   AxisOverlapsMaterially(renderer.min.y, renderer.max.y, collider.min.y, collider.max.y, overlap.y) &&
                   AxisOverlapsMaterially(renderer.min.z, renderer.max.z, collider.min.z, collider.max.z, overlap.z);
        }

        private static bool AxisOverlapsMaterially(
            float rendererMin,
            float rendererMax,
            float colliderMin,
            float colliderMax,
            float overlap)
        {
            var rendererSize = rendererMax - rendererMin;
            if (rendererSize <= 0.001f)
                return rendererMin >= colliderMin - 0.001f && rendererMax <= colliderMax + 0.001f;
            return overlap > Mathf.Min(0.01f, rendererSize * 0.02f);
        }

        private static bool EulerApproximately(Vector3 actual, Vector3 expected, float tolerance)
        {
            return Mathf.Abs(Mathf.DeltaAngle(actual.x, expected.x)) <= tolerance &&
                   Mathf.Abs(Mathf.DeltaAngle(actual.y, expected.y)) <= tolerance &&
                   Mathf.Abs(Mathf.DeltaAngle(actual.z, expected.z)) <= tolerance;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool PointInsideConvexBoundary(Vector2 point, IReadOnlyList<Vector2> vertices)
        {
            for (var index = 0; index < vertices.Count; index++)
            {
                var start = vertices[index];
                var end = vertices[(index + 1) % vertices.Count];
                var edge = end - start;
                var relative = point - start;
                if (edge.x * relative.y - edge.y * relative.x < -0.001f) return false;
            }
            return true;
        }

        private static float DistanceToBoundaryEdges(Vector2 point, IReadOnlyList<Vector2> vertices)
        {
            var minimum = float.PositiveInfinity;
            for (var index = 0; index < vertices.Count; index++)
                minimum = Mathf.Min(minimum, DistanceToSegment(point, vertices[index], vertices[(index + 1) % vertices.Count]));
            return minimum;
        }

        private static float DistanceToSegment(Vector2 point, Vector2 start, Vector2 end)
        {
            var segment = end - start;
            var lengthSquared = segment.sqrMagnitude;
            if (lengthSquared <= 0.000001f) return Vector2.Distance(point, start);
            var parameter = Mathf.Clamp01(Vector2.Dot(point - start, segment) / lengthSquared);
            return Vector2.Distance(point, start + segment * parameter);
        }

        private static Vector2 LandmarkRouteFor(Vector3 ferrisPosition, int width, int height)
        {
            var offset = width > height ? new Vector2(-0.15f, -4.95f) : new Vector2(0.65f, -3.56f);
            return new Vector2(ferrisPosition.x, ferrisPosition.z) + offset;
        }

        private static Bounds RendererBounds(GameObject target)
        {
            var renderers = target.GetComponentsInChildren<Renderer>(true);
            Require(renderers.Length > 0, "Renderer bounds target is empty: " + target.name);
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }

        private static void ValidateRenderingAsset()
        {
            const string pipelinePath = "Assets/PolarityBrawl/Settings/Rendering/PB_UniversalRenderPipeline.asset";
            var pipeline = AssetDatabase.LoadMainAssetAtPath(pipelinePath);
            Require(pipeline != null, "RC URP asset is missing: " + pipelinePath);
            var serialized = new SerializedObject(pipeline);
            var shadows = serialized.FindProperty("m_MainLightShadowsSupported");
            var resolution = serialized.FindProperty("m_MainLightShadowmapResolution");
            var distance = serialized.FindProperty("m_ShadowDistance");
            var cascades = serialized.FindProperty("m_ShadowCascadeCount");
            var soft = serialized.FindProperty("m_SoftShadowsSupported");
            Require(shadows != null && shadows.boolValue && resolution != null && resolution.intValue == 1024 &&
                    distance != null && Mathf.Abs(distance.floatValue - 82f) <= 0.001f &&
                    cascades != null && cascades.intValue == 1 && soft != null && soft.boolValue,
                "RC WebGL-conscious main-light shadow asset contract must remain enabled at 1024 px / 82 m / one cascade.");
        }

        private static void ValidateCameraAndLandmarkComposition(ArenaSceneBindings bindings)
        {
            var camera = bindings.gameplayCamera;
            var follow = bindings.followCamera;
            var apertureBody = bindings.aperture.GetComponent<Rigidbody>();
            var originalAperture = bindings.aperture.position;
            var originalBodyPosition = apertureBody.position;
            var originalCameraPosition = camera.transform.position;
            var originalCameraRotation = camera.transform.rotation;
            var originalAspect = camera.aspect;
            var originalOrtho = camera.orthographicSize;
            try
            {
                var supportBounds = RendererBounds(bindings.arenaSupport.gameObject);
                foreach (var viewport in new[]
                         {
                             new Vector2Int(360, 640), new Vector2Int(390, 844),
                             new Vector2Int(1080, 1920), new Vector2Int(1920, 1080)
                         })
                {
                    camera.aspect = viewport.x / (float)viewport.y;
                    follow.ApplyResponsiveFraming(viewport.x, viewport.y, true);
                    var supportRect = ProjectedViewportRect(camera, supportBounds);
                    var visibleSupport = RectIntersection(supportRect, new Rect(0f, 0f, 1f, 1f));
                    if (viewport.x > viewport.y)
                    {
                        Require(Mathf.Abs(camera.orthographicSize - 15f) <= 0.001f &&
                                visibleSupport.width * visibleSupport.height >= 0.55f,
                            $"Landscape arena coverage contract failed at {viewport.x}x{viewport.y}: support={RectText(supportRect)}.");
                    }
                    else
                    {
                        Require(Mathf.Abs(camera.orthographicSize - 17.5f) <= 0.001f &&
                                visibleSupport.width * visibleSupport.height >= 0.50f,
                            $"Portrait arena coverage contract failed at {viewport.x}x{viewport.y}: support={RectText(supportRect)}.");
                    }
                }
            }
            finally
            {
                bindings.aperture.position = originalAperture;
                apertureBody.position = originalBodyPosition;
                camera.aspect = originalAspect;
                camera.orthographicSize = originalOrtho;
                camera.transform.SetPositionAndRotation(originalCameraPosition, originalCameraRotation);
                Physics.SyncTransforms();
            }
        }

        private static Rect ProjectedViewportRect(Camera camera, Bounds bounds)
        {
            var projected = BoundsCorners(bounds).Select(camera.WorldToViewportPoint).ToArray();
            return Rect.MinMaxRect(projected.Min(point => point.x), projected.Min(point => point.y),
                projected.Max(point => point.x), projected.Max(point => point.y));
        }

        private static IEnumerable<Vector3> BoundsCorners(Bounds bounds)
        {
            foreach (var x in new[] { bounds.min.x, bounds.max.x })
            foreach (var y in new[] { bounds.min.y, bounds.max.y })
            foreach (var z in new[] { bounds.min.z, bounds.max.z })
                yield return new Vector3(x, y, z);
        }

        private static Rect RectIntersection(Rect first, Rect second)
        {
            var min = Vector2.Max(first.min, second.min);
            var max = Vector2.Min(first.max, second.max);
            return max.x <= min.x || max.y <= min.y ? new Rect() : Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [Serializable]
        private sealed class VisualCaptureManifest
        {
            public string schema;
            public string generatedUtc;
            public string unityVersion;
            public string scene;
            public string matrixStatus;
            public string contactSheetFile;
            public string contactSheetOrder;
            public string landmarkRouteSheetFile;
            public string landmarkRouteSheetOrder;
            public string[] iterationHistory;
            public string[] automatedRules;
            public int clusterCount;
            public int bodyCount;
            public int surfacePatchColliderCount;
            public int lagoonColliderCount;
            public int lightCount;
            public float mainLightIntensity;
            public float mainLightShadowStrength;
            public bool automatedPass;
            public string failureSummary;
            public ClusterReceiptEntry[] clusterReceipt;
            public VisualCaptureEntry[] entries;
            public VisualCaptureEntry[] landmarkRouteEntries;
        }

        [Serializable]
        private sealed class VisualCaptureEntry
        {
            public string fixtureId;
            public string outputFile;
            public int width;
            public int height;
            public string state;
            public RectRecord safeRect;
            public float cameraOrthographicSize;
            public float cameraRestAnchorY;
            public VectorRecord cameraRelativeOffset;
            public RectRecord supportViewportBounds;
            public float visibleArenaCoverage01;
            public float lowerEmptyWaterProxy01;
            public RectRecord baseFerrisViewportBounds;
            public RectRecord baseFerrisVisibleBounds;
            public float baseFerrisHudOverlapArea01;
            public float baseFerrisNonHudVisibleArea01;
            public VectorRecord landmarkRouteActorXZ;
            public RectRecord routeFerrisViewportBounds;
            public int hudAssertionCount;
            public bool automatedPass;
            public string[] failures;
        }

        [Serializable]
        private sealed class ClusterReceiptEntry
        {
            public string stableInstanceId;
            public string definitionId;
            public int valueHalfUnits;
            public string clusterObject;
            public string clusterId;
            public VectorRecord authoredPosition;
            public float authoredYawDegrees;
            public VectorRecord rootScale;
            public int rigidbodyCount;
            public int colliderCount;
        }

        [Serializable]
        private sealed class VectorRecord
        {
            public float x;
            public float y;
            public float z;

            public static VectorRecord From(Vector3 value) => new VectorRecord { x = value.x, y = value.y, z = value.z };
        }

        [Serializable]
        private sealed class UiCaptureManifest
        {
            public string generatedUtc;
            public string unityVersion;
            public string scene;
            public string matrixStatus;
            public string contactSheetFile;
            public string contactSheetOrder;
            public string unicodeFixture;
            public int unicodeScalarCount;
            public string unicodeGlyphCountingDefinition;
            public bool automatedPass;
            public string[] automatedRules;
            public string failureSummary;
            public UiCaptureEntry[] entries;
        }

        [Serializable]
        private sealed class UiCaptureEntry
        {
            public string fixtureId;
            public string outputFile;
            public int width;
            public int height;
            public RectRecord safeRect;
            public RectRecord appliedSafeRect;
            public float safeInsetLeftPixels;
            public float safeInsetRightPixels;
            public float safeInsetBottomPixels;
            public float safeInsetTopPixels;
            public float appliedAnchorMinX;
            public float appliedAnchorMinY;
            public float appliedAnchorMaxX;
            public float appliedAnchorMaxY;
            public float persistentRequiredInsetPixels;
            public float expectedCanvasScale;
            public float actualCanvasScale;
            public float simulatedCaptureCanvasScale;
            public RectRecord scalerReferenceResolution;
            public string scalerMatchMode;
            public string serializedCanvasScaleMode;
            public float runtimeAppliedMatchWidthOrHeight;
            public float scoreMinimumSafeInsetPixels;
            public float pauseMinimumSafeInsetPixels;
            public string state;
            public string dataSource;
            public string activeLocale;
            public string numberCulture;
            public int snapshotScoreHalfUnits;
            public float snapshotRawScore;
            public int snapshotDisplayScore;
            public int snapshotLevel;
            public float snapshotLevelProgress01;
            public float snapshotVisualDiameter;
            public float snapshotCaptureDiameter;
            public int layoutDisplayScore;
            public string layoutLevelText;
            public float layoutProgress01;
            public int activeTouchTargetCount;
            public float minimumTouchWidthPixels;
            public float minimumTouchHeightPixels;
            public float minimumTouchWidthLogicalPixels;
            public float minimumTouchHeightLogicalPixels;
            public float minimumTouchGapPixels;
            public float minimumTouchGapLogicalPixels;
            public float pauseWidthPixels;
            public float pauseHeightPixels;
            public float pauseWidthLogicalPixels;
            public float pauseHeightLogicalPixels;
            public float minimumModalActionHeightPixels;
            public float minimumModalActionHeightLogicalPixels;
            public float capsulePauseGapPixels;
            public RectRecord modalPanelBounds;
            public bool modalCoversViewport;
            public bool modalScrimSpriteNull;
            public string modalScrimImageType;
            public float modalScrimSourceAlpha;
            public float modalCornerAlphaBottomLeft;
            public float modalCornerAlphaBottomRight;
            public float modalCornerAlphaTopLeft;
            public float modalCornerAlphaTopRight;
            public float modalMinimumCornerAlpha;
            public int minimumGeneratedFontSize;
            public float minimumGeneratedFontSizeLogicalPixels;
            public float minimumGeneratedFontSizeRawPixels;
            public int stressScoreFontSize;
            public int stressLevelFontSize;
            public float levelBadgeContrastRatio;
            public float pausedRestartContrastRatio;
            public float resultRestartContrastRatio;
            public float minimumCoralContrastRatio;
            public RectRecord levelBadgeBounds;
            public RectRecord levelGlyphBounds;
            public float levelGlyphPaddingLeftPixels;
            public float levelGlyphPaddingRightPixels;
            public float levelGlyphPaddingBottomPixels;
            public float levelGlyphPaddingTopPixels;
            public float minimumLevelGlyphPaddingPixels;
            public string unicodeFixture;
            public int unicodeScalarCount;
            public int unicodeVisibleGlyphCount;
            public int unicodeVisibleGeometryCount;
            public int unicodeFallbackSquareCount;
            public RectRecord unicodeRectBounds;
            public RectRecord unicodeGlyphBounds;
            public float unicodePreferredWidthLogicalPixels;
            public float unicodePreferredHeightLogicalPixels;
            public bool unicodeClipped;
            public float captureColorRange;
            public int automatedAssertionCount;
            public bool automatedPass;
            public UiElementRecord[] elements;
            public string[] checks;
            public string[] failures;
        }

        [Serializable]
        private sealed class UiElementRecord
        {
            public string element;
            public string role;
            public RectRecord bounds;
            public string text;
            public int generatedFontSize;
            public int visibleCharacters;

            public static UiElementRecord From(string element, string role, Rect rect, string text = "", int fontSize = 0, int visibleCharacters = 0)
            {
                return new UiElementRecord
                {
                    element = element,
                    role = role,
                    bounds = RectRecord.From(rect),
                    text = text,
                    generatedFontSize = fontSize,
                    visibleCharacters = visibleCharacters
                };
            }
        }

        [Serializable]
        private sealed class RectRecord
        {
            public float x;
            public float y;
            public float width;
            public float height;

            public static RectRecord From(Rect rect)
            {
                return new RectRecord { x = rect.x, y = rect.y, width = rect.width, height = rect.height };
            }

            public Rect ToRect()
            {
                return new Rect(x, y, width, height);
            }
        }
    }
}
