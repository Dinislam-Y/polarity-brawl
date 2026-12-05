using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Authoring
{
    [CreateAssetMenu(menuName = "Polarity Brawl/World Chunk Definition")]
    public sealed class WorldChunkDefinitionAsset : ScriptableObject
    {
        public string stableId;
        public Vector2Int gridCoordinate;
        public Vector3 authoredBounds = new Vector3(30f, 12f, 30f);
        public GameObject savedChunkPrefab;

        public ChunkDto ToCore()
        {
            return new ChunkDto(
                new StableId(stableId),
                new GridCoordinate(gridCoordinate.x, gridCoordinate.y),
                authoredBounds.x,
                authoredBounds.z);
        }
    }
}
