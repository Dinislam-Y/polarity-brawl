using System;
using UnityEngine;
namespace PolarityBrawl.Runtime.Workshop
{
    [Serializable] public sealed class WorkshopRoadConnection { public int from,to; }
    [DisallowMultipleComponent]
    public sealed class WorkshopRoadSegment:MonoBehaviour
    {
        public string roadId;
        public Vector3[] points=Array.Empty<Vector3>();
        public float width=6;
        public bool twoWay=true;
        public bool majorRoad;
        public bool joinIntersections=true;
        public bool modular;
        public int revision;
        // Empty means a painted polyline; explicit pairs allow T/cross-shaped prefab modules.
        public WorkshopRoadConnection[] connections=Array.Empty<WorkshopRoadConnection>();
        public string displayName="Улица";
    }
}
