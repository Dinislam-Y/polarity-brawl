using UnityEngine;
namespace PolarityBrawl.Runtime.GhostBattle
{
    [CreateAssetMenu(menuName="Polarity Brawl/Arena Bot Tuning")]
    public sealed class ArenaBotTuning : ScriptableObject
    {
        [Min(0)] public float PerceptionEdgeDistance=4f;
        [Min(0)] public float LoseEdgeDistance=8f;
        [Min(.1f)] public float ChaseSeconds=2.25f;
        [Min(0)] public float ChaseCooldownSeconds=8f;
        [Range(.05f,.3f)] public float ReactionSeconds=.2f;
        [Min(.1f)] public float StuckSeconds=2f;
    }
}
