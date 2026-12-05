using PolarityBrawl.Core;
using PolarityBrawl.Core.Match;

namespace PolarityBrawl.Runtime.GhostBattle
{
    /// <summary>
    /// Resolves the deterministic completion target from the session growth profile: a run
    /// completes at the final threshold of its growth ladder. stableMapId is reserved for
    /// map-specific overrides; the current contract keys on the profile only.
    /// </summary>
    public sealed class GrowthProfileCompletionTarget : IMatchCompletionTargetProvider
    {
        public bool TryGetTarget(string stableMapId, GrowthProfileId profile, out int targetHalfUnits)
        {
            try
            {
                var thresholds = GrowthCurve.ThresholdHalfUnitsFor(profile);
                targetHalfUnits = thresholds != null && thresholds.Count > 0
                    ? thresholds[thresholds.Count - 1]
                    : 0;
            }
            catch (System.ArgumentOutOfRangeException)
            {
                targetHalfUnits = 0;
            }
            return targetHalfUnits > 0;
        }
    }
}
