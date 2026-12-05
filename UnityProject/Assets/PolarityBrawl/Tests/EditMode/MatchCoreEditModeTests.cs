using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Core.Match;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class MatchCoreEditModeTests
    {
        private const int Target = 100;

        private static MatchRun NewArenaRun(long id = 1)
        {
            return new MatchRun(MatchRules.ForAsyncArena(Target), new MatchRunId(id));
        }

        private static MatchRun StartedArenaRun(int opponents = 3, long id = 1)
        {
            var run = NewArenaRun(id);
            Assert.That(run.TryStart(), Is.True);
            for (var slot = 1; slot <= opponents; slot++)
                run.RegisterParticipantLife(slot, "bot-" + slot);
            return run;
        }

        private static List<MatchDomainEvent> Drain(MatchRun run)
        {
            var events = new List<MatchDomainEvent>();
            run.DrainEvents(events);
            return events;
        }

        [Test]
        public void RunId_RejectsZeroAndComparesByValue()
        {
            Assert.That(new MatchRunId(0).IsValid, Is.False);
            Assert.That(new MatchRunId(7).IsValid, Is.True);
            Assert.That(new MatchRunId(7), Is.EqualTo(new MatchRunId(7)));
            Assert.That(new MatchRunId(7), Is.Not.EqualTo(new MatchRunId(8)));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new MatchRun(MatchRules.ForSolo(Target), new MatchRunId(0)));
            Assert.Throws<ArgumentNullException>(() => new MatchRun(null, new MatchRunId(1)));
        }

        [Test]
        public void Rules_ValidateConfiguration()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new MatchRules(MatchMode.Solo, 0f, 1, 0f, 0f, 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new MatchRules(MatchMode.Solo, float.NaN, 1, 0f, 0f, 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new MatchRules(MatchMode.Solo, 60f, 0, 0f, 0f, 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new MatchRules(MatchMode.Solo, 60f, 1, -1f, 0f, 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new MatchRules(MatchMode.Solo, 60f, 1, 0f, 0f, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new MatchRules(MatchMode.Solo, 60f, 1, 0f, 0f, 1, 0));
        }

        [Test]
        public void SoloRun_UsesOwnerLockedDurationAndCompletionTarget()
        {
            var run = new MatchRun(MatchRules.ForSolo(Target), new MatchRunId(1));
            Assert.That(run.Rules.Mode, Is.EqualTo(MatchMode.Solo));
            Assert.That(run.Rules.DurationSeconds, Is.EqualTo(600f));
            Assert.That(run.Rules.CompletionTargetHalfUnits, Is.EqualTo(Target));
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Preparing));
            Assert.That(run.TryStart(), Is.True);
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Running));
            Assert.That(run.RemainingSeconds, Is.EqualTo(600f).Within(0.001f));
        }

        [Test]
        public void ArenaRun_UsesOwnerLockedNinetySecondsAndEarlyCompletion()
        {
            var run = new MatchRun(MatchRules.ForAsyncArena(Target), new MatchRunId(1));
            Assert.That(run.Rules.Mode, Is.EqualTo(MatchMode.AsyncArena));
            Assert.That(run.Rules.DurationSeconds, Is.EqualTo(90f));
            Assert.That(run.TryStart(), Is.True);
            run.ReportScore(Target - 1);
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Running));
            run.ReportScore(Target);
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Terminal));
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.AsyncCompletedEarly));
            Assert.That(run.IsCompletionEligible, Is.True);
        }

        [Test]
        public void SoloCompletion_CommitsVictoryExactlyOnce()
        {
            var run = new MatchRun(MatchRules.ForSolo(Target), new MatchRunId(2));
            run.TryStart();
            run.ReportScore(Target);
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Terminal));
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.SoloVictory));
            run.ReportScore(Target + 50);
            run.Tick(1f);
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.SoloVictory),
                "A latched terminal outcome must never change.");
            var outcomes = Drain(run).FindAll(e => e.Kind == MatchDomainEventKind.MatchOutcomeCommitted);
            Assert.That(outcomes.Count, Is.EqualTo(1));
            Assert.That(outcomes[0].Outcome, Is.EqualTo(MatchOutcome.SoloVictory));
        }

        [Test]
        public void SoloExpiry_CommitsFailureAtDuration()
        {
            var run = new MatchRun(MatchRules.ForSolo(Target), new MatchRunId(3));
            run.TryStart();
            run.Tick(599.9f);
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Running));
            run.Tick(0.2f);
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Terminal));
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.SoloFailure));
            Assert.That(run.ElapsedSeconds, Is.EqualTo(600f).Within(0.0001f));
            Assert.That(run.IsCompletionEligible, Is.False, "Solo expiry must never save an arena result.");
        }

        [Test]
        public void SameStep_CompletionBeatsExpiry()
        {
            var run = new MatchRun(MatchRules.ForSolo(Target), new MatchRunId(4));
            run.TryStart();
            run.Tick(599f);
            run.ReportScore(Target);      // progress commits inside the same step as expiry would
            run.Tick(1f);                  // elapsed crosses 600 — expiry must lose the tie
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Terminal));
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.SoloVictory));

            var arena = StartedArenaRun(id: 4);
            arena.Tick(89f);
            arena.ReportScore(Target);
            arena.Tick(2f);
            Assert.That(arena.Outcome, Is.EqualTo(MatchOutcome.AsyncCompletedEarly));
        }

        [Test]
        public void ArenaExpiry_CommitsAsyncExpiredAtDuration()
        {
            var run = StartedArenaRun(id: 5);
            run.Tick(90f);
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Terminal));
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.AsyncExpired));
            Assert.That(run.IsCompletionEligible, Is.True);
        }

        [Test]
        public void Pause_FreezesClockAndResume_Continues()
        {
            var run = StartedArenaRun(id: 6);
            run.Tick(10f);
            run.Pause();
            run.Tick(80f);                 // ignored while paused
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Paused));
            Assert.That(run.ElapsedSeconds, Is.EqualTo(10f).Within(0.0001f));
            run.Resume();
            run.Tick(80f);
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Terminal));
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.AsyncExpired));
        }

        [Test]
        public void Abandon_ClosesRunAndRejectsAllFurtherMutations()
        {
            var run = StartedArenaRun(id: 7);
            run.Tick(10f);
            run.Abandon();
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Abandoned));
            Assert.That(run.IsCompletionEligible, Is.False);
            run.ReportScore(Target * 10);
            run.Tick(200f);
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.None));
            Assert.That(run.TryCommitLocalDefeat(1, 10), Is.False);
            Assert.That(run.CanCommitRivalDefeat(0, 1), Is.False);
            Assert.Throws<InvalidOperationException>(() => run.CommitRivalDefeat(0, 1, 10));
            Assert.That(Drain(run).Exists(e => e.Kind == MatchDomainEventKind.MatchOutcomeCommitted),
                Is.False);
        }

        [Test]
        public void RivalDefeat_CommitsExactlyOncePerVictimLife()
        {
            var run = StartedArenaRun(id: 8);
            run.Tick(MatchRules.LocalProtectionSeconds + 0.1f);   // leave spawn protection
            Assert.That(run.CanCommitRivalDefeat(0, 1), Is.True);
            run.CommitRivalDefeat(0, 1, 20); // below the target — the run must stay live
            Assert.That(run.CanCommitRivalDefeat(0, 1), Is.False,
                "The dead life must reject a second commit.");
            Assert.That(run.CanCommitRivalDefeat(1, 2), Is.False,
                "The dead killer life must reject.");
            Assert.Throws<InvalidOperationException>(() => run.CommitRivalDefeat(0, 1, 20));
            var defeats = Drain(run).FindAll(e => e.Kind == MatchDomainEventKind.RivalDefeatCommitted);
            Assert.That(defeats.Count, Is.EqualTo(1));
            Assert.That(defeats[0].KillerSlot, Is.EqualTo(0));
            Assert.That(defeats[0].VictimSlot, Is.EqualTo(1));
            Assert.That(defeats[0].KillerLifeId, Is.EqualTo(run.LocalLifeId));
            Assert.That(defeats[0].RewardHalfUnits, Is.EqualTo(10));
            Assert.That(run.LocalKills, Is.EqualTo(1));
        }

        [Test]
        public void RivalDefeat_StaleLifeIdIsRejectedAfterRespawn()
        {
            var run = StartedArenaRun(id: 9);
            run.Tick(MatchRules.LocalProtectionSeconds + 0.1f);
            var firstLife = run.ParticipantLifeId(1);
            run.CommitRivalDefeat(0, 1, 20); // below the target — the run must stay live
            run.RegisterParticipantLife(1, "bot-1-r");
            Assert.That(run.ParticipantLifeId(1), Is.Not.EqualTo(firstLife));
            Assert.That(run.CanCommitRivalDefeat(0, 1), Is.True, "The new life is a fresh victim.");
            Assert.Throws<InvalidOperationException>(() =>
                run.CommitRivalDefeat(2, 0, 0), "The local slot is never a rival victim.");
        }

        [Test]
        public void LocalDefeat_RespawnsWithProtectionAndNeverEndsRun()
        {
            var run = StartedArenaRun(id: 10);
            run.Tick(MatchRules.LocalProtectionSeconds + 0.1f);
            Assert.That(run.LocalLifePhase, Is.EqualTo(LocalLifePhase.Alive));
            var firstLifeId = run.LocalLifeId;

            Assert.That(run.TryCommitLocalDefeat(1, 10), Is.True);
            Assert.That(run.LocalLifePhase, Is.EqualTo(LocalLifePhase.DefeatedWaitingRespawn));
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Running), "Local defeat must not end the run.");
            Assert.That(run.IsLocalContactEligible, Is.False);
            Assert.That(run.RespawnRemainingSeconds, Is.EqualTo(3f).Within(0.0001f));
            Assert.That(run.TryCommitLocalDefeat(2, 10), Is.False, "A waiting life cannot be defeated again.");

            run.Tick(1f);
            Assert.That(run.LocalLifePhase, Is.EqualTo(LocalLifePhase.DefeatedWaitingRespawn));
            run.Tick(2.01f);
            Assert.That(run.LocalLifePhase, Is.EqualTo(LocalLifePhase.SpawnProtected));
            Assert.That(run.LocalLifeId, Is.Not.EqualTo(firstLifeId));
            Assert.That(run.IsLocalContactEligible, Is.False, "Protected life is not contact-eligible.");

            run.Tick(MatchRules.LocalProtectionSeconds + 0.01f);
            Assert.That(run.LocalLifePhase, Is.EqualTo(LocalLifePhase.Alive));
            Assert.That(run.IsLocalContactEligible, Is.True);

            var events = Drain(run);
            Assert.That(events.Exists(e => e.Kind == MatchDomainEventKind.LocalDefeated), Is.True);
            Assert.That(events.Exists(e => e.Kind == MatchDomainEventKind.LocalRespawned), Is.True);
            Assert.That(events.Exists(e => e.Kind == MatchDomainEventKind.LocalProtectionEnded), Is.True);
            Assert.That(events.Exists(e => e.Kind == MatchDomainEventKind.MatchOutcomeCommitted), Is.False);
        }

        [Test]
        public void LocalDefeat_DuringMatchStartProtection_IsRejected()
        {
            var run = StartedArenaRun(id: 11);
            Assert.That(run.LocalLifePhase, Is.EqualTo(LocalLifePhase.SpawnProtected),
                "Arena runs start spawn-protected.");
            Assert.That(run.TryCommitLocalDefeat(1, 10), Is.False);
            Assert.That(run.CanCommitRivalDefeat(0, 1), Is.False,
                "A protected local cannot be a killer either.");
        }

        [Test]
        public void BotKillsBot_CommitsThroughDomain()
        {
            var run = StartedArenaRun(id: 12);
            run.Tick(MatchRules.LocalProtectionSeconds + 0.1f);
            Assert.That(run.CanCommitRivalDefeat(1, 2), Is.True);
            run.CommitRivalDefeat(1, 2, 20);
            Assert.That(run.IsParticipantAlive(2), Is.False);
            Assert.That(run.IsParticipantAlive(1), Is.True);
            Assert.That(run.LocalLifePhase, Is.EqualTo(LocalLifePhase.Alive));
        }

        [Test]
        public void TickAndReportScore_RejectInvalidInput()
        {
            var run = new MatchRun(MatchRules.ForSolo(Target), new MatchRunId(13));
            run.TryStart();
            Assert.Throws<ArgumentOutOfRangeException>(() => run.Tick(-1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => run.Tick(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => run.Tick(float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => run.ReportScore(-1));
            Assert.Throws<ArgumentNullException>(() => run.DrainEvents(null));

            var arena = NewArenaRun();
            arena.TryStart();
            Assert.Throws<ArgumentOutOfRangeException>(() => arena.RegisterParticipantLife(0, "x"));
            Assert.Throws<ArgumentOutOfRangeException>(() => arena.RegisterParticipantLife(99, "x"));
            Assert.Throws<ArgumentException>(() => arena.RegisterParticipantLife(1, "  "));
        }

        [Test]
        public void Events_CarryRunIdentityAndMonotonicSequence()
        {
            var run = StartedArenaRun(id: 14);
            run.Tick(MatchRules.LocalProtectionSeconds + 0.1f);
            run.CommitRivalDefeat(0, 1, 20); // below the target — the run must stay live
            var events = Drain(run);
            Assert.That(events.Count, Is.GreaterThanOrEqualTo(3)); // start, protection end, defeat
            for (var i = 0; i < events.Count; i++)
            {
                Assert.That(events[i].RunId, Is.EqualTo(run.RunId));
                Assert.That(events[i].Sequence, Is.EqualTo(i + 1));
            }
            Assert.That(Drain(run), Is.Empty, "Drained events must not repeat.");
        }

        [Test]
        public void Snapshot_IsDeterministicAndReflectsState()
        {
            var run = StartedArenaRun(id: 15);
            run.Tick(1.5f);
            var snapshot = run.Snapshot;
            Assert.That(snapshot.RunId, Is.EqualTo(new MatchRunId(15)));
            Assert.That(snapshot.Mode, Is.EqualTo(MatchMode.AsyncArena));
            Assert.That(snapshot.Phase, Is.EqualTo(MatchPhase.Running));
            Assert.That(snapshot.ElapsedSeconds, Is.EqualTo(1.5f).Within(0.0001f));
            Assert.That(snapshot.RemainingSeconds, Is.EqualTo(88.5f).Within(0.01f));
            Assert.That(snapshot.LocalLifePhase, Is.EqualTo(LocalLifePhase.SpawnProtected));
            Assert.That(snapshot.ProtectionRemainingSeconds, Is.GreaterThan(0f));
        }

        [Test]
        public void CompletionTargetProvider_ResolvesLastGrowthThreshold()
        {
            var provider = new PolarityBrawl.Runtime.GhostBattle.GrowthProfileCompletionTarget();
            foreach (GrowthProfileId profile in Enum.GetValues(typeof(GrowthProfileId)))
            {
                var expected = GrowthCurve.ThresholdHalfUnitsFor(profile);
                Assert.That(provider.TryGetTarget("any-map", profile, out var target), Is.True);
                Assert.That(target, Is.EqualTo(expected[expected.Count - 1]));
            }
        }

        [Test]
        public void CoreMatchAssembly_HasNoUnityEngineDependency()
        {
            var matchDirectory = Path.Combine(Application.dataPath, "PolarityBrawl/Core/Match");
            foreach (var file in Directory.GetFiles(matchDirectory, "*.cs"))
            {
                var source = File.ReadAllText(file);
                Assert.That(source, Does.Not.Contain("UnityEngine"),
                    Path.GetFileName(file) + " must stay engine-free for pure EditMode coverage.");
                Assert.That(source, Does.Not.Contain("UnityEditor"),
                    Path.GetFileName(file) + " must not reference the editor.");
            }
        }

        [Test]
        public void SoloRun_TimerReachesZeroAtExactlyDuration()
        {
            var run = new MatchRun(MatchRules.ForSolo(Target), new MatchRunId(16));
            run.TryStart();
            run.Tick(300f);
            Assert.That(run.RemainingSeconds, Is.EqualTo(300f).Within(0.001f));
            run.Tick(300f);
            Assert.That(run.RemainingSeconds, Is.EqualTo(0f));
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Terminal));
        }

        [Test]
        public void AbandonedRun_LeavesNoCompletionEligibleSave()
        {
            var run = StartedArenaRun(id: 17);
            run.ReportScore(Target);
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.AsyncCompletedEarly));
            run.Abandon(); // no-op on terminal
            Assert.That(run.IsCompletionEligible, Is.True,
                "A legitimately completed run stays save-eligible.");

            var midRun = StartedArenaRun(id: 18);
            midRun.Tick(10f);
            midRun.Abandon();
            Assert.That(midRun.IsCompletionEligible, Is.False,
                "An abandoned mid-run must never upload a result.");
        }

        // ---------- Revision 2 contract tests ----------

        [Test]
        public void Rules_RejectUndefinedMatchMode()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new MatchRules((MatchMode)999, 60f, 1, 0f, 0f, 1, 1));
        }

        [Test]
        public void AsyncArenaFactory_HasNoDurationParameterAndYieldsNinety()
        {
            // The factory accepts only the target; 90 s is a compile-time constant, so no
            // serialized scene drift can change the owner-locked envelope.
            var rules = MatchRules.ForAsyncArena(Target);
            Assert.That(rules.DurationSeconds, Is.EqualTo(90f));
            Assert.That(rules.DurationSeconds, Is.EqualTo(MatchRules.AsyncArenaDurationSeconds));
        }

        [Test]
        public void RegisterParticipantLife_RejectsDuplicateLifeId()
        {
            var run = StartedArenaRun(id: 19);
            Assert.Throws<ArgumentException>(() => run.RegisterParticipantLife(2, "bot-1"),
                "The same life id on two slots would corrupt the alive registry.");
        }

        [Test]
        public void StalePhaseCommands_AreNoOpsBeforePayloadValidation()
        {
            var run = StartedArenaRun(id: 20);
            run.Tick(90f); // terminal
            // Malformed payloads on a terminal run must no-op, not throw.
            Assert.DoesNotThrow(() => run.RegisterParticipantLife(-5, null));
            Assert.DoesNotThrow(() => run.MarkParticipantLifeEnded(99));

            var abandoned = StartedArenaRun(id: 21);
            abandoned.Abandon();
            Assert.DoesNotThrow(() => abandoned.RegisterParticipantLife(-5, "  "));
            Assert.DoesNotThrow(() => abandoned.MarkParticipantLifeEnded(99));
        }

        [Test]
        public void ReportScore_IsMonotonic()
        {
            var run = new MatchRun(MatchRules.ForSolo(Target), new MatchRunId(22));
            run.TryStart();
            run.ReportScore(50);
            run.ReportScore(40);
            Assert.That(run.ScoreHalfUnits, Is.EqualTo(50), "A decrease must be ignored.");
            run.ReportScore(60);
            Assert.That(run.ScoreHalfUnits, Is.EqualTo(60));
        }

        [Test]
        public void IsParticipantAlive_LocalIsFalseBeforeStart()
        {
            var run = NewArenaRun(23);
            Assert.That(run.IsParticipantAlive(0), Is.False,
                "No life exists before TryStart.");
            run.TryStart();
            Assert.That(run.IsParticipantAlive(0), Is.True);
        }

        [Test]
        public void RivalDefeat_EventPayloadIsConsistent()
        {
            var run = StartedArenaRun(id: 24);
            run.Tick(MatchRules.LocalProtectionSeconds + 0.1f);
            run.ReportScore(50);
            run.CommitRivalDefeat(0, 1, 70); // local killer: session score 70 after the reward
            var evt = Drain(run).Find(e => e.Kind == MatchDomainEventKind.RivalDefeatCommitted);
            Assert.That(evt.RewardHalfUnits, Is.EqualTo(MatchRules.RivalDefeatRewardHalfUnits));
            Assert.That(evt.KillerScoreAfterHalfUnits, Is.EqualTo(70));
            Assert.That(evt.LocalMatchScoreAfterHalfUnits, Is.EqualTo(70),
                "Local kill must update the match-score mirror in the same event.");
            Assert.That(evt.Progress01After, Is.EqualTo(0.7f).Within(0.001f));
            Assert.That(evt.KillsAfter, Is.EqualTo(1));
            Assert.That(run.Phase, Is.EqualTo(MatchPhase.Running),
                "70 < target: the run must stay live.");

            var botRun = StartedArenaRun(id: 25);
            botRun.Tick(MatchRules.LocalProtectionSeconds + 0.1f);
            botRun.ReportScore(50);
            botRun.CommitRivalDefeat(1, 2, 20); // bot killer: its own score 20
            var botEvt = Drain(botRun).Find(e => e.Kind == MatchDomainEventKind.RivalDefeatCommitted);
            Assert.That(botEvt.KillerScoreAfterHalfUnits, Is.EqualTo(20));
            Assert.That(botEvt.LocalMatchScoreAfterHalfUnits, Is.EqualTo(50),
                "A bot-vs-bot event keeps the local match score separate from the killer score.");
            Assert.That(botEvt.Progress01After, Is.EqualTo(0.5f).Within(0.001f));
        }

        [Test]
        public void LocalDefeated_EventCarriesKillerScore()
        {
            var run = StartedArenaRun(id: 26);
            run.Tick(MatchRules.LocalProtectionSeconds + 0.1f);
            Assert.That(run.TryCommitLocalDefeat(1, 130), Is.True);
            var evt = Drain(run).Find(e => e.Kind == MatchDomainEventKind.LocalDefeated);
            Assert.That(evt.KillerScoreAfterHalfUnits, Is.EqualTo(130));
            Assert.That(evt.RewardHalfUnits, Is.EqualTo(MatchRules.RivalDefeatRewardHalfUnits));
            Assert.That(evt.KillsAfter, Is.EqualTo(1));
        }

        [Test]
        public void StaleScoreReport_OnTerminalRun_CannotReopenOutcome()
        {
            var run = StartedArenaRun(id: 27);
            run.Tick(90f); // expiry first
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.AsyncExpired));
            run.ReportScore(Target * 2); // stale/late completion cannot reopen
            Assert.That(run.Outcome, Is.EqualTo(MatchOutcome.AsyncExpired));
            Assert.That(Drain(run).FindAll(e => e.Kind == MatchDomainEventKind.MatchOutcomeCommitted).Count,
                Is.EqualTo(1));
        }

        [Test]
        public void CaptureSource_ResumesHonorsRunAndLifeIdentity()
        {
            var localA = new PolarityBrawl.Runtime.ArenaCaptureSource("local-9-1", 0, "local-9-1", 9,
                UnityEngine.Vector3.zero, 2f, false, true);
            var localNewLife = new PolarityBrawl.Runtime.ArenaCaptureSource("local-9-2", 0, "local-9-2", 9,
                UnityEngine.Vector3.zero, 2f, false, true);
            var foreignRun = new PolarityBrawl.Runtime.ArenaCaptureSource("local-8-1", 0, "local-8-1", 8,
                UnityEngine.Vector3.zero, 2f, false, true);
            var opponent = new PolarityBrawl.Runtime.ArenaCaptureSource("bot-3-7", 3, "bot-3-7", 9,
                UnityEngine.Vector3.zero, 2f, false, true);

            Assert.That(localA.IsLocal, Is.True);
            Assert.That(PolarityBrawl.Runtime.ArenaCaptureSource.Resumes(localNewLife, localA), Is.True,
                "The same run's new local life resumes the in-flight capture.");
            Assert.That(PolarityBrawl.Runtime.ArenaCaptureSource.Resumes(foreignRun, localA), Is.False,
                "A different run can never resume the old life capture.");
            Assert.That(PolarityBrawl.Runtime.ArenaCaptureSource.Resumes(localNewLife, opponent), Is.False);
            Assert.That(PolarityBrawl.Runtime.ArenaCaptureSource.Resumes(opponent, localA), Is.False);
            var sameOpponent = new PolarityBrawl.Runtime.ArenaCaptureSource("bot-3-7", 3, "bot-3-7", 9,
                UnityEngine.Vector3.one, 2f, false, true);
            var otherOpponent = new PolarityBrawl.Runtime.ArenaCaptureSource("bot-4-8", 4, "bot-4-8", 9,
                UnityEngine.Vector3.zero, 2f, false, true);
            Assert.That(PolarityBrawl.Runtime.ArenaCaptureSource.Resumes(sameOpponent, opponent), Is.True);
            Assert.That(PolarityBrawl.Runtime.ArenaCaptureSource.Resumes(otherOpponent, opponent), Is.False);
        }

        [Test]
        public void ValidationSeams_AreInternalNotPublic()
        {
            var type = typeof(PolarityBrawl.Runtime.GhostBattle.GhostBattleFlowController);
            foreach (var name in new[] { "SetMatchClockFrozenForValidation", "DebugCommitLocalDefeatForValidation" })
            {
                var method = type.GetMethod(name,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                Assert.That(method, Is.Null, name + " must not be part of the public surface.");
                var nonPublic = type.GetMethod(name,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.That(nonPublic, Is.Not.Null.And.Property("IsAssembly").True,
                    name + " must exist as an internal validation seam.");
            }
        }
    }
}
