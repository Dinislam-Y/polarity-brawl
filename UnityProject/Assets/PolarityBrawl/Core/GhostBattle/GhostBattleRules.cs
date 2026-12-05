using System;
using System.Collections.Generic;

namespace PolarityBrawl.Core.GhostBattle
{
    public enum GhostContactOutcome
    {
        None = 0,
        EvenClash = 1,
        PlayerDefeatsGhost = 2,
        GhostDefeatsPlayer = 3
    }

    public enum GhostMatchOutcome
    {
        Victory = 0,
        Defeat = 1
    }

    public static class GhostBattleRules
    {
        public static GhostContactOutcome ResolveContact(
            float centreDistance,
            float playerDiameter,
            float ghostDiameter,
            float requiredDiameterAdvantage)
        {
            RequireFiniteNonNegative(centreDistance, nameof(centreDistance));
            RequireFinitePositive(playerDiameter, nameof(playerDiameter));
            RequireFinitePositive(ghostDiameter, nameof(ghostDiameter));
            RequireFiniteNonNegative(requiredDiameterAdvantage, nameof(requiredDiameterAdvantage));

            if (centreDistance > (playerDiameter + ghostDiameter) * 0.5f)
                return GhostContactOutcome.None;
            if (playerDiameter > ghostDiameter + requiredDiameterAdvantage)
                return GhostContactOutcome.PlayerDefeatsGhost;
            if (ghostDiameter > playerDiameter + requiredDiameterAdvantage)
                return GhostContactOutcome.GhostDefeatsPlayer;
            return GhostContactOutcome.EvenClash;
        }

        public static GhostMatchOutcome DetermineMatchOutcome(
            bool playerSurvived,
            int playerScoreHalfUnits,
            IEnumerable<int> opponentScoreHalfUnits)
        {
            if (playerScoreHalfUnits < 0) throw new ArgumentOutOfRangeException(nameof(playerScoreHalfUnits));
            if (!playerSurvived) return GhostMatchOutcome.Defeat;

            var highestOpponentScore = 0;
            if (opponentScoreHalfUnits != null)
            {
                foreach (var score in opponentScoreHalfUnits)
                {
                    if (score < 0) throw new ArgumentOutOfRangeException(nameof(opponentScoreHalfUnits));
                    if (score > highestOpponentScore) highestOpponentScore = score;
                }
            }

            return playerScoreHalfUnits >= highestOpponentScore
                ? GhostMatchOutcome.Victory
                : GhostMatchOutcome.Defeat;
        }

        private static void RequireFinitePositive(float value, string name)
        {
            if (!float.IsFinite(value) || value <= 0f) throw new ArgumentOutOfRangeException(name);
        }

        private static void RequireFiniteNonNegative(float value, string name)
        {
            if (!float.IsFinite(value) || value < 0f) throw new ArgumentOutOfRangeException(name);
        }
    }
}
