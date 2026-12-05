using System;
using System.Text.RegularExpressions;

namespace PolarityBrawl.Runtime
{
    public enum CampaignClearRewardStatus
    {
        REJECTED = 0,
        APPLIED = 1,
        DUPLICATE = 2,
        RECOVERY_REQUIRED = 3
    }

    [Serializable]
    public sealed class CampaignClearRewardRequest
    {
        public string runId = string.Empty;
        public string levelId = string.Empty;
        public int scoreHU;
        public int remainingMs;
        public int kills;
        public bool usedContinue;
    }

    [Serializable]
    public sealed class CampaignClearRewardResult
    {
        public CampaignClearRewardStatus status = CampaignClearRewardStatus.REJECTED;
        public string reason = string.Empty;
        public string transactionId = string.Empty;
        public bool firstClear;
        public bool unlockedNext;
        public bool perfectAchieved;
        public int clearCoins;
        public int firstClearCoins;
        public int timeBonusCoins;
        public int hardBonusCoins;
        public int totalCoins;
        public int balanceBefore;
        public int balanceAfter;
    }

    /// <summary>Pure deterministic mutation over explicit Campaign state and catalog data.</summary>
    public static class CampaignClearRewardMutation
    {
        private const int FirstClearCoins = 100;
        private const int ReplayClearCoins = 30;
        private const int FirstClearBonusCoins = 50;
        private const int FastTimeBonusCoins = 50;
        private const int MediumTimeBonusCoins = 25;
        private const int HardBonusCoins = 50;
        private const int MaximumRunIdLength = 154;
        private const double MaximumSafeInteger = 9007199254740991d;

        private static readonly Regex RunIdPattern = new Regex(
            "\\A[a-zA-Z0-9_.:-]{1," + MaximumRunIdLength + "}\\z",
            RegexOptions.CultureInvariant);

        private readonly struct Breakdown
        {
            public readonly bool FirstClear;
            public readonly int ClearCoins;
            public readonly int FirstClearCoins;
            public readonly int TimeBonusCoins;
            public readonly int HardBonusCoins;
            public readonly int TotalCoins;
            public readonly string TransactionType;

            public Breakdown(bool firstClear, int clearCoins, int firstClearCoins,
                int timeBonusCoins, int hardBonusCoins, string transactionType)
            {
                FirstClear = firstClear;
                ClearCoins = clearCoins;
                FirstClearCoins = firstClearCoins;
                TimeBonusCoins = timeBonusCoins;
                HardBonusCoins = hardBonusCoins;
                TotalCoins = clearCoins + firstClearCoins + timeBonusCoins + hardBonusCoins;
                TransactionType = transactionType;
            }
        }

        public static CampaignClearRewardResult Apply(
            CampaignProfileState current,
            CampaignLevelRecord level,
            CampaignClearRewardRequest request,
            double nowMilliseconds,
            out CampaignProfileState updated)
        {
            updated = null;
            var error = ValidateRequest(level, request, nowMilliseconds, out var transactionId);
            if (error != null) return Reject(error, transactionId, current?.coins ?? 0);
            if (CampaignProfileModel.Validate(current) == null)
                return Reject("INVALID_CAMPAIGN_PROFILE", transactionId, current?.coins ?? 0);
            if (level.Ordinal > current.highestUnlockedLevel)
                return Reject("LEVEL_LOCKED", transactionId, current.coins);
            if (request.scoreHU < level.fixedTargetHU)
                return Reject("TARGET_NOT_REACHED", transactionId, current.coins);

            var existingTransaction = FindTransaction(current, transactionId);
            if (existingTransaction != null)
                return ResolveDuplicate(current, level, request, transactionId, existingTransaction);

            if (!IsSafeTimestamp(nowMilliseconds))
                return Reject("INVALID_TIMESTAMP", transactionId, current.coins);
            if (current.transactions.Length >= CampaignProfileModel.MaxTransactions ||
                current.claimedTransactionIds.Length >= CampaignProfileModel.MaxTransactions)
                return Reject("TRANSACTION_LEDGER_FULL", transactionId, current.coins);

            var currentRecord = FindLevelRecord(current.levelRecords, level.levelId, out _);
            var firstClear = currentRecord == null || !currentRecord.cleared;
            var breakdown = CreateBreakdown(firstClear, level, request);
            var balanceAfterLong = (long)current.coins + breakdown.TotalCoins;
            if (balanceAfterLong > int.MaxValue)
                return Reject("COIN_BALANCE_OVERFLOW", transactionId, current.coins);

            var candidate = CampaignProfileModel.Copy(current);
            var record = UpsertLevelRecord(candidate, level.levelId);
            record.cleared = true;
            record.perfectAchieved |= !request.usedContinue && request.remainingMs >= 120000;
            record.bestScoreHU = Math.Max(record.bestScoreHU, request.scoreHU);
            record.bestRemainingMs = Math.Max(record.bestRemainingMs, request.remainingMs);
            record.bestKills = Math.Max(record.bestKills, request.kills);

            var unlockedNext = firstClear && level.Ordinal < CampaignCatalog.LevelCount;
            if (unlockedNext)
                candidate.highestUnlockedLevel = Math.Max(candidate.highestUnlockedLevel, level.Ordinal + 1);
            else if (level.Ordinal == CampaignCatalog.LevelCount)
                candidate.highestUnlockedLevel = CampaignCatalog.LevelCount;

            var createdAt = NextTransactionTimestamp(candidate.transactions, nowMilliseconds);
            if (!IsSafeTimestamp(createdAt))
                return Reject("TRANSACTION_TIMESTAMP_OVERFLOW", transactionId, current.coins);

            var transaction = new CampaignCoinTransaction
            {
                id = transactionId,
                transactionType = breakdown.TransactionType,
                sourceRunId = request.runId,
                levelId = request.levelId,
                placementId = string.Empty,
                balanceBefore = current.coins,
                delta = breakdown.TotalCoins,
                balanceAfter = (int)balanceAfterLong,
                state = CampaignProfileModel.CommittedState,
                createdAt = createdAt,
                providerReceipt = string.Empty,
                error = string.Empty
            };
            candidate.transactions = Append(candidate.transactions, transaction);
            candidate.claimedTransactionIds = InsertSorted(candidate.claimedTransactionIds, transactionId);
            candidate.coins = transaction.balanceAfter;

            if (CampaignProfileModel.Validate(candidate) == null)
                return Reject("MUTATED_PROFILE_INVALID", transactionId, current.coins);

            updated = candidate;
            return BuildResult(
                CampaignClearRewardStatus.APPLIED,
                "APPLIED",
                transactionId,
                breakdown,
                unlockedNext,
                record.perfectAchieved,
                transaction.balanceBefore,
                transaction.balanceAfter);
        }

        internal static bool TryTransactionId(
            CampaignClearRewardRequest request,
            out string transactionId)
        {
            transactionId = string.Empty;
            if (request?.runId == null || request.runId.Length > MaximumRunIdLength ||
                !RunIdPattern.IsMatch(request.runId)) return false;
            transactionId = "clear:" + request.runId;
            return transactionId.Length <= 160;
        }

        private static string ValidateRequest(
            CampaignLevelRecord level,
            CampaignClearRewardRequest request,
            double nowMilliseconds,
            out string transactionId)
        {
            transactionId = string.Empty;
            if (request == null) return "REQUEST_REQUIRED";
            if (!TryTransactionId(request, out transactionId)) return "INVALID_RUN_ID";
            if (level == null || !string.Equals(request.levelId, level.levelId, StringComparison.Ordinal) ||
                level.Ordinal < 1 || level.Ordinal > CampaignCatalog.LevelCount)
                return "INVALID_LEVEL";
            if (request.scoreHU < 0 || request.kills < 0 ||
                request.remainingMs < 0 || request.remainingMs > 600000)
                return "INVALID_RUN_VALUES";
            return null;
        }

        private static CampaignClearRewardResult ResolveDuplicate(
            CampaignProfileState current,
            CampaignLevelRecord level,
            CampaignClearRewardRequest request,
            string transactionId,
            CampaignCoinTransaction transaction)
        {
            if (transaction.state != CampaignProfileModel.CommittedState ||
                transaction.sourceRunId != request.runId || transaction.levelId != request.levelId ||
                transaction.placementId != string.Empty || transaction.providerReceipt != string.Empty ||
                transaction.error != string.Empty ||
                !ContainsOrdinal(current.claimedTransactionIds, transactionId) ||
                !TryDecodeBreakdown(transaction.transactionType, level, request, out var breakdown) ||
                transaction.delta != breakdown.TotalCoins ||
                (long)transaction.balanceBefore + transaction.delta != transaction.balanceAfter)
                return Reject("TRANSACTION_CONFLICT", transactionId, current.coins);

            var record = FindLevelRecord(current.levelRecords, request.levelId, out _);
            if (record == null || !record.cleared)
                return Reject("TRANSACTION_PROFILE_CONFLICT", transactionId, current.coins);

            return BuildResult(
                CampaignClearRewardStatus.DUPLICATE,
                "DUPLICATE",
                transactionId,
                breakdown,
                breakdown.FirstClear && level.Ordinal < CampaignCatalog.LevelCount,
                record.perfectAchieved,
                transaction.balanceBefore,
                transaction.balanceAfter);
        }

        private static Breakdown CreateBreakdown(
            bool firstClear,
            CampaignLevelRecord level,
            CampaignClearRewardRequest request)
        {
            var timeToken = ExpectedTimeToken(request);
            var hard = level.chapterLevel == CampaignCatalog.LevelsPerChapter;
            var type = string.Join(".",
                "clear",
                firstClear ? "first" : "replay",
                timeToken,
                hard ? "hard" : "normal",
                request.usedContinue ? "continued" : "clean");
            return new Breakdown(
                firstClear,
                firstClear ? FirstClearCoins : ReplayClearCoins,
                firstClear ? FirstClearBonusCoins : 0,
                TimeBonusFor(timeToken),
                hard ? HardBonusCoins : 0,
                type);
        }

        private static bool TryDecodeBreakdown(
            string transactionType,
            CampaignLevelRecord level,
            CampaignClearRewardRequest request,
            out Breakdown breakdown)
        {
            breakdown = default;
            var tokens = transactionType?.Split('.');
            if (tokens == null || tokens.Length != 5 || tokens[0] != "clear") return false;
            var firstClear = tokens[1] == "first";
            if (!firstClear && tokens[1] != "replay") return false;
            var expectedTime = ExpectedTimeToken(request);
            var expectedHard = level.chapterLevel == CampaignCatalog.LevelsPerChapter ? "hard" : "normal";
            var expectedContinue = request.usedContinue ? "continued" : "clean";
            if (tokens[2] != expectedTime || tokens[3] != expectedHard ||
                tokens[4] != expectedContinue) return false;
            breakdown = CreateBreakdown(firstClear, level, request);
            return string.Equals(breakdown.TransactionType, transactionType, StringComparison.Ordinal);
        }

        private static string ExpectedTimeToken(CampaignClearRewardRequest request)
        {
            if (request.usedContinue) return "none";
            if (request.remainingMs >= 120000) return "fast";
            return request.remainingMs >= 60000 ? "medium" : "none";
        }

        private static int TimeBonusFor(string token) =>
            token == "fast" ? FastTimeBonusCoins :
            token == "medium" ? MediumTimeBonusCoins : 0;

        private static CampaignLevelProgress UpsertLevelRecord(
            CampaignProfileState candidate,
            string levelId)
        {
            var existing = FindLevelRecord(candidate.levelRecords, levelId, out var insertionIndex);
            if (existing != null) return existing;
            var expanded = new CampaignLevelProgress[candidate.levelRecords.Length + 1];
            Array.Copy(candidate.levelRecords, 0, expanded, 0, insertionIndex);
            existing = new CampaignLevelProgress { levelId = levelId };
            expanded[insertionIndex] = existing;
            Array.Copy(candidate.levelRecords, insertionIndex, expanded, insertionIndex + 1,
                candidate.levelRecords.Length - insertionIndex);
            candidate.levelRecords = expanded;
            return existing;
        }

        private static CampaignLevelProgress FindLevelRecord(
            CampaignLevelProgress[] records,
            string levelId,
            out int insertionIndex)
        {
            CampaignProfileModel.TryLevelOrdinal(levelId, out var targetOrdinal);
            insertionIndex = 0;
            foreach (var record in records ?? Array.Empty<CampaignLevelProgress>())
            {
                CampaignProfileModel.TryLevelOrdinal(record.levelId, out var ordinal);
                if (ordinal == targetOrdinal) return record;
                if (ordinal > targetOrdinal) return null;
                insertionIndex++;
            }
            return null;
        }

        private static CampaignCoinTransaction FindTransaction(
            CampaignProfileState profile,
            string transactionId)
        {
            foreach (var transaction in profile.transactions)
                if (transaction != null && transaction.id == transactionId) return transaction;
            return null;
        }

        private static double NextTransactionTimestamp(
            CampaignCoinTransaction[] transactions,
            double nowMilliseconds)
        {
            if (transactions == null || transactions.Length == 0) return nowMilliseconds;
            return Math.Max(nowMilliseconds, transactions[transactions.Length - 1].createdAt + 1d);
        }

        private static CampaignCoinTransaction[] Append(
            CampaignCoinTransaction[] source,
            CampaignCoinTransaction value)
        {
            var result = new CampaignCoinTransaction[source.Length + 1];
            Array.Copy(source, result, source.Length);
            result[source.Length] = value;
            return result;
        }

        private static string[] InsertSorted(string[] source, string value)
        {
            var index = 0;
            while (index < source.Length && string.CompareOrdinal(source[index], value) < 0) index++;
            var result = new string[source.Length + 1];
            Array.Copy(source, 0, result, 0, index);
            result[index] = value;
            Array.Copy(source, index, result, index + 1, source.Length - index);
            return result;
        }

        private static bool ContainsOrdinal(string[] source, string value)
        {
            foreach (var item in source)
                if (string.Equals(item, value, StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool IsSafeTimestamp(double value) =>
            !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0d &&
            value <= MaximumSafeInteger && Math.Floor(value) == value;

        private static CampaignClearRewardResult BuildResult(
            CampaignClearRewardStatus status,
            string reason,
            string transactionId,
            Breakdown breakdown,
            bool unlockedNext,
            bool perfectAchieved,
            int balanceBefore,
            int balanceAfter) => new CampaignClearRewardResult
        {
            status = status,
            reason = reason,
            transactionId = transactionId,
            firstClear = breakdown.FirstClear,
            unlockedNext = unlockedNext,
            perfectAchieved = perfectAchieved,
            clearCoins = breakdown.ClearCoins,
            firstClearCoins = breakdown.FirstClearCoins,
            timeBonusCoins = breakdown.TimeBonusCoins,
            hardBonusCoins = breakdown.HardBonusCoins,
            totalCoins = breakdown.TotalCoins,
            balanceBefore = balanceBefore,
            balanceAfter = balanceAfter
        };

        private static CampaignClearRewardResult Reject(
            string reason,
            string transactionId,
            int balance) => new CampaignClearRewardResult
        {
            status = CampaignClearRewardStatus.REJECTED,
            reason = reason ?? "REJECTED",
            transactionId = transactionId ?? string.Empty,
            balanceBefore = balance,
            balanceAfter = balance
        };
    }

    /// <summary>Thin single-writer adapter around the pure clear/reward mutation.</summary>
    public static class CampaignClearRewardService
    {
        public static CampaignClearRewardResult Apply(CampaignClearRewardRequest request)
        {
            var liveProfile = PlayerProfileService.Profile;
            var recoveryActive = PlayerProfileService.ProfileRecoveryRequired;
            var retainedRecoveryId = recoveryActive
                ? PlayerProfileService.RecoveryTransactionId
                : string.Empty;
            if (!CampaignClearRewardMutation.TryTransactionId(request, out var requestTransactionId))
                return recoveryActive
                    ? RecoveryService("PROFILE_RECOVERY_REQUIRED", retainedRecoveryId,
                        liveProfile.campaign.coins)
                    : RejectService(request == null ? "REQUEST_REQUIRED" : "INVALID_RUN_ID",
                        string.Empty, liveProfile.campaign.coins);
            if (recoveryActive &&
                !string.Equals(requestTransactionId, retainedRecoveryId, StringComparison.Ordinal))
                return RecoveryService(
                    "PROFILE_RECOVERY_REQUIRED",
                    retainedRecoveryId,
                    liveProfile.campaign.coins);

            CampaignLevelRecord level;
            try { level = CampaignCatalog.FindRequired(request.levelId); }
            catch (ArgumentException)
            {
                return recoveryActive
                    ? RecoveryService("PROFILE_RECOVERY_REQUIRED", retainedRecoveryId,
                        liveProfile.campaign.coins)
                    : RejectService("UNKNOWN_LEVEL", requestTransactionId,
                        liveProfile.campaign.coins);
            }
            catch (InvalidOperationException)
            {
                return recoveryActive
                    ? RecoveryService("PROFILE_RECOVERY_REQUIRED", retainedRecoveryId,
                        liveProfile.campaign.coins)
                    : RejectService("CATALOG_UNAVAILABLE", requestTransactionId,
                        liveProfile.campaign.coins);
            }

            var snapshot = PlayerProfileModel.Copy(liveProfile);
            var result = CampaignClearRewardMutation.Apply(
                snapshot.campaign,
                level,
                request,
                PlayerProfileModel.NowMilliseconds(),
                out var nextCampaign);
            if (result.status != CampaignClearRewardStatus.APPLIED)
                return recoveryActive
                    ? RecoveryService("PROFILE_RECOVERY_REQUIRED", retainedRecoveryId,
                        liveProfile.campaign.coins)
                    : result;

            var candidate = PlayerProfileModel.Copy(snapshot);
            candidate.campaign = nextCampaign;
            var commitStatus = PlayerProfileService.TryCommitCampaignProfile(
                snapshot, candidate, result.transactionId, out var commitReason);
            if (commitStatus == CampaignProfileCommitStatus.Committed) return result;
            if (commitStatus == CampaignProfileCommitStatus.RecoveryRequired)
                return RecoveryService(
                    commitReason, result.transactionId, snapshot.campaign.coins);
            return RejectService(commitReason, result.transactionId, snapshot.campaign.coins);
        }

        private static CampaignClearRewardResult RecoveryService(
            string reason,
            string transactionId,
            int balance) => new CampaignClearRewardResult
        {
            status = CampaignClearRewardStatus.RECOVERY_REQUIRED,
            reason = string.IsNullOrEmpty(reason)
                ? "LOCAL_STORE_RECOVERY_REQUIRED"
                : reason,
            transactionId = transactionId ?? string.Empty,
            balanceBefore = balance,
            balanceAfter = balance
        };

        private static CampaignClearRewardResult RejectService(
            string reason,
            string transactionId,
            int balance) => new CampaignClearRewardResult
        {
            status = CampaignClearRewardStatus.REJECTED,
            reason = string.IsNullOrEmpty(reason) ? "LOCAL_COMMIT_FAILED" : reason,
            transactionId = transactionId ?? string.Empty,
            balanceBefore = balance,
            balanceAfter = balance
        };
    }
}
