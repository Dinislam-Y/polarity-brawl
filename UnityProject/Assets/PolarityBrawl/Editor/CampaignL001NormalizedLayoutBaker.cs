using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor
{
    public static class CampaignL001NormalizedLayoutBaker
    {
        private const string OutputAssetPath =
            "Assets/PolarityBrawl/Resources/Campaign/L001-normalized-layout.json";
        private const string BlueprintPath =
            "docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/24_LEVEL_BLUEPRINTS_L001_L020.json";
        private const string CompositionPath =
            "UnityProject/Assets/PolarityBrawl/Resources/Campaign/L001-composition.json";
        private const string CandidatePath =
            "docs/tasks/pb-campaign-l001-spatial-data-001/NORMALIZED_LAYOUT_CANDIDATE.json";
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        [Serializable]
        private sealed class BlueprintEnvelope
        {
            public string schema = string.Empty;
            public string revision = string.Empty;
            public CampaignLevelRecord[] levels = Array.Empty<CampaignLevelRecord>();
        }

        private static readonly (string path, string sha256)[] ImmutableInputs =
        {
            ("docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/23_LEVEL_AUTHORING_RULES.md",
                "c726abbc1db12064dcd7504ea54515d475acd197921ed1ca6bc653346b89f863"),
            (BlueprintPath, CampaignLevelNormalizedLayout.ExpectedBlueprintSha256),
            ("docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/11_ARENAS_AND_ENEMIES.md",
                "4d6276c252a8f8f6330e3f843598ff873b298c48499bd215556dc6f4faa610f5"),
            ("docs/tasks/pb-campaign-l001-spatial-data-001/SOURCE_AUDIT.json",
                CampaignLevelNormalizedLayout.ExpectedSourceAuditSha256),
            (CandidatePath, CampaignLevelNormalizedLayout.ExpectedCandidateJsonSha256),
            ("docs/tasks/pb-campaign-l001-spatial-data-001/NORMALIZED_LAYOUT_CANDIDATE.svg",
                CampaignLevelNormalizedLayout.ExpectedCandidateSvgSha256),
            (CompositionPath, CampaignLevelNormalizedLayout.ExpectedCompositionFileSha256)
        };

        [MenuItem("Polarity Brawl/Campaign/Bake L001 Normalized Layout")]
        public static void Bake()
        {
            var repositoryRoot = RepositoryRoot();
            VerifyImmutableInputs(repositoryRoot);

            var blueprintBytes = ReadFrozen(repositoryRoot, BlueprintPath);
            var compositionBytes = ReadFrozen(repositoryRoot, CompositionPath);
            var candidateBytes = ReadFrozen(repositoryRoot, CandidatePath);
            ValidateBlueprint(blueprintBytes);

            CampaignLevelCompositionEnvelope composition;
            try
            {
                composition = JsonUtility.FromJson<CampaignLevelCompositionEnvelope>(
                    DecodeStrictUtf8NoBom(compositionBytes, "L001 composition"));
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    "Frozen L001 composition could not be parsed.", exception);
            }
            if (composition == null || composition.manifest == null ||
                !string.Equals(composition.schema, CampaignLevelComposition.Schema,
                    StringComparison.Ordinal) ||
                !string.Equals(composition.compositionSha256,
                    CampaignLevelNormalizedLayout.ExpectedCompositionSha256,
                    StringComparison.Ordinal))
                throw new InvalidOperationException("Frozen L001 composition envelope is invalid.");

            var expected = CampaignLevelNormalizedLayout.CreateExpectedEnvelope(composition.manifest);
            var outputBytes = CampaignLevelNormalizedLayout.SerializeEnvelopeCanonical(expected);
            if (outputBytes.Length != 70768 ||
                !string.Equals(CampaignLevelNormalizedLayout.Sha256Hex(outputBytes),
                    CampaignLevelNormalizedLayout.ExpectedResourceSha256,
                    StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Generated normalized-layout resource does not match the frozen hash.");

            var promotedCandidate = PromoteCandidate(candidateBytes);
            if (!BytesEqual(promotedCandidate, outputBytes))
                throw new InvalidOperationException(
                    "Generated normalized layout differs from the authorized candidate promotion.");
            CampaignLevelNormalizedLayout.ParseAndValidateRequired(outputBytes, compositionBytes);

            var outputFile = Path.Combine(repositoryRoot, "UnityProject", OutputAssetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(outputFile) ??
                                      throw new InvalidOperationException(
                                          "Normalized-layout output directory is invalid."));
            WriteAtomicallyIfChanged(outputFile, outputBytes);

            AssetDatabase.ImportAsset(OutputAssetPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            CampaignLevelNormalizedLayout.ResetCacheForEditorValidation();
            var imported = Resources.Load<TextAsset>(CampaignLevelNormalizedLayout.ResourcePath);
            if (imported == null || !BytesEqual(imported.bytes, outputBytes))
                throw new InvalidOperationException(
                    "Imported L001 normalized-layout bytes differ from the frozen output.");
            var reloaded = CampaignLevelNormalizedLayout.LoadRequired();
            if (reloaded.manifest.placements.Length != 132 ||
                SumHU(reloaded.manifest.placements) != 720)
                throw new InvalidOperationException(
                    "Reloaded L001 normalized-layout summary is invalid.");

            Debug.Log(
                "PB_CAMPAIGN_L001_NORMALIZED_LAYOUT_BAKE_PASS level=L001 instances=132 HU=720 " +
                "layoutSha256=" + reloaded.layoutSha256 + " fileSha256=" +
                CampaignLevelNormalizedLayout.Sha256Hex(imported.bytes));
        }
        private static void ValidateBlueprint(byte[] bytes)
        {
            BlueprintEnvelope blueprint;
            try
            {
                blueprint = JsonUtility.FromJson<BlueprintEnvelope>(
                    DecodeStrictUtf8NoBom(bytes, "L001 blueprint"));
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException("Frozen L001 blueprint could not be parsed.", exception);
            }
            if (blueprint == null || blueprint.levels == null || blueprint.levels.Length != 20 ||
                !string.Equals(blueprint.schema, "pb-level-blueprints-v2", StringComparison.Ordinal) ||
                !string.Equals(blueprint.revision, CampaignCatalog.Revision, StringComparison.Ordinal))
                throw new InvalidOperationException("Frozen L001 blueprint envelope is invalid.");

            CampaignLevelRecord level = null;
            foreach (var row in blueprint.levels)
            {
                if (row == null || !string.Equals(row.levelId, "L001", StringComparison.Ordinal))
                    continue;
                if (level != null)
                    throw new InvalidOperationException("Frozen blueprint contains duplicate L001 rows.");
                level = row;
            }
            if (level == null ||
                !string.Equals(level.layoutId, CampaignLevelNormalizedLayout.LayoutId,
                    StringComparison.Ordinal) ||
                !string.Equals(level.arenaId, CampaignLevelNormalizedLayout.ArenaId,
                    StringComparison.Ordinal) ||
                !string.Equals(level.playerSpawn, "18,18", StringComparison.Ordinal) ||
                !string.Equals(level.zoneGraph,
                    "S@18,18↔A@30,20↔B@43,29↔C@55,42; B↔P@30,44↔C",
                    StringComparison.Ordinal) ||
                !string.Equals(level.criticalRoute, "S→A→B→C", StringComparison.Ordinal) ||
                !string.Equals(level.alternativeRoute, "S→A→B→P→C", StringComparison.Ordinal) ||
                level.bodyTargetCount != 132 || level.sourceTotalHU != 720 ||
                level.guaranteedAvailableHU != 720 || level.reserveHU != 0 ||
                level.fixedTargetHU != 600 || level.tierMix == null ||
                level.clusters == null || level.clusters.Length != 5)
                throw new InvalidOperationException("Frozen L001 blueprint identity changed.");

            var expectedClusterIds = new[] { "C0", "C1", "C2", "C3", "C4" };
            var expectedCenters = new[]
                { "S@18,18", "A@30,20", "B@43,29", "C@55,42", "P@30,44" };
            var expectedTiers = new[,]
            {
                { 17, 6, 3, 3 },
                { 12, 8, 4, 2 },
                { 8, 7, 6, 7 },
                { 3, 5, 7, 11 },
                { 2, 2, 4, 15 }
            };
            for (var index = 0; index < level.clusters.Length; index++)
            {
                var cluster = level.clusters[index];
                if (cluster == null || cluster.tierCounts == null ||
                    !string.Equals(cluster.id, expectedClusterIds[index], StringComparison.Ordinal) ||
                    !string.Equals(cluster.center, expectedCenters[index], StringComparison.Ordinal) ||
                    cluster.tierCounts.T1 != expectedTiers[index, 0] ||
                    cluster.tierCounts.T2 != expectedTiers[index, 1] ||
                    cluster.tierCounts.T3 != expectedTiers[index, 2] ||
                    cluster.tierCounts.T4 != expectedTiers[index, 3])
                    throw new InvalidOperationException(
                        "Frozen L001 blueprint cluster changed at index " + index + ".");
            }
            if (level.tierMix.T1 != 42 || level.tierMix.T2 != 28 ||
                level.tierMix.T3 != 24 || level.tierMix.T4 != 38)
                throw new InvalidOperationException("Frozen L001 blueprint TierMix changed.");
        }

        private static byte[] PromoteCandidate(byte[] candidateBytes)
        {
            var text = DecodeStrictUtf8NoBom(candidateBytes, "Normalized-layout candidate");
            if (!text.EndsWith("\n", StringComparison.Ordinal) ||
                text.EndsWith("\n\n", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Normalized-layout candidate must have exactly one final LF.");
            text = ReplaceSingle(text,
                "\"layoutSha256\": \"" + CampaignLevelNormalizedLayout.CandidateLayoutSha256 + "\"",
                "\"layoutSha256\": \"" + CampaignLevelNormalizedLayout.ExpectedLayoutSha256 + "\"");
            text = ReplaceSingle(text,
                "\"status\": \"" + CampaignLevelNormalizedLayout.CandidateStatus + "\"",
                "\"status\": \"" + CampaignLevelNormalizedLayout.Status + "\"");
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
                    throw new FileNotFoundException("Frozen normalized-layout input is missing.", path);
                var actual = Sha256Hex(File.ReadAllBytes(path));
                if (!string.Equals(actual, input.sha256, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "Frozen normalized-layout input hash changed: " + input.path +
                        " expected=" + input.sha256 + " actual=" + actual);
            }
        }

        private static byte[] ReadFrozen(string repositoryRoot, string relativePath)
        {
            var path = Path.Combine(repositoryRoot, relativePath);
            if (!File.Exists(path)) throw new FileNotFoundException("Frozen input is missing.", path);
            return File.ReadAllBytes(path);
        }

        private static int SumHU(IEnumerable<CampaignNormalizedPlacement> placements)
        {
            var total = 0;
            foreach (var placement in placements)
                total = checked(total + (placement?.valueHU ?? 0));
            return total;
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
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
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
