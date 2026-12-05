using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    public static class MacOSDebugBuildRunner
    {
        public static void Build()
        {
            var output = Environment.GetEnvironmentVariable("PB_MACOS_DEBUG_OUTPUT");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set PB_MACOS_DEBUG_OUTPUT to the output .app path.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled)
                    .Select(scene => scene.path).ToArray(),
                locationPathName = output,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development
            });
            if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors != 0 ||
                (report.summary.options & BuildOptions.Development) == 0)
                throw new InvalidOperationException("macOS Development build failed: " + report.summary.result);
            Debug.Log("PB MACOS DEBUG BUILD PASS: " + report.summary.options);
        }
    }
}
