using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Permanent release-candidate validation/build entry point. It never authors scene content and builds only
    /// the already-saved RC scene. All temporary WebGL/editor settings are restored before the method returns.
    /// </summary>
    public static class ReleaseCandidateWebGlBuildRunner
    {
        private const string EvidenceFolderRelativeToRepository = ".codex-tmp/rc-webgl-current";
        private const string BuildFolderName = "build";
        private const string ReceiptFileName = "current-production-build-report.json";
        private const string ExpectedWebGlTemplate = "PROJECT:PolarityBrawlResponsive";
        private const string UrpAssetProjectPath = "Assets/PolarityBrawl/Settings/Rendering/PB_UniversalRenderPipeline.asset";

        [MenuItem("Polarity Brawl/Release Candidate/Validate Saved Scene Round Trip")]
        public static void ValidateAcceptanceSavedScene()
        {
            var validation = ValidateSavedSceneRoundTrip();
            Debug.Log(
                "PB RC SAVED SCENE ROUND-TRIP PASS\n" +
                $"scene={validation.scenePath}\n" +
                $"sha256Before={validation.sceneSha256Before}\n" +
                $"sha256AfterSave={validation.sceneSha256AfterSave}\n" +
                $"sha256AfterReopen={validation.sceneSha256AfterReopen}\n" +
                "dirtyBefore=false dirtyAfterSave=false dirtyAfterReopen=false");
        }

        [MenuItem("Polarity Brawl/Release Candidate/Build Production WebGL Acceptance")]
        public static void BuildAcceptanceProduction()
        {
            var evidenceFolder = EvidenceFolder();
            var outputFolder = BuildFolder();
            Directory.CreateDirectory(evidenceFolder);

            var receipt = new AcceptanceBuildReceipt
            {
                schema = "pb-rc-webgl-production-build-v5",
                generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                scene = ReferenceAtlasValidationRunner.ScenePath,
                outputDirectory = outputFolder,
                buildOptions = BuildOptions.None.ToString(),
                webGlTemplate = PlayerSettings.WebGL.template,
                originalActiveBuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString(),
                originalCompressionFormat = PlayerSettings.WebGL.compressionFormat.ToString(),
                originalDataCaching = PlayerSettings.WebGL.dataCaching,
                originalThreadsSupport = PlayerSettings.WebGL.threadsSupport,
                projectSettingsSha256Before = Sha256(ProjectSettingsPath()),
                editorBuildSettingsSha256Before = Sha256(EditorBuildSettingsPath()),
                sceneSha256 = Sha256(SceneFilePath()),
                urpAsset = UrpAssetProjectPath,
                urpSha256Before = Sha256(UrpAssetFilePath()),
                inputHashesBefore = CaptureInputHashes(),
                files = Array.Empty<AcceptanceBuildFile>()
            };

            var originalTarget = EditorUserBuildSettings.activeBuildTarget;
            var originalTargetGroup = BuildPipeline.GetBuildTargetGroup(originalTarget);
            var originalCompression = PlayerSettings.WebGL.compressionFormat;
            var originalDataCaching = PlayerSettings.WebGL.dataCaching;
            var originalThreadsSupport = PlayerSettings.WebGL.threadsSupport;
            Exception failure = null;

            try
            {
                receipt.preBuildValidation = ValidateSavedSceneRoundTrip();
                Require(string.Equals(receipt.sceneSha256, receipt.preBuildValidation.sceneSha256Before,
                        StringComparison.Ordinal),
                    "Receipt scene hash drifted before the build started.");
                Require(string.Equals(PlayerSettings.WebGL.template, ExpectedWebGlTemplate,
                        StringComparison.Ordinal),
                    $"Acceptance WebGL build must use {ExpectedWebGlTemplate}, not {PlayerSettings.WebGL.template}.");
                CleanExactBuildFolder(outputFolder);

                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL &&
                    !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL))
                    throw new InvalidOperationException("Unable to switch the active build target to WebGL.");

                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
                PlayerSettings.WebGL.dataCaching = false;
                PlayerSettings.WebGL.threadsSupport = false;
                AssetDatabase.SaveAssets();

                receipt.usedActiveBuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString();
                receipt.usedCompressionFormat = PlayerSettings.WebGL.compressionFormat.ToString();
                receipt.usedDataCaching = PlayerSettings.WebGL.dataCaching;
                receipt.usedThreadsSupport = PlayerSettings.WebGL.threadsSupport;
                Require(EditorUserBuildSettings.activeBuildTarget == BuildTarget.WebGL,
                    "Acceptance build did not activate the WebGL target.");
                Require(PlayerSettings.WebGL.compressionFormat == WebGLCompressionFormat.Disabled,
                    "Acceptance build compression must be disabled for a plain localhost server.");
                Require(!PlayerSettings.WebGL.dataCaching, "Acceptance build data caching must be disabled.");
                Require(!PlayerSettings.WebGL.threadsSupport,
                    "Acceptance build must not require WebGL threading/cross-origin isolation.");

                var buildOptions = new BuildPlayerOptions
                {
                    scenes = new[] { ReferenceAtlasValidationRunner.ScenePath },
                    locationPathName = outputFolder,
                    target = BuildTarget.WebGL,
                    targetGroup = BuildTargetGroup.WebGL,
                    options = BuildOptions.None
                };
                var report = BuildPipeline.BuildPlayer(buildOptions);
                var summary = report.summary;
                receipt.result = summary.result.ToString();
                receipt.totalErrors = summary.totalErrors;
                receipt.totalWarnings = summary.totalWarnings;
                receipt.totalSizeBytes = summary.totalSize.ToString(CultureInfo.InvariantCulture);
                receipt.totalTimeSeconds = summary.totalTime.TotalSeconds;
                receipt.reportPlatform = summary.platform.ToString();
                receipt.reportOptions = summary.options.ToString();

                Require(summary.result == BuildResult.Succeeded,
                    $"Production WebGL build result was {summary.result}.");
                Require(summary.totalErrors == 0,
                    $"Production WebGL build reported {summary.totalErrors} errors.");
                Require(summary.totalWarnings == 0,
                    $"Production WebGL build reported {summary.totalWarnings} warnings.");
                Require(summary.platform == BuildTarget.WebGL,
                    $"Production build report target drifted to {summary.platform}.");
                Require((summary.options & BuildOptions.Development) == 0,
                    $"Production build unexpectedly enabled BuildOptions.Development: {summary.options}.");

                receipt.files = ValidateAndEnumerateOutput(outputFolder);
                receipt.responsiveViewportValidated = true;
                receipt.platformTemplateValidated = true;
                receipt.outputValidated = true;
            }
            catch (Exception exception)
            {
                failure = exception;
                receipt.failure = exception.ToString();
            }
            finally
            {
                Exception restoreFailure = null;
                try
                {
                    PlayerSettings.WebGL.compressionFormat = originalCompression;
                    PlayerSettings.WebGL.dataCaching = originalDataCaching;
                    PlayerSettings.WebGL.threadsSupport = originalThreadsSupport;
                    AssetDatabase.SaveAssets();

                    if (EditorUserBuildSettings.activeBuildTarget != originalTarget &&
                        !EditorUserBuildSettings.SwitchActiveBuildTarget(originalTargetGroup, originalTarget))
                        throw new InvalidOperationException($"Unable to restore active build target {originalTarget}.");

                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
                catch (Exception exception)
                {
                    restoreFailure = exception;
                    receipt.restoreFailure = exception.ToString();
                }

                receipt.restoredActiveBuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString();
                receipt.restoredCompressionFormat = PlayerSettings.WebGL.compressionFormat.ToString();
                receipt.restoredDataCaching = PlayerSettings.WebGL.dataCaching;
                receipt.restoredThreadsSupport = PlayerSettings.WebGL.threadsSupport;
                receipt.projectSettingsSha256After = Sha256(ProjectSettingsPath());
                receipt.editorBuildSettingsSha256After = Sha256(EditorBuildSettingsPath());
                receipt.urpSha256After = Sha256(UrpAssetFilePath());
                receipt.inputHashesAfter = CaptureInputHashes();
                receipt.inputHashesRestored = InputHashesEqual(receipt.inputHashesBefore, receipt.inputHashesAfter);
                receipt.settingsRestored = restoreFailure == null &&
                                           EditorUserBuildSettings.activeBuildTarget == originalTarget &&
                                           PlayerSettings.WebGL.compressionFormat == originalCompression &&
                                           PlayerSettings.WebGL.dataCaching == originalDataCaching &&
                                           PlayerSettings.WebGL.threadsSupport == originalThreadsSupport &&
                                           string.Equals(receipt.projectSettingsSha256Before,
                                               receipt.projectSettingsSha256After, StringComparison.Ordinal) &&
                                           string.Equals(receipt.editorBuildSettingsSha256Before,
                                               receipt.editorBuildSettingsSha256After, StringComparison.Ordinal) &&
                                           string.Equals(receipt.urpSha256Before, receipt.urpSha256After,
                                               StringComparison.Ordinal) &&
                                           receipt.inputHashesRestored;
                receipt.completedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

                var receiptPath = Path.Combine(evidenceFolder, ReceiptFileName);
                File.WriteAllText(receiptPath, JsonUtility.ToJson(receipt, true), new UTF8Encoding(false));
                Debug.Log($"PB RC WEBGL BUILD RECEIPT: {receiptPath}");

                if (restoreFailure != null && failure == null) failure = restoreFailure;
                if (!receipt.settingsRestored && failure == null)
                    failure = new InvalidOperationException(
                        "WebGL acceptance build settings were not restored exactly; inspect the build receipt.");
            }

            if (failure != null)
                throw new InvalidOperationException(
                    $"PB RC production WebGL acceptance build failed. Receipt: {Path.Combine(evidenceFolder, ReceiptFileName)}",
                    failure);

            Debug.Log(
                "PB RC PRODUCTION WEBGL BUILD PASS\n" +
                $"scene={ReferenceAtlasValidationRunner.ScenePath}\n" +
                $"output={outputFolder}\n" +
                $"sizeBytes={receipt.totalSizeBytes}\n" +
                $"durationSeconds={receipt.totalTimeSeconds:R}\n" +
                $"files={receipt.files.Length}\n" +
                "settingsRestored=true");
        }

        private static SavedSceneValidation ValidateSavedSceneRoundTrip()
        {
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var sceneFile = SceneFilePath();
            Require(File.Exists(sceneFile), "Saved RC scene file is missing: " + sceneFile);
            var validation = new SavedSceneValidation
            {
                scenePath = ReferenceAtlasValidationRunner.ScenePath,
                sceneSha256Before = Sha256(sceneFile)
            };

            ReferenceAtlasValidationRunner.ValidateSavedProductionArenaInternal(false);
            var scene = SceneManager.GetActiveScene();
            Require(scene.IsValid() && scene.isLoaded && scene.path == ReferenceAtlasValidationRunner.ScenePath,
                "Current production validator did not leave the saved arena open.");
            Require(!scene.isDirty, "Saved RC scene was dirty before the round-trip save.");
            Require(EditorSceneManager.SaveScene(scene, ReferenceAtlasValidationRunner.ScenePath, false),
                "Unity failed to save the already-authored RC scene.");
            Require(!scene.isDirty, "Saved RC scene remained dirty after save.");
            validation.sceneSha256AfterSave = Sha256(sceneFile);
            Require(string.Equals(validation.sceneSha256Before, validation.sceneSha256AfterSave, StringComparison.Ordinal),
                "Saving the clean RC scene changed its serialized contents.");

            scene = EditorSceneManager.OpenScene(ReferenceAtlasValidationRunner.ScenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded && scene.path == ReferenceAtlasValidationRunner.ScenePath,
                "RC scene did not reopen from its saved asset.");
            Require(!scene.isDirty, "Reopened RC scene is unexpectedly dirty.");
            ReferenceAtlasValidationRunner.ValidateSavedProductionArenaInternal(false);
            scene = SceneManager.GetActiveScene();
            Require(scene.IsValid() && scene.isLoaded && scene.path == ReferenceAtlasValidationRunner.ScenePath &&
                    !scene.isDirty,
                "Current production validator did not preserve a clean reopened arena.");
            validation.sceneSha256AfterReopen = Sha256(sceneFile);
            Require(string.Equals(validation.sceneSha256Before, validation.sceneSha256AfterReopen, StringComparison.Ordinal),
                "RC scene contents changed across save/reopen validation.");
            validation.pass = true;
            return validation;
        }

        private static void CleanExactBuildFolder(string outputFolder)
        {
            var evidenceFolder = EvidenceFolder();
            var expected = Path.GetFullPath(Path.Combine(evidenceFolder, BuildFolderName));
            Require(string.Equals(outputFolder, expected, StringComparison.Ordinal),
                "Refusing to clean an unexpected build directory: " + outputFolder);
            Require(outputFolder.StartsWith(evidenceFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal),
                "Refusing to clean outside the RC acceptance evidence folder: " + outputFolder);

            if (Directory.Exists(outputFolder)) Directory.Delete(outputFolder, true);
            Directory.CreateDirectory(outputFolder);
        }

        private static AcceptanceBuildFile[] ValidateAndEnumerateOutput(string outputFolder)
        {
            var indexPath = Path.Combine(outputFolder, "index.html");
            RequireNonemptyFile(indexPath, "index.html");
            var indexSource = File.ReadAllText(indexPath);
            Require(indexSource.Contains("name=\"viewport\"", StringComparison.Ordinal) &&
                    indexSource.Contains("viewport-fit=cover", StringComparison.Ordinal) &&
                    indexSource.Contains("width: 100dvw", StringComparison.Ordinal) &&
                    indexSource.Contains("height: 100dvh", StringComparison.Ordinal) &&
                    indexSource.Contains("#unity-canvas", StringComparison.Ordinal) &&
                    indexSource.Contains("tabindex=\"0\"", StringComparison.Ordinal) &&
                    indexSource.Contains("PB_HOSTING_CONTRACT", StringComparison.Ordinal) &&
                    indexSource.Contains("compression: \"disabled\"", StringComparison.Ordinal) &&
                    indexSource.Contains("dataCaching: false", StringComparison.Ordinal) &&
                    indexSource.Contains("PolarityBrawlPlatform", StringComparison.Ordinal) &&
                    indexSource.Contains("window.YaGames.init()", StringComparison.Ordinal) &&
                    indexSource.Contains("game_api_pause", StringComparison.Ordinal) &&
                    indexSource.Contains("game_api_resume", StringComparison.Ordinal) &&
                    indexSource.Contains("platform-status", StringComparison.Ordinal) &&
                    indexSource.Contains("unity-fatal-panel", StringComparison.Ordinal) &&
                    indexSource.Contains("autoSyncPersistentDataPath: true", StringComparison.Ordinal) &&
                    !indexSource.Contains("/iPhone|iPad|iPod|Android/i", StringComparison.Ordinal) &&
                    !indexSource.Contains("canvas.style.width = \"960px\"", StringComparison.Ordinal) &&
                    !indexSource.Contains("canvas.style.height = \"600px\"", StringComparison.Ordinal),
                "WebGL output does not retain the user-agent-independent responsive viewport contract.");
            RequireSingleNonemptyMatch(outputFolder, "*.loader.js", "loader JavaScript");
            RequireSingleNonemptyMatch(outputFolder, "*.data", "data file");
            RequireSingleNonemptyMatch(outputFolder, "*.framework.js", "framework JavaScript");
            RequireSingleNonemptyMatch(outputFolder, "*.wasm", "WebAssembly binary");

            var compressedFiles = Directory.GetFiles(outputFolder, "*", SearchOption.AllDirectories)
                .Where(path => path.EndsWith(".br", StringComparison.OrdinalIgnoreCase) ||
                               path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Require(compressedFiles.Length == 0,
                "Compression-disabled acceptance output unexpectedly contains .br/.gz files: " +
                string.Join(", ", compressedFiles));

            return Directory.GetFiles(outputFolder, "*", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => new AcceptanceBuildFile
                {
                    relativePath = path.Substring(outputFolder.Length + 1)
                        .Replace(Path.DirectorySeparatorChar, '/'),
                    sizeBytes = new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture),
                    sha256 = Sha256(path)
                })
                .ToArray();
        }

        private static BuildInputHash[] CaptureInputHashes()
        {
            return new[]
            {
                InputHash(ReferenceAtlasValidationRunner.ScenePath, SceneFilePath()),
                InputHash(UrpAssetProjectPath, UrpAssetFilePath()),
                InputHash("ProjectSettings/ProjectSettings.asset", ProjectSettingsPath()),
                InputHash("ProjectSettings/EditorBuildSettings.asset", EditorBuildSettingsPath()),
                InputHash("ProjectSettings/TimeManager.asset", ProjectSettingFilePath("TimeManager.asset")),
                InputHash("ProjectSettings/GraphicsSettings.asset", ProjectSettingFilePath("GraphicsSettings.asset")),
                InputHash("ProjectSettings/QualitySettings.asset", ProjectSettingFilePath("QualitySettings.asset"))
            };
        }

        private static BuildInputHash InputHash(string projectPath, string filePath)
        {
            Require(File.Exists(filePath), "Build input file is missing: " + filePath);
            return new BuildInputHash { projectPath = projectPath, sha256 = Sha256(filePath) };
        }

        private static bool InputHashesEqual(BuildInputHash[] before, BuildInputHash[] after)
        {
            if (before == null || after == null || before.Length != after.Length) return false;
            return before.OrderBy(item => item.projectPath, StringComparer.Ordinal)
                .Zip(after.OrderBy(item => item.projectPath, StringComparer.Ordinal),
                    (left, right) => string.Equals(left.projectPath, right.projectPath, StringComparison.Ordinal) &&
                                     string.Equals(left.sha256, right.sha256, StringComparison.Ordinal))
                .All(equal => equal);
        }

        private static void RequireSingleNonemptyMatch(string outputFolder, string pattern, string label)
        {
            var matches = Directory.GetFiles(outputFolder, pattern, SearchOption.AllDirectories);
            Require(matches.Length == 1,
                $"Expected exactly one {label} ({pattern}), found {matches.Length}.");
            RequireNonemptyFile(matches[0], label);
        }

        private static void RequireNonemptyFile(string path, string label)
        {
            Require(File.Exists(path), "WebGL output is missing " + label + ": " + path);
            Require(new FileInfo(path).Length > 0, "WebGL output contains an empty " + label + ": " + path);
        }

        private static string EvidenceFolder()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../..", EvidenceFolderRelativeToRepository));
        }

        private static string BuildFolder()
        {
            return Path.GetFullPath(Path.Combine(EvidenceFolder(), BuildFolderName));
        }

        private static string SceneFilePath()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", ReferenceAtlasValidationRunner.ScenePath));
        }

        private static string UrpAssetFilePath()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", UrpAssetProjectPath));
        }

        private static string ProjectSettingsPath()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../ProjectSettings/ProjectSettings.asset"));
        }

        private static string EditorBuildSettingsPath()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../ProjectSettings/EditorBuildSettings.asset"));
        }

        private static string ProjectSettingFilePath(string fileName)
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../ProjectSettings", fileName));
        }

        private static string Sha256(string path)
        {
            using (var algorithm = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty)
                    .ToLowerInvariant();
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [Serializable]
        private sealed class AcceptanceBuildReceipt
        {
            public string schema;
            public string generatedUtc;
            public string completedUtc;
            public string unityVersion;
            public string scene;
            public string sceneSha256;
            public string urpAsset;
            public string urpSha256Before;
            public string urpSha256After;
            public string outputDirectory;
            public string buildOptions;
            public string webGlTemplate;
            public string result;
            public int totalErrors;
            public int totalWarnings;
            public string totalSizeBytes;
            public double totalTimeSeconds;
            public string reportPlatform;
            public string reportOptions;
            public bool outputValidated;
            public bool responsiveViewportValidated;
            public bool platformTemplateValidated;
            public SavedSceneValidation preBuildValidation;
            public string originalActiveBuildTarget;
            public string usedActiveBuildTarget;
            public string restoredActiveBuildTarget;
            public string originalCompressionFormat;
            public string usedCompressionFormat;
            public string restoredCompressionFormat;
            public bool originalDataCaching;
            public bool usedDataCaching;
            public bool restoredDataCaching;
            public bool originalThreadsSupport;
            public bool usedThreadsSupport;
            public bool restoredThreadsSupport;
            public bool settingsRestored;
            public string projectSettingsSha256Before;
            public string projectSettingsSha256After;
            public string editorBuildSettingsSha256Before;
            public string editorBuildSettingsSha256After;
            public BuildInputHash[] inputHashesBefore;
            public BuildInputHash[] inputHashesAfter;
            public bool inputHashesRestored;
            public AcceptanceBuildFile[] files;
            public string failure;
            public string restoreFailure;
        }

        [Serializable]
        private sealed class SavedSceneValidation
        {
            public string scenePath;
            public string sceneSha256Before;
            public string sceneSha256AfterSave;
            public string sceneSha256AfterReopen;
            public bool pass;
        }

        [Serializable]
        private sealed class AcceptanceBuildFile
        {
            public string relativePath;
            public string sizeBytes;
            public string sha256;
        }

        [Serializable]
        private sealed class BuildInputHash
        {
            public string projectPath;
            public string sha256;
        }
    }
}
