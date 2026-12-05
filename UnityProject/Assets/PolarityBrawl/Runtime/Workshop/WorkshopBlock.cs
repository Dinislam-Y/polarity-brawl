using System;
using UnityEngine;
namespace PolarityBrawl.Runtime.Workshop
{
    // Reusable authored content. Turn rules refer to local road identities, not a source scene's network.
    [DisallowMultipleComponent]
    public sealed class WorkshopBlock : MonoBehaviour
    {
        public string blockId;
        public WorkshopTurnRule[] internalTurns = Array.Empty<WorkshopTurnRule>();
        public Vector3[] ports = Array.Empty<Vector3>();
        public string[] portRoadIds = Array.Empty<string>();
    }
}
