using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    internal static class GrandDistrictsAuthoringPrimitives
    {
        internal const float GroundY = .12f;
        internal const string AssetRoot = "Assets/PolarityBrawl/Art/Project/GrandDistricts/FullMap";
        private static readonly Dictionary<Material, Material> Materials = new Dictionary<Material, Material>();

        internal static void HelperInitializeFolders()
        {
            Directory.CreateDirectory(AssetRoot);
            Directory.CreateDirectory(AssetRoot + "/Definitions");
            Directory.CreateDirectory(AssetRoot + "/Materials");
            Materials.Clear();
        }

        internal static RuntimeCollectibleBody CreateBody(Scene scene, Transform parent, string id, string path, Vector2 position, float yaw, int reward, PhysicsMaterial physics, float uniformScale)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) throw new InvalidOperationException("Missing measured source " + path);
            var wrapper = Child(parent, id);
            var pivot = Child(wrapper, "VisualPivot");
            pivot.localScale = Vector3.one * uniformScale;
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            visual.transform.SetParent(pivot, false);
            visual.transform.localPosition = Vector3.zero;
            foreach (var behaviour in visual.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
            foreach (var collider in visual.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (var rigidbody in visual.GetComponentsInChildren<Rigidbody>(true)) { rigidbody.isKinematic = true; rigidbody.detectCollisions = false; }
            foreach (var t in visual.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            var sourceRenderers = visual.GetComponentsInChildren<Renderer>(true);
            var sourceGuid = AssetDatabase.AssetPathToGUID(path);
            for (var ri = 0; ri < sourceRenderers.Length; ri++)
            {
                var rendererIndex = ri;
                sourceRenderers[ri].sharedMaterials = sourceRenderers[ri].sharedMaterials.Select((material, mi) =>
                {
                    var recovered = AssetDatabase.LoadAssetAtPath<Material>(AssetRoot + "/Materials/RecoveredSource_" + sourceGuid + "_" + rendererIndex + "_" + mi + ".mat");
                    return recovered != null ? recovered : AdaptMaterial(material);
                }).ToArray();
            }
            var sourceBounds = RenderedBounds(visual);
            pivot.localPosition = new Vector3(-sourceBounds.center.x, -sourceBounds.min.y, -sourceBounds.center.z);
            var dimensions = sourceBounds.size;
            var box = wrapper.gameObject.AddComponent<BoxCollider>();
            box.size = dimensions; box.center = new Vector3(0, dimensions.y * .5f, 0); box.sharedMaterial = physics;
            var rb = wrapper.gameObject.AddComponent<Rigidbody>();
            rb.mass = Mathf.Clamp(dimensions.x * dimensions.y * dimensions.z * .12f, .1f, 20000f);
            rb.linearDamping = .18f; rb.angularDamping = .48f; rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            definition.name = id; definition.stableId = id; definition.tier = 1;
            definition.collectibleClass = dimensions.y > 8 ? CollectibleClass.Huge : CollectibleClass.Structural;
            definition.normalizedDimensions = dimensions; definition.mass = rb.mass; definition.value = reward;
            definition.semanticRole = id; definition.semanticClass = id; definition.effectiveSize = new Vector2(dimensions.x, dimensions.z).magnitude;
            definition.requiredCaptureDiameter = definition.effectiveSize + .12f; definition.placementClearanceRadius = definition.effectiveSize * .5f + .05f;
            definition.balanceRationale = "Grand districts measured source scale: " + path;
            definition = SaveDefinition(definition, id);
            var authoring = wrapper.gameObject.AddComponent<CollectibleAuthoring>(); authoring.definition = definition;
            var body = wrapper.gameObject.AddComponent<RuntimeCollectibleBody>();
            wrapper.SetPositionAndRotation(new Vector3(position.x, GroundY, position.y), Quaternion.Euler(0, yaw, 0));
            rb.position = wrapper.position; rb.rotation = wrapper.rotation;
            body.Configure(id, CapturePolicy.PhysicalAperture, rb, authoring); body.ConfigureAuthoredWorldCullingExtent(dimensions.magnitude);
            PrefabUtility.RecordPrefabInstancePropertyModifications(visual.transform);
            return body;
        }

        internal static CaptureGeometryLibrary BakeCaptureGeometry(IEnumerable<RuntimeCollectibleBody> bodies)
        {
            var meshes = bodies.SelectMany(body => body.GetComponentsInChildren<MeshFilter>(true).Select(x => x.sharedMesh).Concat(body.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(x => x.sharedMesh))).Where(x => x != null).Distinct().OrderBy(AssetDatabase.GetAssetPath).ThenBy(x => x.name);
            var entries = new List<CaptureGeometryLibrary.Entry>();
            foreach (var mesh in meshes)
            {
                using var snapshot = MeshUtility.AcquireReadOnlyMeshData(mesh); var data = snapshot[0]; using var vertices = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp); data.GetVertices(vertices);
                var triangles = new List<int>();
                for (var sub = 0; sub < data.subMeshCount; sub++) { var descriptor = data.GetSubMesh(sub); if (descriptor.topology != MeshTopology.Triangles) throw new InvalidOperationException("Unsupported capture topology: " + mesh.name); using var indices = new NativeArray<int>(descriptor.indexCount, Allocator.Temp); data.GetIndices(indices, sub, true); triangles.AddRange(indices.ToArray()); }
                entries.Add(new CaptureGeometryLibrary.Entry { source = mesh, vertices = vertices.ToArray(), triangles = triangles.ToArray() });
            }
            var path = AssetRoot + "/CaptureGeometry.asset"; var library = AssetDatabase.LoadAssetAtPath<CaptureGeometryLibrary>(path);
            if (library == null) { library = ScriptableObject.CreateInstance<CaptureGeometryLibrary>(); AssetDatabase.CreateAsset(library, path); }
            library.entries = entries.ToArray(); EditorUtility.SetDirty(library); return library;
        }

        internal static void Surface(Transform root, string name, Vector2 position, Vector2 size, float y, Material material)
        { var plane = GameObject.CreatePrimitive(PrimitiveType.Quad); plane.name = name; Object.DestroyImmediate(plane.GetComponent<Collider>()); plane.transform.SetParent(root, false); plane.transform.SetPositionAndRotation(new Vector3(position.x, y, position.y), Quaternion.Euler(90, 0, 0)); plane.transform.localScale = new Vector3(size.x, size.y, 1); plane.GetComponent<Renderer>().sharedMaterial = material; plane.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off; }

        internal static Material SurfaceMaterial(string name, Color color)
        { var path = AssetRoot + "/Materials/" + name + ".mat"; var material = AssetDatabase.LoadAssetAtPath<Material>(path); if (material == null) { material = new Material(Shader.Find("PolarityBrawl/Aperture Masked Lit")); AssetDatabase.CreateAsset(material, path); } material.SetColor("_BaseColor", color); material.SetFloat("_Smoothness", 0); EditorUtility.SetDirty(material); return material; }

        internal static Material AdaptMaterial(Material source)
        {
            if (source == null) throw new InvalidOperationException("Imported model has a missing material.");
            const string natureRoot = "Assets/PolarityBrawl/Art/ThirdParty/JustCreateNature/Original/";
            // The imported FBX embeds Nature_Mat_01 without its shipped palette.
            // Repair only this known source family in a map-owned material copy.
            if (AssetDatabase.GetAssetPath(source).StartsWith(natureRoot, StringComparison.Ordinal) &&
                source.name == "Nature_Mat_01" && source.HasProperty("_BaseMap") && source.GetTexture("_BaseMap") == null)
            {
                if (Materials.TryGetValue(source, out var restored)) return restored;
                var palette = AssetDatabase.LoadAssetAtPath<Texture2D>(natureRoot + "SimpleNature_Texture_01.png");
                if (palette == null) throw new InvalidOperationException("JustCreateNature source palette missing.");
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string natureGuid, out long natureLocalId);
                var restoredPath = AssetRoot + "/Materials/NaturePalette_" + natureGuid + "_" + natureLocalId + ".mat";
                restored = AssetDatabase.LoadAssetAtPath<Material>(restoredPath);
                if (restored == null) { restored = new Material(source); AssetDatabase.CreateAsset(restored, restoredPath); }
                restored.SetTexture("_BaseMap", palette);
                EditorUtility.SetDirty(restored); Materials[source] = restored;
                return restored;
            }
            if (source.shader.name.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal)) return source;
            if (Materials.TryGetValue(source, out var cached)) return cached;
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId)) throw new InvalidOperationException("No persistent material identity: " + source.name);
            var key = guid + "_" + localId; var path = AssetRoot + "/Materials/Source_" + key + ".mat"; var adapted = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (adapted == null) { adapted = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(adapted, path); }
            adapted.SetColor("_BaseColor", source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white);
            var property = source.HasProperty("_BaseMap") ? "_BaseMap" : source.HasProperty("_MainTex") ? "_MainTex" : null;
            if (property != null) { adapted.SetTexture("_BaseMap", source.GetTexture(property)); adapted.SetTextureScale("_BaseMap", source.GetTextureScale(property)); adapted.SetTextureOffset("_BaseMap", source.GetTextureOffset(property)); }
            var shaderName = source.shader.name;
            var cutout = shaderName.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                shaderName.Contains("TreeSoftOcclusion") || source.HasProperty("_AlphaClip") && source.GetFloat("_AlphaClip") > .5f ||
                source.HasProperty("_Mode") && Mathf.Approximately(source.GetFloat("_Mode"), 1);
            var transparent = !cutout && (shaderName.Contains("Transparent") || adapted.GetColor("_BaseColor").a < .999f ||
                source.HasProperty("_Mode") && source.GetFloat("_Mode") >= 2);
            adapted.SetFloat("_AlphaClip", cutout ? 1 : 0);
            adapted.SetFloat("_Cutoff", source.HasProperty("_Cutoff") ? source.GetFloat("_Cutoff") : .5f);
            if (cutout) adapted.EnableKeyword("_ALPHATEST_ON"); else adapted.DisableKeyword("_ALPHATEST_ON");
            adapted.SetFloat("_Surface", transparent ? 1 : 0);
            adapted.SetFloat("_SrcBlend", (float)(transparent ? BlendMode.SrcAlpha : BlendMode.One));
            adapted.SetFloat("_DstBlend", (float)(transparent ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            adapted.SetFloat("_ZWrite", transparent ? 0 : 1);
            adapted.SetFloat("_Cull", cutout ? 0 : source.HasProperty("_Cull") ? source.GetFloat("_Cull") : 2);
            if (transparent) adapted.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); else adapted.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            adapted.renderQueue = transparent ? 3000 : cutout ? 2450 : 2000;
            adapted.SetOverrideTag("RenderType", transparent ? "Transparent" : cutout ? "TransparentCutout" : "Opaque");
            adapted.SetFloat("_Smoothness", 0); EditorUtility.SetDirty(adapted); Materials[source] = adapted; return adapted;
        }

        internal static CollectibleDefinitionAsset SaveDefinition(CollectibleDefinitionAsset definition, string id)
        { var path = AssetRoot + "/Definitions/" + id + ".asset"; var old = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path); if (old == null) AssetDatabase.CreateAsset(definition, path); else { EditorUtility.CopySerialized(definition, old); Object.DestroyImmediate(definition); return old; } return definition; }
        internal static Bounds RenderedBounds(GameObject root) { var renderers = root.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToArray(); if (renderers.Length == 0) throw new InvalidOperationException("No visible geometry: " + root.name); var bounds = renderers[0].bounds; foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds); return bounds; }
        internal static Transform Child(Transform parent, string name) { var t = new GameObject(name).transform; t.SetParent(parent, false); return t; }
    }
}
