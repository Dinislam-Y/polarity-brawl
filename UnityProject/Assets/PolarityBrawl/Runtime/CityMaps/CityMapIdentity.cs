using System;
using UnityEngine;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>Saved map identity. The scene path remains the routing authority.</summary>
    [DisallowMultipleComponent]
    public sealed class CityMapIdentity : MonoBehaviour
    {
        [SerializeField] private string mapId;

        public string MapId => mapId;
        public CityMapSceneCatalog.MapDefinition Definition => CityMapSceneCatalog.FindById(mapId);

        public void Configure(string id)
        {
            if (CityMapSceneCatalog.FindById(id) == null)
                throw new ArgumentException("Unknown city map identity: " + id, nameof(id));
            mapId = id;
        }

        public void ValidateOrThrow()
        {
            var definition = Definition;
            if (definition == null || !string.Equals(definition.ScenePath, gameObject.scene.path,
                    StringComparison.Ordinal))
                throw new InvalidOperationException("City map identity does not match its saved scene.");
        }
    }
}
