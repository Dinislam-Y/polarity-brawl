using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Emits the run manifest binding an evidence bundle to the exact candidate
    /// revision. Invoked from CI as
    /// <c>-executeMethod PolarityBrawl.Editor.Validation.AbsorptionEvidenceManifest.Emit</c>
    /// after the test runs.
    ///
    /// Provenance rules:
    /// <list type="bullet">
    /// <item><c>PB_ADS_CANDIDATE_SHA</c> pins the expected revision (CI/isolated
    /// copy). When git is reachable, it is cross-checked against
    /// <c>git rev-parse HEAD</c> and a mismatch fails the emit.</item>
    /// <item>Without the pin, HEAD is read from the repository that contains the
    /// project. If the harness source paths are dirty relative to HEAD, the emit
    /// fails — evidence must bind to committed content.</item>
    /// <item>If neither source yields a SHA, no manifest is written at all:
    /// unbound evidence must never look bound.</item>
    /// </list>
    /// </summary>
    public static class AbsorptionEvidenceManifest
    {
        private static readonly string[] HarnessPaths =
        {
            "UnityProject/Assets/PolarityBrawl/Tests/Support/Absorption",
            "UnityProject/Assets/PolarityBrawl/Tests/PlayMode/AbsorptionRegressionHarnessPlayModeTests.cs",
            "UnityProject/Assets/PolarityBrawl/Tests/EditMode/AbsorptionHarnessContractEditModeTests.cs",
            "UnityProject/Assets/PolarityBrawl/Editor/Validation/AbsorptionEvidenceManifest.cs"
        };

        public static void Emit()
        {
            var root = Environment.GetEnvironmentVariable("PB_ADS_REGRESSION_EVIDENCE");
            if (string.IsNullOrEmpty(root))
            {
                UnityEngine.Debug.LogWarning(
                    "PB_ADS_REGRESSION_EVIDENCE unset — manifest not written.");
                return;
            }
            Directory.CreateDirectory(root);

            var repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            var pinned = Environment.GetEnvironmentVariable("PB_ADS_CANDIDATE_SHA");
            var head = RunGit(repoRoot, "rev-parse HEAD");
            string candidateSha;
            if (head != null)
            {
                // Whenever git is reachable the harness paths must be clean —
                // evidence bound to a SHA must describe committed content.
                var dirty = RunGit(repoRoot,
                    "status --porcelain -- " +
                    string.Join(" ", HarnessPaths.Select(p => $"\"{p}\"")));
                if (!string.IsNullOrEmpty(dirty))
                {
                    UnityEngine.Debug.LogError(
                        "AbsorptionEvidenceManifest: harness paths are dirty vs HEAD:\n" +
                        dirty + "\nEvidence NOT bound — refusing emit.");
                    return;
                }
            }
            if (!string.IsNullOrEmpty(pinned))
            {
                candidateSha = pinned;
                if (head != null &&
                    !string.Equals(head, pinned, StringComparison.OrdinalIgnoreCase))
                {
                    UnityEngine.Debug.LogError(
                        $"AbsorptionEvidenceManifest: pinned candidate {pinned} != " +
                        $"working-copy HEAD {head}. Evidence NOT bound — refusing emit.");
                    return;
                }
            }
            else if (head != null)
            {
                candidateSha = head;
            }
            else
            {
                UnityEngine.Debug.LogError(
                    "AbsorptionEvidenceManifest: no PB_ADS_CANDIDATE_SHA and git " +
                    "rev-parse failed — evidence is unbound; refusing emit.");
                return;
            }

            var artifacts = new List<string>();
            var sums = new List<string>();
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel == "candidate.json" || rel == "sha256-manifest.json") continue;
                var hash = Sha256(file);
                artifacts.Add($"{{\"path\":\"{Escape(rel)}\",\"sha256\":\"{hash}\"}}");
                sums.Add($"{hash}  {rel}");
            }
            var sumsText = string.Join("\n", sums) + "\n";
            string bundleDigest;
            using (var sha = SHA256.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(sumsText);
                var d = sha.ComputeHash(bytes);
                var sb = new StringBuilder(64);
                foreach (var x in d) sb.Append(x.ToString("x2"));
                bundleDigest = sb.ToString();
            }

            var required = RequiredRuntimeTypes();
            var c = new StringBuilder(512);
            c.Append("{\n");
            c.Append("  \"schemaVersion\": 1,\n");
            c.AppendFormat("  \"candidateSha\": \"{0}\",\n", candidateSha);
            c.AppendFormat("  \"unityVersion\": \"{0}\",\n", Application.unityVersion);
            c.AppendFormat("  \"platform\": \"{0}\",\n", Application.platform);
            c.AppendFormat("  \"development\": {0},\n",
                UnityEngine.Debug.isDebugBuild ? "true" : "false");
            c.AppendFormat("  \"emittedUtc\": \"{0:O}\",\n", DateTime.UtcNow);
            c.Append("  \"requiredRuntimeTypes\": [\n");
            for (var i = 0; i < required.Length; i++)
                c.AppendFormat("    \"{0}\"{1}\n", required[i],
                    i + 1 < required.Length ? "," : "");
            c.Append("  ]\n}\n");
            File.WriteAllText(Path.Combine(root, "candidate.json"), c.ToString());

            var m = new StringBuilder(1024);
            m.Append("{\n");
            m.AppendFormat("  \"bundleDigestSha256\": \"{0}\",\n", bundleDigest);
            m.AppendFormat("  \"sumsUtf8\": \"{0}\",\n",
                sumsText.Replace("\\", "\\\\").Replace("\"", "\\\"")
                        .Replace("\n", "\\n").Replace("\r", ""));
            m.Append("  \"artifacts\": [\n    ");
            m.Append(string.Join(",\n    ", artifacts));
            m.Append("\n  ]\n}\n");
            File.WriteAllText(Path.Combine(root, "sha256-manifest.json"), m.ToString());
            UnityEngine.Debug.Log(
                $"AbsorptionEvidenceManifest: bound candidate {candidateSha} with " +
                $"{artifacts.Count} artifact hashes; bundle digest {bundleDigest}.");
        }

        /// <summary>
        /// The ADS-R11 required-type list, read from the test support assembly when
        /// present so the manifest stays in lockstep with the validator. Falls back
        /// to the frozen literal list when tests are not compiled.
        /// </summary>
        private static string[] RequiredRuntimeTypes()
        {
            var type = Type.GetType(
                "PolarityBrawl.Tests.Absorption.AdsPlayerReceiptValidator, " +
                "PolarityBrawl.AbsorptionTestSupport");
            var value = type?.GetField("RequiredTypes",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                ?.GetValue(null) as string[];
            return value ?? new[]
            {
                "PolarityBrawl.Runtime.RuntimeCollectibleBody",
                "PolarityBrawl.Runtime.CollectibleCaptureGeometry",
                "PolarityBrawl.Runtime.CaptureGeometryLibrary",
                "PolarityBrawl.Runtime.PolarityArenaSession",
                "PolarityBrawl.Runtime.ApertureContactModifier"
            };
        }

        private static string RunGit(string repoRoot, string args)
        {
            try
            {
                var psi = new ProcessStartInfo("git", $"-C \"{repoRoot}\" {args}")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var process = Process.Start(psi);
                var output = process.StandardOutput.ReadToEnd().Trim();
                if (!process.WaitForExit(10000))
                {
                    try { process.Kill(); } catch { /* best effort */ }
                    return null;
                }
                return process.ExitCode == 0 ? output : null;
            }
            catch { return null; }
        }

        private static string Sha256(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            var hash = sha.ComputeHash(stream);
            var b = new StringBuilder(64);
            foreach (var x in hash) b.Append(x.ToString("x2"));
            return b.ToString();
        }

        private static string Escape(string value)
        {
            return value?.Replace("\\", "\\\\").Replace("\"", "\\\"") ?? string.Empty;
        }
    }
}
