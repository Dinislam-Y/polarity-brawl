#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.DownloadedAssets;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor
{
    /// <summary>Explicit Editor-only import into five new Source tower wrappers.</summary>
    public static class SourceCampaignModelImporter
    {
        public const string ModelFolder = "Assets/PolarityBrawl/Art/SourceCampaign/U13Tower";
        public const string ModelPath = ModelFolder + "/PB_Source_L001_Tower.fbx";
        private const string MaterialFolder = ModelFolder + "/Materials";
        private const string WorldFolder = "Assets/PolarityBrawl/Prefabs/SourceCampaign";
        private const string DefinitionFolder = "Assets/PolarityBrawl/Settings/SourceCampaign";
        private const string ShaderPath = "Assets/PolarityBrawl/Shaders/PB_ApertureMaskedLit.shader";
        private const string ModelSha = "9c35da3c8302cd6bbaa64b2c4259f525d2458e6691532b26f5b3ff484b4e10f9";
        private const string ReceiptSha = "d21c56d58cea15bb7f1e546009a4af3de049d2a2805f717423e1ce083b448652";
        private const string MediaSha = "713962bc38ad5cc0aa32c95a381f3e40c4833055968baf1d2522f7d3b5b917d4";
        private const string GeneratedPackage = "PB-OWNER-GENERATED-U13-TOWER-20261005";
        private const string CanonicalName = "SourceMeshCanonical";
        private const float Diameter = 18f;
        private static readonly string[] Levels = { "L001", "L002", "L003", "L004", "L005" };
        private static readonly Dictionary<string, Color> PaletteSrgb = new Dictionary<string, Color>
        {
            { "PB_U13_GlassBlue", new Color(.245f,.490f,.790f,1) },
            { "PB_U13_GlassLight", new Color(.320f,.600f,.875f,1) },
            { "PB_U13_GlassShade", new Color(.220f,.430f,.735f,1) },
            { "PB_U13_GlassStripe", new Color(.215f,.435f,.745f,1) },
            { "PB_U13_StructureDark", new Color(.255f,.235f,.380f,1) },
            { "PB_U13_TrimLavender", new Color(.610f,.575f,.735f,1) },
            { "PB_U13_BaseWindow", new Color(.650f,.780f,.895f,1) },
            { "PB_U13_RoofBlue", new Color(.520f,.665f,.925f,1) },
            { "PB_U13_HelipadSlate", new Color(.430f,.550f,.640f,1) },
            { "PB_U13_MarkWhite", new Color(.945f,.985f,.975f,1) },
            { "PB_U13_BeaconRed", new Color(.855f,.315f,.435f,1) }
        };

        public static void ValidateInputs() => Run(false);
        public static void ImportGeneratedTower() => Run(true);

        private static void Run(bool apply)
        {
            Require(!Application.isPlaying, "This is saved authoring, never a PlayMode mutation.");
            var output = Arg("-pbSourceTowerReport");
            Require(!string.IsNullOrWhiteSpace(output) && Path.IsPathRooted(output), "Pass an absolute -pbSourceTowerReport path outside Assets.");
            output = Path.GetFullPath(output);
            Require(!output.StartsWith(Path.GetFullPath(Application.dataPath) + Path.DirectorySeparatorChar,
                StringComparison.Ordinal), "The receipt must be outside Assets.");
            var report = new ImportReport { mode = apply ? "IMPORT" : "READ_ONLY_PREFLIGHT" };
            try
            {
                Require(Sha(Disk(ModelPath)) == ModelSha, "The copied FBX differs from the reviewed owner-generated artifact.");
                var receipt = Path.GetFullPath(Path.Combine(Application.dataPath,
                    "../../art/blender/pb_source_l001_tower/REFERENCE_RECEIPT.json"));
                Require(Sha(receipt) == ReceiptSha, "The reference receipt is absent or has changed; re-review instead of importing.");
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
                Require(shader != null && shader.name == "PolarityBrawl/Aperture Masked Lit", "Approved aperture shader missing.");
                var protectedFiles = new[] { "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity",
                    "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity", ShaderPath };
                var protectedBefore = protectedFiles.ToDictionary(p => p, p => Sha(Disk(p)));
                // Validate all five targets before saving any world/definition.
                foreach (var id in Levels)
                {
                    var world = PrefabUtility.LoadPrefabContents(WorldPath(id));
                    try { ValidateWorld(world, id); }
                    finally { PrefabUtility.UnloadPrefabContents(world); }
                }
                CaptureModelDiagnostic(report, "BEFORE_IMPORT_SETTINGS");
                if (apply)
                {
                    ConfigureNewModelImport();
                    var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
                    CaptureModelDiagnostic(report, "AFTER_IMPORT_SETTINGS");
                    Require(model != null, "FBX model import failed.");
                    Require(model.GetComponentsInChildren<Rigidbody>(true).Length == 0 &&
                            model.GetComponentsInChildren<Collider>(true).Length == 0, "The art FBX must contain no physics.");
                    ValidateModel(model);
                    var mats = PrepareMaterials(shader);
                    foreach (var id in Levels) report.levels.Add(ReplaceTower(id, model, mats));
                }
                foreach (var path in protectedFiles)
                    Require(protectedBefore[path] == Sha(Disk(path)), "Protected file changed: " + path);
                report.status = "ПРОЙДЕНО";
                report.scope = apply ? "SAVED_ART_IMPORT_ONLY; RUNTIME_NOT_VERIFIED" : "INPUTS_ONLY; NO_WORLD_OR_DEFINITION_SAVED";
                report.material_paths = PaletteSrgb.Keys.Select(MaterialPath).ToArray();
            }
            catch (Exception ex) { report.status = "НЕ ПРОЙДЕНО"; report.error = ex.ToString(); throw; }
            finally
            {
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllText(output, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
                Debug.Log("PB_SOURCE_TOWER_IMPORT " + report.status + " " + output);
            }
        }

        private static RuntimeCollectibleBody ValidateWorld(GameObject world, string id)
        {
            var bodies = world.GetComponentsInChildren<RuntimeCollectibleBody>(true);
            Require(bodies.Length == 205 && world.GetComponentsInChildren<ArenaMicroScene>(true).Length == 11,
                id + ": expected existing 205 bodies / 11 groups.");
            var tower = bodies.Single(b => b.name == id + "_OBJECTIVE_TOWER");
            var definition = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(DefinitionPath(id));
            Require(definition != null && tower.Collectible != null && tower.Collectible.definition == definition,
                id + ": tower definition reference mismatch.");
            Require(tower.StableInstanceId == id + "-SOURCE-10-0" && definition.stableId == tower.StableInstanceId &&
                    definition.value == 80 && definition.semanticRole == "source-final-tower", id + ": identity/reward mismatch.");
            Require(tower.CapturePolicy == CapturePolicy.PhysicalAperture && tower.Body != null &&
                    tower.Body.useGravity && !tower.Body.isKinematic && tower.CargoCarrier == null, id + ": native physics mismatch.");
            Require(tower.GetComponentsInChildren<RuntimeCollectibleBody>(true).Length == 1 &&
                    tower.GetComponentsInChildren<Rigidbody>(true).Length == 1, id + ": unexpected nested body.");
            Require((tower.Body.constraints & RigidbodyConstraints.FreezePositionY) == 0, id + ": authored Y must remain free.");
            Require(tower.RequiredCaptureDiameterOverride >= Diameter + .119f &&
                    definition.requiredCaptureDiameter >= Diameter + .119f, id + ": capture gate must retain 18.12m.");
            Require(tower.GetComponent<DownloadedAssetPlacementMarker>() != null, id + ": provenance marker missing.");
            Require((tower.transform.parent.lossyScale - Vector3.one).magnitude < .0001f &&
                    Vector3.Dot(tower.transform.up, Vector3.up) > .99999f, id + ": tower requires an unscaled upright parent frame.");
            return tower;
        }

        private static void ValidateModel(GameObject model)
        {
            var filters = model.GetComponentsInChildren<MeshFilter>(true);
            var renderers = model.GetComponentsInChildren<MeshRenderer>(true);
            Require(filters.Length == 1 && renderers.Length == 1 && filters[0].sharedMesh != null,
                "Expected the reviewed single-mesh tower FBX.");
            var mesh = filters[0].sharedMesh;
            // Unity may split exported vertices at UV, normal and material seams.
            Require(mesh.isReadable && mesh.vertexCount >= 3296 && mesh.vertexCount <= 6536 * 3 &&
                    mesh.triangles.Length / 3 == 6536 && mesh.subMeshCount == PaletteSrgb.Count,
                "Imported mesh topology/material count differs from the reviewed artifact.");
            Require(renderers[0].sharedMaterials.Select(MaterialKey).Distinct().Count() == PaletteSrgb.Count,
                "The FBX must expose all eleven reviewed palette slots.");
            // The imported root can carry an exporter/axis rotation. Its TRS belongs to the model.
            var geometry = MeasureConvertedModel(model.transform);
            Require(Mathf.Abs(geometry.diameter - 11.3f) < .01f && Mathf.Abs(geometry.bounds.size.y - 122.452f) < .01f,
                "FBX unit/axis conversion differs from the reviewed 11.3m × 122.452m source: " +
                "convertedSize=" + geometry.bounds.size.ToString("F6") + "; diameter=" + geometry.diameter.ToString("F6") +
                "; rootEuler=" + model.transform.localEulerAngles.ToString("F6") + "; rootScale=" + model.transform.localScale.ToString("F6"));
        }

        private static void ConfigureNewModelImport()
        {
            var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
            Require(importer != null, "Expected a ModelImporter for the new FBX.");
            if (!importer.isReadable || importer.globalScale != 1f || importer.importAnimation ||
                importer.importCameras || importer.importLights || importer.addCollider ||
                !importer.bakeAxisConversion || !importer.useFileScale || importer.meshCompression != ModelImporterMeshCompression.Off)
            {
                importer.isReadable = true; importer.globalScale = 1f; importer.importAnimation = false;
                importer.importCameras = false; importer.importLights = false; importer.addCollider = false;
                // Unity docs: bake conversion into geometry instead of using root TRS for axis conversion.
                // https://docs.unity3d.com/6000.3/Documentation/ScriptReference/ModelImporter-bakeAxisConversion.html
                importer.bakeAxisConversion = true; importer.useFileScale = true;
                importer.meshCompression = ModelImporterMeshCompression.Off;
                importer.SaveAndReimport();
            }
        }

        private static Dictionary<string, Material> PrepareMaterials(Shader shader)
        {
            Require(QualitySettings.activeColorSpace == ColorSpace.Linear, "This palette is reviewed for the project's saved Linear color space.");
            EnsureFolder(MaterialFolder);
            var result = new Dictionary<string, Material>();
            foreach (var pair in PaletteSrgb)
            {
                var path = MaterialPath(pair.Key);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) { mat = new Material(shader) { name = pair.Key }; AssetDatabase.CreateAsset(mat, path); }
                // SetVector writes explicit linear shader input; avoids implicit Color/HDR/Gamma conversion.
                // https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Material.SetVector.html
                var linear = new Vector4(ToLinear(pair.Value.r), ToLinear(pair.Value.g), ToLinear(pair.Value.b), 1);
                if (!MaterialMatches(mat, shader, linear))
                {
                    mat.shader = shader;
                    mat.SetVector("_BaseColor", linear); mat.SetVector("_Color", linear);
                    mat.SetFloat("_Metallic", 0); mat.SetFloat("_Smoothness", .42f);
                    mat.SetFloat("_Surface", 0); mat.SetFloat("_AlphaClip", 0); mat.SetFloat("_ZWrite", 1);
                    mat.SetFloat("_SrcBlend", 1); mat.SetFloat("_DstBlend", 0);
                    mat.SetOverrideTag("RenderType", "Opaque"); mat.renderQueue = 2000;
                    EditorUtility.SetDirty(mat); AssetDatabase.SaveAssetIfDirty(mat);
                }
                result.Add(pair.Key, mat);
            }
            return result;
        }

        private static bool MaterialMatches(Material m, Shader shader, Vector4 color) => m.shader == shader &&
            (m.GetVector("_BaseColor") - color).sqrMagnitude < 1e-12f && (m.GetVector("_Color") - color).sqrMagnitude < 1e-12f &&
            m.GetFloat("_Metallic") == 0 && m.GetFloat("_Smoothness") == .42f && m.GetFloat("_Surface") == 0 &&
            m.GetFloat("_AlphaClip") == 0 && m.GetFloat("_ZWrite") == 1 && m.GetFloat("_SrcBlend") == 1 &&
            m.GetFloat("_DstBlend") == 0 && m.GetTag("RenderType", false) == "Opaque" && m.renderQueue == 2000;

        private static LevelReceipt ReplaceTower(string id, GameObject model, Dictionary<string, Material> materials)
        {
            var path = WorldPath(id);
            var world = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var tower = ValidateWorld(world, id);
                var body = tower.Body;
                var authoring = tower.Collectible;
                var definition = authoring.definition;
                var marker = tower.GetComponent<DownloadedAssetPlacementMarker>();
                var outsideBefore = OutsideTowerDigest(world, tower.transform);
                var position = tower.transform.position;
                var rotation = tower.transform.rotation;
                var mass = body.mass;
                var gate = tower.RequiredCaptureDiameterOverride;
                var stableId = tower.StableInstanceId;
                var identity = DefinitionIdentity(definition);
                var existing = tower.transform.Find(CanonicalName);
                var changed = !IsCurrent(tower, existing, marker, definition, materials);
                if (changed)
                {
                    Require(tower.GetComponentsInChildren<Renderer>(true).All(r => r is MeshRenderer), id + ": unexpected animated/effect visual.");
                    var oldColliders = tower.GetComponentsInChildren<Collider>(true);
                    Require(oldColliders.All(c => c.attachedRigidbody == body), id + ": foreign collider under tower.");
                    var physics = oldColliders.FirstOrDefault(c => c.enabled && !c.isTrigger)?.sharedMaterial;
                    var contactOffset = oldColliders.FirstOrDefault(c => c.enabled && !c.isTrigger)?.contactOffset ?? .01f;
                    // Retire only copied visual components. No legacy source asset or world object is deleted.
                    foreach (var r in tower.GetComponentsInChildren<Renderer>(true)) Object.DestroyImmediate(r);
                    foreach (var f in tower.GetComponentsInChildren<MeshFilter>(true)) Object.DestroyImmediate(f);
                    foreach (var c in oldColliders) Object.DestroyImmediate(c);
                    if (existing != null) Object.DestroyImmediate(existing.gameObject);
                    tower.transform.localScale = Vector3.one;
                    var visual = (GameObject)PrefabUtility.InstantiatePrefab(model, tower.transform);
                    visual.name = CanonicalName;
                    visual.transform.localPosition = Vector3.zero;
                    visual.transform.localRotation = model.transform.localRotation;
                    visual.transform.localScale = model.transform.localScale;
                    foreach (var r in visual.GetComponentsInChildren<MeshRenderer>(true))
                        r.sharedMaterials = r.sharedMaterials.Select(m => materials[MaterialKey(m)]).ToArray();
                    var geometry = Measure(tower.transform);
                    Require(geometry.diameter > .01f, id + ": empty circular footprint.");
                    var uniform = Diameter / geometry.diameter;
                    visual.transform.localScale *= uniform;
                    geometry = Measure(tower.transform);
                    visual.transform.localPosition -= new Vector3(geometry.bounds.center.x, geometry.bounds.min.y, geometry.bounds.center.z);
                    geometry = Measure(tower.transform);
                    Require(Mathf.Abs(geometry.diameter - Diameter) < .001f && geometry.bounds.size.y > 194f &&
                            geometry.bounds.size.y < 196f && Mathf.Abs(geometry.bounds.min.y) < .001f,
                            id + ": normalized geometry differs from the reviewed reconstruction.");
                    var capsule = tower.gameObject.AddComponent<CapsuleCollider>();
                    capsule.direction = 1; capsule.radius = Diameter * .5f; capsule.height = geometry.bounds.size.y;
                    capsule.center = geometry.bounds.center; capsule.sharedMaterial = physics; capsule.contactOffset = contactOffset;
                    capsule.isTrigger = false; capsule.enabled = true;
                    body.constraints |= RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
                    definition.normalizedDimensions = geometry.bounds.size;
                    definition.effectiveSize = geometry.diameter;
                    definition.balanceRationale = "Owner-generated U13 cylindrical tower; diameter18m, height/tier count inferred. " +
                        "Native physical capture, reward80HU and existing18.12m gate unchanged. Rounded Capsule proxy, not original collider evidence.";
                    tower.Configure(stableId, CapturePolicy.PhysicalAperture, body, authoring, gate);
                    tower.ConfigureAuthoredWorldCullingExtent(geometry.bounds.size.magnitude * .5f + .15f);
                    marker.Configure(marker.Ordinal, GeneratedPackage, AssetDatabase.AssetPathToGUID(ModelPath), ModelPath, model,
                        marker.RouteMicroScene, marker.ArtZone, marker.PlacementRole, marker.SemanticCluster, marker.CompositionLayer,
                        position, rotation.eulerAngles.y, position, visual.transform.localEulerAngles, visual.transform.localPosition.y,
                        uniform, gate, geometry.bounds.size, materials.Select(p => p.Key + "=>" + MaterialPath(p.Key)).ToArray());
                    foreach (var receipt in tower.GetComponentsInChildren<CuratedSourceReceipt>(true)) ConfigureReceipt(receipt, visual.transform.localEulerAngles);
                    ConfigureReceipt(tower.GetComponent<CuratedSourceReceipt>() ?? tower.gameObject.AddComponent<CuratedSourceReceipt>(), visual.transform.localEulerAngles);
                }
                var measured = Measure(tower.transform);
                Require(OutsideTowerDigest(world, tower.transform) == outsideBefore, id + ": unrelated content changed.");
                Require(DefinitionIdentity(definition) == identity && tower.StableInstanceId == stableId &&
                        tower.Body == body && body.mass == mass && tower.transform.position == position &&
                        tower.transform.rotation == rotation, id + ": body/reward/spawn identity changed.");
                Require(IsCurrent(tower, tower.transform.Find(CanonicalName), marker, definition, materials), id + ": canonical postcondition failed.");
                ValidateWorld(world, id);
                if (changed)
                {
                    EditorUtility.SetDirty(definition); AssetDatabase.SaveAssetIfDirty(definition);
                    PrefabUtility.SaveAsPrefabAsset(world, path, out var saved);
                    Require(saved, id + ": prefab save failed.");
                }
                return new LevelReceipt { level = id, stable_id = stableId, status = "ПРОЙДЕНО", bodies = 205, groups = 11,
                    reward_half_units = definition.value, spawn = position, bounds_size = measured.bounds.size,
                    measured_circular_diameter = measured.diameter, outside_content_sha256 = outsideBefore,
                    capsule_radius = 9, capsule_height = measured.bounds.size.y, capture_gate = gate,
                    inferred_height = true, changed = changed, constraints = body.constraints.ToString(),
                    prefab_sha256 = Sha(Disk(path)), definition_sha256 = Sha(Disk(DefinitionPath(id))) };
            }
            finally { PrefabUtility.UnloadPrefabContents(world); }
        }

        private static bool IsCurrent(RuntimeCollectibleBody tower, Transform visual, DownloadedAssetPlacementMarker marker,
            CollectibleDefinitionAsset definition, Dictionary<string, Material> materials)
        {
            if (visual == null || marker.SourceAssetPath != ModelPath || marker.PackageId != GeneratedPackage ||
                marker.SourceGuid != AssetDatabase.AssetPathToGUID(ModelPath) || marker.SourcePrefab == null ||
                AssetDatabase.GetAssetPath(marker.SourcePrefab) != ModelPath ||
                Quaternion.Angle(Quaternion.Euler(marker.SourceVisualLocalEuler), visual.localRotation) > .001f) return false;
            var receipts = tower.GetComponentsInChildren<CuratedSourceReceipt>(true);
            if (tower.GetComponent<CuratedSourceReceipt>() == null || receipts.Any(r => r.Provider != "OWNER_GENERATED_REFERENCE_MODEL" ||
                r.SourceAssetPath != ModelPath || r.ReferenceDecision != ReceiptDecision() ||
                Quaternion.Angle(Quaternion.Euler(r.SourceAxisCorrectionEuler), visual.localRotation) > .001f)) return false;
            var geometry = Measure(tower.transform);
            var colliders = tower.GetComponentsInChildren<Collider>(true);
            if (colliders.Length != 1 || !(colliders[0] is CapsuleCollider c) || !c.enabled || c.isTrigger || c.direction != 1 ||
                Mathf.Abs(c.radius-9) > .001f || Mathf.Abs(c.height-geometry.bounds.size.y) > .001f ||
                (c.center-geometry.bounds.center).magnitude > .001f || Mathf.Abs(geometry.diameter-Diameter) > .001f ||
                (definition.normalizedDimensions-geometry.bounds.size).magnitude > .001f ||
                Mathf.Abs(definition.effectiveSize-Diameter) > .001f || tower.transform.localScale != Vector3.one ||
                geometry.bounds.size.y < 194f || geometry.bounds.size.y > 196f || Mathf.Abs(geometry.bounds.min.y) > .001f) return false;
            var freeze = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            if ((tower.Body.constraints & freeze) != freeze) return false;
            var filters = tower.GetComponentsInChildren<MeshFilter>(true);
            var renderers = tower.GetComponentsInChildren<MeshRenderer>(true);
            return filters.Length == 1 && renderers.Length == 1 && AssetDatabase.GetAssetPath(filters[0].sharedMesh) == ModelPath &&
                renderers.All(r => r.transform.IsChildOf(visual) && r.sharedMaterials.Length == PaletteSrgb.Count &&
                r.sharedMaterials.All(m => m != null && materials.TryGetValue(m.name, out var expected) && m == expected));
        }

        private static Geometry Measure(Transform root)
        {
            var points = root.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null)
                .SelectMany(f => f.sharedMesh.vertices.Select(v => root.InverseTransformPoint(f.transform.TransformPoint(v)))).ToArray();
            return MeasurePoints(points);
        }
        private static Geometry MeasureConvertedModel(Transform root) => MeasurePoints(root.GetComponentsInChildren<MeshFilter>(true)
            .Where(f => f.sharedMesh != null).SelectMany(f => f.sharedMesh.vertices.Select(v => f.transform.TransformPoint(v))).ToArray());
        private static Geometry MeasurePoints(Vector3[] points)
        {
            Require(points.Length > 0 && points.All(p => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z)), "Invalid model vertices.");
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var p in points) bounds.Encapsulate(p);
            var center = new Vector2(bounds.center.x, bounds.center.z);
            // Radial vertex envelope, never sqrt(AABB.x² + AABB.z²).
            var radius = Mathf.Sqrt(points.Max(p => (new Vector2(p.x,p.z)-center).sqrMagnitude));
            return new Geometry { bounds = bounds, diameter = radius * 2 };
        }

        private static void CaptureModelDiagnostic(ImportReport report, string stage)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
            Require(model != null && importer != null, "FBX model/importer absent during diagnostic: " + stage);
            var filters = model.GetComponentsInChildren<MeshFilter>(true);
            var diagnostic = new ModelDiagnostic
            {
                stage = stage, global_scale = importer.globalScale, file_scale = importer.fileScale,
                use_file_scale = importer.useFileScale, bake_axis_conversion = importer.bakeAxisConversion,
                importer_readable = importer.isReadable, root_local_position = model.transform.localPosition,
                root_local_euler = model.transform.localEulerAngles, root_local_rotation = model.transform.localRotation,
                root_local_scale = model.transform.localScale, root_lossy_scale = model.transform.lossyScale,
                meshes = filters.Select(f => new MeshDiagnostic { name = f.name,
                    local_position = f.transform.localPosition, local_euler = f.transform.localEulerAngles,
                    local_scale = f.transform.localScale, lossy_scale = f.transform.lossyScale,
                    mesh_bounds = f.sharedMesh != null ? f.sharedMesh.bounds : default,
                    vertices = f.sharedMesh != null ? f.sharedMesh.vertexCount : 0,
                    readable = f.sharedMesh != null && f.sharedMesh.isReadable }).ToArray()
            };
            diagnostic.vertex_measurement_available = filters.Length > 0 && filters.All(f => f.sharedMesh != null && f.sharedMesh.isReadable);
            if (diagnostic.vertex_measurement_available)
            {
                var local = Measure(model.transform); var converted = MeasureConvertedModel(model.transform);
                diagnostic.root_local_bounds = local.bounds; diagnostic.root_local_diameter = local.diameter;
                diagnostic.converted_bounds = converted.bounds; diagnostic.converted_diameter = converted.diameter;
                diagnostic.root_local_size = local.bounds.size; diagnostic.converted_size = converted.bounds.size;
            }
            report.model_diagnostics.Add(diagnostic);
            Debug.Log("PB_SOURCE_TOWER_MODEL_DIAGNOSTIC " + JsonUtility.ToJson(diagnostic));
        }

        private static string OutsideTowerDigest(GameObject world, Transform tower)
        {
            var content = new StringBuilder();
            foreach (var t in world.GetComponentsInChildren<Transform>(true))
            {
                if (t == tower || t.IsChildOf(tower)) continue;
                foreach (var component in t.GetComponents<Component>())
                    if (component != null) content.Append(component.GetType().FullName).Append(EditorJsonUtility.ToJson(component));
                var authoring = t.GetComponent<CollectibleAuthoring>();
                if (authoring != null && authoring.definition != null) content.Append(EditorJsonUtility.ToJson(authoring.definition));
            }
            return ShaBytes(Encoding.UTF8.GetBytes(content.ToString()));
        }
        private static string DefinitionIdentity(CollectibleDefinitionAsset d) => string.Join("|", d.stableId, d.value,
            d.mass, d.tier, d.collectibleClass, d.semanticRole, d.semanticClass, d.hierarchyRank,
            d.requiredCaptureDiameter, d.placementClearanceRadius, d.wrapperPrefab, d.workshopUseDefinitionBalance);
        private static void ConfigureReceipt(CuratedSourceReceipt r, Vector3 sourceEuler) => r.Configure("OWNER_GENERATED_REFERENCE_MODEL", ModelPath, ReceiptDecision(), sourceEuler);
        private static string ReceiptDecision() => "U13/4mU58Cw3xQY; mediaSHA="+MediaSha+"; owner-approved Max generation; receiptSHA="+ReceiptSha+
            "; meters/tier count inferred; Unity axis conversion baked, imported root rotation/scale retained; no measured original visual-parity claim";
        private static string MaterialKey(Material m)
        {
            Require(m != null, "FBX material slot is empty.");
            var key = m.name.Replace(" (Instance)", string.Empty);
            Require(PaletteSrgb.ContainsKey(key), "Unreviewed FBX material: " + key);
            return key;
        }
        private static float ToLinear(float c) => c <= .04045f ? c/12.92f : Mathf.Pow((c+.055f)/1.055f,2.4f);
        private static string MaterialPath(string key) => MaterialFolder + "/" + key + ".mat";
        private static string WorldPath(string id) => WorldFolder + "/Source" + id + "_World.prefab";
        private static string DefinitionPath(string id) => DefinitionFolder + "/" + id + "-SOURCE-10-0.asset";
        private static string Disk(string path) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", path));
        private static string Sha(string path) => ShaBytes(File.ReadAllBytes(path));
        private static string ShaBytes(byte[] data) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant(); }
        private static string Arg(string key) { var args=Environment.GetCommandLineArgs(); var i=Array.IndexOf(args,key); return i>=0 && i+1<args.Length ? args[i+1] : null; }
        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent=Path.GetDirectoryName(path).Replace('\\','/'); EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
        private struct Geometry { public Bounds bounds; public float diameter; }
        [Serializable] private sealed class ImportReport
        {
            public string mode, status, scope, error;
            public string source = ModelPath, source_sha256 = ModelSha, reference_receipt_sha256 = ReceiptSha;
            public string[] material_paths;
            public List<LevelReceipt> levels = new List<LevelReceipt>();
            public List<ModelDiagnostic> model_diagnostics = new List<ModelDiagnostic>();
        }
        [Serializable] private sealed class ModelDiagnostic
        {
            public string stage;
            public float global_scale, file_scale, root_local_diameter, converted_diameter;
            public bool use_file_scale, bake_axis_conversion, importer_readable, vertex_measurement_available;
            public Vector3 root_local_position, root_local_euler, root_local_scale, root_lossy_scale, root_local_size, converted_size;
            public Quaternion root_local_rotation;
            public Bounds root_local_bounds, converted_bounds;
            public MeshDiagnostic[] meshes;
        }
        [Serializable] private sealed class MeshDiagnostic
        {
            public string name;
            public Vector3 local_position, local_euler, local_scale, lossy_scale;
            public Bounds mesh_bounds;
            public int vertices;
            public bool readable;
        }
        [Serializable] private sealed class LevelReceipt
        {
            public string level, stable_id, status, outside_content_sha256, constraints, prefab_sha256, definition_sha256;
            public int bodies, groups, reward_half_units;
            public Vector3 spawn, bounds_size;
            public float measured_circular_diameter, capsule_radius, capsule_height, capture_gate;
            public bool inferred_height, changed;
        }
    }
}
#endif
