using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>
    /// Observes public session facts/events for one target body. Subscribes once in
    /// <see cref="Attach"/> and must be detached in teardown. Counts every
    /// score event, every state transition and the pool transition against the
    /// exactly-once contract.
    /// </summary>
    public sealed class AbsorptionLifecycleObserver
    {
        public sealed class Event
        {
            public float Time;
            public string Kind;
            public string Detail;
            public int ScoreHalfUnits;
            public int Generation;

            public string ToCsvRow()
            {
                var c = CultureInfo.InvariantCulture;
                return string.Format(c, "{0:R},{1},{2},{3},{4}",
                    Time, Kind, Detail ?? string.Empty, ScoreHalfUnits, Generation);
            }
        }

        private readonly List<Event> events = new List<Event>(64);
        private readonly List<CaptureLifecycleState> transitions = new List<CaptureLifecycleState>(8);
        private PolarityArenaSession session;
        private RuntimeCollectibleBody target;
        private CaptureLifecycleState lastState;
        private bool subscribed;

        public IReadOnlyList<Event> Events => events;
        public IReadOnlyList<CaptureLifecycleState> Transitions => transitions;
        public int ScoreEventsForTarget { get; private set; }
        public int PoolTransitions { get; private set; }
        public int CommitTransitions { get; private set; }
        public bool SawRimContact { get; private set; }
        public bool SawFalling { get; private set; }
        public bool SawCommit { get; private set; }
        public bool SawPooled { get; private set; }

        public void Attach(PolarityArenaSession session, RuntimeCollectibleBody target)
        {
            if (subscribed) Detach();
            this.session = session;
            this.target = target;
            lastState = target.State;
            transitions.Clear();
            transitions.Add(lastState);
            events.Clear();
            ScoreEventsForTarget = 0;
            PoolTransitions = 0;
            CommitTransitions = 0;
            SawRimContact = SawFalling = SawCommit = SawPooled = false;
            session.ScoreCommitted += OnScoreCommitted;
            subscribed = true;
        }

        public void Detach()
        {
            if (subscribed && session != null) session.ScoreCommitted -= OnScoreCommitted;
            subscribed = false;
        }

        private void OnScoreCommitted(RuntimeCollectibleBody body, int valueHalfUnits)
        {
            if (body != target) return;
            ScoreEventsForTarget++;
            events.Add(new Event
            {
                Time = UnityEngine.Time.fixedTime,
                Kind = "ScoreCommitted",
                Detail = $"valueHalfUnits={valueHalfUnits}",
                ScoreHalfUnits = session.ScoreHalfUnits,
                Generation = body.Generation
            });
        }

        /// <summary>Call once per fixed step to catch state transitions between events.</summary>
        public void Poll()
        {
            if (!subscribed || target == null) return;
            if (target.State == lastState) return;
            var from = lastState;
            lastState = target.State;
            transitions.Add(lastState);
            if (lastState == CaptureLifecycleState.RimContact) SawRimContact = true;
            if (lastState == CaptureLifecycleState.Falling) SawFalling = true;
            if (lastState == CaptureLifecycleState.CaptureCommitted)
            {
                SawCommit = true;
                CommitTransitions++;
            }
            if (lastState == CaptureLifecycleState.Pooled)
            {
                SawPooled = true;
                PoolTransitions++;
            }
            events.Add(new Event
            {
                Time = UnityEngine.Time.fixedTime,
                Kind = "Transition",
                Detail = $"{from}->{lastState}",
                ScoreHalfUnits = session != null ? session.ScoreHalfUnits : 0,
                Generation = target.Generation
            });
        }

        /// <summary>
        /// Exactly-once verdict for a completed capture: one score event, one commit
        /// transition, one pool transition, and the ledger count moved by exactly one.
        /// </summary>
        public bool ExactlyOnce(PolarityArenaSession session, int commitsAtStart)
        {
            return ScoreEventsForTarget == 1 &&
                   CommitTransitions == 1 &&
                   PoolTransitions == 1 &&
                   session.SuccessfulScoreCommitCount - commitsAtStart == 1;
        }

        public List<string> EventsCsvLines()
        {
            var rows = new List<string>(events.Count + 1) { "time,kind,detail,scoreHalfUnits,generation" };
            foreach (var e in events) rows.Add(e.ToCsvRow());
            return rows;
        }
    }
}
