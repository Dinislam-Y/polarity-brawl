using System;
using System.Collections.Generic;
using PolarityBrawl.Core.Match;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Owns one explicit Campaign Solo run without touching scene, UI or presentation state.
    /// The existing MatchRun remains authoritative for time/outcome and the delivered adapter
    /// remains authoritative for terminal reward persistence.
    /// </summary>
    public sealed class CampaignRunCoordinator
    {
        private readonly MatchRun matchRun;
        private readonly CampaignMatchResultAdapter resultAdapter;
        private readonly List<MatchDomainEvent> eventScratch = new List<MatchDomainEvent>(4);
        private readonly List<MatchDomainEvent> pendingEvents = new List<MatchDomainEvent>(4);

        private bool terminalSnapshotCaptured;
        private MatchRunSnapshot terminalSnapshot;
        private CampaignClearRewardResult latestTerminalResult;

        private CampaignRunCoordinator(
            CampaignRunContext context,
            MatchRun run,
            CampaignMatchResultAdapter adapter)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            matchRun = run ?? throw new ArgumentNullException(nameof(run));
            resultAdapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        }

        public static CampaignRunCoordinator StartNew(string levelId, MatchRunId matchRunId)
        {
            var level = CampaignCatalog.FindRequired(levelId);
            var context = CampaignRunContext.CreateNew(levelId, matchRunId);
            var run = new MatchRun(MatchRules.ForSolo(level.fixedTargetHU), matchRunId);
            var coordinator = new CampaignRunCoordinator(
                context,
                run,
                new CampaignMatchResultAdapter(context));

            if (!run.TryStart())
                throw new InvalidOperationException("A new Campaign MatchRun did not start.");

            coordinator.CapturePendingEvents();
            return coordinator;
        }

        public CampaignRunContext Context { get; }
        public MatchRunSnapshot Snapshot => matchRun.Snapshot;
        public int PendingEventCount => pendingEvents.Count;
        public bool HasTerminalSnapshot => terminalSnapshotCaptured;
        public bool HasTerminalResult => latestTerminalResult != null;
        public CampaignClearRewardResult LatestTerminalResult => latestTerminalResult;

        public void ReportScore(int scoreHalfUnits)
        {
            matchRun.ReportScore(scoreHalfUnits);
            CapturePendingEvents();
        }

        public void Tick(float deltaSeconds)
        {
            matchRun.Tick(deltaSeconds);
            CapturePendingEvents();
        }

        public void Pause()
        {
            matchRun.Pause();
        }

        public void Resume()
        {
            matchRun.Resume();
        }

        public void Abandon()
        {
            matchRun.Abandon();
            CapturePendingEvents();
        }

        public void DrainEvents(List<MatchDomainEvent> target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            target.AddRange(pendingEvents);
            pendingEvents.Clear();
        }

        public CampaignClearRewardResult RetryTerminalReward()
        {
            if (!terminalSnapshotCaptured)
                throw new InvalidOperationException(
                    "Campaign terminal reward cannot be retried before a terminal outcome.");

            latestTerminalResult = resultAdapter.ApplyTerminal(terminalSnapshot);
            return latestTerminalResult;
        }

        private void CapturePendingEvents()
        {
            if (matchRun.PendingEventCount == 0) return;

            eventScratch.Clear();
            matchRun.DrainEvents(eventScratch);
            for (var index = 0; index < eventScratch.Count; index++)
            {
                var domainEvent = eventScratch[index];
                if (domainEvent.RunId != matchRun.RunId) continue;

                pendingEvents.Add(domainEvent);
                if (domainEvent.Kind != MatchDomainEventKind.MatchOutcomeCommitted ||
                    terminalSnapshotCaptured)
                    continue;

                terminalSnapshot = matchRun.Snapshot;
                terminalSnapshotCaptured = true;
                latestTerminalResult = resultAdapter.ApplyTerminal(terminalSnapshot);
            }
        }
    }
}
