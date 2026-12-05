using System;
using UnityEngine;

namespace PolarityBrawl.Authoring
{
    [Serializable]
    public sealed class SpawnRecipeEntry
    {
        public CollectibleDefinitionAsset collectible;
        [Min(1)] public int weight = 1;
    }

}
