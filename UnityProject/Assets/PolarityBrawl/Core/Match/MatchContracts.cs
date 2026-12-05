using System;

namespace PolarityBrawl.Core.Match
{
    public enum MatchMode
    {
        Solo = 0,
        AsyncArena = 1
    }

    public enum MatchPhase
    {
        Preparing = 0,
        Running = 1,
        Paused = 2,
        Terminal = 3,
        Abandoned = 4
    }

    public enum MatchOutcome
    {
        None = 0,
        SoloVictory = 1,
        SoloFailure = 2,
        AsyncCompletedEarly = 3,
        AsyncExpired = 4
    }

    public enum LocalLifePhase
    {
        Alive = 0,
        DefeatedWaitingRespawn = 1,
        SpawnProtected = 2
    }

    public enum MatchDomainEventKind
    {
        RunStarted = 0,
        RivalDefeatCommitted = 1,
        LocalDefeated = 2,
        LocalRespawned = 3,
        LocalProtectionEnded = 4,
        MatchOutcomeCommitted = 5,
        RunAbandoned = 6
    }

    /// <summary>Stable identity of one match run. A stale callback can only carry an old id.</summary>
    public readonly struct MatchRunId : IEquatable<MatchRunId>
    {
        public readonly long Value;
        public MatchRunId(long value) => Value = value;
        public bool IsValid => Value > 0;
        public bool Equals(MatchRunId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is MatchRunId other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public override string ToString() => Value.ToString();
        public static bool operator ==(MatchRunId left, MatchRunId right) => left.Equals(right);
        public static bool operator !=(MatchRunId left, MatchRunId right) => !left.Equals(right);
    }

    /// <summary>
    /// Immutable ordered record of a committed domain fact. The coordinator drains events once per
    /// step and adapts them to existing presentation seams; nothing in here touches Unity.
    /// </summary>
    public readonly struct MatchDomainEvent
    {
        public MatchDomainEvent(
            MatchDomainEventKind kind,
            MatchRunId runId,
            long sequence,
            float matchTimeSeconds,
            int killerSlot = -1,
            string killerLifeId = null,
            int victimSlot = -1,
            string victimLifeId = null,
            int rewardHalfUnits = 0,
            int killerScoreAfterHalfUnits = 0,
            int localMatchScoreAfterHalfUnits = 0,
            int killsAfter = 0,
            float progress01After = 0f,
            MatchOutcome outcome = MatchOutcome.None)
        {
            Kind = kind;
            RunId = runId;
            Sequence = sequence;
            MatchTimeSeconds = matchTimeSeconds;
            KillerSlot = killerSlot;
            KillerLifeId = killerLifeId;
            VictimSlot = victimSlot;
            VictimLifeId = victimLifeId;
            RewardHalfUnits = rewardHalfUnits;
            KillerScoreAfterHalfUnits = killerScoreAfterHalfUnits;
            LocalMatchScoreAfterHalfUnits = localMatchScoreAfterHalfUnits;
            KillsAfter = killsAfter;
            Progress01After = progress01After;
            Outcome = outcome;
        }

        public MatchDomainEventKind Kind { get; }
        public MatchRunId RunId { get; }
        public long Sequence { get; }
        public float MatchTimeSeconds { get; }
        public int KillerSlot { get; }
        public string KillerLifeId { get; }
        public int VictimSlot { get; }
        public string VictimLifeId { get; }
        /// <summary>Always Rules.KillRewardHalfUnits for defeat events; never a caller value.</summary>
        public int RewardHalfUnits { get; }
        /// <summary>The killer participant's score after the transaction (supplied by the adapter).</summary>
        public int KillerScoreAfterHalfUnits { get; }
        /// <summary>The local match-score mirror after the commit — consistent with Progress01After.</summary>
        public int LocalMatchScoreAfterHalfUnits { get; }
        /// <summary>The killer participant's kill count after the transaction.</summary>
        public int KillsAfter { get; }
        /// <summary>LocalMatchScoreAfterHalfUnits / Target, clamped to [0,1].</summary>
        public float Progress01After { get; }
        public MatchOutcome Outcome { get; }
    }

    /// <summary>Immutable point-in-time view of a run; safe to hand to presentation/tests.</summary>
    public readonly struct MatchRunSnapshot
    {
        public MatchRunSnapshot(
            MatchRunId runId,
            MatchMode mode,
            MatchPhase phase,
            MatchOutcome outcome,
            LocalLifePhase localLifePhase,
            string localLifeId,
            float elapsedSeconds,
            float durationSeconds,
            int scoreHalfUnits,
            int targetHalfUnits,
            int localKills,
            float respawnRemainingSeconds,
            float protectionRemainingSeconds)
        {
            RunId = runId;
            Mode = mode;
            Phase = phase;
            Outcome = outcome;
            LocalLifePhase = localLifePhase;
            LocalLifeId = localLifeId;
            ElapsedSeconds = elapsedSeconds;
            DurationSeconds = durationSeconds;
            ScoreHalfUnits = scoreHalfUnits;
            TargetHalfUnits = targetHalfUnits;
            LocalKills = localKills;
            RespawnRemainingSeconds = respawnRemainingSeconds;
            ProtectionRemainingSeconds = protectionRemainingSeconds;
        }

        public MatchRunId RunId { get; }
        public MatchMode Mode { get; }
        public MatchPhase Phase { get; }
        public MatchOutcome Outcome { get; }
        public LocalLifePhase LocalLifePhase { get; }
        public string LocalLifeId { get; }
        public float ElapsedSeconds { get; }
        public float DurationSeconds { get; }
        public float RemainingSeconds => Math.Max(0f, DurationSeconds - ElapsedSeconds);
        public int ScoreHalfUnits { get; }
        public int TargetHalfUnits { get; }
        public float Progress01 => TargetHalfUnits > 0
            ? Math.Min(1f, ScoreHalfUnits / (float)TargetHalfUnits)
            : 0f;
        public int LocalKills { get; }
        public float RespawnRemainingSeconds { get; }
        public float ProtectionRemainingSeconds { get; }
    }

    /// <summary>
    /// Resolves the fixed completion target for a run before it starts. Implementations must return
    /// a stable per-map value; the domain treats a missing/non-positive target as fail-closed.
    /// </summary>
    public interface IMatchCompletionTargetProvider
    {
        bool TryGetTarget(string stableMapId, GrowthProfileId profile, out int targetHalfUnits);
    }
}
