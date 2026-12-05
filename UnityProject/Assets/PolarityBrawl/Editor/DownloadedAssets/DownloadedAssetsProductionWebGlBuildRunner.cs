using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    /// <summary>
    /// Normal, non-development WebGL entry for the ordinary saved production arena. It runs only the
    /// DAPA read-only gate and never depends on the legacy 58-body arena validators.
    /// </summary>
    public static class DownloadedAssetsProductionWebGlBuildRunner
    {
        private const string ExpectedTemplate = "PROJECT:PolarityBrawlResponsive";

        [MenuItem("Polarity Brawl/Downloaded Assets/Build Normal Production WebGL")]
        public static void BuildNormalProductionWebGl()
        {
            var validation = DownloadedAssetsProductionArenaValidationRunner
                .ValidateSavedProductionArenaInternal(true);
            var buildScenes = CityMapSceneCatalog.GetAvailableBuildScenePaths(path =>
                AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null);
            foreach (var scenePath in buildScenes)
            {
                var savedScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (scenePath == CityMapSceneCatalog.DowntownScenePath)
                    PolarityBrawl.Editor.CityMaps.CargoTruckAuthoring.ValidateSaved(savedScene);
                Require(!savedScene.isDirty, "Preflight modified a saved build scene: " + scenePath);
            }
            var scene = EditorSceneManager.OpenScene(buildScenes[0], OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded && !scene.isDirty,
                "The saved production arena must be loaded and clean before WebGL build.");

            var output = BuildFolder();
            var receiptPath = ReceiptPath();
            Directory.CreateDirectory(Path.GetDirectoryName(receiptPath) ??
                                      throw new InvalidOperationException("Build receipt path has no parent."));

            var originalTarget = EditorUserBuildSettings.activeBuildTarget;
            Require(originalTarget == BuildTarget.WebGL,
                "Launch the explicitly authorized build with -buildTarget WebGL; the runner never switches targets.");
            var originalCompression = PlayerSettings.WebGL.compressionFormat;
            var originalDataCaching = PlayerSettings.WebGL.dataCaching;
            var originalThreads = PlayerSettings.WebGL.threadsSupport;
            var originalDevelopment = EditorUserBuildSettings.development;
            var originalConnectProfiler = EditorUserBuildSettings.connectProfiler;
            var originalAllowDebugging = EditorUserBuildSettings.allowDebugging;
            var buildSettingsBefore = EditorBuildSettings.scenes
                .Select(item => item.path + "|" + item.enabled).ToArray();
            var sceneHashBefore = Sha256(AbsoluteScenePath(buildScenes[0]));
            var buildSceneReceipts = buildScenes.Select(path => new BuildScene
            {
                path = path, sha256Before = Sha256(AbsoluteScenePath(path))
            }).ToArray();
            var gitBranch = Git("rev-parse", "--abbrev-ref", "HEAD");
            var gitHead = Git("rev-parse", "HEAD");
            var gitStatus = Git("status", "--porcelain");
            Require(string.IsNullOrEmpty(gitStatus), "Build requires a clean immutable candidate commit.");
            var receipt = new BuildReceipt
            {
                schema = "pb-downtown-normal-production-webgl-v2",
                generatedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                branch = gitBranch,
                candidateHead = gitHead,
                workingTreeCleanAtBuildStart = string.IsNullOrEmpty(gitStatus),
                scene = buildScenes[0],
                scenes = buildSceneReceipts,
                sceneSha256Before = sceneHashBefore,
                validationMappingSha256 = validation.mappingSha256,
                validationReceiptSha256 = Sha256(ValidationReceiptPath()),
                outputDirectory = output,
                buildOptions = BuildOptions.None.ToString(),
                developmentBuild = false,
                debugParameters = "NONE",
                acceptanceParameters = "NONE",
                originalActiveBuildTarget = originalTarget.ToString(),
                originalCompression = originalCompression.ToString(),
                originalDataCaching = originalDataCaching,
                originalThreadsSupport = originalThreads,
                originalDevelopment = originalDevelopment,
                originalConnectProfiler = originalConnectProfiler,
                originalAllowDebugging = originalAllowDebugging,
                files = Array.Empty<BuildFile>()
            };

            Exception failure = null;
            try
            {
                Require(PlayerSettings.WebGL.template == ExpectedTemplate,
                    $"Expected WebGL template {ExpectedTemplate}; found {PlayerSettings.WebGL.template}.");
                Require(EditorBuildSettings.scenes.Length == buildScenes.Length &&
                        EditorBuildSettings.scenes.Select((item, index) =>
                                item.enabled && item.path == buildScenes[index]).All(item => item) &&
                        EditorBuildSettings.scenes.Select(item => item.path)
                            .Distinct(StringComparer.Ordinal).Count() == buildScenes.Length,
                    "Ordinary Build Settings must equal the canonical release roster exactly " +
                    "(Loading, PolarityArena_RC, Downtown, Harbor, Gardens, GrandDistricts; " +
                    "no missing, duplicate, disabled, prototype, or gallery scenes).");
                CleanExactBuildFolder(output);

                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
                PlayerSettings.WebGL.dataCaching = false;
                PlayerSettings.WebGL.threadsSupport = false;
                EditorUserBuildSettings.development = false;
                EditorUserBuildSettings.connectProfiler = false;
                EditorUserBuildSettings.allowDebugging = false;
                receipt.productionCompression = PlayerSettings.WebGL.compressionFormat.ToString();
                receipt.productionDataCaching = PlayerSettings.WebGL.dataCaching;
                receipt.productionThreadsSupport = PlayerSettings.WebGL.threadsSupport;
                AssetDatabase.SaveAssets();

                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = buildScenes,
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
                Require((summary.options & BuildOptions.Development) == 0 &&
                        (summary.options & BuildOptions.ConnectWithProfiler) == 0 &&
                        (summary.options & BuildOptions.AllowDebugging) == 0,
                    "Normal production WebGL unexpectedly enabled development/debug/profiler options.");

                receipt.files = ValidateOutput(output, PlayerSettings.productName);
                receipt.outputValidated = true;
                receipt.platformTemplateValidated = true;
                receipt.sceneSha256After = Sha256(AbsoluteScenePath(buildScenes[0]));
                foreach (var buildScene in buildSceneReceipts)
                {
                    buildScene.sha256After = Sha256(AbsoluteScenePath(buildScene.path));
                    Require(buildScene.sha256Before == buildScene.sha256After,
                        "Saved scene changed during WebGL build: " + buildScene.path);
                }
                Require(receipt.sceneSha256After == sceneHashBefore,
                    "Saved production scene changed during WebGL build.");
                Require(buildSettingsBefore.SequenceEqual(EditorBuildSettings.scenes
                        .Select(item => item.path + "|" + item.enabled), StringComparer.Ordinal),
                    "Normal WebGL entry changed ordinary Editor Build Settings.");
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
                    PlayerSettings.WebGL.threadsSupport = originalThreads;
                    EditorUserBuildSettings.development = originalDevelopment;
                    EditorUserBuildSettings.connectProfiler = originalConnectProfiler;
                    EditorUserBuildSettings.allowDebugging = originalAllowDebugging;
                    AssetDatabase.SaveAssets();
                    Require(EditorUserBuildSettings.activeBuildTarget == originalTarget,
                        "Build unexpectedly changed the active target.");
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
                receipt.restoredDevelopment = EditorUserBuildSettings.development;
                receipt.restoredConnectProfiler = EditorUserBuildSettings.connectProfiler;
                receipt.restoredAllowDebugging = EditorUserBuildSettings.allowDebugging;
                receipt.settingsRestored = restoreFailure == null &&
                                           EditorUserBuildSettings.activeBuildTarget == originalTarget &&
                                           PlayerSettings.WebGL.compressionFormat == originalCompression &&
                                           PlayerSettings.WebGL.dataCaching == originalDataCaching &&
                                           PlayerSettings.WebGL.threadsSupport == originalThreads &&
                                           EditorUserBuildSettings.development == originalDevelopment &&
                                           EditorUserBuildSettings.connectProfiler == originalConnectProfiler &&
                                           EditorUserBuildSettings.allowDebugging == originalAllowDebugging;
                receipt.completedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                File.WriteAllText(receiptPath, JsonUtility.ToJson(receipt, true), new UTF8Encoding(false));
                if (restoreFailure != null && failure == null) failure = restoreFailure;
                if (!receipt.settingsRestored && failure == null)
                    failure = new InvalidOperationException("Temporary WebGL settings were not restored.");
            }

            if (failure != null)
                throw new InvalidOperationException("DAPA normal production WebGL build failed.", failure);

            Debug.Log("PB DAPA NORMAL PRODUCTION WEBGL PASS\n" +
                      $"output={output}\nsceneSha256={receipt.sceneSha256After}\n" +
                      $"sizeBytes={receipt.totalSizeBytes}\ndurationSeconds={receipt.durationSeconds:R}\n" +
                      $"branch={receipt.branch}\ncandidateHead={receipt.candidateHead}\n" +
                      "development=false debugParameters=NONE acceptanceParameters=NONE settingsRestored=true");
        }

        private static BuildFile[] ValidateOutput(string output, string productName)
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
                    html.Contains(productName, StringComparison.Ordinal),
                "Generated WebGL player does not retain the ordinary responsive/lifecycle template.");
            RequireOne(output, "*.loader.js", "loader JavaScript");
            RequireOne(output, "*.data", "data payload");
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
            var files = Directory.GetFiles(output, pattern, SearchOption.AllDirectories);
            Require(files.Length == 1, $"Expected one {label}; found {files.Length}.");
            RequireNonempty(files[0], label);
        }

        private static void RequireNonempty(string path, string label) =>
            Require(File.Exists(path) && new FileInfo(path).Length > 0,
                "Missing or empty " + label + ": " + path);

        private static void CleanExactBuildFolder(string output)
        {
            var expected = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../.codex-tmp/dapa-webgl/build"));
            Require(output == expected, "Refusing to clean unexpected build folder: " + output);
            if (Directory.Exists(output)) Directory.Delete(output, true);
            Directory.CreateDirectory(output);
        }

        private static string BuildFolder() => Path.GetFullPath(Path.Combine(Application.dataPath,
            "../../.codex-tmp/dapa-webgl/build"));

        private static string ReceiptPath() => Path.GetFullPath(Path.Combine(Application.dataPath,
            "../../.codex-tmp/dapa-webgl/build-receipt.json"));

        private static string ValidationReceiptPath() => Path.GetFullPath(Path.Combine(Application.dataPath,
            "../../.codex-tmp/dapa/validation.json"));

        private static string AbsoluteScenePath(string scenePath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", scenePath));

        private static string Git(params string[] arguments)
        {
            var start = new ProcessStartInfo
            {
                FileName = "/usr/bin/git",
                WorkingDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "../..")),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            Require(process != null, "Unable to start git for build provenance.");
            var output = process.StandardOutput.ReadToEnd().Trim();
            var error = process.StandardError.ReadToEnd().Trim();
            process.WaitForExit();
            Require(process.ExitCode == 0, "Git build provenance failed: " + error);
            return output;
        }

        private static string Sha256(string path)
        {
            using var algorithm = SHA256.Create();
            using var stream = File.OpenRead(path);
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
            public string branch;
            public string candidateHead;
            public bool workingTreeCleanAtBuildStart;
            public string scene;
            public BuildScene[] scenes;
            public string sceneSha256Before;
            public string sceneSha256After;
            public string validationMappingSha256;
            public string validationReceiptSha256;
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
            public bool productionThreadsSupport;
            public string originalActiveBuildTarget;
            public string originalCompression;
            public bool originalDataCaching;
            public bool originalThreadsSupport;
            public bool originalDevelopment;
            public bool originalConnectProfiler;
            public bool originalAllowDebugging;
            public string restoredActiveBuildTarget;
            public string restoredCompression;
            public bool restoredDataCaching;
            public bool restoredThreadsSupport;
            public bool restoredDevelopment;
            public bool restoredConnectProfiler;
            public bool restoredAllowDebugging;
            public bool settingsRestored;
            public string failure;
            public string restoreFailure;
            public BuildFile[] files;
        }

        [Serializable]
        private sealed class BuildScene
        {
            public string path;
            public string sha256Before;
            public string sha256After;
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
