using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Editor
{
    /// <summary>
    /// Converts only semantically composite resource assets into saved runtime element prefabs.
    /// Buildings and other authored single objects deliberately remain one capture body.
    /// </summary>
    public static class CompositeCollectibleBaker
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string MeshFolder = "Assets/PolarityBrawl/Art/Project/CompositeParts";
        private const string DefinitionFolder = "Assets/PolarityBrawl/Settings/Collectibles/CompositeParts";
        private const string PrefabFolder = "Assets/PolarityBrawl/Prefabs/Gameplay/CompositeParts";
        private const float CaptureMargin = 0.12f;
        private const float PlacementMargin = 0.05f;
        private const float MaximumCaptureSafetyMargin = 0.01f;
        private const int ExpectedIndependentPartCount = 76;
        private const int ExpectedScenicRepeatCount = 26;
        private const int ExpectedScenicRuntimeElementCount = 129;

        private static readonly Recipe[] Recipes =
        {
            new Recipe("Resource_PineTree_Group.fbx", 10, true, false),
            new Recipe("Resource_Tree_Group.fbx", 12, true, false),
            new Recipe("Resource_PineTree_Group_Cut.fbx", 17, false, false),
            new Recipe("Resource_Tree_Group_Cut.fbx", 16, false, false),
            new Recipe("Mountain_Group_1.fbx", 3, false, true),
            new Recipe("Mountain_Group_2.fbx", 2, false, true),
            new Recipe("Rock_Group.fbx", 9, false, true),
            new Recipe("Logs.fbx", 7, false, false)
        };

        public static int RuntimeBodyCount =>
            PolarityArenaSession.ProductionCollectibleBodyCount +
            Recipes.Sum(recipe => recipe.ExpectedPartCount - 1) +
            ExpectedScenicRuntimeElementCount;

        [MenuItem("Polarity Brawl/Reference Atlas/Bake Independent Composite Elements")]
        public static void Bake()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            BakeOpenScene(bindings);
            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene), "Could not save independent composite elements.");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"PB COMPOSITE ELEMENT BAKE PASS: {Recipes.Length} composites expand to " +
                      $"{Recipes.Sum(recipe => recipe.ExpectedPartCount)} independent elements; " +
                      $"runtime bodies={RuntimeBodyCount}.");
        }

        [MenuItem("Polarity Brawl/Reference Atlas/Normalize Existing Composite Elements For Growth Curve")]
        public static void NormalizeExistingPartsForGrowthCurve()
        {
            var definitions = AssetDatabase.FindAssets(
                    "t:CollectibleDefinitionAsset", new[] { DefinitionFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path))
                .ToArray();
            Require(definitions.Length == ExpectedIndependentPartCount &&
                    definitions.All(definition => definition != null),
                $"Expected {ExpectedIndependentPartCount} existing composite definitions; found {definitions.Length}.");

            var normalizedCount = 0;
            foreach (var definition in definitions)
            {
                Require(definition.wrapperPrefab != null,
                    definition.stableId + " has no existing composite prefab.");
                var prefabPath = AssetDatabase.GetAssetPath(definition.wrapperPrefab);
                Require(prefabPath.StartsWith(PrefabFolder + "/", StringComparison.Ordinal),
                    definition.stableId + " prefab is outside the composite part folder.");

                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(prefabPath);
                    var filter = root.GetComponentsInChildren<MeshFilter>(true).SingleOrDefault();
                    var mesh = filter == null ? null : filter.sharedMesh;
                    Require(mesh != null && AssetDatabase.GetAssetPath(mesh)
                            .StartsWith(MeshFolder + "/", StringComparison.Ordinal),
                        definition.stableId + " does not reference one generated composite mesh.");
                    var scale = CaptureFitScale(mesh.bounds);
                    if (scale >= 0.9999f) continue;

                    var vertices = mesh.vertices;
                    for (var index = 0; index < vertices.Length; index++) vertices[index] *= scale;
                    mesh.vertices = vertices;
                    mesh.RecalculateBounds();
                    EditorUtility.SetDirty(mesh);

                    var colliders = root.GetComponentsInChildren<Collider>(true);
                    Require(colliders.Length == 1,
                        definition.stableId + " must have one generated collider.");
                    if (colliders[0] is BoxCollider box)
                    {
                        box.center = mesh.bounds.center;
                        box.size = new Vector3(
                            Mathf.Max(0.02f, mesh.bounds.size.x),
                            Mathf.Max(0.02f, mesh.bounds.size.y),
                            Mathf.Max(0.02f, mesh.bounds.size.z));
                    }
                    else if (colliders[0] is MeshCollider meshCollider)
                    {
                        meshCollider.sharedMesh = null;
                        meshCollider.sharedMesh = mesh;
                        meshCollider.convex = true;
                    }
                    else
                    {
                        throw new InvalidOperationException(
                            definition.stableId + " uses an unsupported generated collider type.");
                    }

                    ApplyDefinitionDimensions(definition, mesh.bounds.size, true);
                    Require(PrefabUtility.SaveAsPrefabAsset(root, prefabPath) != null,
                        "Could not save normalized composite prefab: " + prefabPath);
                    normalizedCount++;
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"PB COMPOSITE GROWTH NORMALIZATION PASS: normalized={normalizedCount}; " +
                      $"maximumRequiredDiameter={MaximumRequiredCaptureDiameter():F3}m.");
        }

        public static void BakeOpenScene(ArenaSceneBindings bindings)
        {
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            EnsureFolder(MeshFolder);
            EnsureFolder(DefinitionFolder);
            EnsureFolder(PrefabFolder);

            var bodiesBySource = bindings.collectibleBodies
                .Select(body => new
                {
                    body,
                    receipt = body == null ? null : body.GetComponentInChildren<CuratedSourceReceipt>(true)
                })
                .Where(item => item.receipt != null)
                .GroupBy(item => Path.GetFileName(item.receipt.SourceAssetPath), StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Select(item => item.body).ToArray(),
                    StringComparer.Ordinal);

            foreach (var recipe in Recipes)
            {
                Require(bodiesBySource.TryGetValue(recipe.SourceFileName, out var matches) && matches.Length == 1,
                    $"Production scene must contain exactly one collectible source {recipe.SourceFileName}.");
                BakeBody(matches[0], recipe);
            }

            ConfigureScenicCollectibles(bindings, bodiesBySource);

            Require(RuntimeBodyCount == PolarityArenaSession.ProductionRuntimeCollectibleBodyCount,
                $"Runtime body contract drifted: baker={RuntimeBodyCount}, " +
                $"runtime={PolarityArenaSession.ProductionRuntimeCollectibleBodyCount}.");
            EditorUtility.SetDirty(bindings);
            EditorUtility.SetDirty(bindings.session);
        }

        private static void ConfigureScenicCollectibles(
            ArenaSceneBindings bindings,
            IReadOnlyDictionary<string, RuntimeCollectibleBody[]> bodiesBySource)
        {
            var scenicRoot = bindings.arenaSupport.Find(
                "ReferenceAtlas_Editable/ReferenceBackdrop_ScenicRepeats_26");
            Require(scenicRoot != null, "Reference scenic repeat root is missing.");
            var receipts = scenicRoot.GetComponentsInChildren<CuratedSourceReceipt>(true)
                .Where(receipt => receipt.transform.parent == scenicRoot)
                .OrderBy(receipt => receipt.name, StringComparer.Ordinal).ToArray();
            Require(receipts.Length == ExpectedScenicRepeatCount,
                $"Expected {ExpectedScenicRepeatCount} scenic repeats; found {receipts.Length}.");

            var runtimeElementCount = 0;
            var stableIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var receipt in receipts)
            {
                var sourceFileName = Path.GetFileName(receipt.SourceAssetPath);
                Require(bodiesBySource.TryGetValue(sourceFileName, out var sourceMatches) &&
                        sourceMatches.Length == 1,
                    "Scenic repeat must resolve one production source body: " + receipt.name);
                var sourceBody = sourceMatches[0];
                var sourceModel = sourceBody.GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(item => item.name == "Model");
                var repeatModel = receipt.transform.Find("Model");
                Require(sourceModel != null && repeatModel != null &&
                        Mathf.Abs(sourceModel.localScale.x) > 0.0001f,
                    "Scenic repeat scale source is incomplete: " + receipt.name);
                var uniformScale = Mathf.Abs(repeatModel.localScale.x / sourceModel.localScale.x);
                var stableId = "scenic-" + Slug(receipt.name);
                Require(stableIds.Add(stableId), "Scenic repeat stable id is duplicated: " + stableId);

                var marker = receipt.GetComponent<RuntimeScenicCollectible>();
                if (marker == null) marker = receipt.gameObject.AddComponent<RuntimeScenicCollectible>();
                marker.Configure(stableId, sourceBody, uniformScale);
                marker.ValidateOrThrow();
                runtimeElementCount += marker.RuntimeElementCount;
                EditorUtility.SetDirty(marker);
            }

            Require(runtimeElementCount == ExpectedScenicRuntimeElementCount,
                $"Scenic repeats expand to {runtimeElementCount} runtime elements; " +
                $"expected {ExpectedScenicRuntimeElementCount}.");
        }

        private static void BakeBody(RuntimeCollectibleBody body, Recipe recipe)
        {
            var filters = body.GetComponentsInChildren<MeshFilter>(true)
                .Where(filter => filter.sharedMesh != null && filter.GetComponent<MeshRenderer>() != null).ToArray();
            Require(filters.Length == 1,
                $"{body.StableInstanceId} must expose exactly one source mesh for atomic splitting; found {filters.Length}.");
            var sourceFilter = filters[0];
            var sourceRenderer = sourceFilter.GetComponent<MeshRenderer>();
            var sourceMesh = sourceFilter.sharedMesh;

            var sourceToBody = body.transform.worldToLocalMatrix * sourceFilter.transform.localToWorldMatrix;
            var topology = BuildTopology(sourceMesh, sourceToBody);
            var clusters = BuildPhysicalClusters(topology, recipe);
            Require(clusters.Count == recipe.ExpectedPartCount,
                $"{recipe.SourceFileName} produced {clusters.Count} elements; expected {recipe.ExpectedPartCount}.");
            Require(body.Collectible.definition.value >= clusters.Count,
                $"{body.StableInstanceId} value cannot be divided across {clusters.Count} elements.");

            var ordered = clusters
                .Select(componentIndices => new Cluster(componentIndices, CombinedBounds(
                    componentIndices.Select(index => topology.Components[index].Bounds))))
                .OrderBy(cluster => cluster.Bounds.center.x)
                .ThenBy(cluster => cluster.Bounds.center.z)
                .ToArray();
            var sourceDefinition = body.Collectible.definition;
            var sourceRigidbody = body.Body;
            var physicsMaterial = body.GetComponentsInChildren<Collider>(true)
                .Where(collider => !collider.isTrigger)
                .Select(collider => collider.sharedMaterial)
                .FirstOrDefault(material => material != null);
            Require(physicsMaterial != null, body.StableInstanceId + " has no saved collectible physics material.");

            var references = new List<RuntimeCompositeCollectible.PartReference>(ordered.Length);
            var valueBase = sourceDefinition.value / ordered.Length;
            var valueRemainder = sourceDefinition.value % ordered.Length;
            var totalVertexCount = Mathf.Max(1, ordered.Sum(cluster => cluster.ComponentIndices.Sum(
                componentIndex => topology.Components[componentIndex].VertexIndices.Count)));
            var stem = Path.GetFileNameWithoutExtension(recipe.SourceFileName);
            for (var index = 0; index < ordered.Length; index++)
            {
                var number = (index + 1).ToString("00");
                var assetStem = "PB_Composite_" + stem + "_Element_" + number;
                var meshPath = MeshFolder + "/" + assetStem + ".asset";
                var definitionPath = DefinitionFolder + "/" + assetStem + "_Definition.asset";
                var prefabPath = PrefabFolder + "/" + assetStem + ".prefab";
                var anchor = new Vector3(
                    ordered[index].Bounds.center.x,
                    ordered[index].Bounds.min.y,
                    ordered[index].Bounds.center.z);
                var captureFitScale = CaptureFitScale(ordered[index].Bounds);
                var mesh = EnsurePartMesh(sourceMesh, sourceToBody, topology, ordered[index], anchor,
                    captureFitScale, assetStem, meshPath);
                var partVertexCount = ordered[index].ComponentIndices.Sum(
                    componentIndex => topology.Components[componentIndex].VertexIndices.Count);
                var mass = Mathf.Max(0.01f, sourceDefinition.mass * partVertexCount / totalVertexCount);
                var value = valueBase + (index < valueRemainder ? 1 : 0);
                var definition = EnsureDefinition(sourceDefinition, mesh.bounds.size, mass, value,
                    stem, number, captureFitScale, definitionPath);
                var prefab = EnsurePartPrefab(assetStem, prefabPath, mesh, sourceRenderer, definition,
                    sourceRigidbody, physicsMaterial, recipe.UseConvexMeshCollider);
                definition.wrapperPrefab = prefab;
                EditorUtility.SetDirty(definition);
                references.Add(new RuntimeCompositeCollectible.PartReference(prefab, anchor));
            }

            var composite = body.GetComponent<RuntimeCompositeCollectible>();
            if (composite == null) composite = body.gameObject.AddComponent<RuntimeCompositeCollectible>();
            composite.Configure(references);
            EditorUtility.SetDirty(composite);
            RemoveStaleAssets(stem, ordered.Length);
        }

        private static Topology BuildTopology(Mesh mesh, Matrix4x4 sourceToBody)
        {
            var sourceVertices = mesh.vertices;
            var transformedVertices = sourceVertices
                .Select(sourceToBody.MultiplyPoint3x4).ToArray();
            var parent = Enumerable.Range(0, sourceVertices.Length).ToArray();
            var byPosition = new Dictionary<Vector3Int, int>();
            for (var index = 0; index < sourceVertices.Length; index++)
            {
                var vertex = sourceVertices[index];
                var key = new Vector3Int(
                    Mathf.RoundToInt(vertex.x * 10000f),
                    Mathf.RoundToInt(vertex.y * 10000f),
                    Mathf.RoundToInt(vertex.z * 10000f));
                if (byPosition.TryGetValue(key, out var duplicate)) Union(parent, index, duplicate);
                else byPosition.Add(key, index);
            }

            var trianglesBySubMesh = new int[mesh.subMeshCount][];
            for (var subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                var triangles = mesh.GetTriangles(subMesh);
                trianglesBySubMesh[subMesh] = triangles;
                for (var triangle = 0; triangle + 2 < triangles.Length; triangle += 3)
                {
                    Union(parent, triangles[triangle], triangles[triangle + 1]);
                    Union(parent, triangles[triangle], triangles[triangle + 2]);
                }
            }

            var groupedVertices = Enumerable.Range(0, sourceVertices.Length)
                .GroupBy(index => Find(parent, index))
                .Select(group => group.ToList()).ToList();
            var components = new List<Component>(groupedVertices.Count);
            var vertexComponent = new int[sourceVertices.Length];
            for (var componentIndex = 0; componentIndex < groupedVertices.Count; componentIndex++)
            {
                var indices = groupedVertices[componentIndex];
                var bounds = new Bounds(transformedVertices[indices[0]], Vector3.zero);
                for (var index = 0; index < indices.Count; index++)
                {
                    bounds.Encapsulate(transformedVertices[indices[index]]);
                    vertexComponent[indices[index]] = componentIndex;
                }
                components.Add(new Component(indices, bounds));
            }

            return new Topology(sourceVertices, transformedVertices, trianglesBySubMesh,
                vertexComponent, components);
        }

        private static List<List<int>> BuildPhysicalClusters(Topology topology, Recipe recipe)
        {
            if (!recipe.ClusterAroundGroundAnchors)
                return Enumerable.Range(0, topology.Components.Count)
                    .Select(index => new List<int> { index }).ToList();

            var overall = CombinedBounds(topology.Components.Select(component => component.Bounds));
            var groundTolerance = Mathf.Max(0.0005f, overall.size.y * 0.025f);
            var anchors = Enumerable.Range(0, topology.Components.Count)
                .Where(index =>
                    topology.Components[index].Bounds.min.y <= overall.min.y + groundTolerance &&
                    topology.Components[index].Bounds.size.y >= overall.size.y * 0.08f)
                .OrderBy(index => topology.Components[index].Bounds.center.x)
                .ThenBy(index => topology.Components[index].Bounds.center.z)
                .ToArray();
            Require(anchors.Length == recipe.ExpectedPartCount,
                $"{recipe.SourceFileName} exposes {anchors.Length} grounded element anchors; " +
                $"expected {recipe.ExpectedPartCount}.");

            var result = anchors.Select(_ => new List<int>()).ToList();
            for (var componentIndex = 0; componentIndex < topology.Components.Count; componentIndex++)
            {
                var center = topology.Components[componentIndex].Bounds.center;
                var nearest = 0;
                var nearestDistance = float.PositiveInfinity;
                for (var anchorIndex = 0; anchorIndex < anchors.Length; anchorIndex++)
                {
                    var anchorCenter = topology.Components[anchors[anchorIndex]].Bounds.center;
                    var dx = center.x - anchorCenter.x;
                    var dz = center.z - anchorCenter.z;
                    var distance = dx * dx + dz * dz;
                    if (distance >= nearestDistance) continue;
                    nearest = anchorIndex;
                    nearestDistance = distance;
                }
                result[nearest].Add(componentIndex);
            }
            Require(result.All(cluster => cluster.Count > 0), recipe.SourceFileName + " produced an empty element.");
            return result;
        }

        private static Mesh EnsurePartMesh(
            Mesh source,
            Matrix4x4 sourceToBody,
            Topology topology,
            Cluster cluster,
            Vector3 anchor,
            float uniformScale,
            string assetStem,
            string path)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                mesh = new Mesh();
                AssetDatabase.CreateAsset(mesh, path);
            }
            mesh.Clear();
            mesh.name = assetStem;

            var includedComponents = new HashSet<int>(cluster.ComponentIndices);
            var sourceNormals = source.normals;
            var sourceTangents = source.tangents;
            var sourceUv = source.uv;
            var sourceColors = source.colors;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            var uv = new List<Vector2>();
            var colors = new List<Color>();
            var remap = new Dictionary<int, int>();
            var trianglesBySubMesh = Enumerable.Range(0, source.subMeshCount)
                .Select(_ => new List<int>()).ToArray();
            var normalMatrix = sourceToBody.inverse.transpose;

            int Remap(int sourceIndex)
            {
                if (remap.TryGetValue(sourceIndex, out var existing)) return existing;
                var next = vertices.Count;
                remap.Add(sourceIndex, next);
                vertices.Add((sourceToBody.MultiplyPoint3x4(topology.SourceVertices[sourceIndex]) - anchor) *
                             uniformScale);
                if (sourceNormals.Length == topology.SourceVertices.Length)
                    normals.Add(normalMatrix.MultiplyVector(sourceNormals[sourceIndex]).normalized);
                if (sourceTangents.Length == topology.SourceVertices.Length)
                {
                    var tangent = sourceToBody.MultiplyVector(new Vector3(
                        sourceTangents[sourceIndex].x,
                        sourceTangents[sourceIndex].y,
                        sourceTangents[sourceIndex].z)).normalized;
                    tangents.Add(new Vector4(tangent.x, tangent.y, tangent.z, sourceTangents[sourceIndex].w));
                }
                if (sourceUv.Length == topology.SourceVertices.Length) uv.Add(sourceUv[sourceIndex]);
                if (sourceColors.Length == topology.SourceVertices.Length) colors.Add(sourceColors[sourceIndex]);
                return next;
            }

            for (var subMesh = 0; subMesh < topology.TrianglesBySubMesh.Length; subMesh++)
            {
                var sourceTriangles = topology.TrianglesBySubMesh[subMesh];
                var targetTriangles = trianglesBySubMesh[subMesh];
                for (var triangle = 0; triangle + 2 < sourceTriangles.Length; triangle += 3)
                {
                    if (!includedComponents.Contains(topology.VertexComponent[sourceTriangles[triangle]])) continue;
                    targetTriangles.Add(Remap(sourceTriangles[triangle]));
                    targetTriangles.Add(Remap(sourceTriangles[triangle + 1]));
                    targetTriangles.Add(Remap(sourceTriangles[triangle + 2]));
                }
            }

            Require(vertices.Count > 0, assetStem + " produced an empty mesh.");
            mesh.SetVertices(vertices);
            if (normals.Count == vertices.Count) mesh.SetNormals(normals);
            if (tangents.Count == vertices.Count) mesh.SetTangents(tangents);
            if (uv.Count == vertices.Count) mesh.SetUVs(0, uv);
            if (colors.Count == vertices.Count) mesh.SetColors(colors);
            mesh.subMeshCount = source.subMeshCount;
            for (var subMesh = 0; subMesh < trianglesBySubMesh.Length; subMesh++)
                mesh.SetTriangles(trianglesBySubMesh[subMesh], subMesh, false);
            if (normals.Count != vertices.Count) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private static CollectibleDefinitionAsset EnsureDefinition(
            CollectibleDefinitionAsset source,
            Vector3 dimensions,
            float mass,
            int value,
            string sourceStem,
            string number,
            float captureFitScale,
            string path)
        {
            var definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(path);
            if (definition == null)
            {
                definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
                AssetDatabase.CreateAsset(definition, path);
            }

            definition.stableId = "composite-" + Slug(sourceStem) + "-element-" + number;
            definition.mass = mass;
            definition.value = Mathf.Max(1, value);
            definition.semanticRole = "independent runtime element of " + source.semanticRole;
            definition.semanticClass = source.semanticClass + " element " + number;
            ApplyDefinitionDimensions(definition, dimensions, captureFitScale < 0.9999f);
            EditorUtility.SetDirty(definition);
            return definition;
        }

        private static GameObject EnsurePartPrefab(
            string assetStem,
            string path,
            Mesh mesh,
            MeshRenderer sourceRenderer,
            CollectibleDefinitionAsset definition,
            Rigidbody sourceRigidbody,
            PhysicsMaterial physicsMaterial,
            bool useConvexMeshCollider)
        {
            var root = new GameObject(assetStem);
            try
            {
                var filter = root.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                var renderer = root.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = sourceRenderer.sharedMaterials;
                renderer.shadowCastingMode = sourceRenderer.shadowCastingMode;
                renderer.receiveShadows = sourceRenderer.receiveShadows;
                renderer.lightProbeUsage = sourceRenderer.lightProbeUsage;
                renderer.reflectionProbeUsage = sourceRenderer.reflectionProbeUsage;
                renderer.motionVectorGenerationMode = sourceRenderer.motionVectorGenerationMode;

                Collider collider;
                if (useConvexMeshCollider)
                {
                    var meshCollider = root.AddComponent<MeshCollider>();
                    meshCollider.sharedMesh = mesh;
                    meshCollider.convex = true;
                    collider = meshCollider;
                }
                else
                {
                    var boxCollider = root.AddComponent<BoxCollider>();
                    boxCollider.center = mesh.bounds.center;
                    boxCollider.size = new Vector3(
                        Mathf.Max(0.02f, mesh.bounds.size.x),
                        Mathf.Max(0.02f, mesh.bounds.size.y),
                        Mathf.Max(0.02f, mesh.bounds.size.z));
                    collider = boxCollider;
                }
                collider.sharedMaterial = physicsMaterial;

                var authoring = root.AddComponent<CollectibleAuthoring>();
                authoring.definition = definition;
                var rigidbody = root.AddComponent<Rigidbody>();
                rigidbody.mass = definition.mass;
                rigidbody.linearDamping = sourceRigidbody.linearDamping;
                rigidbody.angularDamping = sourceRigidbody.angularDamping;
                rigidbody.useGravity = true;
                rigidbody.isKinematic = false;
                rigidbody.interpolation = sourceRigidbody.interpolation;
                rigidbody.collisionDetectionMode = sourceRigidbody.collisionDetectionMode;
                rigidbody.constraints = sourceRigidbody.constraints;
                var runtimeBody = root.AddComponent<RuntimeCollectibleBody>();
                runtimeBody.Configure("template-" + definition.stableId, CapturePolicy.PhysicalAperture,
                    rigidbody, authoring);
                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static int TierForCaptureDiameter(float requiredDiameter)
        {
            for (var tier = 1; tier <= GrowthCurve.ThresholdHalfUnits.Count + 1; tier++)
                if (requiredDiameter <= GrowthCurve.DiameterForAuthoredTier(tier) *
                    RuntimeCollectibleBody.CaptureFitClearanceRatio) return tier;
            throw new InvalidOperationException(
                $"Independent element requires {requiredDiameter:F3}m and cannot fit the maximum aperture.");
        }

        private static float CaptureFitScale(Bounds bounds)
        {
            var horizontalDiagonal = Mathf.Sqrt(
                bounds.size.x * bounds.size.x + bounds.size.z * bounds.size.z);
            Require(horizontalDiagonal > 0.0001f, "Composite element has no horizontal footprint.");
            var maximumFootprint = MaximumRequiredCaptureDiameter() - CaptureMargin;
            Require(maximumFootprint > 0f, "Maximum aperture cannot admit a composite element footprint.");
            return Mathf.Min(1f, maximumFootprint / horizontalDiagonal);
        }

        private static float MaximumRequiredCaptureDiameter() =>
            GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnits.Count) *
            RuntimeCollectibleBody.CaptureFitClearanceRatio - MaximumCaptureSafetyMargin;

        private static void ApplyDefinitionDimensions(
            CollectibleDefinitionAsset definition,
            Vector3 dimensions,
            bool normalizedForMaximumAperture)
        {
            var horizontalDiagonal = Mathf.Sqrt(
                dimensions.x * dimensions.x + dimensions.z * dimensions.z);
            var requiredCaptureDiameter = horizontalDiagonal + CaptureMargin;
            var tier = TierForCaptureDiameter(requiredCaptureDiameter);
            definition.collectibleClass = tier <= 2 ? CollectibleClass.Micro :
                tier <= 4 ? CollectibleClass.Structural : CollectibleClass.Huge;
            definition.tier = tier;
            definition.normalizedDimensions = new Vector3(
                Mathf.Max(0.01f, dimensions.x),
                Mathf.Max(0.01f, dimensions.y),
                Mathf.Max(0.01f, dimensions.z));
            definition.hierarchyRank = Mathf.Max(1, tier);
            definition.effectiveSize = Mathf.Max(0.01f, horizontalDiagonal);
            definition.requiredCaptureDiameter = requiredCaptureDiameter;
            definition.placementClearanceRadius = horizontalDiagonal * 0.5f + PlacementMargin;
            definition.balanceRationale = normalizedForMaximumAperture
                ? "Separated from a composite source and uniformly normalized to the frozen maximum " +
                  "aperture so the visible element falls and scores independently."
                : "Separated from a composite source so each visible element falls and scores independently.";
            EditorUtility.SetDirty(definition);
        }

        private static void RemoveStaleAssets(string sourceStem, int retainedCount)
        {
            RemoveStaleAssetsInFolder(MeshFolder, sourceStem, retainedCount);
            RemoveStaleAssetsInFolder(DefinitionFolder, sourceStem, retainedCount);
            RemoveStaleAssetsInFolder(PrefabFolder, sourceStem, retainedCount);
        }

        private static void RemoveStaleAssetsInFolder(string folder, string sourceStem, int retainedCount)
        {
            var prefix = "PB_Composite_" + sourceStem + "_Element_";
            foreach (var path in AssetDatabase.FindAssets(string.Empty, new[] { folder })
                         .Select(AssetDatabase.GUIDToAssetPath)
                         .Where(path => Path.GetFileNameWithoutExtension(path).StartsWith(prefix, StringComparison.Ordinal)))
            {
                var fileName = Path.GetFileNameWithoutExtension(path);
                var suffix = fileName.Substring(prefix.Length, Math.Min(2, fileName.Length - prefix.Length));
                if (int.TryParse(suffix, out var number) && number > retainedCount) AssetDatabase.DeleteAsset(path);
            }
        }

        private static Bounds CombinedBounds(IEnumerable<Bounds> source)
        {
            var bounds = source.ToArray();
            Require(bounds.Length > 0, "Cannot combine an empty bounds collection.");
            var result = bounds[0];
            for (var index = 1; index < bounds.Length; index++) result.Encapsulate(bounds[index]);
            return result;
        }

        private static int Find(int[] parent, int value)
        {
            while (parent[value] != value)
            {
                parent[value] = parent[parent[value]];
                value = parent[value];
            }
            return value;
        }

        private static void Union(int[] parent, int left, int right)
        {
            var leftRoot = Find(parent, left);
            var rightRoot = Find(parent, right);
            if (leftRoot != rightRoot) parent[rightRoot] = leftRoot;
        }

        private static string Slug(string value)
        {
            return new string(value.ToLowerInvariant()
                .Select(character => char.IsLetterOrDigit(character) ? character : '-')
                .ToArray()).Trim('-');
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            var name = Path.GetFileName(path);
            Require(!string.IsNullOrEmpty(parent) && AssetDatabase.IsValidFolder(parent),
                "Cannot create generated asset folder: " + path);
            AssetDatabase.CreateFolder(parent, name);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct Recipe
        {
            public Recipe(
                string sourceFileName,
                int expectedPartCount,
                bool clusterAroundGroundAnchors,
                bool useConvexMeshCollider)
            {
                SourceFileName = sourceFileName;
                ExpectedPartCount = expectedPartCount;
                ClusterAroundGroundAnchors = clusterAroundGroundAnchors;
                UseConvexMeshCollider = useConvexMeshCollider;
            }

            public string SourceFileName { get; }
            public int ExpectedPartCount { get; }
            public bool ClusterAroundGroundAnchors { get; }
            public bool UseConvexMeshCollider { get; }
        }

        private sealed class Component
        {
            public Component(List<int> vertexIndices, Bounds bounds)
            {
                VertexIndices = vertexIndices;
                Bounds = bounds;
            }

            public List<int> VertexIndices { get; }
            public Bounds Bounds { get; }
        }

        private sealed class Topology
        {
            public Topology(
                Vector3[] sourceVertices,
                Vector3[] transformedVertices,
                int[][] trianglesBySubMesh,
                int[] vertexComponent,
                List<Component> components)
            {
                SourceVertices = sourceVertices;
                TransformedVertices = transformedVertices;
                TrianglesBySubMesh = trianglesBySubMesh;
                VertexComponent = vertexComponent;
                Components = components;
            }

            public Vector3[] SourceVertices { get; }
            public Vector3[] TransformedVertices { get; }
            public int[][] TrianglesBySubMesh { get; }
            public int[] VertexComponent { get; }
            public List<Component> Components { get; }
        }

        private sealed class Cluster
        {
            public Cluster(List<int> componentIndices, Bounds bounds)
            {
                ComponentIndices = componentIndices;
                Bounds = bounds;
            }

            public List<int> ComponentIndices { get; }
            public Bounds Bounds { get; }
        }
    }
}
