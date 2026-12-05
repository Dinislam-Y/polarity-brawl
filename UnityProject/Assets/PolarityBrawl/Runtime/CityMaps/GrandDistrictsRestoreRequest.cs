using PolarityBrawl.Core;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>One generation transition in a synchronous, all-or-nothing server recovery commit.</summary>
    public readonly struct GrandDistrictsRestoreRequest
    {
        public RuntimeCollectibleBody Body { get; }
        public int ExpectedGeneration { get; }
        public int NextGeneration => ExpectedGeneration + 1;

        public GrandDistrictsRestoreRequest(RuntimeCollectibleBody body)
        {
            Body = body;
            ExpectedGeneration = body != null ? body.Generation : -1;
        }

        public bool IsCurrent => Body != null && ExpectedGeneration >= 0 && ExpectedGeneration < int.MaxValue &&
            Body.Generation == ExpectedGeneration && Body.State == CaptureLifecycleState.Pooled &&
            Body.ScoreCommitted && !Body.IsRevealInProgress;
    }
}
