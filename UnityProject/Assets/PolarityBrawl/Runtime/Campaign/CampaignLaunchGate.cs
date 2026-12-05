using System;
using PolarityBrawl.Core.Match;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public enum CampaignLaunchStatus
    {
        REJECTED = 0,
        READY = 1
    }

    public readonly struct CampaignLaunchResult
    {
        private readonly string reason;
        private readonly string levelId;
        private readonly string arenaId;
        private readonly string compositionSha256;
        private readonly CampaignLevelCompositionManifest composition;

        private CampaignLaunchResult(
            CampaignLaunchStatus status,
            string reason,
            string levelId,
            int levelOrdinal,
            string arenaId,
            int fixedTargetHU,
            int highestUnlockedLevelAtLaunch,
            CampaignRunCoordinator coordinator,
            string compositionSha256,
            CampaignLevelCompositionManifest composition)
        {
            Status = status;
            this.reason = reason;
            this.levelId = levelId;
            LevelOrdinal = levelOrdinal;
            this.arenaId = arenaId;
            FixedTargetHU = fixedTargetHU;
            HighestUnlockedLevelAtLaunch = highestUnlockedLevelAtLaunch;
            Coordinator = coordinator;
            this.compositionSha256 = compositionSha256 ?? string.Empty;
            this.composition = CampaignLevelComposition.DeepCopyManifest(composition);
        }

        public CampaignLaunchStatus Status { get; }
        public string Reason => Status == CampaignLaunchStatus.REJECTED
            ? (string.IsNullOrEmpty(reason) ? CampaignLaunchGate.RunStartFailed : reason)
            : string.Empty;
        public string LevelId => levelId ?? string.Empty;
        public int LevelOrdinal { get; }
        public string ArenaId => arenaId ?? string.Empty;
        public int FixedTargetHU { get; }
        public int HighestUnlockedLevelAtLaunch { get; }
        public CampaignRunCoordinator Coordinator { get; }
        public string CompositionSha256 => compositionSha256 ?? string.Empty;
        public CampaignLevelCompositionManifest Composition =>
            CampaignLevelComposition.DeepCopyManifest(composition);
        public bool Succeeded => Status == CampaignLaunchStatus.READY;

        internal static CampaignLaunchResult Ready(
            CampaignLevelRecord level,
            int highestUnlockedLevel,
            CampaignRunCoordinator coordinator,
            CampaignLevelCompositionEnvelope compositionEnvelope)
        {
            if (level == null) throw new ArgumentNullException(nameof(level));
            if (coordinator == null) throw new ArgumentNullException(nameof(coordinator));
            var requiresComposition = string.Equals(
                level.levelId, CampaignLevelComposition.LevelId, StringComparison.Ordinal);
            if (requiresComposition != (compositionEnvelope != null))
                throw new InvalidOperationException(
                    "Campaign launch composition does not match the selected level.");
            return new CampaignLaunchResult(
                CampaignLaunchStatus.READY,
                string.Empty,
                level.levelId,
                level.Ordinal,
                level.arenaId,
                level.fixedTargetHU,
                highestUnlockedLevel,
                coordinator,
                compositionEnvelope?.compositionSha256,
                compositionEnvelope?.manifest);
        }

        internal static CampaignLaunchResult Reject(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                throw new ArgumentException("A rejected Campaign launch requires a reason.",
                    nameof(reason));
            return new CampaignLaunchResult(
                CampaignLaunchStatus.REJECTED,
                reason,
                string.Empty,
                0,
                string.Empty,
                0,
                0,
                null,
                string.Empty,
                null);
        }
    }

    /// <summary>
    /// Fail-closed non-UI authority between a future Campaign selection and the
    /// canonical Campaign run coordinator. This type owns no profile mutation.
    /// </summary>
    public static class CampaignLaunchGate
    {
        public const string InvalidMatchRunId = "INVALID_MATCH_RUN_ID";
        public const string InvalidLevelId = "INVALID_LEVEL_ID";
        public const string UnknownLevel = "UNKNOWN_LEVEL";
        public const string CatalogUnavailable = "CATALOG_UNAVAILABLE";
        public const string LevelCompositionUnavailable = "LEVEL_COMPOSITION_UNAVAILABLE";
        public const string ProfileUnavailable = "PROFILE_UNAVAILABLE";
        public const string ProfileRecoveryRequired = "PROFILE_RECOVERY_REQUIRED";
        public const string LocalStorageUnavailable = "LOCAL_STORAGE_UNAVAILABLE";
        public const string ProfileInvalid = "PROFILE_INVALID";
        public const string LevelLocked = "LEVEL_LOCKED";
        public const string RunStartFailed = "RUN_START_FAILED";

        public static CampaignLaunchResult TryLaunch(
            string levelId,
            MatchRunId matchRunId)
        {
            if (!matchRunId.IsValid)
                return CampaignLaunchResult.Reject(InvalidMatchRunId);
            if (string.IsNullOrWhiteSpace(levelId))
                return CampaignLaunchResult.Reject(InvalidLevelId);

            if (!TryResolveCanonicalLevel(levelId, out var level, out var catalogReason))
                return CampaignLaunchResult.Reject(catalogReason);

            CampaignLevelCompositionEnvelope compositionEnvelope = null;
            if (string.Equals(level.levelId, CampaignLevelComposition.LevelId, StringComparison.Ordinal))
            {
                try
                {
                    compositionEnvelope = CampaignLevelComposition.LoadRequired();
                }
                catch (CampaignCatalogBytesException)
                {
                    return CampaignLaunchResult.Reject(CatalogUnavailable);
                }
                catch (CampaignCompositionException)
                {
                    return CampaignLaunchResult.Reject(LevelCompositionUnavailable);
                }
            }

            var profile = PlayerProfileService.Profile;
            if (profile?.campaign == null)
                return CampaignLaunchResult.Reject(ProfileUnavailable);
            if (PlayerProfileService.ProfileRecoveryRequired)
                return CampaignLaunchResult.Reject(ProfileRecoveryRequired);
            if (!PlayerProfileService.StorageAvailable)
                return CampaignLaunchResult.Reject(LocalStorageUnavailable);

            var campaign = CampaignProfileModel.Validate(profile.campaign);
            if (campaign == null)
                return CampaignLaunchResult.Reject(ProfileInvalid);
            if (level.Ordinal > campaign.highestUnlockedLevel)
                return CampaignLaunchResult.Reject(LevelLocked);

            CampaignRunCoordinator coordinator;
            try
            {
                // The cached catalog was compared with a newly parsed canonical payload above.
                // The delivered coordinator therefore receives the same exact LevelId/target,
                // and no normal rejection path exists after it has created a running MatchRun.
                coordinator = CampaignRunCoordinator.StartNew(level.levelId, matchRunId);
            }
            catch (ArgumentException)
            {
                return CampaignLaunchResult.Reject(RunStartFailed);
            }
            catch (InvalidOperationException)
            {
                return CampaignLaunchResult.Reject(RunStartFailed);
            }

            var snapshot = coordinator.Snapshot;
            if (coordinator.Context.LevelId != level.levelId ||
                coordinator.Context.MatchRunId != matchRunId ||
                snapshot.Mode != MatchMode.Solo ||
                snapshot.Phase != MatchPhase.Running ||
                snapshot.DurationSeconds != MatchRules.SoloDurationSeconds ||
                snapshot.TargetHalfUnits != level.fixedTargetHU ||
                coordinator.PendingEventCount != 1)
                throw new InvalidOperationException(
                    "Started Campaign coordinator violated the launch contract.");

            return CampaignLaunchResult.Ready(
                level,
                campaign.highestUnlockedLevel,
                coordinator,
                compositionEnvelope);
        }

        private static bool TryResolveCanonicalLevel(
            string requestedLevelId,
            out CampaignLevelRecord level,
            out string rejectionReason)
        {
            level = null;
            rejectionReason = CatalogUnavailable;

            var asset = Resources.Load<TextAsset>(CampaignCatalog.ResourcePath);
            if (asset == null) return false;

            CampaignCatalogPayload canonical;
            CampaignCatalogPayload cached;
            try
            {
                canonical = CampaignCatalog.ParseAndValidateRequired(asset.text);
                cached = CampaignCatalog.LoadRequired();
            }
            catch (InvalidOperationException)
            {
                return false;
            }

            if (!CatalogsEqual(cached, canonical)) return false;

            CampaignLevelRecord canonicalLevel = null;
            for (var index = 0; index < canonical.levels.Length; index++)
            {
                var candidate = canonical.levels[index];
                if (!string.Equals(candidate.levelId, requestedLevelId, StringComparison.Ordinal))
                    continue;
                canonicalLevel = candidate;
                break;
            }

            if (canonicalLevel == null)
            {
                rejectionReason = UnknownLevel;
                return false;
            }

            CampaignLevelRecord indexedLevel;
            try
            {
                indexedLevel = CampaignCatalog.FindRequired(requestedLevelId);
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }

            // CampaignCatalog keeps a public payload and a separate private LevelId index.
            // Both representations must match the fresh canonical TextAsset before StartNew,
            // otherwise a detached stale index row could create a different run than authorized.
            if (!LevelsEqual(indexedLevel, canonicalLevel)) return false;

            level = canonicalLevel;
            rejectionReason = string.Empty;
            return true;
        }

        private static bool CatalogsEqual(
            CampaignCatalogPayload left,
            CampaignCatalogPayload right) =>
            JsonEqual(left, right);

        private static bool LevelsEqual(
            CampaignLevelRecord left,
            CampaignLevelRecord right) =>
            JsonEqual(left, right);

        private static bool JsonEqual<T>(T left, T right)
            where T : class
        {
            if (left == null || right == null) return false;
            return string.Equals(
                JsonUtility.ToJson(left),
                JsonUtility.ToJson(right),
                StringComparison.Ordinal);
        }

    }
}
