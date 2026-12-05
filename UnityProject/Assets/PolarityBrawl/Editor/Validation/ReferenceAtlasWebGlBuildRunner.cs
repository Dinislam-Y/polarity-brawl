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

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Builds the saved production arena with normal player settings. This entry point does not
    /// author content and does not enable development, debug, or acceptance runtime behaviour.
    /// </summary>
    public static class ReferenceAtlasWebGlBuildRunner
    {
        private const string ExpectedTemplate = "PROJECT:PolarityBrawlResponsive";
        private const string ReceiptName = "ItemArena_WebGL_Production_Build.json";
        private const string ProductionPlayerTitle = "Polarity Brawl - Item Arena";

        [MenuItem("Polarity Brawl/Reference Atlas/Build Normal Production WebGL")]
        public static void BuildNormalProductionWebGl()
        {
            ReferenceAtlasValidationRunner.ValidateSavedProductionArenaInternal(true);
            var scene = EditorSceneManager.OpenScene(ReferenceAtlasValidationRunner.ScenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded && !scene.isDirty,
                "The production scene must be loaded from disk and clean before the build.");

            var output = BuildFolder();
            var receiptPath = ReceiptPath();
            Directory.CreateDirectory(Path.GetDirectoryName(receiptPath) ??
                                      throw new InvalidOperationException("Receipt folder is invalid."));

            var originalTarget = EditorUserBuildSettings.activeBuildTarget;
            var originalGroup = BuildPipeline.GetBuildTargetGroup(originalTarget);
            var originalCompression = PlayerSettings.WebGL.compressionFormat;
            var originalCaching = PlayerSettings.WebGL.dataCaching;
            var originalThreads = PlayerSettings.WebGL.threadsSupport;
            var originalProductName = PlayerSettings.productName;
            var sceneHashBefore = Sha256(AbsoluteScenePath());
            var receipt = new BuildReceipt
            {
                schema = "pb-item-arena-normal-production-webgl-v2",
                generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                scene = ReferenceAtlasValidationRunner.ScenePath,
                sceneSha256Before = sceneHashBefore,
                outputDirectory = output,
                buildOptions = BuildOptions.None.ToString(),
                developmentBuild = false,
                debugParameters = "NONE",
                acceptanceParameters = "NONE",
                originalActiveBuildTarget = originalTarget.ToString(),
                originalCompression = originalCompression.ToString(),
                originalDataCaching = originalCaching,
                originalThreadsSupport = originalThreads,
                originalProductName = originalProductName,
                files = Array.Empty<BuildFile>()
            };

            Exception failure = null;
            try
            {
                Require(string.Equals(PlayerSettings.WebGL.template, ExpectedTemplate, StringComparison.Ordinal),
                    $"Expected WebGL template {ExpectedTemplate}; found {PlayerSettings.WebGL.template}.");
                CleanExactBuildFolder(output);

                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL &&
                    !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL))
                    throw new InvalidOperationException("Unable to activate the WebGL build target.");

                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
                PlayerSettings.WebGL.dataCaching = false;
                PlayerSettings.WebGL.threadsSupport = false;
                PlayerSettings.productName = ProductionPlayerTitle;
                receipt.productionCompression = PlayerSettings.WebGL.compressionFormat.ToString();
                receipt.productionDataCaching = PlayerSettings.WebGL.dataCaching;
                AssetDatabase.SaveAssets();

                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { ReferenceAtlasValidationRunner.ScenePath },
                    locationPathName = output,
                    target = BuildTarget.WebGL,
                    targetGroup = BuildTargetGroup.WebGL,
                    options = BuildOptions.None
                });
                var summary = report.summary;
                receipt.result = summary.result.ToString();
                receipt.totalErrors = summary.totalErrors;
                receipt.totalWarnings = summary.totalWarnings;
                receipt.totalSizeBytes = summary.totalSize.ToString(CultureInfo.InvariantCulture);
                receipt.durationSeconds = summary.totalTime.TotalSeconds;
                receipt.reportOptions = summary.options.ToString();

                Require(summary.result == BuildResult.Succeeded,
                    "Normal production WebGL build failed: " + summary.result);
                Require(summary.totalErrors == 0,
                    $"Normal production WebGL build reported {summary.totalErrors} errors.");
                Require(summary.totalWarnings == 0,
                    $"Normal production WebGL build reported {summary.totalWarnings} warnings.");
                Require((summary.options & BuildOptions.Development) == 0,
                    "Normal production WebGL build unexpectedly enabled Development.");

                receipt.files = ValidateOutput(output);
                receipt.outputValidated = true;
                receipt.platformTemplateValidated = true;
                receipt.sceneSha256After = Sha256(AbsoluteScenePath());
                Require(string.Equals(sceneHashBefore, receipt.sceneSha256After, StringComparison.Ordinal),
                    "The production scene changed during the build.");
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
                    PlayerSettings.WebGL.dataCaching = originalCaching;
                    PlayerSettings.WebGL.threadsSupport = originalThreads;
                    PlayerSettings.productName = originalProductName;
                    AssetDatabase.SaveAssets();

                    if (EditorUserBuildSettings.activeBuildTarget != originalTarget &&
                        !EditorUserBuildSettings.SwitchActiveBuildTarget(originalGroup, originalTarget))
                        throw new InvalidOperationException("Unable to restore build target " + originalTarget + ".");
                    AssetDatabase.SaveAssets();
                }
                catch (Exception exception)
                {
                    restoreFailure = exception;
                    receipt.restoreFailure = exception.ToString();
                }

                receipt.restoredActiveBuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString();
                receipt.restoredCompression = PlayerSettings.WebGL.compressionFormat.ToString();
                receipt.restoredDataCaching = PlayerSettings.WebGL.dataCaching;
                receipt.restoredThreadsSupport = PlayerSettings.WebGL.threadsSupport;
                receipt.restoredProductName = PlayerSettings.productName;
                receipt.settingsRestored = restoreFailure == null &&
                                           EditorUserBuildSettings.activeBuildTarget == originalTarget &&
                                           PlayerSettings.WebGL.compressionFormat == originalCompression &&
                                           PlayerSettings.WebGL.dataCaching == originalCaching &&
                                           PlayerSettings.WebGL.threadsSupport == originalThreads &&
                                           string.Equals(PlayerSettings.productName, originalProductName,
                                               StringComparison.Ordinal);
                receipt.completedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                File.WriteAllText(receiptPath, JsonUtility.ToJson(receipt, true), new UTF8Encoding(false));
                if (restoreFailure != null && failure == null) failure = restoreFailure;
                if (!receipt.settingsRestored && failure == null)
                    failure = new InvalidOperationException("Temporary WebGL settings were not restored.");
            }

            if (failure != null)
                throw new InvalidOperationException("Item Arena normal production WebGL build failed.", failure);

            Debug.Log(
                "PB ITEM ARENA NORMAL PRODUCTION WEBGL PASS\n" +
                $"output={output}\n" +
                $"sceneSha256={receipt.sceneSha256After}\n" +
                $"sizeBytes={receipt.totalSizeBytes}\n" +
                $"durationSeconds={receipt.durationSeconds:R}\n" +
                "development=false debugParameters=NONE acceptanceParameters=NONE settingsRestored=true");
        }

        private static BuildFile[] ValidateOutput(string output)
        {
            var indexPath = Path.Combine(output, "index.html");
            RequireNonempty(indexPath, "index.html");
            var html = File.ReadAllText(indexPath);
            Require(html.Contains("name=\"viewport\"", StringComparison.Ordinal) &&
                    html.Contains("viewport-fit=cover", StringComparison.Ordinal) &&
                    html.Contains("#unity-canvas", StringComparison.Ordinal) &&
                    html.Contains("tabindex=\"0\"", StringComparison.Ordinal) &&
                    html.Contains("PB_HOSTING_CONTRACT", StringComparison.Ordinal) &&
                    html.Contains("compression: \"disabled\"", StringComparison.Ordinal) &&
                    html.Contains("dataCaching: false", StringComparison.Ordinal) &&
                    html.Contains("PolarityBrawlPlatform", StringComparison.Ordinal) &&
                    html.Contains("YaGames.init()", StringComparison.Ordinal) &&
                    html.Contains("game_api_pause", StringComparison.Ordinal) &&
                    html.Contains("game_api_resume", StringComparison.Ordinal) &&
                    html.Contains("platform-status", StringComparison.Ordinal) &&
                    html.Contains("unity-fatal-panel", StringComparison.Ordinal) &&
                    html.Contains("autoSyncPersistentDataPath: true", StringComparison.Ordinal) &&
                    html.Contains(ProductionPlayerTitle, StringComparison.Ordinal),
                "Generated player does not retain the responsive platform/lifecycle template.");
            RequireOne(output, "*.loader.js", "loader JavaScript");
            RequireOne(output, "*.data", "data file");
            RequireOne(output, "*.framework.js", "framework JavaScript");
            RequireOne(output, "*.wasm", "WebAssembly binary");
            Require(!Directory.GetFiles(output, "*.br", SearchOption.AllDirectories).Any() &&
                    !Directory.GetFiles(output, "*.gz", SearchOption.AllDirectories).Any(),
                "Compression-disabled localhost build contains compressed payloads.");

            return Directory.GetFiles(output, "*", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => new BuildFile
                {
                    relativePath = path.Substring(output.Length + 1).Replace(Path.DirectorySeparatorChar, '/'),
                    sizeBytes = new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture),
                    sha256 = Sha256(path)
                }).ToArray();
        }

        private static void RequireOne(string output, string pattern, string label)
        {
            var paths = Directory.GetFiles(output, pattern, SearchOption.AllDirectories);
            Require(paths.Length == 1, $"Expected one {label}; found {paths.Length}.");
            RequireNonempty(paths[0], label);
        }

        private static void RequireNonempty(string path, string label)
        {
            Require(File.Exists(path) && new FileInfo(path).Length > 0, "Missing or empty " + label + ": " + path);
        }

        private static void CleanExactBuildFolder(string output)
        {
            var expected = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../.codex-tmp/reference-atlas-webgl/build"));
            Require(string.Equals(output, expected, StringComparison.Ordinal),
                "Refusing to clean unexpected build folder: " + output);
            if (Directory.Exists(output)) Directory.Delete(output, true);
            Directory.CreateDirectory(output);
        }

        private static string BuildFolder() => Path.GetFullPath(Path.Combine(Application.dataPath,
            "../../.codex-tmp/reference-atlas-webgl/build"));

        private static string ReceiptPath() => Path.GetFullPath(Path.Combine(Application.dataPath,
            "../../docs/release-candidate/evidence/reference-atlas", ReceiptName));

        private static string AbsoluteScenePath() => Path.GetFullPath(Path.Combine(Application.dataPath, "..",
            ReferenceAtlasValidationRunner.ScenePath));

        private static string Sha256(string path)
        {
            using (var algorithm = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty)
                    .ToLowerInvariant();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [Serializable]
        private sealed class BuildReceipt
        {
            public string schema;
            public string generatedUtc;
            public string completedUtc;
            public string unityVersion;
            public string scene;
            public string sceneSha256Before;
            public string sceneSha256After;
            public string outputDirectory;
            public string buildOptions;
            public bool developmentBuild;
            public string debugParameters;
            public string acceptanceParameters;
            public string result;
            public int totalErrors;
            public int totalWarnings;
            public string totalSizeBytes;
            public double durationSeconds;
            public string reportOptions;
            public bool outputValidated;
            public bool platformTemplateValidated;
            public string productionCompression;
            public bool productionDataCaching;
            public string originalActiveBuildTarget;
            public string originalCompression;
            public bool originalDataCaching;
            public bool originalThreadsSupport;
            public string originalProductName;
            public string restoredActiveBuildTarget;
            public string restoredCompression;
            public bool restoredDataCaching;
            public bool restoredThreadsSupport;
            public string restoredProductName;
            public bool settingsRestored;
            public string failure;
            public string restoreFailure;
            public BuildFile[] files;
        }

        [Serializable]
        private sealed class BuildFile
        {
            public string relativePath;
            public string sizeBytes;
            public string sha256;
        }
    }
}
