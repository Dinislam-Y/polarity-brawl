using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolarityBrawl.Editor
{
    /// <summary>
    /// Bakes editable primitive or convex-hull collider bands from the actual visible silhouette. The generated
    /// colliders are saved into the semantic wrapper prefabs; no runtime generator is required.
    /// </summary>
    public static class CollectibleCaptureProfileBaker
    {
        private const string ProfileRootName = "CaptureColliderProfile";
        private const string GeneratedMeshFolder = "Assets/PolarityBrawl/Physics/CaptureProfiles";

        // HP3 pine meshes are alpha-cutout cards. Their triangle bounds include transparent texels, so the
        // ordinary mesh slice is much wider than the visible trunk and lower branches. These eight authored
        // ratios come from the opaque silhouette of HP3_pine.tga, bottom-to-top, and are baked into the saved
        // primitive profile. The runtime does not read the texture or generate colliders.
        private static readonly float[] Hp3PineOpaqueWidthRatios =
        {
            0.274f, 0.535f, 0.625f, 0.652f, 0.633f, 0.539f, 0.359f, 0.152f
        };

        private static readonly ProfileContract[] Contracts =
        {
            ConvexHullProfile("PB_COL_Curated_Q_Mine_Tier05.prefab", 5, 0.18f),
            Profile("PB_COL_Curated_Q_Resource_Tree1_Tier04.prefab", 8, 0.16f),
            Profile("PB_COL_Curated_Q_Resource_Tree2_Tier04.prefab", 8, 0.16f),
            Profile("PB_COL_Curated_Q_Resource_PineTree_Tier04.prefab", 8, 0.16f),
            Profile("PB_COL_Curated_Q_Resource_PineTree_Group_Tier05.prefab", 8, 0.16f),
            Profile("PB_COL_Curated_Q_Resource_Tree_Group_Tier05.prefab", 8, 0.16f),
            Profile("PB_COL_Curated_Q_WatchTower_FirstAge_Level1_Tier04.prefab", 8, 0.20f),
            Profile("PB_COL_Curated_Q_WatchTower_FirstAge_Level2_Tier05.prefab", 9, 0.20f),
            Profile("PB_COL_Curated_Q_WatchTower_FirstAge_Level3_Tier06.prefab", 10, 0.20f),
            Profile("PB_COL_Curated_Q_WatchTower_SecondAge_Level1_Tier04.prefab", 8, 0.20f),
            Profile("PB_COL_Curated_Q_WatchTower_SecondAge_Level2_Tier05.prefab", 9, 0.20f),
            Profile("PB_COL_Curated_Q_WatchTower_SecondAge_Level3_Tier06.prefab", 10, 0.20f),
            AlphaCardProfile("PB_COL_Curated_Y_HP3_pine1_Tier04.prefab", 8, 0.35f),
            AlphaCardProfile("PB_COL_Curated_Y_HP3_pine2_Tier04.prefab", 8, 0.35f),
            AlphaCardProfile("PB_COL_Curated_Y_HP3_pine3_Tier04.prefab", 8, 0.35f),
            AlphaCardProfile("PB_COL_Curated_Y_HP3_pine4_Tier04.prefab", 8, 0.35f),
            AlphaCardProfile("PB_COL_Curated_Y_HP3_pineBig1_Tier05.prefab", 8, 0.35f),
            AlphaCardProfile("PB_COL_Curated_Y_HP3_pineBig2_Tier05.prefab", 8, 0.35f),
            AlphaCardProfile("PB_COL_Curated_Y_HP3_pineBig3_Tier05.prefab", 8, 0.35f),
            AlphaCardProfile("PB_COL_Curated_Y_HP3_pineBig4_Tier05.prefab", 8, 0.35f)
        };

        [MenuItem("Polarity Brawl/Release Candidate/Bake Capture Collider Profiles")]
        public static void BakeAll()
        {
            foreach (var contract in Contracts) Bake(contract);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"PB CAPTURE COLLIDER PROFILE BAKE PASS: prefabs={Contracts.Length}");
        }

        private static void Bake(ProfileContract contract)
        {
            var root = PrefabUtility.LoadPrefabContents(contract.prefabPath);
            try
            {
                if (root.TryGetComponent<PolarityBrawl.Authoring.WorkshopObjectAuthoring>(out var manual) && manual.manualColliders)
                {
                    Debug.Log("Skipped manually authored collider profile: " + contract.prefabPath);
                    return;
                }
                var sourceTriangles = CollectTriangles(root);
                if (sourceTriangles.Count == 0)
                    throw new InvalidOperationException("No source mesh triangles found: " + contract.prefabPath);

                var sourceBounds = BoundsFor(sourceTriangles.SelectMany(triangle => triangle.Points));
                var oldColliders = root.GetComponentsInChildren<Collider>(true);
                var physicsMaterial = oldColliders.Select(collider => collider.sharedMaterial)
                    .FirstOrDefault(material => material != null);
                foreach (var collider in oldColliders) UnityEngine.Object.DestroyImmediate(collider);

                var previousProfile = root.transform.Find(ProfileRootName);
                if (previousProfile != null) UnityEngine.Object.DestroyImmediate(previousProfile.gameObject);

                var profileRoot = new GameObject(ProfileRootName);
                profileRoot.layer = root.layer;
                profileRoot.transform.SetParent(root.transform, false);

                var bands = Slice(sourceTriangles, sourceBounds, contract.bandCount);
                FillEmptyBands(bands, sourceBounds);
                var generatedMeshAssetPath = contract.shape == ProfileShape.ConvexHullBands
                    ? GeneratedMeshAssetPath(contract)
                    : string.Empty;
                var hasCreatedGeneratedMeshAsset = false;
                if (!string.IsNullOrEmpty(generatedMeshAssetPath))
                {
                    EnsureAssetFolder(GeneratedMeshFolder);
                    if (AssetDatabase.LoadMainAssetAtPath(generatedMeshAssetPath) != null)
                        AssetDatabase.DeleteAsset(generatedMeshAssetPath);
                }

                for (var bandIndex = 0; bandIndex < bands.Length; bandIndex++)
                {
                    var band = bands[bandIndex];
                    var bandMinY = Mathf.Lerp(sourceBounds.min.y, sourceBounds.max.y,
                        bandIndex / (float)bands.Length);
                    var bandMaxY = Mathf.Lerp(sourceBounds.min.y, sourceBounds.max.y,
                        (bandIndex + 1) / (float)bands.Length);
                    if (bandIndex > 0) bandMinY -= 0.005f;
                    if (bandIndex + 1 < bands.Length) bandMaxY += 0.005f;

                    var child = new GameObject($"CaptureBand_{bandIndex + 1:00}");
                    child.layer = root.layer;
                    child.transform.SetParent(profileRoot.transform, false);
                    if (contract.shape == ProfileShape.ConvexHullBands)
                    {
                        var mesh = BuildConvexPrismMesh(
                            band,
                            bandMinY,
                            bandMaxY,
                            contract.minimumHorizontalThickness,
                            $"{Path.GetFileNameWithoutExtension(contract.prefabPath)}_Band_{bandIndex + 1:00}");
                        if (!hasCreatedGeneratedMeshAsset)
                        {
                            AssetDatabase.CreateAsset(mesh, generatedMeshAssetPath);
                            hasCreatedGeneratedMeshAsset = true;
                        }
                        else
                        {
                            AssetDatabase.AddObjectToAsset(mesh, generatedMeshAssetPath);
                        }

                        var hull = child.AddComponent<MeshCollider>();
                        hull.sharedMesh = mesh;
                        hull.convex = true;
                        hull.sharedMaterial = physicsMaterial;
                        hull.isTrigger = false;
                        hull.enabled = true;
                    }
                    else
                    {
                        var horizontalScale = contract.HorizontalScaleForBand(bandIndex);
                        var sizeX = Mathf.Max(contract.minimumHorizontalThickness,
                            (band.maxX - band.minX) * horizontalScale);
                        var sizeZ = Mathf.Max(contract.minimumHorizontalThickness,
                            (band.maxZ - band.minZ) * horizontalScale);
                        var box = child.AddComponent<BoxCollider>();
                        box.center = new Vector3(
                            (band.minX + band.maxX) * 0.5f,
                            (bandMinY + bandMaxY) * 0.5f,
                            (band.minZ + band.maxZ) * 0.5f);
                        box.size = new Vector3(sizeX, bandMaxY - bandMinY, sizeZ);
                        box.sharedMaterial = physicsMaterial;
                        box.isTrigger = false;
                        box.enabled = true;
                    }
                }

                PrefabUtility.SaveAsPrefabAsset(root, contract.prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static List<Triangle> CollectTriangles(GameObject root)
        {
            var result = new List<Triangle>();
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var renderer = filter.GetComponent<Renderer>();
                var mesh = filter.sharedMesh;
                if (renderer == null || !renderer.enabled || mesh == null) continue;
                var rootFromMesh = root.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                using var meshDataArray = Mesh.AcquireReadOnlyMeshData(mesh);
                var meshData = meshDataArray[0];
                using var vertices = new NativeArray<Vector3>(mesh.vertexCount, Allocator.Temp);
                meshData.GetVertices(vertices);

                if (meshData.indexFormat == IndexFormat.UInt16)
                {
                    var indices = meshData.GetIndexData<ushort>();
                    AddSubMeshTriangles(meshData, vertices, indices, rootFromMesh, result);
                }
                else
                {
                    var indices = meshData.GetIndexData<uint>();
                    AddSubMeshTriangles(meshData, vertices, indices, rootFromMesh, result);
                }
            }
            return result;
        }

        private static void AddSubMeshTriangles<T>(
            Mesh.MeshData meshData,
            NativeArray<Vector3> vertices,
            NativeArray<T> indices,
            Matrix4x4 rootFromMesh,
            ICollection<Triangle> destination) where T : unmanaged
        {
            for (var subMeshIndex = 0; subMeshIndex < meshData.subMeshCount; subMeshIndex++)
            {
                var subMesh = meshData.GetSubMesh(subMeshIndex);
                if (subMesh.topology != MeshTopology.Triangles) continue;
                for (var index = 0; index + 2 < subMesh.indexCount; index += 3)
                {
                    var first = ReadIndex(indices, subMesh.indexStart + index) + subMesh.baseVertex;
                    var second = ReadIndex(indices, subMesh.indexStart + index + 1) + subMesh.baseVertex;
                    var third = ReadIndex(indices, subMesh.indexStart + index + 2) + subMesh.baseVertex;
                    destination.Add(new Triangle(
                        rootFromMesh.MultiplyPoint3x4(vertices[first]),
                        rootFromMesh.MultiplyPoint3x4(vertices[second]),
                        rootFromMesh.MultiplyPoint3x4(vertices[third])));
                }
            }
        }

        private static int ReadIndex<T>(NativeArray<T> indices, int index) where T : unmanaged
        {
            if (typeof(T) == typeof(ushort))
                return Convert.ToInt32(indices.Reinterpret<ushort>(sizeof(ushort))[index]);
            return checked((int)indices.Reinterpret<uint>(sizeof(uint))[index]);
        }

        private static BandBounds[] Slice(
            IReadOnlyList<Triangle> triangles,
            Bounds bounds,
            int bandCount)
        {
            var bands = Enumerable.Range(0, bandCount).Select(_ => new BandBounds()).ToArray();
            for (var bandIndex = 0; bandIndex < bands.Length; bandIndex++)
            {
                var minY = Mathf.Lerp(bounds.min.y, bounds.max.y, bandIndex / (float)bands.Length);
                var maxY = Mathf.Lerp(bounds.min.y, bounds.max.y, (bandIndex + 1) / (float)bands.Length);
                foreach (var triangle in triangles)
                {
                    if (triangle.MaxY < minY || triangle.MinY > maxY) continue;
                    IncludeTriangleSlice(bands[bandIndex], triangle, minY, maxY);
                }
            }
            return bands;
        }

        private static void IncludeTriangleSlice(BandBounds band, Triangle triangle, float minY, float maxY)
        {
            var points = triangle.Points;
            for (var pointIndex = 0; pointIndex < points.Length; pointIndex++)
            {
                var point = points[pointIndex];
                if (point.y >= minY && point.y <= maxY) band.Include(point);
                var next = points[(pointIndex + 1) % points.Length];
                IncludeEdgeIntersection(band, point, next, minY);
                IncludeEdgeIntersection(band, point, next, maxY);
            }
        }

        private static void IncludeEdgeIntersection(BandBounds band, Vector3 first, Vector3 second, float y)
        {
            var delta = second.y - first.y;
            if (Mathf.Abs(delta) <= 0.000001f) return;
            var t = (y - first.y) / delta;
            if (t < 0f || t > 1f) return;
            band.Include(Vector3.LerpUnclamped(first, second, t));
        }

        private static void FillEmptyBands(BandBounds[] bands, Bounds fallback)
        {
            for (var index = 0; index < bands.Length; index++)
            {
                if (bands[index].found) continue;
                var nearest = Enumerable.Range(0, bands.Length)
                    .Where(candidate => bands[candidate].found)
                    .OrderBy(candidate => Mathf.Abs(candidate - index))
                    .DefaultIfEmpty(-1)
                    .First();
                if (nearest >= 0) bands[index].CopyHorizontalFrom(bands[nearest]);
                else bands[index].SetHorizontal(fallback.min.x, fallback.max.x, fallback.min.z, fallback.max.z);
            }
        }

        private static Bounds BoundsFor(IEnumerable<Vector3> points)
        {
            using var enumerator = points.GetEnumerator();
            if (!enumerator.MoveNext()) throw new InvalidOperationException("Cannot calculate empty bounds.");
            var bounds = new Bounds(enumerator.Current, Vector3.zero);
            while (enumerator.MoveNext()) bounds.Encapsulate(enumerator.Current);
            return bounds;
        }

        private static Mesh BuildConvexPrismMesh(
            BandBounds band,
            float minimumY,
            float maximumY,
            float minimumHorizontalThickness,
            string meshName)
        {
            var hull = HorizontalConvexHull(band.points);
            if (hull.Count < 3)
            {
                hull = new List<Vector2>
                {
                    new Vector2(band.minX, band.minZ),
                    new Vector2(band.maxX, band.minZ),
                    new Vector2(band.maxX, band.maxZ),
                    new Vector2(band.minX, band.maxZ)
                };
            }

            var hullBounds = new Bounds(new Vector3(hull[0].x, 0f, hull[0].y), Vector3.zero);
            for (var index = 1; index < hull.Count; index++)
                hullBounds.Encapsulate(new Vector3(hull[index].x, 0f, hull[index].y));
            var targetWidth = Mathf.Max(minimumHorizontalThickness, hullBounds.size.x);
            var targetDepth = Mathf.Max(minimumHorizontalThickness, hullBounds.size.z);
            var widthScale = hullBounds.size.x > 0.00001f ? targetWidth / hullBounds.size.x : 1f;
            var depthScale = hullBounds.size.z > 0.00001f ? targetDepth / hullBounds.size.z : 1f;
            for (var index = 0; index < hull.Count; index++)
            {
                hull[index] = new Vector2(
                    hullBounds.center.x + (hull[index].x - hullBounds.center.x) * widthScale,
                    hullBounds.center.z + (hull[index].y - hullBounds.center.z) * depthScale);
            }

            if (hull.Count > 64)
                throw new InvalidOperationException($"Capture hull {meshName} has {hull.Count} vertices; expected at most 64.");

            var vertices = new Vector3[hull.Count * 2];
            for (var index = 0; index < hull.Count; index++)
            {
                vertices[index] = new Vector3(hull[index].x, minimumY, hull[index].y);
                vertices[index + hull.Count] = new Vector3(hull[index].x, maximumY, hull[index].y);
            }

            var triangles = new List<int>((hull.Count - 2) * 6 + hull.Count * 6);
            for (var index = 1; index + 1 < hull.Count; index++)
            {
                triangles.Add(0);
                triangles.Add(index + 1);
                triangles.Add(index);
                triangles.Add(hull.Count);
                triangles.Add(hull.Count + index);
                triangles.Add(hull.Count + index + 1);
            }
            for (var index = 0; index < hull.Count; index++)
            {
                var next = (index + 1) % hull.Count;
                triangles.Add(index);
                triangles.Add(next);
                triangles.Add(hull.Count + next);
                triangles.Add(index);
                triangles.Add(hull.Count + next);
                triangles.Add(hull.Count + index);
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static List<Vector2> HorizontalConvexHull(IEnumerable<Vector3> points)
        {
            var ordered = points
                .Select(point => new Vector2(point.x, point.z))
                .OrderBy(point => point.x)
                .ThenBy(point => point.y)
                .ToList();
            var unique = new List<Vector2>(ordered.Count);
            foreach (var point in ordered)
                if (unique.Count == 0 || (unique[unique.Count - 1] - point).sqrMagnitude > 0.00000001f)
                    unique.Add(point);
            if (unique.Count <= 2) return unique;

            var lower = new List<Vector2>();
            foreach (var point in unique)
            {
                while (lower.Count >= 2 && Cross(lower[lower.Count - 2], lower[lower.Count - 1], point) <= 0f)
                    lower.RemoveAt(lower.Count - 1);
                lower.Add(point);
            }
            var upper = new List<Vector2>();
            for (var index = unique.Count - 1; index >= 0; index--)
            {
                var point = unique[index];
                while (upper.Count >= 2 && Cross(upper[upper.Count - 2], upper[upper.Count - 1], point) <= 0f)
                    upper.RemoveAt(upper.Count - 1);
                upper.Add(point);
            }
            lower.RemoveAt(lower.Count - 1);
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);
            return lower;
        }

        private static float Cross(Vector2 first, Vector2 second, Vector2 third) =>
            (second.x - first.x) * (third.y - first.y) -
            (second.y - first.y) * (third.x - first.x);

        private static string GeneratedMeshAssetPath(ProfileContract contract) =>
            $"{GeneratedMeshFolder}/{Path.GetFileNameWithoutExtension(contract.prefabPath)}_CaptureHulls.asset";

        private static void EnsureAssetFolder(string folder)
        {
            var segments = folder.Split('/');
            var current = segments[0];
            for (var index = 1; index < segments.Length; index++)
            {
                var next = current + "/" + segments[index];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, segments[index]);
                current = next;
            }
        }

        private static ProfileContract Profile(string fileName, int bands, float minimumHorizontalThickness) =>
            new ProfileContract(
                "Assets/PolarityBrawl/Prefabs/Collectibles/CompleteCurated/" + fileName,
                bands,
                minimumHorizontalThickness,
                ProfileShape.BoxBands,
                null);

        private static ProfileContract AlphaCardProfile(string fileName, int bands, float minimumHorizontalThickness) =>
            new ProfileContract(
                "Assets/PolarityBrawl/Prefabs/Collectibles/CompleteCurated/" + fileName,
                bands,
                minimumHorizontalThickness,
                ProfileShape.BoxBands,
                Hp3PineOpaqueWidthRatios);

        private static ProfileContract ConvexHullProfile(string fileName, int bands, float minimumHorizontalThickness) =>
            new ProfileContract(
                "Assets/PolarityBrawl/Prefabs/Collectibles/CompleteCurated/" + fileName,
                bands,
                minimumHorizontalThickness,
                ProfileShape.ConvexHullBands,
                null);

        private enum ProfileShape
        {
            BoxBands,
            ConvexHullBands
        }

        private readonly struct ProfileContract
        {
            public ProfileContract(
                string prefabPath,
                int bandCount,
                float minimumHorizontalThickness,
                ProfileShape shape,
                float[] horizontalBandScales)
            {
                this.prefabPath = prefabPath;
                this.bandCount = bandCount;
                this.minimumHorizontalThickness = minimumHorizontalThickness;
                this.shape = shape;
                this.horizontalBandScales = horizontalBandScales;
            }

            public readonly string prefabPath;
            public readonly int bandCount;
            public readonly float minimumHorizontalThickness;
            public readonly ProfileShape shape;
            private readonly float[] horizontalBandScales;

            public float HorizontalScaleForBand(int bandIndex) =>
                horizontalBandScales == null ? 1f : horizontalBandScales[bandIndex];
        }

        private readonly struct Triangle
        {
            public Triangle(Vector3 first, Vector3 second, Vector3 third)
            {
                Points = new[] { first, second, third };
                MinY = Mathf.Min(first.y, Mathf.Min(second.y, third.y));
                MaxY = Mathf.Max(first.y, Mathf.Max(second.y, third.y));
            }

            public Vector3[] Points { get; }
            public float MinY { get; }
            public float MaxY { get; }
        }

        private sealed class BandBounds
        {
            public readonly List<Vector3> points = new List<Vector3>();
            public bool found;
            public float minX;
            public float maxX;
            public float minZ;
            public float maxZ;

            public void Include(Vector3 point)
            {
                points.Add(point);
                if (!found)
                {
                    minX = maxX = point.x;
                    minZ = maxZ = point.z;
                    found = true;
                    return;
                }
                minX = Mathf.Min(minX, point.x);
                maxX = Mathf.Max(maxX, point.x);
                minZ = Mathf.Min(minZ, point.z);
                maxZ = Mathf.Max(maxZ, point.z);
            }

            public void CopyHorizontalFrom(BandBounds source)
            {
                SetHorizontal(source.minX, source.maxX, source.minZ, source.maxZ);
                points.AddRange(source.points);
            }

            public void SetHorizontal(float nextMinX, float nextMaxX, float nextMinZ, float nextMaxZ)
            {
                minX = nextMinX;
                maxX = nextMaxX;
                minZ = nextMinZ;
                maxZ = nextMaxZ;
                found = true;
            }
        }
    }
}
