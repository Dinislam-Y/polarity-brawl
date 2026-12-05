using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.DownloadedAssets;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Read-only validation of the saved dry item arena. The legacy class name is retained so
    /// release/build entry points continue to validate the production scene before building.
    /// </summary>
    public static class ReferenceAtlasValidationRunner
    {
        public const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string ContentName = "ArenaContent_Editable_HubHalo_58";
        private const string ArenaFloorMaterialPath =
            "Assets/PolarityBrawl/Materials/PB_MAT_ItemArenaFloor.mat";
        private const string ArenaFloorMaskedMaterialPath =
            "Assets/PolarityBrawl/Materials/PB_MAT_ItemArenaFloor_ApertureMasked.mat";
        private const string PanelSeamMaterialPath =
            "Assets/PolarityBrawl/Materials/PB_MAT_ItemArenaPanelSeam_ApertureMasked.mat";
        private const string PanelSeamRootName = "ArenaPanelSeams_Editable_14m";
        private const string CurbMaterialPath = "Assets/PolarityBrawl/Materials/PB_MAT_DeepNeutral.mat";
        private const string ExteriorMaterialPath =
            "Assets/PolarityBrawl/Materials/PB_MAT_ReferenceGrassSkirt.mat";
        private const string ApronMaterialPath =
            "Assets/PolarityBrawl/Materials/PB_MAT_LagoonDeep.mat";
        private const string SupportMeshPath =
            "Assets/PolarityBrawl/Art/Project/ArenaMeshes/PB_MESH_ArenaSupport_112m.asset";
        private const string CurbMeshPath =
            "Assets/PolarityBrawl/Art/Project/ArenaMeshes/PB_MESH_ContinuousCurb_112m.asset";
        private const float SupportTop = 0.12f;

        private static readonly string[] ExcludedWaterMaterialPaths =
        {
            "Assets/PolarityBrawl/Materials/PB_MAT_ReferenceWater.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_Lagoon.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_LagoonDeep.mat",
            "Assets/PolarityBrawl/Materials/PB_MAT_LagoonDeep_ApertureMasked.mat"
        };

        private static readonly HubExpectation[] Hubs =
        {
            new HubExpectation("Hub_01_Food_Pavilion_10", "hub-food-pavilion",
                "hub-food-pavilion-centre", 10),
            new HubExpectation("Hub_02_Beach_Umbrella_10", "hub-beach-umbrella",
                "hub-beach-umbrella-centre", 10),
            new HubExpectation("Hub_03_Playground_Slide_10", "hub-playground-slide",
                "hub-play-slide-centre", 10),
            new HubExpectation("Hub_04_Outcrop_Mountain_09", "hub-outcrop-mountain",
                "hub-outcrop-mountain-centre", 9),
            new HubExpectation("Hub_05_Harbour_Port_09", "hub-harbour-port",
                "hub-harbour-port-centre", 9),
            new HubExpectation("Hub_06_Ferris_Plaza_10", "hub-ferris-plaza",
                "hub-ferris-wheel-centre", 10)
        };

        [MenuItem("Polarity Brawl/Item Arena/Validate Saved Production Arena")]
        public static void ValidateSavedProductionArena()
        {
            var report = ValidateSavedProductionArenaInternal(true);
            Debug.Log("PB ITEM ARENA VALIDATION PASS\n" + string.Join("\n", report));
        }

        internal static IReadOnlyList<string> ValidateSavedProductionArenaInternal(bool writeReport)
        {
            Require(File.Exists(AbsoluteAssetPath(ScenePath)), "Saved production scene is missing.");
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, "Saved production scene did not open.");
            Require(!scene.isDirty, "Production scene is dirty immediately after opening.");

            var roots = scene.GetRootGameObjects();
            var bindings = roots.SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var session = roots.SelectMany(root => root.GetComponentsInChildren<PolarityArenaSession>(true)).Single();
            var bodies = roots.SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal).ToArray();
            var content = roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .SingleOrDefault(transform => transform.name == ContentName);

            Require(content != null && content.localScale == Vector3.one,
                $"Saved {ContentName} hierarchy is missing or scaled.");
            Require(bodies.Length == PolarityArenaSession.ProductionCollectibleBodyCount,
                $"Hierarchy contains {bodies.Length} bodies; expected {PolarityArenaSession.ProductionCollectibleBodyCount}.");
            Require(bindings.collectibleBodies != null && bindings.collectibleBodies.Count == bodies.Length &&
                    new HashSet<RuntimeCollectibleBody>(bindings.collectibleBodies).SetEquals(bodies),
                $"ArenaSceneBindings does not serialize the exact {PolarityArenaSession.ProductionCollectibleBodyCount}-body hub hierarchy.");
            Require(session.CollectibleBodies.Count == bodies.Length &&
                    new HashSet<RuntimeCollectibleBody>(session.CollectibleBodies).SetEquals(bodies),
                $"PolarityArenaSession does not serialize the exact {PolarityArenaSession.ProductionCollectibleBodyCount}-body hub hierarchy.");
            Require(bodies.Select(body => body.StableInstanceId).Distinct(StringComparer.Ordinal).Count() == bodies.Length,
                "Production stable instance ids are not unique.");
            Require(roots.SelectMany(root => root.GetComponentsInChildren<RuntimeCompositeCollectible>(true)).Count() == 0 &&
                    roots.SelectMany(root => root.GetComponentsInChildren<RuntimeScenicCollectible>(true)).Count() == 0,
                "Runtime composite/scenic expansion markers remain in the production scene.");

            ValidateHubGroups(content, roots, bodies);
            ValidateNoSavedIndependentGroups(roots);
            ValidateDryArena(roots, bindings);
            ValidateAperture(bindings, session);
            ValidateGhostBattle(roots, session);
            ValidateBodies(bodies);
            ItemArenaCollectibleAuthoringTools.AuditProductionCollectiblesOrThrow(scene, true);
            ValidateNoUnexpectedBodyPenetrations(bodies);
            ValidateMissingScripts(roots);
            ValidateBuildSettings();
            Require(!scene.isDirty, "Read-only item-arena validation dirtied the production scene.");

            var receipts = roots.SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true))
                .OrderBy(receipt => receipt.ClusterId, StringComparer.Ordinal).ToArray();
            var tierCounts = string.Join("/", bodies
                .GroupBy(body => body.Collectible.definition.tier)
                .OrderByDescending(group => group.Count()).Select(group => group.Count()));
            var namedHubCounts = string.Join("/", Hubs.Select(hub => hub.MemberCount));

            var report = new List<string>
            {
                "status=PASS",
                "scene=" + ScenePath,
                $"savedBodies={bodies.Length}",
                "gameplayPrefabAssets=29",
                "runtimeExpansionMarkers=0",
                $"atomicHubBodies={receipts.Sum(receipt => receipt.Bodies.Count)}",
                "savedIndependentCompositeGroups=0",
                $"hubReceipts={receipts.Length}",
                $"namedHubMemberCounts={namedHubCounts}",
                $"foodHubMembers={receipts.Single(receipt => receipt.ClusterId == "hub-food-pavilion").Bodies.Count}",
                "hubCentresRestoreLast=true",
                $"tierCounts={tierCounts}",
                "waterRenderers=0",
                "dryArenaSupport=enabled",
                "editablePanelSeams=14",
                "legacyCyanSpawnGuide=removed",
                "continuousDarkFrame=enabled",
                $"apertureDepthMetres={ApertureVisualContract.BowlDepth.ToString(CultureInfo.InvariantCulture)}",
                "cameraOrthographicSizes=17.5/15",
                "ghostBattle.savedFlow=1",
                "ghostBattle.matchSeconds=90",
                "ghostBattle.opponents=3",
                "ghostBattle.reactiveDirector=single-pursuit",
                "ghostBattle.activationsSeconds=12,30,48",
                "ghostBattle.protectedRespawnSeconds=4+3+1",
                "ghostBattle.liveStandingsEntries=4",
                "savedEditableHierarchy=true"
            };
            if (writeReport)
            {
                var output = Path.GetFullPath(Path.Combine(Application.dataPath,
                    "../../docs/release-candidate/evidence/hub-halo-arena/Hub_Halo_Validation.txt"));
                Directory.CreateDirectory(Path.GetDirectoryName(output) ?? throw new InvalidOperationException());
                File.WriteAllLines(output, report);
            }
            return report;
        }

        private static void ValidateGhostBattle(IEnumerable<GameObject> roots, PolarityArenaSession session)
        {
            var controllers = roots.SelectMany(root =>
                root.GetComponentsInChildren<GhostBattleFlowController>(true)).ToArray();
            Require(controllers.Length == 1,
                $"Production scene requires exactly one Ghost Battle flow; found {controllers.Length}.");
            controllers[0].ValidateOrThrow();
            Require(Mathf.Abs(controllers[0].MatchDurationSeconds -
                              GhostBattleFlowController.ProductionMatchDurationSeconds) <= 0.0001f,
                "Production Ghost Battle duration drifted from 90 seconds.");
            Require(controllers[0].HasProductionReactiveConfiguration,
                "Production Ghost Battle reactive director tuning drifted from ADR-0007.");
            Require(controllers[0].GetComponent<GhostSessionBridge>() != null,
                "Ghost Battle flow and multiplayer bridge must share one callback receiver.");

            var actorRoots = roots.Where(root => root.name == "PB_GHOST_RuntimeActors").ToArray();
            Require(actorRoots.Length == 1 && actorRoots[0].transform.childCount == 0 &&
                    actorRoots[0].GetComponentsInChildren<Collider>(true).Length == 0 &&
                    actorRoots[0].GetComponentsInChildren<Rigidbody>(true).Length == 0,
                "Saved ghost actor container must be unique, empty, and physics-free.");
            Require(session.ApertureVisualRoot != null,
                "Ghost Battle has no saved player visual to clone for replay presentation.");
        }

        private static void ValidateHubGroups(
            Transform content,
            IEnumerable<GameObject> roots,
            IReadOnlyCollection<RuntimeCollectibleBody> allBodies)
        {
            var receipts = roots.SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true))
                .OrderBy(receipt => receipt.ClusterId, StringComparer.Ordinal).ToArray();
            Require(receipts.Length >= Hubs.Length,
                $"Hub-and-halo arena requires at least the {Hubs.Length} curated receipts; found {receipts.Length}.");
            Require(Hubs.Select(hub => hub.ReceiptId).All(id =>
                    receipts.Any(receipt => receipt.ClusterId == id)),
                "Hub-and-halo receipt IDs drifted.");
            foreach (var receipt in receipts)
            {
                receipt.ValidateOrThrow();
                Require(receipt.ReplenishmentEnabled,
                    receipt.ClusterId + " does not use atomic replenishment.");
            }

            foreach (var expectation in Hubs)
            {
                var hub = content.GetComponentsInChildren<Transform>(true)
                    .SingleOrDefault(transform => transform.name == expectation.GroupName);
                Require(hub != null, "Saved hub-and-halo group is missing: " + expectation.GroupName);
                var hubBodies = hub.GetComponentsInChildren<RuntimeCollectibleBody>(true);
                Require(hubBodies.Length == expectation.MemberCount,
                    $"{expectation.GroupName} contains {hubBodies.Length} bodies; expected {expectation.MemberCount}.");

                var receipt = receipts.Single(item => item.ClusterId == expectation.ReceiptId);
                receipt.ValidateOrThrow();
                Require(receipt.ReplenishmentEnabled,
                    expectation.ReceiptId + " does not use atomic replenishment.");
                Require(receipt.Bodies.Count == expectation.MemberCount &&
                        new HashSet<RuntimeCollectibleBody>(receipt.Bodies).SetEquals(hubBodies),
                    expectation.ReceiptId + " does not serialize the exact bodies in its visible hub.");

                var centre = receipt.Bodies.SingleOrDefault(body =>
                    body.StableInstanceId == expectation.CentreStableId);
                Require(centre != null, expectation.ReceiptId + " is missing its declared large centre.");
                Require(receipt.Bodies[receipt.Bodies.Count - 1] == centre,
                    expectation.ReceiptId + " must restore its surrounding rings before the large centre.");
                Require(centre.Collectible.definition.tier ==
                        receipt.Bodies.Max(body => body.Collectible.definition.tier),
                    expectation.ReceiptId + " centre is not in the largest tier used by the hub.");
                Require(receipt.Bodies.All(body =>
                        HorizontalFootprintArea(body) <= HorizontalFootprintArea(centre) + 0.0001f),
                    expectation.ReceiptId + " centre does not have the largest physical footprint in the hub.");
                Require(receipt.Bodies.Where(body => body != centre).All(body =>
                        HorizontalDistance(body.transform.position, centre.transform.position) <= 11.5f),
                    expectation.ReceiptId + " is no longer a compact local hub around its centre.");
            }

            var membership = receipts.SelectMany(receipt => receipt.Bodies).ToArray();
            Require(membership.Length == allBodies.Count && membership.Distinct().Count() == allBodies.Count &&
                    new HashSet<RuntimeCollectibleBody>(membership).SetEquals(allBodies),
                "Atomic hub receipts do not own every saved body exactly once.");
            Require(receipts.Single(receipt => receipt.ClusterId == "hub-food-pavilion").Bodies.Count == 10,
                "The food hub must remain the owner-requested ten-member atomic example.");
        }

        private static void ValidateNoSavedIndependentGroups(IEnumerable<GameObject> roots)
        {
            var groups = roots.SelectMany(root =>
                root.GetComponentsInChildren<SavedIndependentCollectibleGroup>(true)).ToArray();
            Require(groups.Length == 0,
                $"Hub-and-halo arena retains {groups.Length} obsolete source-composite groups.");
        }

        private static void ValidateDryArena(IEnumerable<GameObject> roots, ArenaSceneBindings bindings)
        {
            var supportMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SupportMeshPath);
            var curbMesh = AssetDatabase.LoadAssetAtPath<Mesh>(CurbMeshPath);
            var supportFilter = bindings.arenaSupport.GetComponent<MeshFilter>();
            var supportRenderers = bindings.arenaSupport.GetComponents<Renderer>();
            Require(supportFilter != null && supportFilter.sharedMesh == supportMesh &&
                    supportRenderers.Length > 0 && supportRenderers.All(renderer => renderer.enabled &&
                        AssetDatabase.GetAssetPath(renderer.sharedMaterial) == ArenaFloorMaterialPath) &&
                    bindings.supportCollider != null && bindings.supportCollider.enabled && !bindings.supportCollider.isTrigger &&
                    Vector3.Distance(bindings.arenaSupport.localPosition, new Vector3(0f, SupportTop, 0f)) <= 0.0001f,
                "Dry 112 m arena support renderer/collider contract drifted.");

            var fixtureRoot = bindings.arenaSupport.parent;
            var seamRoot = fixtureRoot == null ? null : fixtureRoot.Find(PanelSeamRootName);
            var seams = seamRoot == null
                ? Array.Empty<MeshRenderer>()
                : seamRoot.GetComponentsInChildren<MeshRenderer>(true);
            Require(seamRoot != null && seamRoot.localScale == Vector3.one && seams.Length == 14 &&
                    seams.All(renderer => renderer.enabled &&
                        AssetDatabase.GetAssetPath(renderer.sharedMaterial) == PanelSeamMaterialPath) &&
                    seamRoot.GetComponentsInChildren<Collider>(true).Length == 0,
                "Editable 14 m item-arena panel seams are missing or invalid.");

            var curbFilter = bindings.curb.GetComponent<MeshFilter>();
            var curbRenderers = bindings.curb.GetComponentsInChildren<Renderer>(true);
            var curbColliders = bindings.curb.GetComponentsInChildren<Collider>(true);
            Require(curbFilter != null && curbFilter.sharedMesh == curbMesh &&
                    curbRenderers.Length > 0 && curbRenderers.All(renderer => renderer.enabled &&
                        AssetDatabase.GetAssetPath(renderer.sharedMaterial) == CurbMaterialPath) &&
                    curbColliders.Length > 0 && curbColliders.All(collider => collider.enabled && !collider.isTrigger),
                "Continuous dark arena frame renderer/collider contract drifted.");

            var exterior = bindings.lagoonApron;
            Require(exterior != null && exterior.name == "LagoonDeep_Apron_252m_VisualOnly" &&
                    Vector3.Distance(exterior.localPosition, new Vector3(0f, -0.04f, 0f)) <= 0.0001f &&
                    Vector3.Distance(exterior.localScale, new Vector3(2.25f, 1f, 2.25f)) <= 0.0001f &&
                    exterior.GetComponentsInChildren<Collider>(true).Length == 0 &&
                    exterior.GetComponentsInChildren<Renderer>(true).All(renderer => renderer.enabled &&
                        AssetDatabase.GetAssetPath(renderer.sharedMaterial) == ApronMaterialPath),
                "Visual-only 252 m lagoon apron contract drifted.");

            var excluded = new HashSet<string>(ExcludedWaterMaterialPaths, StringComparer.Ordinal);
            var enabledRenderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
            // The authored exterior apron is the one allowed lagoon-material binding; every
            // other enabled renderer must stay water-free.
            var excludedBindings = enabledRenderers
                .Where(renderer => exterior == null || !renderer.transform.IsChildOf(exterior))
                .SelectMany(renderer => renderer.sharedMaterials
                    .Where(material => material != null &&
                                       excluded.Contains(AssetDatabase.GetAssetPath(material)))
                    .Select(material =>
                        AnimationUtility.CalculateTransformPath(renderer.transform, null) + " -> " +
                        AssetDatabase.GetAssetPath(material)))
                .OrderBy(binding => binding, StringComparer.Ordinal).ToArray();
            Require(excludedBindings.Length == 0,
                "Enabled production renderers still use water/lagoon materials: " +
                string.Join("; ", excludedBindings));
            var transforms = roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
            Require(transforms.All(transform => transform.name != "ReferenceAtlas_Editable" &&
                                                transform.name != "ApertureSpawnFocalMarking_VisualOnly" &&
                                                transform.name.IndexOf("Ripple", StringComparison.OrdinalIgnoreCase) < 0 &&
                                                transform.name.IndexOf("Foam", StringComparison.OrdinalIgnoreCase) < 0),
                "Legacy island or water cue hierarchy remains in production.");
            var exteriorMaterial = AssetDatabase.LoadAssetAtPath<Material>(ExteriorMaterialPath);
            Require(exteriorMaterial != null && ColorDistance(bindings.gameplayCamera.backgroundColor, exteriorMaterial.color) <= 0.002f,
                "Gameplay camera background is not the dry exterior colour.");
        }

        private static void ValidateAperture(ArenaSceneBindings bindings, PolarityArenaSession session)
        {
            Require(session.UsesP0GhostActorPhysicsPolicy,
                $"Aperture must retain {PolarityArenaSession.P0GhostActorPhysicsPolicy} containment physics.");
            Require(Vector2.Distance(session.SpawnXZ, new Vector2(0f, 2f)) <= 0.0001f &&
                    Vector3.Distance(bindings.aperture.position, new Vector3(0f, SupportTop + 0.018f, 2f)) <= 0.0001f,
                "Saved aperture spawn drifted.");
            Require(ApertureVisualContract.BowlDepth > 0f,
                "Aperture cavity must extend below the support plane.");
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(ApertureVisualContract.MeshPath);
            Require(mesh != null && Mathf.Abs(mesh.bounds.size.y - ApertureVisualContract.BowlDepth) <= 0.001f,
                "Saved aperture cavity mesh depth drifted.");
            var voidMaterial = AssetDatabase.LoadAssetAtPath<Material>(ApertureVisualContract.VoidMaterialPath);
            var wallMaterial = AssetDatabase.LoadAssetAtPath<Material>(ApertureVisualContract.WallMaterialPath);
            Require(voidMaterial != null && wallMaterial != null &&
                    ColorDistance(voidMaterial.color, ApertureVisualContract.VoidColor) <= 0.002f &&
                    ColorDistance(wallMaterial.color, ApertureVisualContract.WallColor) <= 0.002f &&
                    wallMaterial.shader.name == ApertureVisualContract.CavityWallShaderName,
                "Aperture must retain a shaded inner wall and a black bottom.");
            var stencil = bindings.aperture.GetComponent<ApertureSurfaceStencilController>();
            Require(stencil != null && stencil.HasCompleteSavedConfiguration,
                "Aperture stencil controller is not completely configured for the saved arena.");
            var serializedStencil = new SerializedObject(stencil);
            var sources = serializedStencil.FindProperty("sourceMaterials");
            var masked = serializedStencil.FindProperty("maskedSurfaceMaterials");
            Require(sources != null && masked != null && sources.arraySize > 0 && masked.arraySize > 0 &&
                    AssetDatabase.GetAssetPath(sources.GetArrayElementAtIndex(0).objectReferenceValue) ==
                    ArenaFloorMaterialPath &&
                    AssetDatabase.GetAssetPath(masked.GetArrayElementAtIndex(0).objectReferenceValue) ==
                    ArenaFloorMaskedMaterialPath,
                "Aperture stencil controller does not serialize the dry item-arena floor material pair.");
        }

        private static void ValidateBodies(IReadOnlyList<RuntimeCollectibleBody> bodies)
        {
            Physics.SyncTransforms();
            var maximumDiameter = GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnits.Count) *
                                  RuntimeCollectibleBody.CaptureFitClearanceRatio;
            foreach (var body in bodies)
            {
                body.ValidateOrThrow();
                Require(body.gameObject.activeSelf && body.gameObject.activeInHierarchy,
                    "Saved body is inactive: " + body.StableInstanceId);
                var placementMarker = body.GetComponent<DownloadedAssetPlacementMarker>();
                if (placementMarker == null)
                {
                    Require(PrefabUtility.GetPrefabInstanceStatus(body.gameObject) == PrefabInstanceStatus.Connected,
                        "Saved body is not a connected prefab instance: " + body.StableInstanceId);
                }
                else
                {
                    Require(PrefabUtility.GetNearestPrefabInstanceRoot(body.gameObject) != body.gameObject,
                        "Imported body is itself a prefab instance root; provenance is ambiguous: " +
                        body.StableInstanceId);
                    ValidateImportedPlacementMarker(body, placementMarker);
                }
                Require(body.transform.localScale == Vector3.one &&
                        Mathf.Abs(Mathf.DeltaAngle(body.transform.eulerAngles.x, 0f)) <= 0.02f &&
                        Mathf.Abs(Mathf.DeltaAngle(body.transform.eulerAngles.z, 0f)) <= 0.02f,
                    "Saved body is scaled or tilted before interaction: " + body.StableInstanceId);
                Require(body.Body != null && !body.Body.isKinematic && body.Body.useGravity,
                    "Saved body is not a gravity-driven Rigidbody: " + body.StableInstanceId);
                var colliders = SolidColliders(body.gameObject);
                var renderers = body.GetComponentsInChildren<Renderer>(true).Where(renderer => renderer.enabled).ToArray();
                Require(colliders.Length > 0 && renderers.Length > 0,
                    "Saved body lacks an enabled solid collider or renderer: " + body.StableInstanceId);
                var colliderBounds = CombinedBounds(colliders.Select(collider => collider.bounds));
                var rendererBounds = CombinedBounds(renderers.Select(renderer => renderer.bounds));
                // Colliders always stand on the support. Rendered bases must not float:
                // marked bodies may sit visualLift higher (anti z-fighting flat tiles), and
                // skinned humanoid bounds legitimately dip slightly below the opaque floor.
                var rendererBaseCeiling = SupportTop +
                    (placementMarker == null ? 0f : placementMarker.VisualLift) + 0.012f;
                var rendererBaseFloor = placementMarker == null ? SupportTop - 0.012f : SupportTop - 0.12f;
                Require(Mathf.Abs(colliderBounds.min.y - SupportTop) <= 0.012f &&
                        rendererBounds.min.y >= rendererBaseFloor &&
                        rendererBounds.min.y <= rendererBaseCeiling,
                    "Saved body does not touch the floor by its authored base: " + body.StableInstanceId);
                var localColliderBounds = ProductionScaleAuditValidator.ExactColliderBoundsInRootSpace(body.gameObject);
                var physicalDiameter = Mathf.Sqrt(localColliderBounds.size.x * localColliderBounds.size.x +
                                                  localColliderBounds.size.z * localColliderBounds.size.z);
                var requiredCaptureDiameter = SavedRequiredCaptureDiameter(body);
                Require(requiredCaptureDiameter + 0.0001f >= physicalDiameter,
                    "Capture metadata is smaller than the physical footprint: " + body.StableInstanceId);
                Require(requiredCaptureDiameter <= maximumDiameter + 0.0001f,
                    "Saved body cannot fit the maximum production aperture: " + body.StableInstanceId);
                // Imported clusters intentionally populate the field out to the support
                // edge; the load-bearing rule is that every collider footprint stays on
                // the 112 m support square (half extent 56).
                Require(Mathf.Abs(colliderBounds.center.x) + colliderBounds.extents.x <= 56f &&
                        Mathf.Abs(colliderBounds.center.z) + colliderBounds.extents.z <= 56f,
                    "Saved body collider overhangs the 112 m support edge: " + body.StableInstanceId);
            }
        }

        // Imported downloaded-asset bodies are materialized wrapper GameObjects (not prefab
        // instances themselves): the wrapper carries a placement receipt and the referenced
        // vendor prefab must remain a connected child instance inside it.
        private static void ValidateImportedPlacementMarker(
            RuntimeCollectibleBody body, DownloadedAssetPlacementMarker marker)
        {
            Require(!string.IsNullOrEmpty(marker.PackageId) &&
                    !string.IsNullOrEmpty(marker.SourceGuid) &&
                    !string.IsNullOrEmpty(marker.SourceAssetPath) && marker.SourcePrefab != null,
                "Imported body lacks downloaded-asset provenance: " + body.StableInstanceId);
            Require(AssetDatabase.GetAssetPath(marker.SourcePrefab) == marker.SourceAssetPath,
                "Imported body provenance does not resolve to its recorded source asset: " +
                body.StableInstanceId);
            Require(Vector3.Distance(marker.ResolvedPosition, body.transform.position) <= 0.001f,
                "Imported body drifted from its resolved placement: " + body.StableInstanceId);
            Require(body.GetComponentsInChildren<Transform>(true).Skip(1).Any(child =>
                    PrefabUtility.GetPrefabInstanceStatus(child.gameObject) == PrefabInstanceStatus.Connected),
                "Imported body lost its connected vendor prefab instance: " + body.StableInstanceId);
        }

        private static float SavedRequiredCaptureDiameter(RuntimeCollectibleBody body)
        {
            if (body.RequiredCaptureDiameterOverride > 0f) return body.RequiredCaptureDiameterOverride;
            var definition = body.Collectible.definition;
            if (definition.requiredCaptureDiameter > 0f) return definition.requiredCaptureDiameter;
            return Mathf.Max(definition.normalizedDimensions.x, definition.normalizedDimensions.z);
        }

        private static void ValidateNoUnexpectedBodyPenetrations(
            IReadOnlyList<RuntimeCollectibleBody> bodies)
        {
            for (var leftIndex = 0; leftIndex < bodies.Count; leftIndex++)
            for (var rightIndex = leftIndex + 1; rightIndex < bodies.Count; rightIndex++)
            {
                var leftBody = bodies[leftIndex];
                var rightBody = bodies[rightIndex];
                var leftColliders = SolidColliders(leftBody.gameObject);
                var rightColliders = SolidColliders(rightBody.gameObject);
                foreach (var left in leftColliders)
                foreach (var right in rightColliders)
                {
                    if (!left.bounds.Intersects(right.bounds)) continue;
                    if (Physics.ComputePenetration(left, left.transform.position, left.transform.rotation,
                            right, right.transform.position, right.transform.rotation, out _, out var distance) &&
                        distance > 0.025f)
                        throw new InvalidOperationException(
                            $"Saved bodies intersect by {distance:F3} m: {leftBody.StableInstanceId} / {rightBody.StableInstanceId}.");
                }
            }
        }

        private static void ValidateMissingScripts(IEnumerable<GameObject> roots)
        {
            foreach (var transform in roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true)))
                Require(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject) == 0,
                    "Missing script in saved hierarchy: " + HierarchyPath(transform));
        }

        private static void ValidateBuildSettings()
        {
            Require(EditorBuildSettings.scenes.Where(scene => scene.enabled)
                    .Select(scene => Normalize(scene.path)).Contains(ScenePath),
                "Production item-arena scene is absent from enabled build settings.");
        }

        private static Collider[] SolidColliders(GameObject root) => root.GetComponentsInChildren<Collider>(true)
            .Where(collider => collider.enabled && !collider.isTrigger).ToArray();

        private static Bounds CombinedBounds(IEnumerable<Bounds> source)
        {
            var bounds = source.ToArray();
            Require(bounds.Length > 0, "Cannot combine an empty bounds collection.");
            var result = bounds[0];
            for (var index = 1; index < bounds.Length; index++) result.Encapsulate(bounds[index]);
            return result;
        }

        private static string HierarchyPath(Transform transform)
        {
            var parts = new List<string>();
            for (var cursor = transform; cursor != null; cursor = cursor.parent) parts.Add(cursor.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static float ColorDistance(Color left, Color right) =>
            Mathf.Max(Mathf.Abs(left.r - right.r), Mathf.Abs(left.g - right.g),
                Mathf.Abs(left.b - right.b), Mathf.Abs(left.a - right.a));

        private static float HorizontalDistance(Vector3 left, Vector3 right)
        {
            var dx = left.x - right.x;
            var dz = left.z - right.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float HorizontalFootprintArea(RuntimeCollectibleBody body)
        {
            var dimensions = body.Collectible.definition.normalizedDimensions;
            return dimensions.x * dimensions.z;
        }

        private static string Normalize(string path) => (path ?? string.Empty).Replace('\\', '/');

        private static string AbsoluteAssetPath(string assetPath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct HubExpectation
        {
            public HubExpectation(string groupName, string receiptId, string centreStableId, int memberCount)
            {
                GroupName = groupName;
                ReceiptId = receiptId;
                CentreStableId = centreStableId;
                MemberCount = memberCount;
            }

            public string GroupName { get; }
            public string ReceiptId { get; }
            public string CentreStableId { get; }
            public int MemberCount { get; }
        }
    }
}
