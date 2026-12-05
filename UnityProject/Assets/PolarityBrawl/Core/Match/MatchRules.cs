using System;

namespace PolarityBrawl.Core.Match
{
    /// <summary>
    /// Immutable per-run rule configuration. All values are validated in the constructor so an
    /// invalid configuration fails closed before a run can start.
    /// </summary>
    public sealed class MatchRules
    {
        public const float SoloDurationSeconds = 600f;
        public const float AsyncArenaDurationSeconds = 90f;
        public const float LocalRespawnDelaySeconds = 3f;
        public const float LocalProtectionSeconds = 3f;
        public const int RivalDefeatRewardHalfUnits = 10;
        public const int ArenaParticipantSlots = 30;
        public const int LocalParticipantSlot = 0;

        public MatchRules(
            MatchMode mode,
            float durationSeconds,
            int completionTargetHalfUnits,
            float respawnDelaySeconds,
            float protectionSeconds,
            int killRewardHalfUnits,
            int participantSlots)
        {
            if (mode != MatchMode.Solo && mode != MatchMode.AsyncArena)
                throw new ArgumentOutOfRangeException(nameof(mode));
            if (!float.IsFinite(durationSeconds) || durationSeconds <= 0f)
                throw new ArgumentOutOfRangeException(nameof(durationSeconds));
            if (completionTargetHalfUnits <= 0)
                throw new ArgumentOutOfRangeException(nameof(completionTargetHalfUnits));
            if (!float.IsFinite(respawnDelaySeconds) || respawnDelaySeconds < 0f)
                throw new ArgumentOutOfRangeException(nameof(respawnDelaySeconds));
            if (!float.IsFinite(protectionSeconds) || protectionSeconds < 0f)
                throw new ArgumentOutOfRangeException(nameof(protectionSeconds));
            if (killRewardHalfUnits <= 0)
                throw new ArgumentOutOfRangeException(nameof(killRewardHalfUnits));
            if (participantSlots < 1 || participantSlots > ArenaParticipantSlots)
                throw new ArgumentOutOfRangeException(nameof(participantSlots));

            Mode = mode;
            DurationSeconds = durationSeconds;
            CompletionTargetHalfUnits = completionTargetHalfUnits;
            RespawnDelaySeconds = respawnDelaySeconds;
            ProtectionSeconds = protectionSeconds;
            KillRewardHalfUnits = killRewardHalfUnits;
            ParticipantSlots = participantSlots;
        }

        public MatchMode Mode { get; }
        public float DurationSeconds { get; }
        public int CompletionTargetHalfUnits { get; }
        public float RespawnDelaySeconds { get; }
        public float ProtectionSeconds { get; }
        public int KillRewardHalfUnits { get; }
        public int ParticipantSlots { get; }

        public static MatchRules ForSolo(int completionTargetHalfUnits)
        {
            return new MatchRules(
                MatchMode.Solo,
                SoloDurationSeconds,
                completionTargetHalfUnits,
                LocalRespawnDelaySeconds,
                LocalProtectionSeconds,
                RivalDefeatRewardHalfUnits,
                1);
        }

        /// <summary>
        /// The async arena envelope is owner-locked at exactly 90 seconds — a constant, not a
        /// serialized value — so no scene or Inspector drift can change the match length.
        /// </summary>
        public static MatchRules ForAsyncArena(int completionTargetHalfUnits)
        {
            return new MatchRules(
                MatchMode.AsyncArena,
                AsyncArenaDurationSeconds,
                completionTargetHalfUnits,
                LocalRespawnDelaySeconds,
                LocalProtectionSeconds,
                RivalDefeatRewardHalfUnits,
                ArenaParticipantSlots);
        }
    }
}
