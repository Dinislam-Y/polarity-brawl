using System;
using System.IO;
using System.Security.Cryptography;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor
{
    public static class CampaignCatalogBaker
    {
        private const string OutputAssetPath =
            "Assets/PolarityBrawl/Resources/Campaign/pb-campaign-v2.json";

        [Serializable]
        private sealed class BlueprintFile
        {
            public string schema = string.Empty;
            public string revision = string.Empty;
            public BlueprintLevel[] levels = Array.Empty<BlueprintLevel>();
        }

        [Serializable]
        private sealed class BlueprintLevel
        {
            public string levelId = string.Empty;
            public string layoutId = string.Empty;
            public string arenaId = string.Empty;
            public string title = string.Empty;
            public string playerSpawn = string.Empty;
            public string zoneGraph = string.Empty;
            public string rivals = string.Empty;
            public string trafficPedestrians = string.Empty;
            public string criticalRoute = string.Empty;
            public string alternativeRoute = string.Empty;
            public string tailRisk = string.Empty;
            public string blueprintAcceptance = string.Empty;
            public string status = string.Empty;
            public int bodyTargetCount;
            public int sourceTotalHU;
            public int guaranteedAvailableHU;
            public int reserveHU;
            public int fixedTargetHU;
            public CampaignTierCounts tierMix = new CampaignTierCounts();
            public CampaignClusterRecord[] clusters = Array.Empty<CampaignClusterRecord>();
            public string[] assetFamilies = Array.Empty<string>();
        }

        [MenuItem("Polarity Brawl/Campaign/Bake Canonical Catalog")]
        public static void Bake()
        {
            var repositoryRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            var sourceDirectory = Path.Combine(repositoryRoot, "docs", "product",
                "HOLEIO_BIBLE_DRAFT_2026-09-30");
            var payload = new CampaignCatalogPayload
            {
                schema = CampaignCatalog.Schema,
                revision = CampaignCatalog.Revision,
                sources = new CampaignCatalogSource[CampaignCatalog.RequiredSourceCount],
                levels = new CampaignLevelRecord[CampaignCatalog.LevelCount]
            };

            var levelWriteIndex = 0;
            for (var sourceIndex = 0; sourceIndex < CampaignCatalog.RequiredSourceCount; sourceIndex++)
            {
                var sourceName = CampaignCatalog.CanonicalSourceFileAt(sourceIndex);
                var expectedSha = CampaignCatalog.CanonicalSourceSha256At(sourceIndex);
                var sourcePath = Path.Combine(sourceDirectory, sourceName);
                if (!File.Exists(sourcePath))
                    throw new FileNotFoundException("Canonical Campaign blueprint is missing.", sourcePath);
                var bytes = File.ReadAllBytes(sourcePath);
                var sourceSha = Sha256(bytes);
                if (!string.Equals(sourceSha, expectedSha, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "Canonical Campaign source hash changed: " + sourceName + " expected=" +
                        expectedSha + " actual=" + sourceSha);
                var json = System.Text.Encoding.UTF8.GetString(bytes);
                var source = JsonUtility.FromJson<BlueprintFile>(json);
                if (source == null || source.levels == null || source.levels.Length != 20 ||
                    !string.Equals(source.revision, CampaignCatalog.Revision, StringComparison.Ordinal))
                    throw new InvalidOperationException("Canonical Campaign source is invalid: " + sourceName);

                payload.sources[sourceIndex] = new CampaignCatalogSource
                {
                    file = sourceName,
                    sha256 = sourceSha,
                    firstLevel = sourceIndex * 20 + 1,
                    lastLevel = sourceIndex * 20 + 20
                };

                foreach (var input in source.levels)
                {
                    if (input == null)
                        throw new InvalidOperationException("Null level in " + sourceName);
                    var ordinal = levelWriteIndex + 1;
                    payload.levels[levelWriteIndex++] = new CampaignLevelRecord
                    {
                        levelId = input.levelId,
                        layoutId = input.layoutId,
                        arenaId = input.arenaId,
                        title = input.title,
                        playerSpawn = input.playerSpawn,
                        zoneGraph = input.zoneGraph,
                        rivals = input.rivals,
                        trafficPedestrians = input.trafficPedestrians,
                        criticalRoute = input.criticalRoute,
                        alternativeRoute = input.alternativeRoute,
                        tailRisk = input.tailRisk,
                        blueprintAcceptance = input.blueprintAcceptance,
                        status = input.status,
                        sourceFile = sourceName,
                        sourceSha256 = sourceSha,
                        chapter = (ordinal - 1) / CampaignCatalog.LevelsPerChapter + 1,
                        chapterLevel = (ordinal - 1) % CampaignCatalog.LevelsPerChapter + 1,
                        bodyTargetCount = input.bodyTargetCount,
                        sourceTotalHU = input.sourceTotalHU,
                        guaranteedAvailableHU = input.guaranteedAvailableHU,
                        reserveHU = input.reserveHU,
                        fixedTargetHU = input.fixedTargetHU,
                        tierMix = CopyTierCounts(input.tierMix),
                        clusters = CopyClusters(input.clusters),
                        assetFamilies = CopyStrings(input.assetFamilies)
                    };
                }
            }

            if (levelWriteIndex != CampaignCatalog.LevelCount)
                throw new InvalidOperationException(
                    "Campaign baker did not produce exactly 100 levels.");
            CampaignCatalog.ValidateOrThrow(payload);

            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var outputDiskPath = Path.Combine(projectRoot, OutputAssetPath);
            var outputDirectory = Path.GetDirectoryName(outputDiskPath) ??
                                  throw new InvalidOperationException(
                                      "Campaign output directory is invalid.");
            Directory.CreateDirectory(outputDirectory);
            var outputText = JsonUtility.ToJson(payload, true) + Environment.NewLine;
            var outputBytes = new System.Text.UTF8Encoding(false).GetBytes(outputText);
            if (!File.Exists(outputDiskPath) ||
                !BytesEqual(File.ReadAllBytes(outputDiskPath), outputBytes))
                File.WriteAllBytes(outputDiskPath, outputBytes);

            AssetDatabase.ImportAsset(OutputAssetPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            AssetDatabase.SaveAssets();
            CampaignCatalog.ResetCacheForEditorValidation();
            var imported = CampaignCatalog.LoadRequired();
            if (imported.levels.Length != CampaignCatalog.LevelCount)
                throw new InvalidOperationException(
                    "Imported Campaign catalog level count is invalid.");
            var importedAsset = Resources.Load<TextAsset>(CampaignCatalog.ResourcePath);
            if (importedAsset == null ||
                !string.Equals(importedAsset.text.TrimEnd('\r', '\n'),
                    outputText.TrimEnd('\r', '\n'), StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Imported Campaign resource bytes do not match generated data.");

            Debug.Log("PB_CAMPAIGN_CATALOG_BAKE_PASS levels=" +
                      imported.levels.Length + " sha256=" + Sha256(outputBytes));
        }

        private static CampaignTierCounts CopyTierCounts(CampaignTierCounts source)
        {
            if (source == null) return null;
            return new CampaignTierCounts
            {
                T1 = source.T1, T2 = source.T2, T3 = source.T3, T4 = source.T4,
                T5 = source.T5, T6 = source.T6, T7 = source.T7, T8 = source.T8,
                T9 = source.T9, T10 = source.T10, T11 = source.T11, T12 = source.T12
            };
        }

        private static CampaignClusterRecord[] CopyClusters(CampaignClusterRecord[] source)
        {
            if (source == null) return null;
            var result = new CampaignClusterRecord[source.Length];
            for (var index = 0; index < source.Length; index++)
            {
                var cluster = source[index];
                if (cluster == null) continue;
                result[index] = new CampaignClusterRecord
                {
                    id = cluster.id,
                    center = cluster.center,
                    tierCounts = CopyTierCounts(cluster.tierCounts)
                };
            }
            return result;
        }

        private static string[] CopyStrings(string[] source)
        {
            if (source == null) return null;
            var result = new string[source.Length];
            Array.Copy(source, result, source.Length);
            return result;
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Length != right.Length)
                return false;
            for (var index = 0; index < left.Length; index++)
                if (left[index] != right[index]) return false;
            return true;
        }

        private static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(bytes);
                return BitConverter.ToString(digest).Replace("-", string.Empty)
                    .ToLowerInvariant();
            }
        }
    }
}
