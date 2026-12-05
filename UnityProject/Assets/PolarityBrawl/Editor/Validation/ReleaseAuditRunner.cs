using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Read-only release audit for every enabled scene and every project-owned prefab. The runner
    /// complements the authored-content validators with generic missing-script/reference checks and
    /// a reproducible static cost profile for the production arena.
    /// </summary>
    public static class ReleaseAuditRunner
    {
        private const string PrefabRoot = "Assets/PolarityBrawl/Prefabs";
        private const string EvidenceRelativePath =
            "../../docs/release-candidate/evidence/release-audit/Static_Release_Audit.txt";

        [MenuItem("Polarity Brawl/Validation/Run Static Release Audit")]
        public static void RunStaticReleaseAudit()
        {
            var lines = new List<string>
            {
                "schema=pb-static-release-audit-v2",
                "status=RUNNING",
                "generatedUtc=" + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                "unityVersion=" + Application.unityVersion
            };
            var failures = new List<string>();
            // Persist RUNNING first so an import failure or batch-process interruption cannot leave a
            // stale PASS receipt from an earlier invocation.
            WriteEvidence(lines);
            try
            {
                ReleaseCandidateValidationRunner.ValidateBuildSettings(lines);
                ReleaseCandidateValidationRunner.ValidateGameplayPrefabs(lines);
                ProductionAssetCatalogValidator.ValidateAndWrite(lines);
                ResponsiveUiValidator.ValidateAndWrite(lines);
                LocalSettingsValidator.ValidateAndWrite(lines);
                PlatformInfrastructureValidator.ValidateAndWrite(lines);
                lines.AddRange(ReferenceAtlasValidationRunner.ValidateSavedProductionArenaInternal(false)
                    .Select(line => "referenceAtlas." + line));

                var enabledScenes = EditorBuildSettings.scenes.Where(scene => scene.enabled)
                    .Select(scene => scene.path)
                    .ToArray();
                Require(enabledScenes.Length > 0, "Build Settings has no enabled scenes.");
                foreach (var scenePath in enabledScenes)
                    AuditScene(scenePath, lines, failures);
                lines.Add($"scenes.checked={enabledScenes.Length}");

                // AssetDatabase.FindAssets omits prefabs that Unity cannot import. Start from the files on
                // disk, compare both inventories, and then require every file to load successfully.
                var prefabPaths = EnumeratePrefabFiles().ToArray();
                var importedPrefabPaths = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabRoot })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(path => path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();
                lines.Add($"prefabs.filesOnDisk={prefabPaths.Length}");
                lines.Add($"prefabs.discoveredByAssetDatabase={importedPrefabPaths.Length}");
                if (!prefabPaths.SequenceEqual(importedPrefabPaths, StringComparer.Ordinal))
                {
                    var missingFromAssetDatabase = prefabPaths.Except(importedPrefabPaths, StringComparer.Ordinal);
                    var missingFromDisk = importedPrefabPaths.Except(prefabPaths, StringComparer.Ordinal);
                    failures.Add("prefabInventoryMismatch=" +
                                 $"missingFromAssetDatabase:[{string.Join(",", missingFromAssetDatabase)}];" +
                                 $"missingFromDisk:[{string.Join(",", missingFromDisk)}]");
                }
                foreach (var prefabPath in prefabPaths)
                    AuditPrefab(prefabPath, failures);
                lines.Add($"prefabs.checked={prefabPaths.Length}");

                AppendProductionCostProfile(lines);
                lines.Add($"integrityFailures={failures.Count}");
                if (failures.Count > 0)
                    lines.AddRange(failures.Select(failure => "failure=" + failure));

                lines[1] = failures.Count == 0 ? "status=PASS" : "status=FAIL";
                Require(failures.Count == 0,
                    "Static release audit found missing scripts/references:\n" +
                    string.Join("\n", failures.Take(50)));
                Debug.Log("PB STATIC RELEASE AUDIT PASS\n" + string.Join("\n", lines));
            }
            catch (Exception exception)
            {
                lines[1] = "status=FAIL";
                lines.Add($"fatal={exception.GetType().Name}:{ReceiptValue(exception.Message)}");
                throw;
            }
            finally
            {
                WriteEvidence(lines);
            }
        }

        private static void AuditScene(string scenePath, ICollection<string> lines, ICollection<string> failures)
        {
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, "Enabled scene could not be opened: " + scenePath);
            Require(!scene.isDirty, "Enabled scene is dirty immediately after opening: " + scenePath);

            var gameObjects = EnumerateSceneObjects(scene).ToArray();
            var components = gameObjects.SelectMany(gameObject => gameObject.GetComponents<Component>())
                .Where(component => component != null)
                .ToArray();
            foreach (var gameObject in gameObjects)
            {
                var missingScripts = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(gameObject);
                if (missingScripts > 0)
                    failures.Add($"scene={scenePath} object={HierarchyPath(gameObject.transform)} " +
                                 $"missingScripts={missingScripts}");
            }
            AuditComponents(scenePath, components, failures);
            lines.Add($"scene={scenePath};objects={gameObjects.Length};components={components.Length};" +
                      $"dependencies={AssetDatabase.GetDependencies(scenePath, true).Length}");
            Require(!scene.isDirty, "Static audit dirtied enabled scene: " + scenePath);
        }

        private static void AuditPrefab(string prefabPath, ICollection<string> failures)
        {
            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(prefabPath)) ||
                AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
            {
                failures.Add($"prefab={prefabPath} importFailure=true");
                return;
            }

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(prefabPath);
                var gameObjects = EnumerateHierarchy(root.transform).Select(transform => transform.gameObject).ToArray();
                foreach (var gameObject in gameObjects)
                {
                    var missingScripts = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(gameObject);
                    if (missingScripts > 0)
                        failures.Add($"prefab={prefabPath} object={HierarchyPath(gameObject.transform)} " +
                                     $"missingScripts={missingScripts}");
                }
                var components = gameObjects.SelectMany(gameObject => gameObject.GetComponents<Component>())
                    .Where(component => component != null)
                    .ToArray();
                AuditComponents(prefabPath, components, failures);
            }
            catch (Exception exception)
            {
                failures.Add($"prefab={prefabPath} loadFailure={exception.GetType().Name}:{exception.Message}");
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void AuditComponents(
            string assetPath,
            IEnumerable<Component> components,
            ICollection<string> failures)
        {
            foreach (var component in components)
            {
                AuditSerializedReferences(assetPath, component, failures);

                if (component is MeshRenderer meshRenderer && meshRenderer.enabled)
                {
                    var filter = meshRenderer.GetComponent<MeshFilter>();
                    // TextMesh and other procedural renderers legitimately have no MeshFilter.
                    if (filter != null && filter.sharedMesh == null)
                        failures.Add($"asset={assetPath} object={HierarchyPath(component.transform)} " +
                                     "enabledMeshRendererMissingMesh=true");
                }
                if (component is SkinnedMeshRenderer skinned && skinned.enabled && skinned.sharedMesh == null)
                    failures.Add($"asset={assetPath} object={HierarchyPath(component.transform)} " +
                                 "enabledSkinnedRendererMissingMesh=true");
                if (component is Renderer renderer && renderer.enabled &&
                    renderer.sharedMaterials.Any(material => material == null))
                    failures.Add($"asset={assetPath} object={HierarchyPath(component.transform)} " +
                                 "enabledRendererMissingMaterial=true");
                if (component is MeshCollider meshCollider && meshCollider.enabled && meshCollider.sharedMesh == null)
                    failures.Add($"asset={assetPath} object={HierarchyPath(component.transform)} " +
                                 "enabledMeshColliderMissingMesh=true");
            }
        }

        private static void AuditSerializedReferences(
            string assetPath,
            Component component,
            ICollection<string> failures)
        {
            SerializedObject serialized;
            try
            {
                serialized = new SerializedObject(component);
            }
            catch (Exception exception)
            {
                failures.Add($"asset={assetPath} object={HierarchyPath(component.transform)} " +
                             $"component={component.GetType().FullName} serializationFailure=" +
                             $"{exception.GetType().Name}:{exception.Message}");
                return;
            }

            var property = serialized.GetIterator();
            // Always enter children: arrays, nested serializable structs, managed references, and
            // UnityEvent payloads can all contain broken object references below the top level.
            while (property.Next(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference ||
                    property.objectReferenceValue != null || property.objectReferenceInstanceIDValue == 0)
                    continue;
                failures.Add($"asset={assetPath} object={HierarchyPath(component.transform)} " +
                             $"component={component.GetType().FullName} missingReference={property.propertyPath}");
            }
        }

        private static IEnumerable<string> EnumeratePrefabFiles()
        {
            var projectRoot = Path.GetDirectoryName(Application.dataPath) ??
                              throw new InvalidOperationException("Unity project root is unavailable.");
            var absoluteRoot = Path.Combine(projectRoot,
                PrefabRoot.Replace('/', Path.DirectorySeparatorChar));
            Require(Directory.Exists(absoluteRoot), "Project-owned prefab root is missing: " + absoluteRoot);
            return Directory.GetFiles(absoluteRoot, "*.prefab", SearchOption.AllDirectories)
                .Select(AssetPathFromAbsolutePath)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }

        private static string AssetPathFromAbsolutePath(string absolutePath)
        {
            var normalizedDataPath = Path.GetFullPath(Application.dataPath).Replace('\\', '/');
            var normalizedPath = Path.GetFullPath(absolutePath).Replace('\\', '/');
            Require(normalizedPath.StartsWith(normalizedDataPath + "/", StringComparison.Ordinal),
                "Prefab is outside Assets: " + normalizedPath);
            return "Assets" + normalizedPath.Substring(normalizedDataPath.Length);
        }

        private static void AppendProductionCostProfile(ICollection<string> lines)
        {
            var scene = EditorSceneManager.OpenScene(ReferenceAtlasValidationRunner.ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var bodies = roots.SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true)).ToArray();
            var rigidbodies = roots.SelectMany(root => root.GetComponentsInChildren<Rigidbody>(true)).ToArray();
            var renderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy)
                .ToArray();
            var meshes = renderers.Select(RendererMesh).Where(mesh => mesh != null).Distinct().ToArray();
            var materials = renderers.SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null).Distinct().ToArray();
            var textures = materials.SelectMany(MaterialTextures).Distinct().ToArray();
            var colliders = roots.SelectMany(root => root.GetComponentsInChildren<Collider>(true))
                .Where(collider => collider.enabled).ToArray();
            var lodGroups = roots.SelectMany(root => root.GetComponentsInChildren<LODGroup>(true)).ToArray();
            var collectibleRenderers = bodies.SelectMany(body => body.GetComponentsInChildren<Renderer>(true))
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy)
                .Distinct()
                .ToArray();
            var collectibleMaterials = collectibleRenderers.SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null).Distinct().ToArray();
            var collectibleMaterialSignatureCount = collectibleMaterials
                .Select(MaterialSignature)
                .Distinct(StringComparer.Ordinal)
                .Count();
            var instancingSlotGroups = new Dictionary<string, int>(StringComparer.Ordinal);
            long collectibleMaterialSlots = 0;
            foreach (var renderer in collectibleRenderers)
            {
                var mesh = RendererMesh(renderer);
                if (mesh == null) continue;
                var sharedMaterials = renderer.sharedMaterials;
                var slots = Math.Min(mesh.subMeshCount, sharedMaterials.Length);
                collectibleMaterialSlots += slots;
                for (var slot = 0; slot < slots; slot++)
                {
                    var material = sharedMaterials[slot];
                    if (material == null) continue;
                    var signature = mesh.GetInstanceID().ToString(CultureInfo.InvariantCulture) + ":" + slot +
                                    ":" + MaterialSignature(material);
                    instancingSlotGroups.TryGetValue(signature, out var count);
                    instancingSlotGroups[signature] = count + 1;
                }
            }
            var repeatedInstancingSlotInstances = instancingSlotGroups.Values.Where(count => count > 1).Sum();
            var instancingDrawCallSavingsProxy = instancingSlotGroups.Values.Where(count => count > 1)
                .Sum(count => count - 1);

            long triangleInstances = 0;
            long drawCallProxy = 0;
            foreach (var renderer in renderers)
            {
                var mesh = RendererMesh(renderer);
                if (mesh == null) continue;
                var slots = Math.Min(mesh.subMeshCount, renderer.sharedMaterials.Length);
                drawCallProxy += slots;
                for (var index = 0; index < slots; index++)
                    triangleInstances += (long)mesh.GetIndexCount(index) / 3L;
            }

            lines.Add($"production.bodies={bodies.Length}");
            lines.Add($"production.rigidbodies={rigidbodies.Length}");
            lines.Add($"production.dynamicRigidbodies={rigidbodies.Count(body => !body.isKinematic)}");
            lines.Add($"production.renderers={renderers.Length}");
            lines.Add($"production.uniqueMeshes={meshes.Length}");
            lines.Add($"production.readableMeshes={meshes.Count(mesh => mesh.isReadable)}");
            lines.Add($"production.uniqueMaterials={materials.Length}");
            lines.Add($"production.uniqueTextures={textures.Length}");
            lines.Add($"production.colliders={colliders.Length}");
            lines.Add($"production.lodGroups={lodGroups.Length}");
            lines.Add($"production.drawCallProxyMaterialSlots={drawCallProxy}");
            lines.Add($"production.collectibleRenderers={collectibleRenderers.Length}");
            lines.Add($"production.collectibleMaterialSlots={collectibleMaterialSlots}");
            lines.Add($"production.collectibleUniqueMaterials={collectibleMaterials.Length}");
            lines.Add($"production.collectibleExactMaterialSignatures={collectibleMaterialSignatureCount}");
            lines.Add($"production.collectibleExactMaterialDuplicateAssets={collectibleMaterials.Length - collectibleMaterialSignatureCount}");
            lines.Add($"production.collectibleRepeatedInstancingSlotInstances={repeatedInstancingSlotInstances}");
            lines.Add($"production.collectibleInstancingDrawCallSavingsProxy={instancingDrawCallSavingsProxy}");
            lines.Add($"production.triangleInstances={triangleInstances}");
            lines.Add($"production.meshRuntimeMemoryBytes={meshes.Sum(Profiler.GetRuntimeMemorySizeLong)}");
            lines.Add($"production.textureRuntimeMemoryBytes={textures.Sum(Profiler.GetRuntimeMemorySizeLong)}");
            lines.Add("production.sleepThresholds=" + string.Join(",",
                rigidbodies.Where(body => !body.isKinematic).GroupBy(body => body.sleepThreshold)
                    .OrderBy(group => group.Key)
                    .Select(group => group.Key.ToString("R", CultureInfo.InvariantCulture) + ":" + group.Count())));
            lines.Add("production.collisionDetectionModes=" + string.Join(",",
                rigidbodies.Where(body => !body.isKinematic).GroupBy(body => body.collisionDetectionMode)
                    .OrderBy(group => group.Key.ToString(), StringComparer.Ordinal)
                    .Select(group => group.Key + ":" + group.Count())));
            lines.Add("production.interpolationModes=" + string.Join(",",
                rigidbodies.Where(body => !body.isKinematic).GroupBy(body => body.interpolation)
                    .OrderBy(group => group.Key.ToString(), StringComparer.Ordinal)
                    .Select(group => group.Key + ":" + group.Count())));
            Require(!scene.isDirty, "Cost profiling dirtied the production scene.");
        }

        private static IEnumerable<Texture> MaterialTextures(Material material)
        {
            foreach (var propertyName in material.GetTexturePropertyNames())
            {
                var texture = material.GetTexture(propertyName);
                if (texture != null) yield return texture;
            }
        }

        private static string MaterialSignature(Material material)
        {
            return (material.shader == null ? 0 : material.shader.GetInstanceID())
                   .ToString(CultureInfo.InvariantCulture) + ":" +
                   material.ComputeCRC().ToString(CultureInfo.InvariantCulture);
        }

        private static Mesh RendererMesh(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
            return renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
        }

        private static IEnumerable<GameObject> EnumerateSceneObjects(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(root => EnumerateHierarchy(root.transform))
                .Select(transform => transform.gameObject);

        private static IEnumerable<Transform> EnumerateHierarchy(Transform root)
        {
            yield return root;
            for (var index = 0; index < root.childCount; index++)
            foreach (var descendant in EnumerateHierarchy(root.GetChild(index)))
                yield return descendant;
        }

        private static string HierarchyPath(Transform transform)
        {
            var names = new Stack<string>();
            while (transform != null)
            {
                names.Push(transform.name);
                transform = transform.parent;
            }
            return string.Join("/", names);
        }

        private static void WriteEvidence(IEnumerable<string> lines)
        {
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, EvidenceRelativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path) ??
                                      throw new InvalidOperationException("Release audit evidence path is invalid."));
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }

        private static string ReceiptValue(string value) =>
            value.Replace("\r", " ").Replace("\n", " | ");

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
