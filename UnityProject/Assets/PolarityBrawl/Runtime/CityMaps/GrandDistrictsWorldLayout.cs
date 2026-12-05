using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>Saved full-map identity and authoring receipt; never constructs the world at runtime.</summary>
    [DisallowMultipleComponent]
    public sealed class GrandDistrictsWorldLayout : MonoBehaviour
    {
        public const float DistrictSize = 320f;
        public const int ParticipantCapacity = 50;

        [Serializable]
        public sealed class Instance
        {
            public string sourceGuid;
            public string district;
            public string colorVariant;
            public RuntimeCollectibleBody body;
        }

        [SerializeField] private string sourceManifestSha256;
        [SerializeField] private Vector3[] spawnAnchors = Array.Empty<Vector3>();
        [SerializeField] private Instance[] instances = Array.Empty<Instance>();
        [SerializeField] private Vector3[] portalAnchors = Array.Empty<Vector3>();

        public IReadOnlyList<Vector3> SpawnAnchors => spawnAnchors;
        public IReadOnlyList<Instance> Instances => instances;
        public IReadOnlyList<Vector3> PortalAnchors => portalAnchors;
        public string SourceManifestSha256 => sourceManifestSha256;
        public Bounds WorldBounds => new Bounds(Vector3.zero, new Vector3(640, 120, 640));

        public void Configure(string manifestDigest, Vector3[] spawns, Instance[] savedInstances, Vector3[] portals)
        {
            if (Application.isPlaying) throw new InvalidOperationException("World layout must be saved before play.");
            sourceManifestSha256 = manifestDigest;
            spawnAnchors = spawns ?? throw new ArgumentNullException(nameof(spawns));
            instances = savedInstances ?? throw new ArgumentNullException(nameof(savedInstances));
            portalAnchors = portals ?? throw new ArgumentNullException(nameof(portals));
            ValidateOrThrow();
        }

        public void ValidateOrThrow()
        {
            if (sourceManifestSha256 == null || sourceManifestSha256.Length != 64 || spawnAnchors.Length != ParticipantCapacity || portalAnchors.Length != 4)
                throw new InvalidOperationException("Full map requires a bound manifest, fifty starts and four portal anchors.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in instances)
                if (entry == null || entry.body == null || entry.body.gameObject.scene != gameObject.scene ||
                    !ids.Add(entry.body.StableInstanceId) || string.IsNullOrEmpty(entry.sourceGuid))
                    throw new InvalidOperationException("Missing, foreign or duplicated full-map instance.");
            for (var i = 0; i < spawnAnchors.Length; i++)
            {
                var p = spawnAnchors[i];
                if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z) ||
                    Mathf.Abs(p.x) > DistrictSize - 4 || Mathf.Abs(p.z) > DistrictSize - 4)
                    throw new InvalidOperationException("Invalid full-map spawn anchor.");
                for (var j = 0; j < i; j++)
                    if ((p - spawnAnchors[j]).sqrMagnitude < 25)
                        throw new InvalidOperationException("Full-map starts overlap.");
            }
        }
    }
}
