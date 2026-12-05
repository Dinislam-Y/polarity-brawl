using NUnit.Framework;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class WorkshopTrafficStartupPolicyEditModeTests
    {
        [TestCase(false,false,false,0d,WorkshopTrafficStartupState.WaitingForPlayMode)]
        [TestCase(true,false,false,1d,WorkshopTrafficStartupState.WaitingForSession)]
        [TestCase(true,true,false,2d,WorkshopTrafficStartupState.WaitingForGameplay)]
        [TestCase(true,true,true,2d,WorkshopTrafficStartupState.Ready)]
        [TestCase(true,true,false,30d,WorkshopTrafficStartupState.TimedOut)]
        public void Evaluate_ReturnsReachableStartupState(bool isPlaying,bool hasSession,
            bool simulationActive,double elapsed,WorkshopTrafficStartupState expected)
        {
            Assert.AreEqual(expected,WorkshopTrafficStartupPolicy.Evaluate(
                isPlaying,hasSession,simulationActive,elapsed,30d));
        }

        [Test]
        public void Evaluate_TimeoutWinsForMissingPlayModeAndSession()
        {
            Assert.AreEqual(WorkshopTrafficStartupState.TimedOut,
                WorkshopTrafficStartupPolicy.Evaluate(false,false,false,31d,30d));
        }

        [Test]
        public void PersistedClock_RoundTripsAcrossDomainReload()
        {
            const double started=611.23456789d;
            string persisted=WorkshopTrafficStartupPolicy.PersistStartTime(started);
            Assert.AreEqual(started,WorkshopTrafficStartupPolicy.RestoreStartTime(persisted,700d),1e-9d);
        }

        [TestCase("")]
        [TestCase("not-a-number")]
        [TestCase("900")]
        public void PersistedClock_InvalidOrFutureValueFallsBackToCurrentEditorTime(string persisted)
        {
            Assert.AreEqual(700d,WorkshopTrafficStartupPolicy.RestoreStartTime(persisted,700d));
        }
    }
}
