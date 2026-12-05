using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolarityBrawl.Editor
{
    /// <summary>Reproducibly authors the saved, colliderless aperture cavity.</summary>
    public static class ApertureCavityBaker
    {
        private static readonly string[] HiddenSandPatchIds =
        {
            "beach-play-southwest",
            "shore-gear-northwest"
        };

        [MenuItem("Polarity Brawl/Release Candidate/Bake Aperture Cavity")]
        public static void Bake() => BakeAssets(true);

        // Repair the shared existing bowl without rebaking any arena layout/presentation.
        public static void BakeCavityOnly() => BakeAssets(false);

        private static void BakeAssets(bool updateScenePresentation)
        {
            var mesh = EnsureCavityMesh();
            var rimMesh = EnsureRimMeshVerticalOffset();
            var wallMaterial = EnsureOpaqueUnlitMaterial(ApertureVisualContract.WallMaterialPath,
                "PB_MAT_ApertureCavityWall", ApertureVisualContract.WallColor);
            var wallShader = Shader.Find(ApertureVisualContract.CavityWallShaderName);
            Require(wallShader != null, "Aperture cavity depth shader is missing.");
            wallMaterial.shader = wallShader;
            wallMaterial.SetColor("_BaseColor", ApertureVisualContract.WallColor);
            var voidMaterial = EnsureOpaqueUnlitMaterial(ApertureVisualContract.VoidMaterialPath,
                "PB_MAT_ApertureVoid", ApertureVisualContract.VoidColor);
            var stencilMaskMaterial = EnsureStencilMaskMaterial();
            var sourceSurfaceMaterials = ApertureVisualContract.SurfaceSourceMaterialPaths
                .Select(path => AssetDatabase.LoadAssetAtPath<Material>(path)).ToArray();
            Require(sourceSurfaceMaterials.All(material => material != null),
                "One or more aperture surface source materials are missing.");
            var maskedSurfaceMaterials = sourceSurfaceMaterials.Select((source, index) =>
                EnsureMaskedSurfaceMaterial(source, ApertureVisualContract.MaskedSurfaceMaterialPaths[index])).ToArray();

            var prefabRoot = PrefabUtility.LoadPrefabContents(ApertureVisualContract.PrefabPath);
            try
            {
                var visual = prefabRoot.transform.Find("Visual");
                Require(visual != null && visual.parent == prefabRoot.transform,
                    "Aperture Visual must remain a direct child of the prefab root.");
                visual.localPosition = new Vector3(0f, ApertureVisualContract.VisualSurfaceOffsetY, 0f);
                var darkOpening = visual.Find("DarkOpening");
                var rim = visual.Find("WarmWhiteRim");
                Require(darkOpening != null && rim != null, "Saved aperture opening or rim is missing.");

                var cavity = visual.Find("CavityInnerWall");
                if (cavity == null)
                {
                    cavity = new GameObject("CavityInnerWall").transform;
                    cavity.SetParent(visual, false);
                }
                var cavityFilter = EnsureComponent<MeshFilter>(cavity.gameObject);
                var cavityRenderer = EnsureComponent<MeshRenderer>(cavity.gameObject);
                Require(cavity.GetComponents<Component>().All(component =>
                        component is Transform || component is MeshFilter || component is MeshRenderer),
                    "CavityInnerWall may contain only rendering components.");
                cavity.localPosition = Vector3.zero;
                cavity.localRotation = Quaternion.identity;
                cavity.localScale = Vector3.one;
                cavityFilter.sharedMesh = mesh;
                cavityRenderer.sharedMaterial = wallMaterial;
                NormalizeApertureRenderer(cavityRenderer);

                darkOpening.localPosition = new Vector3(0f, ApertureVisualContract.BowlBottomY, 0f);
                darkOpening.localScale = Vector3.one * ApertureVisualContract.BottomDiscScale;
                var darkRenderer = EnsureComponent<MeshRenderer>(darkOpening.gameObject);
                darkRenderer.sharedMaterial = voidMaterial;
                NormalizeApertureRenderer(darkRenderer);

                var stencilMask = visual.Find(ApertureVisualContract.StencilMaskName);
                if (stencilMask == null)
                {
                    stencilMask = new GameObject(ApertureVisualContract.StencilMaskName).transform;
                    stencilMask.SetParent(visual, false);
                }
                var stencilMaskFilter = EnsureComponent<MeshFilter>(stencilMask.gameObject);
                var stencilMaskRenderer = EnsureComponent<MeshRenderer>(stencilMask.gameObject);
                stencilMask.localPosition = new Vector3(0f, ApertureVisualContract.StencilMaskY, 0f);
                stencilMask.localRotation = darkOpening.localRotation;
                stencilMask.localScale = new Vector3(ApertureVisualContract.StencilMaskScale, 1f,
                    ApertureVisualContract.StencilMaskScale);
                stencilMaskFilter.sharedMesh = darkOpening.GetComponent<MeshFilter>().sharedMesh;
                stencilMaskRenderer.sharedMaterial = stencilMaskMaterial;
                NormalizeApertureRenderer(stencilMaskRenderer);

                rim.localPosition = new Vector3(0f, ApertureVisualContract.RimAnchorY, 0f);
                var rimFilter = EnsureComponent<MeshFilter>(rim.gameObject);
                var rimRenderer = EnsureComponent<MeshRenderer>(rim.gameObject);
                rimFilter.sharedMesh = rimMesh;
                NormalizeApertureRenderer(rimRenderer);
                foreach (var progress in visual.GetComponentsInChildren<Transform>(true)
                             .Where(item => item.name.StartsWith("Progress_", StringComparison.Ordinal)))
                {
                    ApertureVisualContract.ApplyProgressTransform(progress);
                    var progressRenderer = progress.GetComponent<MeshRenderer>();
                    if (progressRenderer != null) NormalizeApertureRenderer(progressRenderer);
                }

                var stencilController = EnsureComponent<ApertureSurfaceStencilController>(prefabRoot);
                stencilController.Configure(sourceSurfaceMaterials, maskedSurfaceMaterials);

                Require(prefabRoot.GetComponentsInChildren<Collider>(true).Length == 0,
                    "Aperture cavity must remain visual-only and colliderless.");
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, ApertureVisualContract.PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if (updateScenePresentation) BakeScenePresentation();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("PB APERTURE CAVITY BAKE PASS");
        }

        private static Mesh EnsureCavityMesh()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(ApertureVisualContract.MeshPath);
            var mesh = existing != null ? existing : new Mesh { name = "PB_MESH_ApertureCavity" };
            var vertices = new List<Vector3>(ApertureVisualContract.ExpectedVertexCount);
            var uv = new List<Vector2>(ApertureVisualContract.ExpectedVertexCount);
            var triangles = new List<int>(ApertureVisualContract.ExpectedTriangleIndexCount);
            for (var index = 0; index <= ApertureVisualContract.SegmentCount; index++)
            {
                var angle = index * Mathf.PI * 2f / ApertureVisualContract.SegmentCount;
                var radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                vertices.Add(radial * ApertureVisualContract.OuterRadius + Vector3.up * ApertureVisualContract.WallTopY);
                vertices.Add(radial * ApertureVisualContract.InnerRadius + Vector3.up * ApertureVisualContract.BowlBottomY);
                var u = index / (float)ApertureVisualContract.SegmentCount;
                uv.Add(new Vector2(u, 1f));
                uv.Add(new Vector2(u, 0f));
                if (index == ApertureVisualContract.SegmentCount) continue;
                var top = index * 2;
                var bottom = top + 1;
                var nextTop = top + 2;
                var nextBottom = top + 3;
                triangles.Add(top);
                triangles.Add(bottom);
                triangles.Add(nextTop);
                triangles.Add(nextTop);
                triangles.Add(bottom);
                triangles.Add(nextBottom);
            }

            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            if (existing == null) AssetDatabase.CreateAsset(mesh, ApertureVisualContract.MeshPath);
            return mesh;
        }

        private static Mesh EnsureRimMeshVerticalOffset()
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(ApertureVisualContract.RimMeshPath);
            Require(mesh != null, $"Saved aperture rim mesh is missing: {ApertureVisualContract.RimMeshPath}");
            const int bands = 8;
            var segments = ApertureVisualContract.SegmentCount;
            var vertices = new Vector3[(segments + 1) * (bands + 1)];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[segments * bands * 6];
            for (var band = 0; band <= bands; band++)
            {
                var t = band / (float)bands;
                var radius = Mathf.Lerp(ApertureVisualContract.OuterRadius,
                    ApertureVisualContract.RimOuterRadius, t);
                // Round over the existing ring footprint; inner bevel descends
                // into the cavity. Physical opening/support are unchanged.
                // Keep the crown above the support plane: a submerged crown
                // leaves only a thin blue edge visible on city ground materials.
                // Vertical scale is fixed, so growth cannot lift it over props.
                var y = .065f * Mathf.Sin(t * Mathf.PI) + .012f - .037f * (1f - t);
                for (var segment = 0; segment <= segments; segment++)
                {
                    var angle = segment * Mathf.PI * 2f / segments;
                    var index = band * (segments + 1) + segment;
                    vertices[index] = new Vector3(Mathf.Cos(angle) * radius,
                        y - ApertureVisualContract.RimAnchorY, Mathf.Sin(angle) * radius);
                    uv[index] = new Vector2(t, segment / (float)segments);
                    if (band == bands || segment == segments) continue;
                    var next = index + segments + 1;
                    var offset = (band * segments + segment) * 6;
                    triangles[offset] = index;
                    triangles[offset + 1] = next + 1;
                    triangles[offset + 2] = next;
                    triangles[offset + 3] = index;
                    triangles[offset + 4] = index + 1;
                    triangles[offset + 5] = next + 1;
                }
            }
            mesh.Clear();
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        public static void BakeRoundedRim()
        {
            EnsureRimMeshVerticalOffset();
            AssetDatabase.SaveAssets();
        }

        private static Material EnsureOpaqueUnlitMaterial(string path, string assetName, Color color)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            var material = existing;
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            Require(shader != null, "URP Unlit shader is unavailable.");
            if (material == null)
            {
                material = new Material(shader) { name = assetName };
                AssetDatabase.CreateAsset(material, path);
            }

            material.shader = shader;
            material.name = assetName;
            material.SetColor("_BaseColor", color);
            material.SetColor("_Color", color);
            SetFloatIfPresent(material, "_Surface", 0f);
            SetFloatIfPresent(material, "_Blend", 0f);
            SetFloatIfPresent(material, "_SrcBlend", (float)BlendMode.One);
            SetFloatIfPresent(material, "_DstBlend", (float)BlendMode.Zero);
            SetFloatIfPresent(material, "_SrcBlendAlpha", (float)BlendMode.One);
            SetFloatIfPresent(material, "_DstBlendAlpha", (float)BlendMode.Zero);
            SetFloatIfPresent(material, "_ZWrite", 1f);
            SetFloatIfPresent(material, "_Cull", (float)CullMode.Back);
            SetFloatIfPresent(material, "_AlphaClip", 0f);
            material.SetOverrideTag("RenderType", "Opaque");
            material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.DisableKeyword("_ALPHATEST_ON");
            material.doubleSidedGI = false;
            material.enableInstancing = false;
            material.renderQueue = -1;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material EnsureStencilMaskMaterial()
        {
            var shader = Shader.Find(ApertureVisualContract.StencilMaskShaderName);
            Require(shader != null, $"Stencil mask shader is unavailable: {ApertureVisualContract.StencilMaskShaderName}");
            var material = AssetDatabase.LoadAssetAtPath<Material>(ApertureVisualContract.StencilMaskMaterialPath);
            if (material == null)
            {
                material = new Material(shader) { name = "PB_MAT_ApertureStencilMask" };
                AssetDatabase.CreateAsset(material, ApertureVisualContract.StencilMaskMaterialPath);
            }
            material.shader = shader;
            material.name = "PB_MAT_ApertureStencilMask";
            material.renderQueue = 1980;
            material.enableInstancing = false;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material EnsureMaskedSurfaceMaterial(Material source, string path)
        {
            var shader = Shader.Find(ApertureVisualContract.MaskedSurfaceShaderName);
            Require(shader != null, $"Masked surface shader is unavailable: {ApertureVisualContract.MaskedSurfaceShaderName}");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.CopyPropertiesFromMaterial(source);
            material.shader = shader;
            material.shaderKeywords = source.shaderKeywords;
            material.name = source.name + "_ApertureMasked";
            material.renderQueue = source.renderQueue;
            material.enableInstancing = source.enableInstancing;
            material.SetOverrideTag("RenderType", "Opaque");
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void BakeScenePresentation()
        {
            var scene = EditorSceneManager.OpenScene(ApertureVisualContract.ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var bindings = roots.SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var microScenes = roots.SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();

            foreach (var microScene in microScenes)
            {
                microScene.ConfigureReplenishment(true);
                EditorUtility.SetDirty(microScene);
                if (!HiddenSandPatchIds.Contains(microScene.ClusterId, System.StringComparer.Ordinal)) continue;
                foreach (var renderer in microScene.SurfacePatch.GetComponentsInChildren<Renderer>(true))
                {
                    renderer.enabled = false;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    EditorUtility.SetDirty(renderer);
                }
            }

            foreach (var renderer in bindings.aperture.GetComponentsInChildren<Renderer>(true))
            {
                RevertPrefabRendererProperty(renderer, "m_CastShadows");
                RevertPrefabRendererProperty(renderer, "m_ReceiveShadows");
                RevertPrefabRendererProperty(renderer, "m_LightProbeUsage");
                RevertPrefabRendererProperty(renderer, "m_ReflectionProbeUsage");
            }

            EditorSceneManager.MarkSceneDirty(scene);
            Require(EditorSceneManager.SaveScene(scene), "Could not save the corrected release-candidate scene.");
        }

        private static void RevertPrefabRendererProperty(Renderer renderer, string propertyName)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(renderer)) return;
            var serialized = new SerializedObject(renderer);
            var property = serialized.FindProperty(propertyName);
            if (property == null || !property.prefabOverride) return;
            PrefabUtility.RevertPropertyOverride(property, InteractionMode.AutomatedAction);
        }

        private static T EnsureComponent<T>(GameObject target) where T : Component
        {
            var component = target.GetComponent<T>();
            return component != null ? component : target.AddComponent<T>();
        }

        private static void NormalizeApertureRenderer(Renderer renderer)
        {
            renderer.enabled = true;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        private static void SetFloatIfPresent(Material material, string propertyName, float value)
        {
            if (material.HasProperty(propertyName)) material.SetFloat(propertyName, value);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
