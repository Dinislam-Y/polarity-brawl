using System;
using System.Collections.Generic;
using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Authoring
{
    [CreateAssetMenu(menuName = "Polarity Brawl/Spawn Recipe")]
    public sealed class SpawnRecipeAsset : ScriptableObject
    {
        public string stableId;
        public List<SpawnRecipeEntry> entries = new List<SpawnRecipeEntry>();

        public IReadOnlyList<SpawnEntryDto> ToCore()
        {
            var result = new List<SpawnEntryDto>(entries.Count);
            foreach (var entry in entries)
            {
                if (entry == null || entry.collectible == null)
                    throw new InvalidOperationException($"Spawn recipe '{stableId}' contains a missing collectible reference.");
                result.Add(new SpawnEntryDto(new StableId(entry.collectible.stableId), entry.weight));
            }
            return result;
        }
    }
}
