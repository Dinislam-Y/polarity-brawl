using NUnit.Framework;
using PolarityBrawl.Core.GhostBattle;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class GhostBattleRulesEditModeTests
    {
        [Test]
        public void Contact_LargerApertureWinsAndEqualSizesClash()
        {
            Assert.That(GhostBattleRules.ResolveContact(1.1f, 1.6f, 1.4f, 0.05f),
                Is.EqualTo(GhostContactOutcome.PlayerDefeatsGhost));
            Assert.That(GhostBattleRules.ResolveContact(1.1f, 1.4f, 1.6f, 0.05f),
                Is.EqualTo(GhostContactOutcome.GhostDefeatsPlayer));
            Assert.That(GhostBattleRules.ResolveContact(1.1f, 1.42f, 1.4f, 0.05f),
                Is.EqualTo(GhostContactOutcome.EvenClash));
            Assert.That(GhostBattleRules.ResolveContact(2f, 1.6f, 1.4f, 0.05f),
                Is.EqualTo(GhostContactOutcome.None));
        }

        [Test]
        public void MatchOutcome_RequiresSurvivalAndAtLeastTopScore()
        {
            Assert.That(GhostBattleRules.DetermineMatchOutcome(true, 42, new[] { 10, 42, 30 }),
                Is.EqualTo(GhostMatchOutcome.Victory));
            Assert.That(GhostBattleRules.DetermineMatchOutcome(true, 41, new[] { 10, 42, 30 }),
                Is.EqualTo(GhostMatchOutcome.Defeat));
            Assert.That(GhostBattleRules.DetermineMatchOutcome(false, 100, new[] { 10 }),
                Is.EqualTo(GhostMatchOutcome.Defeat));
        }
    }
}
