using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor
{
    public static class CampaignL001CompositionBaker
    {
        private const string OutputAssetPath =
            "Assets/PolarityBrawl/Resources/Campaign/L001-composition.json";
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly Regex AssetRowPattern = new Regex(
            @"^\| `(PB_AR01_OBJ_\d{3})` \|[^|]*\| ([^|]+?) \|",
            RegexOptions.CultureInvariant);

        private static readonly (string path, string sha256)[] ImmutableInputs =
        {
            ("docs/product/PRODUCT_CONTRACT.md",
                "86cdebda477f811d03ca86dac72f9a5512809f6337efc049ad60eca1f7be644f"),
            ("docs/product/ACCEPTANCE.md",
                "1d1ecdf4e2859dcdd331d08efd465c92aca822f2abd6bea68bfc04247ea3bdc6"),
            ("docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/23_LEVEL_AUTHORING_RULES.md",
                "c726abbc1db12064dcd7504ea54515d475acd197921ed1ca6bc653346b89f863"),
            ("docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/19_ASSET_REGISTER.md",
                "5fd351777053e42388ca6ebbd144be910195617a7fc867196d06104c8bbc7295"),
            ("docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/24_LEVEL_BLUEPRINTS_L001_L020.json",
                "c3d87710fd1da47d961867bb208104a5938a5d0a4dd45c98dd4759b629a7e038"),
            ("docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/44_OWNER_PRESERVATION_LOCK_2026-10-01.md",
                "2919df343873dd1f2dc2205f2d0f2d964cc8df311679e922bf33a1b895fa5d9c"),
            ("UnityProject/Assets/PolarityBrawl/Resources/Campaign/pb-campaign-v2.json",
                CampaignLevelComposition.ExpectedCatalogSha256),
            ("UnityProject/Assets/PolarityBrawl/Resources/Campaign/pb-campaign-v2.json.meta",
                "ce42eb584f07dfd9882e67895fdddabffdd04cb2711368f612837222715bdd3a")
        };

        [MenuItem("Polarity Brawl/Campaign/Bake L001 Composition")]
        public static void Bake()
        {
            var repositoryRoot = RepositoryRoot();
            VerifyImmutableInputs(repositoryRoot);

            var catalogFile = Path.Combine(repositoryRoot,
                "UnityProject/Assets/PolarityBrawl/Resources/Campaign/pb-campaign-v2.json");
            var catalogBytes = File.ReadAllBytes(catalogFile);
            if (!string.Equals(
                    CampaignLevelComposition.Sha256Hex(catalogBytes),
                    CampaignLevelComposition.ExpectedCatalogSha256,
                    StringComparison.Ordinal))
                throw new InvalidOperationException("Campaign catalog file hash changed before L001 bake.");
            var catalogText = DecodeStrictUtf8NoBom(catalogBytes, "Campaign catalog");
            var catalog = CampaignCatalog.ParseAndValidateRequired(catalogText);
            var level = FindL001(catalog);

            VerifyAssetRegister(repositoryRoot, level);
            var envelope = CampaignLevelComposition.CreateExpectedEnvelope(
                level,
                CampaignLevelComposition.ExpectedCatalogSha256);
            var outputBytes = CampaignLevelComposition.SerializeEnvelopeCanonical(envelope);
            CampaignLevelComposition.ParseAndValidateRequired(outputBytes, catalogBytes);

            var outputFile = Path.Combine(repositoryRoot, "UnityProject", OutputAssetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(outputFile) ??
                                      throw new InvalidOperationException("L001 output directory is invalid."));
            if (!File.Exists(outputFile) || !BytesEqual(File.ReadAllBytes(outputFile), outputBytes))
                File.WriteAllBytes(outputFile, outputBytes);

            AssetDatabase.ImportAsset(OutputAssetPath, ImportAssetOptions.ForceSynchronousImport |
                                                       ImportAssetOptions.ForceUpdate);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            CampaignLevelComposition.ResetCacheForEditorValidation();
            var imported = Resources.Load<TextAsset>(CampaignLevelComposition.ResourcePath);
            if (imported == null || !BytesEqual(imported.bytes, outputBytes))
                throw new InvalidOperationException("Imported L001 composition differs from written bytes.");
            var reloaded = CampaignLevelComposition.ParseAndValidateRequired(imported.bytes, catalogBytes);
            if (reloaded.manifest.instances.Length != 132 ||
                reloaded.manifest.compositionTotalHU != 720)
                throw new InvalidOperationException("Reloaded L001 composition summary is invalid.");

            var fileSha = CampaignLevelComposition.Sha256Hex(imported.bytes);
            Debug.Log(
                "PB_CAMPAIGN_L001_COMPOSITION_BAKE_PASS level=L001 instances=132 compositionSha256=" +
                reloaded.compositionSha256 + " fileSha256=" + fileSha);
        }

        private static void VerifyImmutableInputs(string repositoryRoot)
        {
            foreach (var input in ImmutableInputs)
            {
                var path = Path.Combine(repositoryRoot, input.path);
                if (!File.Exists(path))
                    throw new FileNotFoundException("Frozen L001 input is missing.", path);
                var actual = Sha256Hex(File.ReadAllBytes(path));
                if (!string.Equals(actual, input.sha256, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "Frozen L001 input hash changed: " + input.path +
                        " expected=" + input.sha256 + " actual=" + actual);
            }
        }

        private static CampaignLevelRecord FindL001(CampaignCatalogPayload catalog)
        {
            CampaignLevelRecord result = null;
            foreach (var level in catalog.levels)
            {
                if (level == null ||
                    !string.Equals(level.levelId, CampaignLevelComposition.LevelId,
                        StringComparison.Ordinal)) continue;
                if (result != null)
                    throw new InvalidOperationException("Campaign catalog contains duplicate L001 rows.");
                result = level;
            }
            return result ?? throw new InvalidOperationException("Campaign catalog does not contain L001.");
        }

        private static void VerifyAssetRegister(string repositoryRoot, CampaignLevelRecord level)
        {
            var registerPath = Path.Combine(repositoryRoot,
                "docs/product/HOLEIO_BIBLE_DRAFT_2026-09-30/19_ASSET_REGISTER.md");
            var rows = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in File.ReadAllLines(registerPath))
            {
                var match = AssetRowPattern.Match(line);
                if (!match.Success) continue;
                if (!rows.TryAdd(match.Groups[1].Value, match.Groups[2].Value.Trim()))
                    throw new InvalidOperationException(
                        "Asset register contains duplicate AR01 ID: " + match.Groups[1].Value);
            }
            if (rows.Count != 16)
                throw new InvalidOperationException(
                    "Asset register must contain exactly 16 AR01 object rows; actual=" + rows.Count);

            var witnessed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in level.assetFamilies)
            {
                if (!CampaignCatalog.TryParseAssetFamilyRule(
                        rule, out var startSlot, out var endSlot, out var tier, out var permanent))
                    throw new InvalidOperationException("L001 contains an invalid slot-family rule: " + rule);
                var expectedTier = "T" + tier + (permanent ? "/P" : string.Empty);
                for (var slot = startSlot; slot <= endSlot; slot++)
                {
                    var assetId = "PB_" + CampaignLevelComposition.ArenaId + "_OBJ_" +
                                  slot.ToString("000");
                    if (!witnessed.Add(assetId) ||
                        !rows.TryGetValue(assetId, out var registeredTier) ||
                        !string.Equals(registeredTier, expectedTier, StringComparison.Ordinal))
                        throw new InvalidOperationException(
                            "L001 slot-family rule disagrees with asset register: " + assetId);
                }
            }
            if (witnessed.Count != 8)
                throw new InvalidOperationException(
                    "L001 must reference exactly eight AR01 object IDs; actual=" + witnessed.Count);
        }

        private static string DecodeStrictUtf8NoBom(byte[] bytes, string subject)
        {
            if (bytes == null || bytes.Length == 0)
                throw new InvalidOperationException(subject + " is empty.");
            if (bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf)
                throw new InvalidOperationException(subject + " must not contain a UTF-8 BOM.");
            try { return StrictUtf8.GetString(bytes); }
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
