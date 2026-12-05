using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    /// <summary>
    /// Shares already-identical collectible materials and enables instancing only for repeated
    /// mesh/submesh/material combinations. It never creates a Material instance and does not alter appearance.
    /// </summary>
    public static class RuntimeMaterialCanonicalizer
    {
        public static Result Canonicalize(IReadOnlyList<RuntimeCollectibleBody> bodies)
        {
            if (bodies == null) throw new ArgumentNullException(nameof(bodies));
            var canonicalBySignature = new Dictionary<MaterialSignature, Material>(512);
            var originalMaterials = new HashSet<Material>();
            var canonicalMaterials = new HashSet<Material>();
            var rendererCount = 0;
            var materialSlotCount = 0;
            var canonicalizedSlots = 0;

            for (var bodyIndex = 0; bodyIndex < bodies.Count; bodyIndex++)
            {
                var body = bodies[bodyIndex];
                if (body == null) continue;
                var renderers = body.CachedRenderers;
                for (var rendererIndex = 0; rendererIndex < renderers.Count; rendererIndex++)
                {
                    var renderer = renderers[rendererIndex];
                    if (renderer == null) continue;
                    rendererCount++;
                    var materials = renderer.sharedMaterials;
                    var changed = false;
                    for (var slotIndex = 0; slotIndex < materials.Length; slotIndex++)
                    {
                        var material = materials[slotIndex];
                        if (material == null) continue;
                        materialSlotCount++;
                        originalMaterials.Add(material);
                        var signature = new MaterialSignature(material.shader, material.ComputeCRC());
                        if (!canonicalBySignature.TryGetValue(signature, out var canonical))
                        {
                            canonical = material;
                            canonicalBySignature.Add(signature, canonical);
                        }
                        else if (canonical != material)
                        {
                            materials[slotIndex] = canonical;
                            canonicalizedSlots++;
                            changed = true;
                        }
                        canonicalMaterials.Add(canonical);
                    }
                    if (changed) renderer.sharedMaterials = materials;
                }
            }

            var repeatedSlots = new Dictionary<InstancingSignature, RepeatedSlot>(512);
            for (var bodyIndex = 0; bodyIndex < bodies.Count; bodyIndex++)
            {
                var body = bodies[bodyIndex];
                if (body == null) continue;
                var renderers = body.CachedRenderers;
                for (var rendererIndex = 0; rendererIndex < renderers.Count; rendererIndex++)
                {
                    var renderer = renderers[rendererIndex];
                    var mesh = RendererMesh(renderer);
                    if (mesh == null) continue;
                    var materials = renderer.sharedMaterials;
                    var slots = Mathf.Min(mesh.subMeshCount, materials.Length);
                    for (var slotIndex = 0; slotIndex < slots; slotIndex++)
                    {
                        var material = materials[slotIndex];
                        if (material == null) continue;
                        var signature = new InstancingSignature(mesh, slotIndex, material);
                        if (repeatedSlots.TryGetValue(signature, out var repeated))
                        {
                            repeated.count++;
                            repeatedSlots[signature] = repeated;
                        }
                        else
                        {
                            repeatedSlots.Add(signature, new RepeatedSlot { material = material, count = 1 });
                        }
                    }
                }
            }

            var instancedMaterials = new HashSet<Material>();
            var repeatedSlotInstances = 0;
            var instancingDrawCallSavingsProxy = 0;
            foreach (var repeated in repeatedSlots.Values)
            {
                if (repeated.count < 2) continue;
                repeatedSlotInstances += repeated.count;
                instancingDrawCallSavingsProxy += repeated.count - 1;
                instancedMaterials.Add(repeated.material);
            }
            // Player material objects are runtime bundle instances, so enabling instancing there is safe.
            // In Editor Play, however, the same references point at imported/shared project assets and Unity
            // can serialize this optimization back to disk when the editor closes. Keep authoring bytes and
            // source-faithful adapter settings immutable during visual review; the built player retains the
            // appearance-equivalent runtime optimization.
            if (!Application.isEditor)
            {
                foreach (var material in instancedMaterials)
                    material.enableInstancing = true;
            }

            var result = new Result
            {
                renderers = rendererCount,
                materialSlots = materialSlotCount,
                uniqueMaterialsBefore = originalMaterials.Count,
                uniqueMaterialsAfter = canonicalMaterials.Count,
                canonicalizedSlots = canonicalizedSlots,
                instancedMaterials = instancedMaterials.Count,
                repeatedSlotInstances = repeatedSlotInstances,
                instancingDrawCallSavingsProxy = instancingDrawCallSavingsProxy
            };
            Debug.Log("PB_RUNTIME_MATERIAL_OPTIMIZATION " + JsonUtility.ToJson(result));
            return result;
        }

        private static Mesh RendererMesh(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
            return renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
        }

        private readonly struct MaterialSignature : IEquatable<MaterialSignature>
        {
            private readonly Shader shader;
            private readonly int crc;

            public MaterialSignature(Shader shader, int crc)
            {
                this.shader = shader;
                this.crc = crc;
            }

            public bool Equals(MaterialSignature other) => shader == other.shader && crc == other.crc;
            public override bool Equals(object obj) => obj is MaterialSignature other && Equals(other);
            public override int GetHashCode() => unchecked(((shader != null ? shader.GetInstanceID() : 0) * 397) ^ crc);
        }

        private readonly struct InstancingSignature : IEquatable<InstancingSignature>
        {
            private readonly Mesh mesh;
            private readonly int subMesh;
            private readonly Material material;

            public InstancingSignature(Mesh mesh, int subMesh, Material material)
            {
                this.mesh = mesh;
                this.subMesh = subMesh;
                this.material = material;
            }

            public bool Equals(InstancingSignature other) =>
                mesh == other.mesh && subMesh == other.subMesh && material == other.material;

            public override bool Equals(object obj) => obj is InstancingSignature other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = mesh != null ? mesh.GetInstanceID() : 0;
                    hash = hash * 397 ^ subMesh;
                    return hash * 397 ^ (material != null ? material.GetInstanceID() : 0);
                }
            }
        }

        private struct RepeatedSlot
        {
            public Material material;
            public int count;
        }

        [Serializable]
        public struct Result
        {
            public int renderers;
            public int materialSlots;
            public int uniqueMaterialsBefore;
            public int uniqueMaterialsAfter;
            public int canonicalizedSlots;
            public int instancedMaterials;
            public int repeatedSlotInstances;
            public int instancingDrawCallSavingsProxy;
        }
    }
}
