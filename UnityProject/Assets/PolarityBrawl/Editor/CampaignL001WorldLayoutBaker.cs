using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor
{
    public static class CampaignL001WorldLayoutBaker
    {
        private const string OutputAssetPath =
            "Assets/PolarityBrawl/Resources/Campaign/L001-world-layout.json";
        private const string NormalizedPath =
            "UnityProject/Assets/PolarityBrawl/Resources/Campaign/L001-normalized-layout.json";
        private const string CandidatePath =
            "docs/tasks/pb-campaign-l001-world-conversion-001/WORLD_LAYOUT_CANDIDATE.json";
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private static readonly (string path, string sha256)[] ImmutableInputs =
        {
            ("docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/23_LEVEL_AUTHORING_RULES.md",
                "c726abbc1db12064dcd7504ea54515d475acd197921ed1ca6bc653346b89f863"),
            ("docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/11_ARENAS_AND_ENEMIES.md",
                "4d6276c252a8f8f6330e3f843598ff873b298c48499bd215556dc6f4faa610f5"),
            (NormalizedPath, CampaignLevelWorldLayout.ExpectedNormalizedFileSha256),
            ("UnityProject/Assets/PolarityBrawl/Core/GameplayContracts.cs",
                "e043f59d6b0569decffb739a4606632dd4383c05b9dcc1eb06c518a162e205cb"),
            ("UnityProject/Assets/PolarityBrawl/Runtime/Gameplay/ApertureVisualContract.cs",
                "2edd1dfe27373448837342102edf4c113debedd48c71d96d6ebb262c8d5b5054"),
            ("UnityProject/Assets/PolarityBrawl/Runtime/Gameplay/PolarityArenaSession.cs",
                "088ed09d8fe5eaffb3e141b219b1faef7e0b464dbecc5f37c4ea31721d151e57"),
            ("UnityProject/Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity",
                "7fd04fc59b6862f5bded3f92a5c84c30617e04a369becc5dd3afa4a858628c3b"),
            ("docs/tasks/pb-campaign-l001-world-conversion-001/SOURCE_AUDIT.json",
                CampaignLevelWorldLayout.ExpectedSourceAuditSha256),
            (CandidatePath, CampaignLevelWorldLayout.ExpectedCandidateJsonSha256),
            ("docs/tasks/pb-campaign-l001-world-conversion-001/WORLD_LAYOUT_CANDIDATE.svg",
                CampaignLevelWorldLayout.ExpectedCandidateSvgSha256)
        };

        [MenuItem("Polarity Brawl/Campaign/Bake L001 World Layout")]
        public static void Bake()
        {
            var repositoryRoot = RepositoryRoot();
            VerifyImmutableInputs(repositoryRoot);
            var normalized = CampaignLevelNormalizedLayout.LoadRequired();
            var expected = CampaignLevelWorldLayout.CreateExpectedEnvelope(normalized);
            var outputBytes = CampaignLevelWorldLayout.SerializeEnvelopeCanonical(expected);
            if (outputBytes.Length != CampaignLevelWorldLayout.ExpectedResourceLength ||
                !string.Equals(CampaignLevelWorldLayout.Sha256Hex(outputBytes),
                    CampaignLevelWorldLayout.ExpectedResourceSha256, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Generated L001 world-layout resource does not match the frozen hash.");
            var candidateBytes = ReadFrozen(repositoryRoot, CandidatePath);
            var promotedCandidate = PromoteCandidate(candidateBytes);
            if (!BytesEqual(promotedCandidate, outputBytes))
                throw new InvalidOperationException(
                    "Generated L001 world layout differs from the authorized candidate promotion.");
            CampaignLevelWorldLayout.ParseAndValidateRequired(outputBytes, normalized);

            var outputFile = Path.Combine(repositoryRoot, "UnityProject", OutputAssetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(outputFile) ??
                                      throw new InvalidOperationException(
                                          "World-layout output directory is invalid."));
            WriteAtomicallyIfChanged(outputFile, outputBytes);

            AssetDatabase.ImportAsset(OutputAssetPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            CampaignLevelWorldLayout.ResetCacheForEditorValidation();
            var imported = Resources.Load<TextAsset>(CampaignLevelWorldLayout.ResourcePath);
            if (imported == null || !BytesEqual(imported.bytes, outputBytes))
                throw new InvalidOperationException(
                    "Imported L001 world-layout bytes differ from the frozen output.");
            var reloaded = CampaignLevelWorldLayout.LoadRequired();
            if (reloaded.manifest.placements.Length != 132 ||
                reloaded.manifest.diagnostics.totalHU != 720 ||
                reloaded.manifest.claims.spawnPhysicalClearance ||
                reloaded.manifest.claims.colliderClearance)
                throw new InvalidOperationException(
                    "Reloaded L001 world-layout summary or non-claims are invalid.");

            Debug.Log(
                "PB_CAMPAIGN_L001_WORLD_LAYOUT_BAKE_PASS level=L001 instances=132 HU=720 " +
                "worldLayoutSha256=" + reloaded.worldLayoutSha256 + " fileSha256=" +
                CampaignLevelWorldLayout.Sha256Hex(imported.bytes));
        }
        private static byte[] PromoteCandidate(byte[] candidateBytes)
        {
            var text = DecodeStrictUtf8NoBom(candidateBytes, "World-layout candidate");
            if (!text.EndsWith("\n", StringComparison.Ordinal) ||
                text.EndsWith("\n\n", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "World-layout candidate must have exactly one final LF.");
            text = ReplaceSingle(text,
                "\"worldLayoutSha256\": \"" +
                CampaignLevelWorldLayout.CandidateWorldLayoutSha256 + "\"",
                "\"worldLayoutSha256\": \"" +
                CampaignLevelWorldLayout.ExpectedWorldLayoutSha256 + "\"");
            text = ReplaceSingle(text,
                "\"status\": \"" + CampaignLevelWorldLayout.CandidateStatus + "\"",
                "\"status\": \"" + CampaignLevelWorldLayout.Status + "\"");
            return StrictUtf8.GetBytes(text);
        }

        private static string ReplaceSingle(string source, string oldValue, string newValue)
        {
            var first = source.IndexOf(oldValue, StringComparison.Ordinal);
            if (first < 0 || source.IndexOf(oldValue, first + oldValue.Length,
                    StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException(
                    "Frozen candidate token is missing or duplicated: " + oldValue);
            return source.Substring(0, first) + newValue +
                   source.Substring(first + oldValue.Length);
        }

        private static void VerifyImmutableInputs(string repositoryRoot)
        {
            foreach (var input in ImmutableInputs)
            {
                var path = Path.Combine(repositoryRoot, input.path);
                if (!File.Exists(path))
                    throw new FileNotFoundException("Frozen world-layout input is missing.", path);
                var actual = Sha256Hex(File.ReadAllBytes(path));
                if (!string.Equals(actual, input.sha256, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "Frozen world-layout input hash changed: " + input.path +
                        " expected=" + input.sha256 + " actual=" + actual);
            }
        }
        private static byte[] ReadFrozen(string repositoryRoot, string relativePath)
        {
            var path = Path.Combine(repositoryRoot, relativePath);
            if (!File.Exists(path)) throw new FileNotFoundException("Frozen input is missing.", path);
            return File.ReadAllBytes(path);
        }

        private static void WriteAtomicallyIfChanged(string path, byte[] bytes)
        {
            if (File.Exists(path) && BytesEqual(File.ReadAllBytes(path), bytes)) return;
            var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(
                           temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static string DecodeStrictUtf8NoBom(byte[] bytes, string subject)
        {
            if (bytes == null || bytes.Length == 0)
                throw new InvalidOperationException(subject + " is empty.");
            if (bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ||
                bytes.Length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe ||
                bytes.Length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff ||
                bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 &&
                    bytes[2] == 0xfe && bytes[3] == 0xff ||
                bytes.Length >= 4 && bytes[0] == 0xff && bytes[1] == 0xfe &&
                    bytes[2] == 0x00 && bytes[3] == 0x00)
                throw new InvalidOperationException(subject + " must not contain a BOM.");
            try
            {
                var text = StrictUtf8.GetString(bytes);
                if (!BytesEqual(bytes, StrictUtf8.GetBytes(text)))
                    throw new InvalidOperationException(subject + " is not canonical UTF-8.");
                return text;
            }
            catch (InvalidOperationException) { throw; }
            catch (Exception exception)
            {
                throw new InvalidOperationException(subject + " is not strict UTF-8.", exception);
            }
        }
        private static string RepositoryRoot() =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));

        private static string Sha256Hex(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(bytes);
                var builder = new StringBuilder(digest.Length * 2);
                foreach (var value in digest) builder.Append(value.ToString("x2"));
                return builder.ToString();
            }
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Length != right.Length) return false;
            for (var index = 0; index < left.Length; index++)
                if (left[index] != right[index]) return false;
            return true;
        }
    }
}
