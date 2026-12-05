using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Canonical versioned player profile (schema v2). Local durable storage is the offline
    /// source of truth; the publication/cloud store mirrors the same shape. Merge is
    /// deterministic and symmetric: best score takes the max, grant receipts union by id,
    /// tutorial completion is monotonic, and each last-writer-wins field group carries its
    /// own millisecond timestamp.
    /// </summary>
    [Serializable]
    public sealed class PlayerProfile
    {
        public int version = PlayerProfileModel.CurrentVersion;
        public string name = "";
        public double nameUpdatedAt;
        public string locale = "";
        public double localeUpdatedAt;
        public int selectedMode;
        public string selectedAppearance = "";
        public string selectedArena = "";
        public double selectionUpdatedAt;
        public int bestScoreHalfUnits;
        public bool tutorialCompleted;
        public PublicationGrant[] grants = Array.Empty<PublicationGrant>();
        public CampaignProfileState campaign = CampaignProfileModel.CreateDefault();
    }

    [Serializable]
    public sealed class CampaignLevelProgress
    {
        public string levelId = "";
        public bool cleared;
        public bool perfectAchieved;
        public int bestScoreHU;
        public int bestRemainingMs;
        public int bestKills;
    }

    [Serializable]
    public sealed class CampaignCoinTransaction
    {
        public string id = "";
        public string transactionType = "";
        public string sourceRunId = "";
        public string levelId = "";
        public string placementId = "";
        public int balanceBefore;
        public int delta;
        public int balanceAfter;
        public string state = "PENDING";
        public double createdAt;
        public string providerReceipt = "";
        public string error = "";
    }

    [Serializable]
    public sealed class CampaignPendingCloudOperation
    {
        public string id = "";
        public string operationType = "";
        public string payloadHash = "";
        public double createdAt;
    }

    [Serializable]
    public sealed class CampaignProfileState
    {
        public int version = CampaignProfileModel.CurrentVersion;
        public int coins;
        public int highestUnlockedLevel = 1;
        public CampaignLevelProgress[] levelRecords = Array.Empty<CampaignLevelProgress>();
        public string[] ownedCosmetics = Array.Empty<string>();
        public CampaignCoinTransaction[] transactions = Array.Empty<CampaignCoinTransaction>();
        public string[] claimedTransactionIds = Array.Empty<string>();
        public CampaignPendingCloudOperation[] pendingCloudOperations =
            Array.Empty<CampaignPendingCloudOperation>();
    }

    public enum PlayerProfileLoadStatus
    {
        NotLoaded = 0,
        DefaultsCreated = 1,
        Loaded = 2,
        MigratedLegacy = 3,
        RecoveredCorruptPayload = 4,
        RecoveredUnknownVersion = 5,
        StorageUnavailable = 6
    }

    public static class CampaignProfileModel
    {
        public const int CurrentVersion = 1;
        public const int MaxLevelRecords = 100;
        public const int MaxOwnedCosmetics = 256;
        public const int MaxTransactions = 512;
        public const int MaxPendingOperations = 64;
        public const string PendingState = "PENDING";
        public const string CommittedState = "COMMITTED";
        public const string ReversedState = "REVERSED";

        private static readonly Regex TokenPattern = new Regex(
            "^[a-zA-Z0-9_.:-]{1,160}$", RegexOptions.CultureInvariant);
        private static readonly Regex HashPattern = new Regex(
            "^[a-f0-9]{64}$", RegexOptions.CultureInvariant);

        public static CampaignProfileState CreateDefault() => new CampaignProfileState
        {
            version = CurrentVersion,
            coins = 0,
            highestUnlockedLevel = 1,
            levelRecords = Array.Empty<CampaignLevelProgress>(),
            ownedCosmetics = Array.Empty<string>(),
            transactions = Array.Empty<CampaignCoinTransaction>(),
            claimedTransactionIds = Array.Empty<string>(),
            pendingCloudOperations = Array.Empty<CampaignPendingCloudOperation>()
        };

        public static CampaignProfileState Validate(CampaignProfileState value)
        {
            if (value == null || value.version != CurrentVersion || value.coins < 0 ||
                value.highestUnlockedLevel < 1 || value.highestUnlockedLevel > CampaignCatalog.LevelCount ||
                value.levelRecords == null || value.levelRecords.Length > MaxLevelRecords ||
                value.ownedCosmetics == null || value.ownedCosmetics.Length > MaxOwnedCosmetics ||
                value.transactions == null || value.transactions.Length > MaxTransactions ||
                value.claimedTransactionIds == null || value.claimedTransactionIds.Length > MaxTransactions ||
                value.pendingCloudOperations == null ||
                value.pendingCloudOperations.Length > MaxPendingOperations)
                return null;

            if (!ValidateLevels(value.levelRecords, value.highestUnlockedLevel) ||
                !ValidateSortedTokens(value.ownedCosmetics) ||
                !ValidateTransactions(value.transactions, value.claimedTransactionIds, value.coins) ||
                !ValidatePendingOperations(value.pendingCloudOperations))
                return null;
            return value;
        }

        public static CampaignProfileState Copy(CampaignProfileState source)
        {
            if (source == null) return null;
            var levels = new CampaignLevelProgress[source.levelRecords?.Length ?? 0];
            for (var i = 0; i < levels.Length; i++) levels[i] = Copy(source.levelRecords[i]);
            var cosmetics = CopyStrings(source.ownedCosmetics);
            var transactions = new CampaignCoinTransaction[source.transactions?.Length ?? 0];
            for (var i = 0; i < transactions.Length; i++) transactions[i] = Copy(source.transactions[i]);
            var claimed = CopyStrings(source.claimedTransactionIds);
            var pending = new CampaignPendingCloudOperation[source.pendingCloudOperations?.Length ?? 0];
            for (var i = 0; i < pending.Length; i++) pending[i] = Copy(source.pendingCloudOperations[i]);
            return new CampaignProfileState
            {
                version = source.version,
                coins = source.coins,
                highestUnlockedLevel = source.highestUnlockedLevel,
                levelRecords = levels,
                ownedCosmetics = cosmetics,
                transactions = transactions,
                claimedTransactionIds = claimed,
                pendingCloudOperations = pending
            };
        }

        public static CampaignProfileState Merge(CampaignProfileState local, CampaignProfileState remote)
        {
            var left = Validate(local);
            var right = Validate(remote);
            if (left == null) return right == null ? null : Copy(right);
            if (right == null) return Copy(left);

            var ledger = SelectCompatibleLedger(left.transactions, right.transactions);
            if (ledger == null) return null;
            var pending = MergePendingOperations(left.pendingCloudOperations, right.pendingCloudOperations);
            if (pending == null) return null;
            var levels = MergeLevels(left.levelRecords, right.levelRecords);
            var result = new CampaignProfileState
            {
                version = CurrentVersion,
                levelRecords = levels,
                highestUnlockedLevel = DeriveHighestUnlocked(levels),
                ownedCosmetics = UnionSorted(left.ownedCosmetics, right.ownedCosmetics),
                transactions = ledger,
                claimedTransactionIds = CommittedIds(ledger),
                coins = DeriveCoins(ledger),
                pendingCloudOperations = pending
            };
            return Validate(result) == null ? null : result;
        }

        public static bool Equivalent(CampaignProfileState left, CampaignProfileState right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.version != right.version ||
                left.coins != right.coins || left.highestUnlockedLevel != right.highestUnlockedLevel ||
                !Equivalent(left.levelRecords, right.levelRecords) ||
                !Equivalent(left.ownedCosmetics, right.ownedCosmetics) ||
                !Equivalent(left.transactions, right.transactions) ||
                !Equivalent(left.claimedTransactionIds, right.claimedTransactionIds) ||
                !Equivalent(left.pendingCloudOperations, right.pendingCloudOperations))
                return false;
            return true;
        }

        private static bool ValidateLevels(CampaignLevelProgress[] records, int highestUnlocked)
        {
            var byOrdinal = new CampaignLevelProgress[CampaignCatalog.LevelCount + 1];
            var previous = 0;
            foreach (var record in records)
            {
                if (record == null || !TryLevelOrdinal(record.levelId, out var ordinal) ||
                    ordinal <= previous || ordinal > highestUnlocked ||
                    record.bestScoreHU < 0 || record.bestRemainingMs < 0 || record.bestKills < 0 ||
                    record.perfectAchieved && !record.cleared)
                    return false;
                previous = ordinal;
                byOrdinal[ordinal] = record;
            }
            for (var ordinal = 1; ordinal < highestUnlocked; ordinal++)
                if (byOrdinal[ordinal] == null || !byOrdinal[ordinal].cleared) return false;
            if (highestUnlocked < CampaignCatalog.LevelCount &&
                byOrdinal[highestUnlocked] != null && byOrdinal[highestUnlocked].cleared)
                return false;
            return true;
        }

        private static bool ValidateSortedTokens(string[] values)
        {
            string previous = null;
            foreach (var value in values)
            {
                if (!ValidToken(value) || previous != null &&
                    string.CompareOrdinal(previous, value) >= 0) return false;
                previous = value;
            }
            return true;
        }

        private static bool ValidateTransactions(
            CampaignCoinTransaction[] transactions, string[] claimedIds, int coins)
        {
            var runningBalance = 0;
            CampaignCoinTransaction previous = null;
            var committed = new List<string>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var transaction in transactions)
            {
                if (transaction == null || !ValidToken(transaction.id) || !ids.Add(transaction.id) ||
                    !ValidToken(transaction.transactionType) ||
                    !ValidOptionalToken(transaction.sourceRunId) ||
                    !ValidOptionalLevelId(transaction.levelId) ||
                    !ValidOptionalToken(transaction.placementId) ||
                    !ValidTimestamp(transaction.createdAt) ||
                    transaction.providerReceipt == null || transaction.providerReceipt.Length > 256 ||
                    transaction.error == null || transaction.error.Length > 256 ||
                    transaction.balanceBefore != runningBalance ||
                    !ValidTransactionOrder(previous, transaction))
                    return false;

                if (transaction.state == CommittedState)
                {
                    var after = (long)transaction.balanceBefore + transaction.delta;
                    if (after < 0 || after > int.MaxValue || transaction.balanceAfter != after)
                        return false;
                    runningBalance = transaction.balanceAfter;
                    committed.Add(transaction.id);
                }
                else if (transaction.state == PendingState || transaction.state == ReversedState)
                {
                    if (transaction.balanceAfter != transaction.balanceBefore) return false;
                }
                else return false;
                previous = transaction;
            }
            if (runningBalance != coins || !ValidateSortedTokens(claimedIds)) return false;
            committed.Sort(StringComparer.Ordinal);
            if (committed.Count != claimedIds.Length) return false;
            for (var i = 0; i < committed.Count; i++)
                if (!string.Equals(committed[i], claimedIds[i], StringComparison.Ordinal)) return false;
            return true;
        }

        private static bool ValidatePendingOperations(CampaignPendingCloudOperation[] operations)
        {
            string previous = null;
            foreach (var operation in operations)
            {
                if (operation == null || !ValidToken(operation.id) ||
                    !ValidToken(operation.operationType) ||
                    operation.payloadHash == null || !HashPattern.IsMatch(operation.payloadHash) ||
                    !ValidTimestamp(operation.createdAt) ||
                    previous != null && string.CompareOrdinal(previous, operation.id) >= 0)
                    return false;
                previous = operation.id;
            }
            return true;
        }

        private static CampaignLevelProgress[] MergeLevels(
            CampaignLevelProgress[] left, CampaignLevelProgress[] right)
        {
            var levels = new SortedDictionary<int, CampaignLevelProgress>();
            MergeLevelSet(levels, left);
            MergeLevelSet(levels, right);
            var result = new CampaignLevelProgress[levels.Count];
            var index = 0;
            foreach (var pair in levels) result[index++] = pair.Value;
            return result;
        }

        private static void MergeLevelSet(
            SortedDictionary<int, CampaignLevelProgress> target, CampaignLevelProgress[] source)
        {
            foreach (var record in source)
            {
                TryLevelOrdinal(record.levelId, out var ordinal);
                if (!target.TryGetValue(ordinal, out var existing))
                {
                    target[ordinal] = Copy(record);
                    continue;
                }
                existing.cleared |= record.cleared;
                existing.perfectAchieved |= record.perfectAchieved;
                existing.bestScoreHU = Math.Max(existing.bestScoreHU, record.bestScoreHU);
                existing.bestRemainingMs = Math.Max(existing.bestRemainingMs, record.bestRemainingMs);
                existing.bestKills = Math.Max(existing.bestKills, record.bestKills);
            }
        }

        private static int DeriveHighestUnlocked(CampaignLevelProgress[] records)
        {
            var cleared = new bool[CampaignCatalog.LevelCount + 1];
            foreach (var record in records)
                if (TryLevelOrdinal(record.levelId, out var ordinal)) cleared[ordinal] = record.cleared;
            var highest = 1;
            for (var ordinal = 1; ordinal < CampaignCatalog.LevelCount && cleared[ordinal]; ordinal++)
                highest = ordinal + 1;
            return highest;
        }

        private static string[] UnionSorted(string[] left, string[] right)
        {
            var set = new SortedSet<string>(left, StringComparer.Ordinal);
            set.UnionWith(right);
            var result = new string[set.Count];
            set.CopyTo(result);
            return result;
        }

        private static CampaignPendingCloudOperation[] MergePendingOperations(
            CampaignPendingCloudOperation[] left, CampaignPendingCloudOperation[] right)
        {
            var operations = new SortedDictionary<string, CampaignPendingCloudOperation>(StringComparer.Ordinal);
            foreach (var source in new[] { left, right })
            foreach (var operation in source)
            {
                if (!operations.TryGetValue(operation.id, out var existing))
                {
                    operations[operation.id] = Copy(operation);
                    continue;
                }
                if (existing.operationType != operation.operationType ||
                    existing.payloadHash != operation.payloadHash) return null;
                existing.createdAt = Math.Min(existing.createdAt, operation.createdAt);
            }
            var result = new CampaignPendingCloudOperation[operations.Count];
            var index = 0;
            foreach (var pair in operations) result[index++] = pair.Value;
            return result;
        }

        private static CampaignCoinTransaction[] SelectCompatibleLedger(
            CampaignCoinTransaction[] left, CampaignCoinTransaction[] right)
        {
            if (Equivalent(left, right)) return CopyTransactions(left);
            var rightAdvancesLeft = LedgerCanAdvance(left, right);
            var leftAdvancesRight = LedgerCanAdvance(right, left);
            if (rightAdvancesLeft == leftAdvancesRight) return null;
            return CopyTransactions(rightAdvancesLeft ? right : left);
        }

        private static bool LedgerCanAdvance(
            CampaignCoinTransaction[] baseline, CampaignCoinTransaction[] candidate)
        {
            if (candidate.Length < baseline.Length) return false;
            for (var i = 0; i < baseline.Length; i++)
                if (!TransactionCanAdvance(baseline[i], candidate[i])) return false;
            return true;
        }

        private static bool TransactionCanAdvance(
            CampaignCoinTransaction baseline, CampaignCoinTransaction candidate)
        {
            if (!SameTransactionIdentity(baseline, candidate)) return false;
            if (baseline.state == candidate.state)
                return Equivalent(baseline, candidate);
            return baseline.state == PendingState &&
                   (candidate.state == CommittedState || candidate.state == ReversedState);
        }

        private static bool SameTransactionIdentity(
            CampaignCoinTransaction left, CampaignCoinTransaction right) =>
            left.id == right.id && left.transactionType == right.transactionType &&
            left.sourceRunId == right.sourceRunId && left.levelId == right.levelId &&
            left.placementId == right.placementId && left.balanceBefore == right.balanceBefore &&
            left.delta == right.delta && left.createdAt == right.createdAt;

        private static string[] CommittedIds(CampaignCoinTransaction[] transactions)
        {
            var result = new List<string>();
            foreach (var transaction in transactions)
                if (transaction.state == CommittedState) result.Add(transaction.id);
            result.Sort(StringComparer.Ordinal);
            return result.ToArray();
        }

        private static int DeriveCoins(CampaignCoinTransaction[] transactions)
        {
            var coins = 0;
            foreach (var transaction in transactions)
                if (transaction.state == CommittedState) coins = transaction.balanceAfter;
            return coins;
        }

        private static bool ValidTransactionOrder(
            CampaignCoinTransaction previous, CampaignCoinTransaction current)
        {
            if (previous == null) return true;
            if (previous.createdAt < current.createdAt) return true;
            return previous.createdAt == current.createdAt &&
                   string.CompareOrdinal(previous.id, current.id) < 0;
        }

        public static bool TryLevelOrdinal(string levelId, out int ordinal)
        {
            ordinal = 0;
            if (levelId == null || levelId.Length != 4 || levelId[0] != 'L' ||
                !int.TryParse(levelId.Substring(1), out ordinal)) return false;
            return ordinal >= 1 && ordinal <= CampaignCatalog.LevelCount &&
                   levelId == "L" + ordinal.ToString("000");
        }

        private static bool ValidOptionalLevelId(string value) =>
            string.IsNullOrEmpty(value) || TryLevelOrdinal(value, out _);

        private static bool ValidToken(string value) =>
            value != null && TokenPattern.IsMatch(value);

        private static bool ValidOptionalToken(string value) =>
            value != null && (value.Length == 0 || TokenPattern.IsMatch(value));

        private static bool ValidTimestamp(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0d &&
            value <= 9007199254740991d && Math.Floor(value) == value;

        private static CampaignLevelProgress Copy(CampaignLevelProgress source) =>
            source == null ? null : new CampaignLevelProgress
            {
                levelId = source.levelId,
                cleared = source.cleared,
                perfectAchieved = source.perfectAchieved,
                bestScoreHU = source.bestScoreHU,
                bestRemainingMs = source.bestRemainingMs,
                bestKills = source.bestKills
            };

        private static CampaignCoinTransaction Copy(CampaignCoinTransaction source) =>
            source == null ? null : new CampaignCoinTransaction
            {
                id = source.id,
                transactionType = source.transactionType,
                sourceRunId = source.sourceRunId,
                levelId = source.levelId,
                placementId = source.placementId,
                balanceBefore = source.balanceBefore,
                delta = source.delta,
                balanceAfter = source.balanceAfter,
                state = source.state,
                createdAt = source.createdAt,
                providerReceipt = source.providerReceipt,
                error = source.error
            };

        private static CampaignPendingCloudOperation Copy(CampaignPendingCloudOperation source) =>
            source == null ? null : new CampaignPendingCloudOperation
            {
                id = source.id,
                operationType = source.operationType,
                payloadHash = source.payloadHash,
                createdAt = source.createdAt
            };

        private static string[] CopyStrings(string[] source)
        {
            if (source == null) return Array.Empty<string>();
            var result = new string[source.Length];
            Array.Copy(source, result, source.Length);
            return result;
        }

        private static CampaignCoinTransaction[] CopyTransactions(CampaignCoinTransaction[] source)
        {
            var result = new CampaignCoinTransaction[source.Length];
            for (var i = 0; i < source.Length; i++) result[i] = Copy(source[i]);
            return result;
        }

        private static bool Equivalent(CampaignLevelProgress[] left, CampaignLevelProgress[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            for (var i = 0; i < left.Length; i++)
            {
                var a = left[i]; var b = right[i];
                if (a == null || b == null || a.levelId != b.levelId || a.cleared != b.cleared ||
                    a.perfectAchieved != b.perfectAchieved || a.bestScoreHU != b.bestScoreHU ||
                    a.bestRemainingMs != b.bestRemainingMs || a.bestKills != b.bestKills)
                    return false;
            }
            return true;
        }

        private static bool Equivalent(string[] left, string[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            for (var i = 0; i < left.Length; i++)
                if (left[i] != right[i]) return false;
            return true;
        }

        private static bool Equivalent(
            CampaignCoinTransaction[] left, CampaignCoinTransaction[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            for (var i = 0; i < left.Length; i++)
                if (!Equivalent(left[i], right[i])) return false;
            return true;
        }

        private static bool Equivalent(
            CampaignCoinTransaction left, CampaignCoinTransaction right)
        {
            if (ReferenceEquals(left, right)) return true;
            return left != null && right != null && SameTransactionIdentity(left, right) &&
                   left.balanceAfter == right.balanceAfter && left.state == right.state &&
                   left.providerReceipt == right.providerReceipt && left.error == right.error;
        }

        private static bool Equivalent(
            CampaignPendingCloudOperation[] left, CampaignPendingCloudOperation[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            for (var i = 0; i < left.Length; i++)
            {
                var a = left[i]; var b = right[i];
                if (a == null || b == null || a.id != b.id ||
                    a.operationType != b.operationType || a.payloadHash != b.payloadHash ||
                    a.createdAt != b.createdAt) return false;
            }
            return true;
        }
    }

    public static class PlayerProfileModel
    {
        public const int CurrentVersion = 2;
        public const int MaxNameLength = 64;
        public const int MaxSerializedBytes = 180000;
        public const int SoloModeValue = 0;
        public const int GhostModeValue = 1;
        private static readonly Regex IdPattern = new Regex("^[a-zA-Z0-9_-]{1,96}$",
            RegexOptions.CultureInvariant);
        private static readonly string[] Placements = { "stronger-start", "appearance", "arena" };

        public static PlayerProfile CreateDefault() => new PlayerProfile();

        public static double NowMilliseconds() =>
            (double)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public static bool ValidId(string value, bool allowEmpty = false) =>
            value != null && ((allowEmpty && value.Length == 0) || IdPattern.IsMatch(value));

        public static bool ValidLocale(string value) =>
            value == null || value == "" || value == "ru" || value == "en";

        /// <summary>
        /// Validates a deserialized payload. Returns null when invalid; callers must never let
        /// malformed data reach gameplay or overwrite a healthy store.
        /// </summary>
        public static PlayerProfile Validate(PlayerProfile value)
        {
            if (value == null || value.version != CurrentVersion ||
                value.name == null || value.name.Length > MaxNameLength ||
                !IsNonNegativeSafeNumber(value.nameUpdatedAt) ||
                !ValidLocale(value.locale) ||
                !IsNonNegativeSafeNumber(value.localeUpdatedAt) ||
                (value.selectedMode != SoloModeValue && value.selectedMode != GhostModeValue) ||
                !ValidId(value.selectedAppearance, true) || !ValidId(value.selectedArena, true) ||
                !IsNonNegativeSafeNumber(value.selectionUpdatedAt) ||
                value.bestScoreHalfUnits < 0 ||
                value.grants == null || CampaignProfileModel.Validate(value.campaign) == null)
                return null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var grant in value.grants)
            {
                if (grant == null || !ValidId(grant.id) || !ids.Add(grant.id) ||
                    Array.IndexOf(Placements, grant.placement) < 0 ||
                    !ValidId(grant.itemId) || !ValidId(grant.consumedBy, true) ||
                    (grant.placement != "stronger-start" && !string.IsNullOrEmpty(grant.consumedBy)))
                    return null;
            }
            return value;
        }

        /// <summary>
        /// Normalizes a stored version-1 payload (name/appearance/arena/best/grants) into the v2
        /// shape. Returns null when the source is not a valid v1 profile.
        /// </summary>
        public static PlayerProfile MigrateV1(PublicationProfileV1 legacy)
        {
            if (legacy == null || legacy.version != 1 || legacy.bestScoreHalfUnits < 0 ||
                legacy.name == null || legacy.name.Length > MaxNameLength ||
                !ValidId(legacy.selectedAppearance, true) || !ValidId(legacy.selectedArena, true) ||
                legacy.grants == null) return null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var grant in legacy.grants)
            {
                if (grant == null || !ValidId(grant.id) || !ids.Add(grant.id) ||
                    Array.IndexOf(Placements, grant.placement) < 0 ||
                    !ValidId(grant.itemId) || !ValidId(grant.consumedBy, true) ||
                    (grant.placement != "stronger-start" && !string.IsNullOrEmpty(grant.consumedBy)))
                    return null;
            }
            return new PlayerProfile
            {
                version = CurrentVersion,
                name = legacy.name,
                nameUpdatedAt = legacy.nameUpdatedAt,
                selectedAppearance = legacy.selectedAppearance,
                selectedArena = legacy.selectedArena,
                selectionUpdatedAt = legacy.selectionUpdatedAt,
                bestScoreHalfUnits = legacy.bestScoreHalfUnits,
                grants = legacy.grants,
                campaign = CampaignProfileModel.CreateDefault()
            };
        }

        /// <summary>
        /// Adds the versioned Campaign extension to a valid pre-extension schema-v2 payload.
        /// </summary>
        public static PlayerProfile MigrateV2(PlayerProfileV2 legacy)
        {
            if (legacy == null || legacy.version != CurrentVersion) return null;
            var migrated = new PlayerProfile
            {
                version = CurrentVersion,
                name = legacy.name,
                nameUpdatedAt = legacy.nameUpdatedAt,
                locale = legacy.locale,
                localeUpdatedAt = legacy.localeUpdatedAt,
                selectedMode = legacy.selectedMode,
                selectedAppearance = legacy.selectedAppearance,
                selectedArena = legacy.selectedArena,
                selectionUpdatedAt = legacy.selectionUpdatedAt,
                bestScoreHalfUnits = legacy.bestScoreHalfUnits,
                tutorialCompleted = legacy.tutorialCompleted,
                grants = legacy.grants,
                campaign = CampaignProfileModel.CreateDefault()
            };
            return Validate(migrated) == null ? null : Copy(migrated);
        }

        /// <summary>
        /// Deterministic symmetric merge. Monotonic fields never regress; each LWW group follows
        /// its own timestamp. Returns null on a conflicting grant receipt or Campaign ledger so
        /// the caller keeps the intact local profile.
        /// </summary>
        public static PlayerProfile Merge(PlayerProfile local, PlayerProfile remote)
        {
            // Merge is pure: inputs are never mutated, so callers can compare the result
            // against the live profile to detect a real change.
            var validLocal = Validate(local);
            var result = validLocal == null ? null : Copy(validLocal);
            var incoming = Validate(remote);
            if (result == null) return incoming == null ? null : Copy(incoming);
            if (incoming == null) return result;
            var mergedCampaign = CampaignProfileModel.Merge(result.campaign, incoming.campaign);
            if (mergedCampaign == null) return null;
            result.campaign = mergedCampaign;
            result.bestScoreHalfUnits = Math.Max(result.bestScoreHalfUnits, incoming.bestScoreHalfUnits);
            result.tutorialCompleted |= incoming.tutorialCompleted;
            if (incoming.nameUpdatedAt > result.nameUpdatedAt)
            {
                result.name = incoming.name;
                result.nameUpdatedAt = incoming.nameUpdatedAt;
            }
            if (incoming.localeUpdatedAt > result.localeUpdatedAt)
            {
                result.locale = incoming.locale;
                result.localeUpdatedAt = incoming.localeUpdatedAt;
            }
            if (incoming.selectionUpdatedAt > result.selectionUpdatedAt)
            {
                result.selectedAppearance = incoming.selectedAppearance;
                result.selectedArena = incoming.selectedArena;
                result.selectedMode = incoming.selectedMode;
                result.selectionUpdatedAt = incoming.selectionUpdatedAt;
            }
            var grants = new Dictionary<string, PublicationGrant>(StringComparer.Ordinal);
            foreach (var grant in result.grants) grants[grant.id] = grant;
            foreach (var grant in incoming.grants)
            {
                if (!grants.TryGetValue(grant.id, out var existing)) { grants[grant.id] = grant; continue; }
                if (existing.placement != grant.placement || existing.itemId != grant.itemId) return null;
                if (!string.IsNullOrEmpty(grant.consumedBy) &&
                    (string.IsNullOrEmpty(existing.consumedBy) ||
                     string.CompareOrdinal(grant.consumedBy, existing.consumedBy) < 0))
                    existing.consumedBy = grant.consumedBy;
            }
            var merged = new PublicationGrant[grants.Count];
            grants.Values.CopyTo(merged, 0);
            Array.Sort(merged, (a, b) => string.CompareOrdinal(a.id, b.id));
            result.grants = merged;
            return result;
        }

        /// <summary>Structural equality over every merged field — used to break sync echo loops.</summary>
        public static bool Equivalent(PlayerProfile a, PlayerProfile b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.version != b.version || a.name != b.name ||
                a.nameUpdatedAt != b.nameUpdatedAt || a.locale != b.locale ||
                a.localeUpdatedAt != b.localeUpdatedAt || a.selectedMode != b.selectedMode ||
                a.selectedAppearance != b.selectedAppearance || a.selectedArena != b.selectedArena ||
                a.selectionUpdatedAt != b.selectionUpdatedAt ||
                a.bestScoreHalfUnits != b.bestScoreHalfUnits ||
                a.tutorialCompleted != b.tutorialCompleted ||
                !CampaignProfileModel.Equivalent(a.campaign, b.campaign)) return false;
            var la = a.grants ?? Array.Empty<PublicationGrant>();
            var lb = b.grants ?? Array.Empty<PublicationGrant>();
            if (la.Length != lb.Length) return false;
            for (var i = 0; i < la.Length; i++)
                if (la[i].id != lb[i].id || la[i].placement != lb[i].placement ||
                    la[i].itemId != lb[i].itemId || la[i].consumedBy != lb[i].consumedBy) return false;
            return true;
        }

        public static PlayerProfile Copy(PlayerProfile source)
        {
            if (source == null) return null;
            var grants = source.grants ?? Array.Empty<PublicationGrant>();
            var copy = new PublicationGrant[grants.Length];
            for (var i = 0; i < grants.Length; i++)
            {
                var g = grants[i];
                copy[i] = g == null ? null : new PublicationGrant
                {
                    id = g.id, placement = g.placement, itemId = g.itemId,
                    // The wire contract stores an empty string, never null, for unconsumed receipts.
                    consumedBy = g.consumedBy ?? ""
                };
            }
            return new PlayerProfile
            {
                version = source.version,
                name = source.name,
                nameUpdatedAt = source.nameUpdatedAt,
                locale = source.locale,
                localeUpdatedAt = source.localeUpdatedAt,
                selectedMode = source.selectedMode,
                selectedAppearance = source.selectedAppearance,
                selectedArena = source.selectedArena,
                selectionUpdatedAt = source.selectionUpdatedAt,
                bestScoreHalfUnits = source.bestScoreHalfUnits,
                tutorialCompleted = source.tutorialCompleted,
                grants = copy,
                campaign = CampaignProfileModel.Copy(source.campaign)
            };
        }

        /// <summary>
        /// An unconsumed stronger-start receipt is the single pending boost — never a stackable
        /// currency. Consumed receipts carry their consuming run id in consumedBy.
        /// </summary>
        public static bool HasPendingStrongerStart(PlayerProfile profile)
        {
            foreach (var grant in profile?.grants ?? Array.Empty<PublicationGrant>())
                if (grant != null && grant.placement == "stronger-start" &&
                    string.IsNullOrEmpty(grant.consumedBy))
                    return true;
            return false;
        }

        /// <summary>Serialized size guard shared with the JS store's bounded payload contract.</summary>
        public static bool WithinSizeLimit(PlayerProfile value) =>
            value != null &&
            System.Text.Encoding.UTF8.GetByteCount(JsonUtility.ToJson(value)) <= MaxSerializedBytes;

        private static bool IsNonNegativeSafeNumber(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0d &&
            value <= 9007199254740991d && Math.Floor(value) == value;
    }

    /// <summary>Pre-Campaign additive schema-v2 profile shape.</summary>
    [Serializable]
    public sealed class PlayerProfileV2
    {
        public int version;
        public string name = "";
        public double nameUpdatedAt;
        public string locale = "";
        public double localeUpdatedAt;
        public int selectedMode;
        public string selectedAppearance = "";
        public string selectedArena = "";
        public double selectionUpdatedAt;
        public int bestScoreHalfUnits;
        public bool tutorialCompleted;
        public PublicationGrant[] grants = Array.Empty<PublicationGrant>();
    }

    /// <summary>Deserialization shape of a stored schema-v1 publication profile.</summary>
    [Serializable]
    public sealed class PublicationProfileV1
    {
        public int version;
        public int bestScoreHalfUnits;
        public string name = "";
        public double nameUpdatedAt;
        public string selectedAppearance = "";
        public string selectedArena = "";
        public double selectionUpdatedAt;
        public PublicationGrant[] grants = Array.Empty<PublicationGrant>();
    }
}
