using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime.Workshop
{
    /// <summary>Normal game data for a variable author-built roster. Not an editor bootstrap.</summary>
    [DisallowMultipleComponent]
    public sealed class WorkshopMapContract : MonoBehaviour
    {
        public string mapId;
        public string displayName = "Новая карта";
        public int expectedBodyCount;
        public Transform contentRoot;
        public string sourceSceneGuid;
        public void Validate(IReadOnlyList<RuntimeCollectibleBody> bodies)
        {
            if (string.IsNullOrWhiteSpace(mapId) || contentRoot == null || bodies == null ||
                expectedBodyCount < 0 || expectedBodyCount != bodies.Count)
                throw new InvalidOperationException("Workshop map: invalid saved identity, content or roster.");
        }
    }
}
