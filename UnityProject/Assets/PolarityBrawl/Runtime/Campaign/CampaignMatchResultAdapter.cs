using System;
using PolarityBrawl.Core.Match;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Explicit identity for one Campaign run. A generic Solo run never receives this context and
    /// therefore cannot accidentally create Campaign progress or rewards.
    /// </summary>
    public sealed class CampaignRunContext
    {
        private CampaignRunContext(
            string levelId,
            MatchRunId matchRunId,
            string runToken,
            bool usedContinue)
        {
            LevelId = levelId;
            MatchRunId = matchRunId;
            RunToken = runToken;
            UsedContinue = usedContinue;
        }

        public string LevelId { get; }
        public MatchRunId MatchRunId { get; }
        public string RunToken { get; }
        public bool UsedContinue { get; private set; }

        public static CampaignRunContext CreateNew(string levelId, MatchRunId matchRunId)
        {
            ValidateLevelAndRun(levelId, matchRunId);
            var token = "campaign:" + levelId + ":" + Guid.NewGuid().ToString("N");
            return CreateValidated(levelId, matchRunId, token, false);
        }

        public static CampaignRunContext Restore(
            string levelId,
            MatchRunId matchRunId,
            string runToken,
            bool usedContinue)
        {
            ValidateLevelAndRun(levelId, matchRunId);
            return CreateValidated(levelId, matchRunId, runToken, usedContinue);
        }

        public void MarkContinueUsed()
        {
            UsedContinue = true;
        }

        private static CampaignRunContext CreateValidated(
            string levelId,
            MatchRunId matchRunId,
            string runToken,
            bool usedContinue)
        {
            var validationRequest = new CampaignClearRewardRequest { runId = runToken };
            if (!CampaignClearRewardMutation.TryTransactionId(
                    validationRequest,
                    out var transactionId) ||
                transactionId.Length > 160)
                throw new ArgumentException(
                    "Campaign run token does not satisfy the clear transaction contract.",
                    nameof(runToken));

            return new CampaignRunContext(levelId, matchRunId, runToken, usedContinue);
        }

        private static void ValidateLevelAndRun(string levelId, MatchRunId matchRunId)
        {
            if (!CampaignProfileModel.TryLevelOrdinal(levelId, out _))
                throw new ArgumentException("Campaign LevelId must be L001 through L100.",
                    nameof(levelId));
            if (!matchRunId.IsValid)
                throw new ArgumentOutOfRangeException(nameof(matchRunId));
        }
    }

    /// <summary>
    /// Converts one explicit Campaign terminal snapshot into the delivered clear/reward service.
    /// It owns no UI, profile mutation, result routing or match outcome state.
    /// </summary>
    public sealed class CampaignMatchResultAdapter
    {
        public CampaignMatchResultAdapter(CampaignRunContext context)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public CampaignRunContext Context { get; }

        public CampaignClearRewardResult ApplyTerminal(MatchRunSnapshot snapshot)
        {
            if (!TryBuildRequest(snapshot, out var request, out var reason))
                return Reject(reason);
            return CampaignClearRewardService.Apply(request);
        }

        public bool TryBuildRequest(
            MatchRunSnapshot snapshot,
            out CampaignClearRewardRequest request,
            out string reason)
        {
            request = null;
            reason = string.Empty;

            if (snapshot.RunId != Context.MatchRunId)
                return Fail("MATCH_RUN_MISMATCH", out reason);
            if (snapshot.Mode != MatchMode.Solo)
                return Fail("MATCH_MODE_MISMATCH", out reason);
            if (snapshot.Phase != MatchPhase.Terminal)
                return Fail("MATCH_NOT_TERMINAL", out reason);
            if (snapshot.Outcome != MatchOutcome.SoloVictory)
                return Fail("MATCH_NOT_VICTORY", out reason);
            if (!ValidSnapshot(snapshot))
                return Fail("MATCH_SNAPSHOT_INVALID", out reason);

            CampaignLevelRecord level;
            try
            {
                level = CampaignCatalog.FindRequired(Context.LevelId);
            }
            catch (ArgumentException)
            {
                return Fail("CAMPAIGN_CATALOG_UNAVAILABLE", out reason);
            }
            catch (InvalidOperationException)
            {
                return Fail("CAMPAIGN_CATALOG_UNAVAILABLE", out reason);
            }

            if (snapshot.TargetHalfUnits != level.fixedTargetHU)
                return Fail("CAMPAIGN_TARGET_MISMATCH", out reason);
            if (snapshot.ScoreHalfUnits < snapshot.TargetHalfUnits)
                return Fail("MATCH_SNAPSHOT_INVALID", out reason);

            request = new CampaignClearRewardRequest
            {
                runId = Context.RunToken,
                levelId = Context.LevelId,
                scoreHU = snapshot.ScoreHalfUnits,
                remainingMs = RemainingMilliseconds(snapshot),
                kills = snapshot.LocalKills,
                usedContinue = Context.UsedContinue
            };
            return true;
        }

        private static bool ValidSnapshot(MatchRunSnapshot snapshot)
        {
            return snapshot.RunId.IsValid &&
                   snapshot.ScoreHalfUnits >= 0 &&
                   snapshot.TargetHalfUnits > 0 &&
                   snapshot.LocalKills >= 0 &&
                   float.IsFinite(snapshot.ElapsedSeconds) &&
                   snapshot.ElapsedSeconds >= 0f &&
                   float.IsFinite(snapshot.DurationSeconds) &&
                   snapshot.DurationSeconds > 0f &&
                   snapshot.ElapsedSeconds <= snapshot.DurationSeconds &&
                   float.IsFinite(snapshot.RemainingSeconds);
        }

        private static int RemainingMilliseconds(MatchRunSnapshot snapshot)
        {
            var seconds = Math.Max(0d, Math.Min(600d, snapshot.RemainingSeconds));
            return (int)Math.Floor(seconds * 1000d);
        }

        private static bool Fail(string value, out string reason)
        {
            reason = value;
            return false;
        }

        private static CampaignClearRewardResult Reject(string reason)
        {
            return new CampaignClearRewardResult
            {
                status = CampaignClearRewardStatus.REJECTED,
                reason = string.IsNullOrEmpty(reason)
                    ? "CAMPAIGN_CONTEXT_INVALID"
                    : reason,
                transactionId = string.Empty,
                balanceBefore = 0,
                balanceAfter = 0
            };
        }
    }
}
