using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    // Packaging only. Deliberately does not start the generated Player.
    public static class StadiumGroundMacBuild
    {
        [Serializable] private sealed class Receipt
        {
            public string candidate, buildCommit, branch, unity, target, options;
            public string result, output, backend, bundleId, product;
            public string[] scenes;
            public int architecture, errors, warnings;
            public long bytes;
            public double seconds;
            public bool permanentGroundValidated, autoRunRequested;
        }
        public static void Build()
        {
            var output = Required("PB_MACOS_DEBUG_OUTPUT");
            var receiptPath = Required("PB_MACOS_BUILD_RECEIPT");
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneOSX)
                throw new InvalidOperationException("macOS build target and Edit Mode required.");
            if (!output.EndsWith(".app", StringComparison.Ordinal) || Directory.Exists(output))
                throw new InvalidOperationException("A new .app path is required; never overwrite old builds.");
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            const string stadium = "Assets/PolarityBrawl/Scenes/CityMaps/CityGrandDistricts.unity";
            if (!scenes.Contains(stadium)) throw new InvalidOperationException("Stadium map missing from build.");
            EditorSceneManager.OpenScene(stadium);
            var validator = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("PolarityBrawl.Editor.CityMaps.StadiumGroundBaker"))
                .FirstOrDefault(type => type != null);
            var validate = validator?.GetMethod("ValidateCurrent", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (validate == null) throw new InvalidOperationException("Permanent ground validator is not loaded.");
            validate.Invoke(null, null);
            var target = NamedBuildTarget.Standalone;
            var oldArchitecture = PlayerSettings.GetArchitecture(target);
            var oldProduct = PlayerSettings.productName;
            var oldBundle = PlayerSettings.GetApplicationIdentifier(target);
            try
            {
                PlayerSettings.SetArchitecture(target, 1);
                PlayerSettings.productName = "Polarity Brawl - Stadium Ground Test";
                PlayerSettings.SetApplicationIdentifier(target, "com.polaritybrawl.stadiumground40e7993f");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes, locationPathName = output,
                    target = BuildTarget.StandaloneOSX, targetGroup = BuildTargetGroup.Standalone,
                    options = BuildOptions.Development
                });
                var summary = report.summary;
                var receipt = new Receipt
                {
                    candidate = Required("PB_MACOS_SOURCE_COMMIT"),
                    buildCommit = Required("PB_MACOS_BUILD_COMMIT"),
                    branch = Required("PB_MACOS_BUILD_BRANCH"), unity = Application.unityVersion,
                    target = summary.platform.ToString(), options = summary.options.ToString(),
                    result = summary.result.ToString(), output = output, scenes = scenes,
                    backend = PlayerSettings.GetScriptingBackend(target).ToString(),
                    bundleId = PlayerSettings.GetApplicationIdentifier(target), product = PlayerSettings.productName,
                    architecture = PlayerSettings.GetArchitecture(target), errors = (int)summary.totalErrors,
                    warnings = (int)summary.totalWarnings, bytes = (long)summary.totalSize,
                    seconds = summary.totalTime.TotalSeconds, permanentGroundValidated = true,
                    autoRunRequested = (summary.options & BuildOptions.AutoRunPlayer) != 0
                };
                File.WriteAllText(receiptPath, JsonUtility.ToJson(receipt, true));
                if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0 ||
                    (summary.options & BuildOptions.Development) == 0 || receipt.autoRunRequested)
                    throw new InvalidOperationException("macOS Development build failed; see receipt.");
                Debug.Log("STADIUM_GROUND_MACOS_BUILD_SUCCEEDED " + receipt.buildCommit + " NO_LAUNCH");
            }
            finally
            {
                PlayerSettings.SetArchitecture(target, oldArchitecture);
                PlayerSettings.productName = oldProduct;
                PlayerSettings.SetApplicationIdentifier(target, oldBundle);
                AssetDatabase.SaveAssets();
            }
        }
        private static string Required(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("Missing " + name);
            return value;
        }
    }
}
