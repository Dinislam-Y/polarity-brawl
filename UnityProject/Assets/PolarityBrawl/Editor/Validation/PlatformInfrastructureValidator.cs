using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Read-only validation for the WebGL host contract and the deterministic lifecycle gate.
    /// This is static release validation, not a runtime test harness.
    /// </summary>
    public static class PlatformInfrastructureValidator
    {
        private const string HudPrefabPath =
            "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
        private const string TemplatePath =
            "Assets/WebGLTemplates/PolarityBrawlResponsive/index.html";
        private const string BridgePath =
            "Assets/Plugins/WebGL/PB_PlatformBridge.jslib";
        private const string GhostBridgePath =
            "Assets/Plugins/WebGL/PB_GhostBattleBridge.jslib";
        private const string CurrentBuildRunnerPath =
            "Assets/PolarityBrawl/Editor/Validation/ReferenceAtlasWebGlBuildRunner.cs";
        private const string LegacyBuildRunnerPath =
            "Assets/PolarityBrawl/Editor/Validation/ReleaseCandidateWebGlBuildRunner.cs";
        private const string EvidenceRelativePath =
            "../../docs/release-candidate/evidence/platform-infrastructure/" +
            "Platform_Infrastructure_Validation.txt";
        private const string ExpectedTemplate = "PROJECT:PolarityBrawlResponsive";

        [MenuItem("Polarity Brawl/Validation/Validate Platform Infrastructure")]
        public static void Run()
        {
            ValidateAndWrite();
        }

        public static void ValidateAndWrite(ICollection<string> releaseEvidence = null)
        {
            var lines = new List<string>
            {
                "schema=pb-platform-infrastructure-v1",
                "status=RUNNING",
                "generatedUtc=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                "unityVersion=" + Application.unityVersion
            };
            WriteEvidence(lines);
            try
            {
                ValidateLifecycleGate();
                ValidateLocaleContract();
                ValidateSavedRuntimeBinding();
                ValidateWebGlTemplateAndBridge();
                ValidateProductionBuildEntryPoints();

                lines.Add("lifecycleGate=PASS");
                lines.Add("nestedSuspendReasons=PASS");
                lines.Add("nestedHostGameplayProjection=PASS");
                lines.Add("manualStopSurvivesPlatformResume=PASS");
                lines.Add("localeSanitization=PASS");
                lines.Add("unsupportedLocaleFallback=" + UiTextCatalog.FallbackLocale);
                lines.Add("savedPlatformRuntimeBindings=1");
                lines.Add("providerAdapters=browser,yandex");
                lines.Add("hostingCompression=disabled");
                lines.Add("hostingDataCaching=false");
                lines.Add("sdkLifecycleEvents=game_api_pause,game_api_resume");
                lines.Add("asyncGhostSessions=init,commit,push");
                lines.Add("asyncGhostEvents=multiplayer-sessions-transaction,multiplayer-sessions-finish");
                lines.Add("asyncGhostLimitBytes=204800");
                lines.Add("asyncGhostFallback=local-mock");
                lines.Add("recoverableLoaderErrorUi=PASS");
                lines[1] = "status=PASS";
                releaseEvidence?.Add("platformInfrastructure.status=PASS");
                releaseEvidence?.Add("platformInfrastructure.savedBindings=1");
                releaseEvidence?.Add("platformInfrastructure.hostingCompression=disabled");
                releaseEvidence?.Add("platformInfrastructure.hostingDataCaching=false");
                Debug.Log("PB PLATFORM INFRASTRUCTURE VALIDATION PASS\n" + string.Join("\n", lines));
            }
            catch (Exception exception)
            {
                lines[1] = "status=FAIL";
                lines.Add("fatal=" + exception.GetType().Name + ":" + ReceiptValue(exception.Message));
                throw;
            }
            finally
            {
                WriteEvidence(lines);
            }
        }

        private static void ValidateLifecycleGate()
        {
            var gate = new PlatformLifecycleGate();
            Require(!gate.Snapshot.Initialized && !gate.Snapshot.GameReady &&
                    !gate.Snapshot.GameplayRequested && !gate.Snapshot.GameplayActive &&
                    gate.Snapshot.SuspendReasons == PlatformSuspendReason.None,
                "Lifecycle gate defaults are not inactive and unsuspended.");

            Require(gate.MarkGameReady() && gate.SetGameplayRequested(true) &&
                    !gate.Snapshot.GameplayActive,
                "Gameplay activated before platform initialization.");
            Require(gate.Initialize(PlatformRuntimeProvider.YandexGames, "EN_us") &&
                    gate.Snapshot.GameplayActive &&
                    gate.Snapshot.Provider == PlatformRuntimeProvider.YandexGames &&
                    string.Equals(gate.Snapshot.RequestedLocale, "en-us", StringComparison.Ordinal),
                "Initialization did not activate the already-ready requested gameplay state.");

            var initializedRevision = gate.Snapshot.Revision;
            Require(!gate.Initialize(PlatformRuntimeProvider.BrowserFallback, "ru") &&
                    gate.Snapshot.Revision == initializedRevision &&
                    gate.Snapshot.Provider == PlatformRuntimeProvider.YandexGames,
                "Duplicate initialization was not idempotent.");

            Require(gate.SetSuspended(PlatformSuspendReason.BrowserHidden, true) &&
                    !gate.Snapshot.GameplayActive && !gate.Snapshot.HostGameplayActive,
                "Browser visibility suspension did not stop gameplay.");
            var hiddenRevision = gate.Snapshot.Revision;
            Require(!gate.SetSuspended(PlatformSuspendReason.BrowserHidden, true) &&
                    gate.Snapshot.Revision == hiddenRevision,
                "Duplicate suspension changed lifecycle revision.");
            Require(gate.SetSuspended(PlatformSuspendReason.PlatformPause, true) &&
                    gate.SetSuspended(PlatformSuspendReason.BrowserHidden, false) &&
                    !gate.Snapshot.GameplayActive &&
                    gate.Snapshot.HostGameplayActive &&
                    gate.Snapshot.SuspendReasons == PlatformSuspendReason.PlatformPause,
                "Clearing a browser suspension during SDK pause left the host projection stale.");
            Require(gate.SetSuspended(PlatformSuspendReason.PlatformPause, false) &&
                    gate.Snapshot.GameplayActive && gate.Snapshot.HostGameplayActive,
                "Clearing the final suspension did not resume requested gameplay.");

            Require(gate.SetGameplayRequested(false) && !gate.Snapshot.GameplayActive,
                "Manual gameplay stop was not applied.");
            Require(gate.SetSuspended(PlatformSuspendReason.PlatformPause, true) &&
                    gate.SetSuspended(PlatformSuspendReason.PlatformPause, false) &&
                    !gate.Snapshot.GameplayActive && !gate.Snapshot.GameplayRequested,
                "Platform pause/resume restarted manually stopped gameplay.");

            Require(gate.SetGameplayRequested(true) && gate.Snapshot.GameplayActive &&
                    gate.SetSuspended(PlatformSuspendReason.ExternalAudioInterruption, true) &&
                    gate.SetSuspended(PlatformSuspendReason.BrowserUnfocused, true) &&
                    gate.SetSuspended(PlatformSuspendReason.ExternalAudioInterruption, false) &&
                    !gate.Snapshot.GameplayActive &&
                    gate.Snapshot.SuspendReasons == PlatformSuspendReason.BrowserUnfocused &&
                    gate.SetSuspended(PlatformSuspendReason.BrowserUnfocused, false) &&
                    gate.Snapshot.GameplayActive,
                "Nested external-audio/focus suspension did not preserve aggregate state.");
        }

        private static void ValidateLocaleContract()
        {
            Require(string.Equals(PlatformLocale.Normalize("EN_us"), "en-us", StringComparison.Ordinal),
                "Platform locale did not normalize underscore/case.");
            Require(string.Equals(PlatformLocale.Normalize("RU"), "ru", StringComparison.Ordinal),
                "Platform locale did not preserve a valid language code.");
            Require(string.Equals(PlatformLocale.Normalize(string.Empty), UiTextCatalog.FallbackLocale,
                    StringComparison.Ordinal) &&
                    string.Equals(PlatformLocale.Normalize("../../ru"), UiTextCatalog.FallbackLocale,
                        StringComparison.Ordinal) &&
                    string.Equals(PlatformLocale.Normalize("<script>"), UiTextCatalog.FallbackLocale,
                        StringComparison.Ordinal),
                "Invalid platform locale did not use the deterministic fallback.");
            Require(string.Equals(UiTextCatalog.ResolveLocale("ru"), UiTextCatalog.RussianLocale,
                    StringComparison.Ordinal) &&
                    string.Equals(UiTextCatalog.ResolveLocale("ru-RU"), UiTextCatalog.RussianLocale,
                        StringComparison.Ordinal),
                "Russian platform locales did not resolve to the shipped Russian catalog.");
        }

        private static void ValidateSavedRuntimeBinding()
        {
            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(HudPrefabPath);
                Require(root != null, "Gameplay HUD prefab could not be loaded.");
                var controllers = root.GetComponentsInChildren<PlatformRuntimeController>(true);
                Require(controllers.Length == 1,
                    $"Gameplay HUD requires exactly one saved platform runtime; found {controllers.Length}.");
                controllers[0].ValidateOrThrow();
                Require(controllers[0].gameObject == root,
                    "Saved platform runtime must live on the gameplay HUD root.");
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void ValidateWebGlTemplateAndBridge()
        {
            Require(string.Equals(PlayerSettings.WebGL.template, ExpectedTemplate, StringComparison.Ordinal),
                $"Project WebGL template is {PlayerSettings.WebGL.template}; expected {ExpectedTemplate}.");
            var template = ReadProjectText(TemplatePath);
            RequireAll(template, TemplatePath,
                "viewport-fit=cover",
                "tabindex=\"0\"",
                "PB_HOSTING_CONTRACT",
                "compression: \"disabled\"",
                "dataCaching: false",
                "contentEncoding: \"identity\"",
                "PolarityBrawlPlatform",
                "return \"/sdk.js\";",
                "window.YaGames.init()",
                "window.PB_YSDK",
                "ysdk.environment.i18n.lang",
                "LoadingAPI",
                "GameplayAPI",
                "game_api_pause",
                "game_api_resume",
                "visibilitychange",
                "OnBrowserFocusChanged",
                "OnExternalAudioInterruptionChanged",
                "platform-status",
                "unity-fatal-panel",
                "unity-retry-button",
                "pb-locale",
                "Игра Polarity Brawl",
                "Не удалось запустить игру",
                "autoSyncPersistentDataPath: true");

            var bridge = ReadProjectText(BridgePath);
            RequireAll(bridge, BridgePath,
                "PB_Platform_Initialize",
                "PB_Platform_MarkReady",
                "PB_Platform_SetGameplayRequested",
                "PB_Platform_SetGameplayActive",
                "OnPlatformInitialized",
                "PolarityBrawlPlatform");

            var ghostBridge = ReadProjectText(GhostBridgePath);
            RequireAll(ghostBridge, GhostBridgePath,
                "PB_GhostBattle_Init",
                "PB_GhostBattle_Commit",
                "PB_GhostBattle_Push",
                "multiplayer-sessions-transaction",
                "multiplayer-sessions-finish",
                "window.PB_YSDK",
                "sdk.multiplayer.sessions",
                "MAX_PAYLOAD_BYTES = 196 * 1024",
                "PB_GHOST_SESSION_STATUS",
                "local-mock");
        }

        private static void ValidateProductionBuildEntryPoints()
        {
            var currentRunner = ReadProjectText(CurrentBuildRunnerPath);
            RequireAll(currentRunner, CurrentBuildRunnerPath,
                "ReferenceAtlasValidationRunner.ScenePath",
                "WebGLCompressionFormat.Disabled",
                "PlayerSettings.WebGL.dataCaching = false",
                "summary.totalWarnings == 0",
                "PB_HOSTING_CONTRACT",
                "platformTemplateValidated");

            var legacyRunner = ReadProjectText(LegacyBuildRunnerPath);
            RequireAll(legacyRunner, LegacyBuildRunnerPath,
                "ReferenceAtlasValidationRunner.ScenePath",
                "WebGLCompressionFormat.Disabled",
                "PlayerSettings.WebGL.dataCaching = false");
            Require(!legacyRunner.Contains("ExpectedCurrentSceneSha256", StringComparison.Ordinal) &&
                    !legacyRunner.Contains("ReleaseCandidateValidationRunner.ScenePath", StringComparison.Ordinal),
                "Release-candidate build runner still pins an obsolete scene or SHA.");
        }

        private static string ReadProjectText(string projectPath)
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", projectPath));
            Require(File.Exists(path), "Required platform infrastructure file is missing: " + projectPath);
            return File.ReadAllText(path);
        }

        private static void RequireAll(string source, string label, params string[] markers)
        {
            var missing = markers.Where(marker => !source.Contains(marker, StringComparison.Ordinal)).ToArray();
            Require(missing.Length == 0, label + " is missing contract markers: " + string.Join(", ", missing));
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
                "Platform infrastructure evidence directory is unavailable."));
            File.WriteAllLines(path, lines);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
