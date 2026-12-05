using System;
using System.Collections.Generic;

namespace PolarityBrawl.Core.Match
{
    /// <summary>
    /// The deterministic match-rules state machine. One instance owns one run: the owned clock,
    /// completion/outcome latch, local-life cycle (alive → waiting respawn → protected) and the
    /// participant life registry used by the exactly-once defeat transaction. All mutating
    /// commands are no-ops on Terminal/Abandoned runs, so stale commands from an old run or an
    /// old life can never reopen or double-commit an outcome.
    /// </summary>
    public sealed class MatchRun
    {
        private struct Participant
        {
            public string LifeId;
            public bool Alive;
            public int Kills;
        }

        private readonly Participant[] participants;
        private readonly HashSet<string> aliveLifeIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<MatchDomainEvent> pendingEvents = new List<MatchDomainEvent>(16);

        private MatchPhase phase = MatchPhase.Preparing;
        private MatchOutcome outcome = MatchOutcome.None;
        private float elapsedSeconds;
        private int scoreHalfUnits;
        private LocalLifePhase localLifePhase = LocalLifePhase.Alive;
        private float respawnAtSeconds = float.NaN;
        private float protectedUntilSeconds = float.NaN;
        private int localLifeIndex;
        private long eventSequence;

        public MatchRun(MatchRules rules, MatchRunId runId)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            if (!runId.IsValid) throw new ArgumentOutOfRangeException(nameof(runId));
            RunId = runId;
            participants = new Participant[rules.ParticipantSlots];
        }

        public MatchRunId RunId { get; }
        public MatchRules Rules { get; }
        public MatchPhase Phase => phase;
        public MatchOutcome Outcome => outcome;
        public LocalLifePhase LocalLifePhase => localLifePhase;
        public string LocalLifeId => participants[MatchRules.LocalParticipantSlot].LifeId ?? string.Empty;
        public int LocalKills => participants[MatchRules.LocalParticipantSlot].Kills;
        public float ElapsedSeconds => elapsedSeconds;
        public float RemainingSeconds => Math.Max(0f, Rules.DurationSeconds - elapsedSeconds);
        public int ScoreHalfUnits => scoreHalfUnits;
        public int TargetHalfUnits => Rules.CompletionTargetHalfUnits;
        public float Progress01 => scoreHalfUnits >= Rules.CompletionTargetHalfUnits
            ? 1f
            : scoreHalfUnits / (float)Rules.CompletionTargetHalfUnits;
        public float RespawnRemainingSeconds => localLifePhase == LocalLifePhase.DefeatedWaitingRespawn
            ? Math.Max(0f, respawnAtSeconds - elapsedSeconds)
            : 0f;
        public float ProtectionRemainingSeconds => localLifePhase == LocalLifePhase.SpawnProtected
            ? Math.Max(0f, protectedUntilSeconds - elapsedSeconds)
            : 0f;
        public bool IsLocalContactEligible =>
            phase == MatchPhase.Running &&
            Rules.Mode == MatchMode.AsyncArena &&
            localLifePhase == LocalLifePhase.Alive;
        public bool IsCompletionEligible =>
            Rules.Mode == MatchMode.AsyncArena &&
            phase == MatchPhase.Terminal &&
            (outcome == MatchOutcome.AsyncCompletedEarly || outcome == MatchOutcome.AsyncExpired);
        public int PendingEventCount => pendingEvents.Count;

        public MatchRunSnapshot Snapshot => new MatchRunSnapshot(
            RunId, Rules.Mode, phase, outcome, localLifePhase, LocalLifeId,
            elapsedSeconds, Rules.DurationSeconds, scoreHalfUnits, Rules.CompletionTargetHalfUnits,
            LocalKills, RespawnRemainingSeconds, ProtectionRemainingSeconds);

        /// <summary>Preparing → Running; registers the initial local life.</summary>
        public bool TryStart()
        {
            if (phase != MatchPhase.Preparing) return false;
            phase = MatchPhase.Running;
            var lifeId = NextLocalLifeId();
            participants[MatchRules.LocalParticipantSlot] =
                new Participant { LifeId = lifeId, Alive = true };
            aliveLifeIds.Add(lifeId);
            if (Rules.Mode == MatchMode.AsyncArena && Rules.ProtectionSeconds > 0f)
            {
                // The existing arena already gives the local player a symmetric no-contact window
                // at match start; the domain phase now owns that window.
                localLifePhase = LocalLifePhase.SpawnProtected;
                protectedUntilSeconds = Rules.ProtectionSeconds;
            }
            QueueEvent(MatchDomainEventKind.RunStarted);
            return true;
        }

        /// <summary>Running → Paused. Idempotent: every other phase is a no-op.</summary>
        public void Pause()
        {
            if (phase == MatchPhase.Running) phase = MatchPhase.Paused;
        }

        /// <summary>Paused → Running. Idempotent: every other phase is a no-op.</summary>
        public void Resume()
        {
            if (phase == MatchPhase.Paused) phase = MatchPhase.Running;
        }

        /// <summary>Any live phase → Abandoned. Terminal is never reopened.</summary>
        public void Abandon()
        {
            if (phase == MatchPhase.Terminal || phase == MatchPhase.Abandoned) return;
            phase = MatchPhase.Abandoned;
            QueueEvent(MatchDomainEventKind.RunAbandoned);
        }

        /// <summary>
        /// Advances the owned match clock by exactly one step. Order per step: advance clock →
        /// local-life transitions → completion → expiry, so a 100% score committed on the expiry
        /// frame wins the same-step tie.
        /// </summary>
        public void Tick(float deltaSeconds)
        {
            if (phase != MatchPhase.Running) return;
            if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));

            elapsedSeconds = Math.Min(Rules.DurationSeconds, elapsedSeconds + deltaSeconds);
            AdvanceLocalLife();
            TryCommitProgressOutcome();
            if (phase != MatchPhase.Running) return;
            if (elapsedSeconds >= Rules.DurationSeconds)
                CommitOutcome(Rules.Mode == MatchMode.Solo
                    ? MatchOutcome.SoloFailure
                    : MatchOutcome.AsyncExpired);
        }

        /// <summary>
        /// Reports the authoritative score mirror (owned by ScoreLedger in the adapter). The
        /// mirror is monotonic — a decrease is ignored; the ledger is already monotonic.
        /// </summary>
        public void ReportScore(int reportedScoreHalfUnits)
        {
            if (phase != MatchPhase.Running && phase != MatchPhase.Paused) return;
            if (reportedScoreHalfUnits < 0)
                throw new ArgumentOutOfRangeException(nameof(reportedScoreHalfUnits));
            if (reportedScoreHalfUnits < scoreHalfUnits) return;
            scoreHalfUnits = reportedScoreHalfUnits;
            TryCommitProgressOutcome();
        }

        public bool IsParticipantAlive(int slot)
        {
            if (slot == MatchRules.LocalParticipantSlot)
                return participants[slot].Alive && localLifePhase != LocalLifePhase.DefeatedWaitingRespawn;
            return slot > 0 && slot < participants.Length && participants[slot].Alive;
        }

        public string ParticipantLifeId(int slot)
        {
            return slot >= 0 && slot < participants.Length ? participants[slot].LifeId : null;
        }

        /// <summary>
        /// Registers a new life for a participant slot (spawn/respawn/recording install). Stale
        /// commands on a non-running run are no-ops before any payload validation, so a malformed
        /// stale call can never throw inside the domain.
        /// </summary>
        public void RegisterParticipantLife(int slot, string lifeId)
        {
            if (phase != MatchPhase.Running) return;
            if (slot < 1 || slot >= participants.Length)
                throw new ArgumentOutOfRangeException(nameof(slot));
            if (string.IsNullOrWhiteSpace(lifeId))
                throw new ArgumentException("Participant life id is required.", nameof(lifeId));
            if (aliveLifeIds.Contains(lifeId))
                throw new ArgumentException("Participant life id is already alive.", nameof(lifeId));
            var participant = participants[slot];
            if (participant.Alive && participant.LifeId != null) aliveLifeIds.Remove(participant.LifeId);
            participants[slot] = new Participant { LifeId = lifeId, Alive = true, Kills = participant.Kills };
            aliveLifeIds.Add(lifeId);
        }

        /// <summary>Marks a participant's current life ended without a defeat commit (retire).</summary>
        public void MarkParticipantLifeEnded(int slot)
        {
            if (phase != MatchPhase.Running) return;
            if (slot < 1 || slot >= participants.Length)
                throw new ArgumentOutOfRangeException(nameof(slot));
            var participant = participants[slot];
            if (!participant.Alive) return;
            if (participant.LifeId != null) aliveLifeIds.Remove(participant.LifeId);
            participants[slot] = new Participant { LifeId = participant.LifeId, Kills = participant.Kills };
        }

        /// <summary>
        /// Pure pre-check for a rival-defeat transaction: both lives must be registered and alive,
        /// slots distinct, victim is an arena participant, and a protected/waiting local cannot kill.
        /// </summary>
        public bool CanCommitRivalDefeat(int killerSlot, int victimSlot)
        {
            if (phase != MatchPhase.Running || Rules.Mode != MatchMode.AsyncArena) return false;
            if (killerSlot < 0 || killerSlot >= participants.Length ||
                victimSlot < 1 || victimSlot >= participants.Length || killerSlot == victimSlot)
                return false;
            var killer = participants[killerSlot];
            var victim = participants[victimSlot];
            if (!killer.Alive || !victim.Alive) return false;
            if (killerSlot == MatchRules.LocalParticipantSlot &&
                localLifePhase != LocalLifePhase.Alive) return false;
            return killer.LifeId != null && aliveLifeIds.Contains(killer.LifeId) &&
                   victim.LifeId != null && aliveLifeIds.Contains(victim.LifeId);
        }

        /// <summary>
        /// The single atomic mutation of a rival-defeat transaction. Must be preceded by
        /// CanCommitRivalDefeat in the same step. The reward is always Rules.KillRewardHalfUnits;
        /// kills arithmetic runs before any state change so a checked overflow cannot leave
        /// partial state. When the killer is the local player the score mirror updates here too,
        /// so the queued event's score/progress fields are mutually consistent.
        /// </summary>
        public void CommitRivalDefeat(int killerSlot, int victimSlot, int killerScoreAfterHalfUnits)
        {
            if (killerScoreAfterHalfUnits < 0)
                throw new ArgumentOutOfRangeException(nameof(killerScoreAfterHalfUnits));
            if (!CanCommitRivalDefeat(killerSlot, victimSlot))
                throw new InvalidOperationException("Rival defeat commit rejected by the run contract.");
            var killer = participants[killerSlot];
            var killsAfter = checked(killer.Kills + 1);
            var victim = participants[victimSlot];
            var victimLifeId = victim.LifeId;
            aliveLifeIds.Remove(victimLifeId);
            participants[victimSlot] = new Participant { LifeId = victimLifeId, Kills = victim.Kills };
            killer.Kills = killsAfter;
            participants[killerSlot] = killer;
            if (killerSlot == MatchRules.LocalParticipantSlot)
                scoreHalfUnits = killerScoreAfterHalfUnits;
            QueueEvent(MatchDomainEventKind.RivalDefeatCommitted,
                killerSlot, killer.LifeId, victimSlot, victimLifeId,
                Rules.KillRewardHalfUnits, killerScoreAfterHalfUnits, scoreHalfUnits, killsAfter);
            // A local kill can cross the completion target in the same step; the defeat event is
            // already queued, so the outcome event keeps causal order.
            if (killerSlot == MatchRules.LocalParticipantSlot)
                TryCommitProgressOutcome();
        }

        /// <summary>
        /// Commits a local defeat once for the current local life: retires the life, enters
        /// DefeatedWaitingRespawn and schedules the respawn on the owned clock. Never ends the run.
        /// The event carries the bot killer's score so the payload stays consistent.
        /// </summary>
        public bool TryCommitLocalDefeat(int killerSlot, int killerScoreAfterHalfUnits)
        {
            if (phase != MatchPhase.Running || Rules.Mode != MatchMode.AsyncArena) return false;
            if (localLifePhase != LocalLifePhase.Alive) return false;
            if (killerSlot < 1 || killerSlot >= participants.Length) return false;
            if (killerScoreAfterHalfUnits < 0) return false;
            var killer = participants[killerSlot];
            if (!killer.Alive || killer.LifeId == null || !aliveLifeIds.Contains(killer.LifeId))
                return false;

            var killsAfter = checked(killer.Kills + 1);
            var defeatedLifeId = participants[MatchRules.LocalParticipantSlot].LifeId;
            aliveLifeIds.Remove(defeatedLifeId);
            participants[MatchRules.LocalParticipantSlot] =
                new Participant { LifeId = defeatedLifeId, Kills = LocalKills };
            killer.Kills = killsAfter;
            participants[killerSlot] = killer;
            localLifePhase = LocalLifePhase.DefeatedWaitingRespawn;
            respawnAtSeconds = elapsedSeconds + Rules.RespawnDelaySeconds;
            QueueEvent(MatchDomainEventKind.LocalDefeated,
                killerSlot, killer.LifeId, MatchRules.LocalParticipantSlot, defeatedLifeId,
                Rules.KillRewardHalfUnits, killerScoreAfterHalfUnits, scoreHalfUnits, killsAfter);
            return true;
        }

        /// <summary>Copies the ordered pending domain events into target and clears the queue.</summary>
        public void DrainEvents(List<MatchDomainEvent> target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            target.AddRange(pendingEvents);
            pendingEvents.Clear();
        }

        private void AdvanceLocalLife()
        {
            if (localLifePhase == LocalLifePhase.DefeatedWaitingRespawn &&
                elapsedSeconds >= respawnAtSeconds)
            {
                var lifeId = NextLocalLifeId();
                participants[MatchRules.LocalParticipantSlot] =
                    new Participant { LifeId = lifeId, Alive = true, Kills = LocalKills };
                aliveLifeIds.Add(lifeId);
                localLifePhase = LocalLifePhase.SpawnProtected;
                protectedUntilSeconds = respawnAtSeconds + Rules.ProtectionSeconds;
                respawnAtSeconds = float.NaN;
                QueueEvent(MatchDomainEventKind.LocalRespawned,
                    victimSlot: MatchRules.LocalParticipantSlot, victimLifeId: lifeId);
            }
            if (localLifePhase == LocalLifePhase.SpawnProtected &&
                elapsedSeconds >= protectedUntilSeconds)
            {
                localLifePhase = LocalLifePhase.Alive;
                protectedUntilSeconds = float.NaN;
                QueueEvent(MatchDomainEventKind.LocalProtectionEnded,
                    victimSlot: MatchRules.LocalParticipantSlot,
                    victimLifeId: LocalLifeId);
            }
        }

        private void TryCommitProgressOutcome()
        {
            if (phase != MatchPhase.Running) return;
            if (scoreHalfUnits < Rules.CompletionTargetHalfUnits) return;
            CommitOutcome(Rules.Mode == MatchMode.Solo
                ? MatchOutcome.SoloVictory
                : MatchOutcome.AsyncCompletedEarly);
        }

        private void CommitOutcome(MatchOutcome committed)
        {
            if (phase != MatchPhase.Running) return;
            phase = MatchPhase.Terminal;
            outcome = committed;
            QueueEvent(MatchDomainEventKind.MatchOutcomeCommitted, eventOutcome: committed);
        }

        private string NextLocalLifeId()
        {
            localLifeIndex = checked(localLifeIndex + 1);
            return "local-" + RunId.Value + "-" + localLifeIndex;
        }

        private void QueueEvent(
            MatchDomainEventKind kind,
            int killerSlot = -1,
            string killerLifeId = null,
            int victimSlot = -1,
            string victimLifeId = null,
            int rewardHalfUnits = 0,
            int killerScoreAfterHalfUnits = 0,
            int localMatchScoreAfterHalfUnits = 0,
            int killsAfter = 0,
            MatchOutcome eventOutcome = MatchOutcome.None)
        {
            pendingEvents.Add(new MatchDomainEvent(
                kind, RunId, ++eventSequence, elapsedSeconds,
                killerSlot, killerLifeId, victimSlot, victimLifeId,
                rewardHalfUnits, killerScoreAfterHalfUnits, localMatchScoreAfterHalfUnits,
                killsAfter, Progress01, eventOutcome));
        }
    }
}
