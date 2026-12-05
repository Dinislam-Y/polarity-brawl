using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.DownloadedAssets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.Validation
{
    /// <summary>
    /// Explicit, undoable authoring operations for already-created gameplay collectible prefabs.
    /// None of the mutation commands saves the scene or changes X/Z placement, rotation, or scale.
    /// </summary>
    public static class ItemArenaCollectibleAuthoringTools
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
        private const string MenuRoot = "Polarity Brawl/Item Arena/Authoring/";
        private const string GameplayPrefabFolder = "Assets/PolarityBrawl/Prefabs/Gameplay/";
        private const float GroundTolerance = 0.012f;
        private const int MinimumTier = 1;
        private const int MaximumTier = 7;
        private const int ProductionGameplayPrefabCount = 29;
        private const int ProductionDefinitionCount = 29;
        private static readonly IReadOnlyDictionary<string, string> HubCentres =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["hub-food-pavilion"] = "hub-food-pavilion-centre",
                ["hub-beach-umbrella"] = "hub-beach-umbrella-centre",
                ["hub-playground-slide"] = "hub-play-slide-centre",
                ["hub-outcrop-mountain"] = "hub-outcrop-mountain-centre",
                ["hub-harbour-port"] = "hub-harbour-port-centre",
                ["hub-ferris-plaza"] = "hub-ferris-wheel-centre"
            };
        private static readonly IReadOnlyDictionary<string, int> HubMemberCounts =
            new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["hub-food-pavilion"] = 10,
                ["hub-beach-umbrella"] = 10,
                ["hub-playground-slide"] = 10,
                ["hub-outcrop-mountain"] = 9,
                ["hub-harbour-port"] = 9,
                ["hub-ferris-plaza"] = 10
            };

        [MenuItem(MenuRoot + "1. Validate Selected Collectibles", false, 2100)]
        public static void ValidateSelectedCollectibles()
        {
            var context = RequireActiveProductionContext();
            var selectedBodies = RequireSelectedBodies(context.Scene);
            var allBodies = FindBodies(context.Scene);
            ValidateUniqueSceneIds(allBodies);
            foreach (var body in selectedBodies)
                ValidateBodyOrThrow(body, context.Bindings.supportCollider, true);
            Debug.Log($"PB SELECTED COLLECTIBLE VALIDATION PASS: selected={selectedBodies.Count}; " +
                      "gameplay prefab/body/stable ID/ground/collider/definition/tier are valid.");
        }

        [MenuItem(MenuRoot + "1. Validate Selected Collectibles", true)]
        private static bool CanValidateSelectedCollectibles() =>
            CanRefreshSerializedLists() && SelectedSceneBodies().Count > 0;

        [MenuItem(MenuRoot + "2. Generate Missing or Duplicate Stable IDs", false, 2101)]
        public static void GenerateMissingOrDuplicateStableIds()
        {
            var context = RequireActiveProductionContext();
            var selectedBodies = RequireSelectedBodies(context.Scene)
                .OrderBy(body => HierarchyPath(body.transform), StringComparer.Ordinal).ToArray();
            var allBodies = FindBodies(context.Scene);
            var selectedSet = new HashSet<RuntimeCollectibleBody>(selectedBodies);
            var nonSelectedBodies = allBodies.Where(body => !selectedSet.Contains(body)).ToArray();
            var invalidNonSelected = nonSelectedBodies.Where(body => !IsValidStableId(body.StableInstanceId))
                .Select(body => HierarchyPath(body.transform)).ToArray();
            Require(invalidNonSelected.Length == 0,
                "Generate IDs for these invalid non-selected bodies in a separate selection first: " +
                string.Join(", ", invalidNonSelected));
            var duplicateNonSelected = nonSelectedBodies.GroupBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToArray();
            Require(duplicateNonSelected.Length == 0,
                "Select every body participating in these duplicate IDs before generation: " +
                string.Join(", ", duplicateNonSelected));
            var reserved = new HashSet<string>(StringComparer.Ordinal);
            foreach (var body in nonSelectedBodies) reserved.Add(body.StableInstanceId);

            // Reserve every valid selected ID before generating anything. For a duplicate
            // selected ID, the first body in deterministic hierarchy order keeps it unless
            // a non-selected body already owns it; only the conflicting bodies are changed.
            var retainedSelectedIds = new Dictionary<string, RuntimeCollectibleBody>(StringComparer.Ordinal);
            foreach (var body in selectedBodies)
            {
                var current = body.StableInstanceId;
                if (!IsValidStableId(current) || reserved.Contains(current) ||
                    retainedSelectedIds.ContainsKey(current)) continue;
                retainedSelectedIds.Add(current, body);
                reserved.Add(current);
            }

            var plannedChanges = new List<StableIdChange>();
            foreach (var body in selectedBodies)
            {
                var current = body.StableInstanceId;
                if (IsValidStableId(current) &&
                    retainedSelectedIds.TryGetValue(current, out var retainedBody) &&
                    retainedBody == body) continue;

                var stem = "item-" + Slug(body.name);
                var candidate = stem;
                var suffix = 1;
                while (!reserved.Add(candidate)) candidate = stem + "-" + (suffix++).ToString("00");
                plannedChanges.Add(new StableIdChange(body, current, candidate));
            }

            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Generate collectible stable IDs");
            foreach (var change in plannedChanges)
            {
                Undo.RecordObject(change.Body, "Generate collectible stable ID");
                var serializedBody = new SerializedObject(change.Body);
                serializedBody.FindProperty("stableInstanceId").stringValue = change.Next;
                serializedBody.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(change.Body);
                EditorUtility.SetDirty(change.Body);
            }
            Undo.CollapseUndoOperations(undoGroup);

            if (plannedChanges.Count > 0) EditorSceneManager.MarkSceneDirty(context.Scene);
            ValidateUniqueSceneIds(allBodies);
            Debug.Log(plannedChanges.Count == 0
                ? "PB STABLE ID PASS: every selected collectible already had a valid unique scene ID; no changes."
                : "PB STABLE ID UPDATE PASS (scene not saved):\n" + string.Join("\n",
                    plannedChanges.Select(change =>
                        $"{HierarchyPath(change.Body.transform)}: '{change.Previous}' -> '{change.Next}'")));
        }

        [MenuItem(MenuRoot + "2. Generate Missing or Duplicate Stable IDs", true)]
        private static bool CanGenerateStableIds() => CanValidateSelectedCollectibles();

        [MenuItem(MenuRoot + "3. Snap Selected Collectibles To Ground", false, 2102)]
        public static void SnapSelectedCollectiblesToGround()
        {
            var context = RequireActiveProductionContext();
            var selectedBodies = RequireSelectedBodies(context.Scene);
            Require(context.Bindings.supportCollider != null && context.Bindings.supportCollider.enabled,
                "The production arena support collider is missing or disabled.");
            Physics.SyncTransforms();

            var adjustments = new List<GroundAdjustment>();
            foreach (var body in selectedBodies)
            {
                ValidateBodyOrThrow(body, context.Bindings.supportCollider, false);
                BodyBounds(body, out var colliderBounds, out var rendererBounds);
                var combinedBounds = colliderBounds;
                combinedBounds.Encapsulate(rendererBounds);
                Require(TryGetSupportHeight(context.Bindings.supportCollider, combinedBounds.center,
                        combinedBounds.max.y, out var supportY),
                    "No arena support was found directly below " + body.StableInstanceId + ".");
                var deltaY = supportY - combinedBounds.min.y;
                Require(Mathf.Abs(colliderBounds.min.y + deltaY - supportY) <= GroundTolerance &&
                        Mathf.Abs(rendererBounds.min.y + deltaY - supportY) <= GroundTolerance,
                    body.StableInstanceId +
                    " collider and renderer bases differ; fix the gameplay prefab before ground snapping.");
                adjustments.Add(new GroundAdjustment(body, body.transform.position, deltaY));
            }

            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Snap collectibles to arena ground");
            var moved = new List<string>();
            foreach (var adjustment in adjustments)
            {
                if (Mathf.Abs(adjustment.DeltaY) <= 0.0001f) continue;
                Undo.RecordObject(adjustment.Body.transform, "Snap collectible to arena ground");
                adjustment.Body.transform.position = new Vector3(
                    adjustment.Position.x,
                    adjustment.Position.y + adjustment.DeltaY,
                    adjustment.Position.z);
                PrefabUtility.RecordPrefabInstancePropertyModifications(adjustment.Body.transform);
                EditorUtility.SetDirty(adjustment.Body.transform);
                moved.Add($"{adjustment.Body.StableInstanceId}: Y {adjustment.Position.y:F4} -> " +
                          $"{adjustment.Body.transform.position.y:F4}");
            }
            Undo.CollapseUndoOperations(undoGroup);

            Physics.SyncTransforms();
            foreach (var body in selectedBodies)
                ValidateGroundContactOrThrow(body, context.Bindings.supportCollider);
            if (moved.Count > 0) EditorSceneManager.MarkSceneDirty(context.Scene);
            Debug.Log(moved.Count == 0
                ? "PB GROUND SNAP PASS: selected collectibles already touch the arena support; no changes."
                : "PB GROUND SNAP PASS (Y only; scene not saved):\n" + string.Join("\n", moved));
        }

        [MenuItem(MenuRoot + "3. Snap Selected Collectibles To Ground", true)]
        private static bool CanSnapSelectedCollectibles() => CanValidateSelectedCollectibles();

        [MenuItem(MenuRoot + "4. Register Selected Collectibles", false, 2103)]
        public static void RegisterSelectedCollectibles()
        {
            var context = RequireActiveProductionContext();
            var selectedBodies = RequireSelectedBodies(context.Scene);
            var selectedGroups = Selection.gameObjects
                .Select(item => item.GetComponentInParent<ArenaMicroScene>(true))
                .Where(item => item != null && item.gameObject.scene == context.Scene)
                .Distinct().ToArray();
            Require(selectedGroups.Length <= 1,
                "Select at most one ArenaMicroScene together with the collectible bodies.");

            var groups = FindGroups(context.Scene);
            var proposedMembership = groups.ToDictionary(
                group => group,
                group => group.Bodies.ToList());
            if (selectedGroups.Length == 1)
            {
                var target = selectedGroups[0];
                Require(proposedMembership.ContainsKey(target), "The selected ArenaMicroScene is outside the active scene.");
                foreach (var list in proposedMembership.Values) list.RemoveAll(selectedBodies.Contains);
                foreach (var body in selectedBodies.OrderBy(body => body.StableInstanceId, StringComparer.Ordinal))
                    proposedMembership[target].Add(body);
            }

            var allBodies = FindBodies(context.Scene);
            ValidateRegistrationPlanOrThrow(context, allBodies, proposedMembership);

            ValidateSerializedListTargets(context, groups);
            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Register selected item-arena collectibles");
            foreach (var pair in proposedMembership)
                SetObjectReferenceList(pair.Key, "bodies", pair.Value.Cast<UnityEngine.Object>().ToArray());
            RefreshSerializedLists(context, allBodies, groups);
            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(context.Scene);

            Debug.Log($"PB COLLECTIBLE REGISTRATION PASS (scene not saved): selected={selectedBodies.Count}; " +
                      $"savedBodies={allBodies.Count}; groups={groups.Count}. Run the full audit before saving.");
        }

        [MenuItem(MenuRoot + "4. Register Selected Collectibles", true)]
        private static bool CanRegisterSelectedCollectibles() => CanValidateSelectedCollectibles();

        [MenuItem(MenuRoot + "5. Refresh Serialized Lists From Scene", false, 2104)]
        public static void RefreshSerializedListsFromScene()
        {
            var context = RequireActiveProductionContext();
            var bodies = FindBodies(context.Scene);
            var groups = FindGroups(context.Scene);
            var membership = groups.ToDictionary(group => group, group => group.Bodies.ToList());
            ValidateRegistrationPlanOrThrow(context, bodies, membership);

            ValidateSerializedListTargets(context, groups);
            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Refresh item-arena serialized lists");
            RefreshSerializedLists(context, bodies, groups);
            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(context.Scene);
            Debug.Log($"PB SERIALIZED LIST REFRESH PASS (scene not saved): bodies={bodies.Count}; groups={groups.Count}.");
        }

        [MenuItem(MenuRoot + "5. Refresh Serialized Lists From Scene", true)]
        private static bool CanRefreshSerializedLists() =>
            !EditorApplication.isPlayingOrWillChangePlaymode &&
            SceneManager.GetActiveScene().path == ScenePath;

        [MenuItem(MenuRoot + "6. Audit Active Production Scene", false, 2105)]
        public static void AuditActiveProductionScene()
        {
            var context = RequireActiveProductionContext();
            var summary = AuditProductionCollectiblesOrThrow(context.Scene, true);
            Debug.Log(summary.ToLogMessage());
        }

        [MenuItem(MenuRoot + "6. Audit Active Production Scene", true)]
        private static bool CanAuditActiveProductionScene() => CanRefreshSerializedLists();

        // Public command-line entry point used for read-only CI/editor verification.
        public static void AuditSavedProductionCollectibles()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Require(scene.IsValid() && scene.isLoaded, "The saved production scene did not open.");
            Require(!scene.isDirty, "The production scene was dirty immediately after opening.");
            var summary = AuditProductionCollectiblesOrThrow(scene, true);
            Require(!scene.isDirty, "The collectible audit dirtied the production scene.");
            Debug.Log(summary.ToLogMessage());
        }

        internal static AuditSummary AuditProductionCollectiblesOrThrow(Scene scene, bool requireGroundContact)
        {
            var context = RequireProductionContext(scene);
            var bodies = FindBodies(scene);
            Require(bodies.Count == PolarityArenaSession.ProductionCollectibleBodyCount,
                $"Production scene contains {bodies.Count} collectible bodies; " +
                $"expected {PolarityArenaSession.ProductionCollectibleBodyCount}.");
            ValidateUniqueSceneIds(bodies);
            foreach (var body in bodies)
                ValidateBodyOrThrow(body, context.Bindings.supportCollider, requireGroundContact);

            // Only the curated hub bodies are prefab instances backed by gameplay prefab
            // assets; imported bodies carry DownloadedAssetPlacementMarker provenance and
            // materialize their vendor prefab as a connected child instead.
            var curatedBodies = bodies.Where(body =>
                body.GetComponent<DownloadedAssetPlacementMarker>() == null).ToArray();
            var gameplayPrefabPaths = curatedBodies.Select(GameplayPrefabPath).ToArray();
            var definitionCount = curatedBodies.Select(body => body.Collectible.definition).Distinct().Count();
            Require(gameplayPrefabPaths.Distinct(StringComparer.Ordinal).Count() == ProductionGameplayPrefabCount,
                $"The saved curated bodies must resolve to {ProductionGameplayPrefabCount} gameplay prefab assets.");
            Require(definitionCount == ProductionDefinitionCount,
                $"The saved curated bodies resolve to {definitionCount} definitions; expected {ProductionDefinitionCount}.");
            var sourceGroups = scene.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<SavedIndependentCollectibleGroup>(true)).ToArray();
            Require(sourceGroups.Length == 0,
                $"Production scene retains {sourceGroups.Length} obsolete source-composite groups.");
            Require(scene.GetRootGameObjects().SelectMany(root =>
                        root.GetComponentsInChildren<RuntimeCompositeCollectible>(true)).Count() == 0 &&
                    scene.GetRootGameObjects().SelectMany(root =>
                        root.GetComponentsInChildren<RuntimeScenicCollectible>(true)).Count() == 0,
                "Runtime expansion markers remain in the saved production scene.");

            var receipts = FindGroups(scene);
            Require(receipts.Count >= HubCentres.Count &&
                    HubCentres.Keys.All(id => receipts.Any(receipt => receipt.ClusterId == id)),
                "Production scene must contain the six authored hub-and-halo receipt IDs.");
            foreach (var receipt in receipts)
            {
                receipt.ValidateOrThrow();
                Require(receipt.ReplenishmentEnabled, receipt.ClusterId + " must use atomic replenishment.");
                if (!HubCentres.TryGetValue(receipt.ClusterId, out var centreId)) continue;
                Require(receipt.Bodies.Count == HubMemberCounts[receipt.ClusterId],
                    $"{receipt.ClusterId} contains {receipt.Bodies.Count} bodies; " +
                    $"expected {HubMemberCounts[receipt.ClusterId]}.");
                var centre = receipt.Bodies.Single(body =>
                    body.StableInstanceId == centreId);
                Require(receipt.Bodies[receipt.Bodies.Count - 1] == centre,
                    receipt.ClusterId + " must restore the large centre after its surrounding rings.");
                Require(centre.Collectible.definition.tier ==
                        receipt.Bodies.Max(body => body.Collectible.definition.tier),
                    receipt.ClusterId + " centre is not in the largest tier used by the hub.");
                Require(receipt.Bodies.All(body =>
                        HorizontalFootprintArea(body) <= HorizontalFootprintArea(centre) + 0.0001f),
                    receipt.ClusterId + " centre does not have the largest physical footprint in the hub.");
            }
            var receiptBodies = receipts.SelectMany(receipt => receipt.Bodies).ToArray();
            Require(receiptBodies.Length == bodies.Count && receiptBodies.Distinct().Count() == bodies.Count &&
                    new HashSet<RuntimeCollectibleBody>(receiptBodies).SetEquals(bodies),
                "Every saved body must belong to exactly one atomic hub receipt.");
            return new AuditSummary(
                bodies.Count,
                gameplayPrefabPaths.Distinct(StringComparer.Ordinal).Count(),
                definitionCount,
                sourceGroups.Length,
                0,
                bodies.Count,
                receipts.Count,
                receipts.Single(receipt => receipt.ClusterId == "hub-food-pavilion").Bodies.Count);
        }

        private static void ValidateRegistrationPlanOrThrow(
            SceneContext context,
            IReadOnlyList<RuntimeCollectibleBody> bodies,
            IReadOnlyDictionary<ArenaMicroScene, List<RuntimeCollectibleBody>> membership)
        {
            Require(bodies.Count == PolarityArenaSession.ProductionCollectibleBodyCount,
                $"Registration requires the complete {PolarityArenaSession.ProductionCollectibleBodyCount}-body hierarchy; " +
                $"found {bodies.Count}.");
            Require(HubCentres.Keys.All(id => membership.Keys.Any(group => group.ClusterId == id)),
                "Registration requires all six authored hub-and-halo receipt IDs to be present.");
            ValidateUniqueSceneIds(bodies);
            foreach (var body in bodies)
                ValidateBodyOrThrow(body, context.Bindings.supportCollider, true);
            foreach (var pair in membership)
            {
                pair.Key.ValidateOrThrow();
                Require(pair.Key.ReplenishmentEnabled,
                    pair.Key.ClusterId + " must keep atomic replenishment enabled.");
                Require(pair.Value.Count > 0 && pair.Value.All(body => body != null),
                    pair.Key.ClusterId + " must contain at least one non-null body.");
                Require(pair.Value.Distinct().Count() == pair.Value.Count,
                    pair.Key.ClusterId + " would contain a repeated body.");
                if (!HubCentres.TryGetValue(pair.Key.ClusterId, out var centreId)) continue;
                Require(pair.Value.Count == HubMemberCounts[pair.Key.ClusterId],
                    $"{pair.Key.ClusterId} must contain exactly {HubMemberCounts[pair.Key.ClusterId]} bodies.");
                Require(pair.Value[pair.Value.Count - 1].StableInstanceId == centreId,
                    pair.Key.ClusterId + " must keep its large centre last in restoration order.");
            }

            var flattened = membership.Values.SelectMany(list => list).ToArray();
            Require(flattened.Length == bodies.Count && flattened.Distinct().Count() == bodies.Count &&
                    new HashSet<RuntimeCollectibleBody>(flattened).SetEquals(bodies),
                "Every scene body must belong to exactly one ArenaMicroScene before lists can be refreshed.");
        }

        private static void RefreshSerializedLists(
            SceneContext context,
            IReadOnlyList<RuntimeCollectibleBody> bodies,
            IReadOnlyList<ArenaMicroScene> groups)
        {
            var orderedBodies = bodies.OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Cast<UnityEngine.Object>().ToArray();
            var orderedGroups = groups.OrderBy(group => group.ClusterId, StringComparer.Ordinal).ToArray();
            SetObjectReferenceList(context.Bindings, "collectibleBodies", orderedBodies);
            SetObjectReferenceList(context.Session, "collectibleBodies", orderedBodies);
            SetObjectReferenceList(context.Bindings, "scenicClusters",
                orderedGroups.Select(group => (UnityEngine.Object)group.transform).ToArray());
        }

        private static void ValidateSerializedListTargets(
            SceneContext context,
            IReadOnlyList<ArenaMicroScene> groups)
        {
            RequireSerializedArray(context.Bindings, "collectibleBodies");
            RequireSerializedArray(context.Session, "collectibleBodies");
            RequireSerializedArray(context.Bindings, "scenicClusters");
            foreach (var group in groups) RequireSerializedArray(group, "bodies");
        }

        private static void RequireSerializedArray(UnityEngine.Object owner, string propertyName)
        {
            var property = new SerializedObject(owner).FindProperty(propertyName);
            Require(property != null && property.isArray,
                owner.name + " has no serialized list named " + propertyName + ".");
        }

        private static void SetObjectReferenceList(
            UnityEngine.Object owner,
            string propertyName,
            IReadOnlyList<UnityEngine.Object> values)
        {
            Undo.RecordObject(owner, "Update item-arena serialized list");
            var serialized = new SerializedObject(owner);
            var property = serialized.FindProperty(propertyName);
            Require(property != null && property.isArray,
                owner.name + " has no serialized list named " + propertyName + ".");
            property.arraySize = values.Count;
            for (var index = 0; index < values.Count; index++)
                property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(owner);
        }

        private static void ValidateBodyOrThrow(
            RuntimeCollectibleBody body,
            Collider supportCollider,
            bool requireGroundContact)
        {
            Require(body != null, "A collectible body reference is missing.");
            var placementMarker = body.GetComponent<DownloadedAssetPlacementMarker>();
            if (placementMarker == null)
            {
                Require(body.gameObject == PrefabUtility.GetNearestPrefabInstanceRoot(body.gameObject),
                    HierarchyPath(body.transform) + " is not the root of its own gameplay prefab instance.");
                var prefabPath = GameplayPrefabPath(body);
                Require(prefabPath.StartsWith(GameplayPrefabFolder, StringComparison.Ordinal),
                    body.StableInstanceId + " is not backed by a project gameplay prefab.");
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Require(prefab != null,
                    body.StableInstanceId + " gameplay prefab cannot be loaded: " + prefabPath);
                var prefabBodies = prefab.GetComponentsInChildren<RuntimeCollectibleBody>(true);
                Require(prefabBodies.Length == 1 && prefabBodies[0].gameObject == prefab,
                    prefabPath + " must contain exactly one RuntimeCollectibleBody on its root.");
            }
            else
            {
                // Imported bodies are materialized wrapper GameObjects: provenance lives in
                // the marker and the referenced vendor prefab stays a connected child.
                Require(PrefabUtility.GetNearestPrefabInstanceRoot(body.gameObject) != body.gameObject,
                    body.StableInstanceId +
                    " is both a prefab instance root and a marked import; provenance is ambiguous.");
                Require(!string.IsNullOrEmpty(placementMarker.PackageId) &&
                        !string.IsNullOrEmpty(placementMarker.SourceGuid) &&
                        !string.IsNullOrEmpty(placementMarker.SourceAssetPath) &&
                        placementMarker.SourcePrefab != null,
                    body.StableInstanceId + " lacks downloaded-asset provenance.");
                Require(AssetDatabase.GetAssetPath(placementMarker.SourcePrefab) ==
                        placementMarker.SourceAssetPath,
                    body.StableInstanceId +
                    " provenance does not resolve to its recorded source asset.");
                Require(Vector3.Distance(placementMarker.ResolvedPosition, body.transform.position) <= 0.001f,
                    body.StableInstanceId + " drifted from its resolved placement.");
                Require(body.GetComponentsInChildren<Transform>(true).Skip(1).Any(child =>
                        PrefabUtility.GetPrefabInstanceStatus(child.gameObject) ==
                        PrefabInstanceStatus.Connected),
                    body.StableInstanceId + " lost its connected vendor prefab instance.");
            }

            body.ValidateOrThrow();
            Require(IsValidStableId(body.StableInstanceId),
                "Invalid stable instance ID on " + HierarchyPath(body.transform) + ": " + body.StableInstanceId);
            Require(body.Collectible != null && body.Collectible.gameObject == body.gameObject &&
                    body.GetComponentsInChildren<CollectibleAuthoring>(true).Length == 1,
                body.StableInstanceId + " must contain exactly one root CollectibleAuthoring.");
            var definition = body.Collectible.definition;
            Require(definition != null, body.StableInstanceId + " has no collectible definition.");
            Require(IsValidStableId(definition.stableId),
                body.StableInstanceId + " has an invalid definition stable ID: " + definition.stableId);
            Require(definition.tier >= MinimumTier && definition.tier <= MaximumTier,
                $"{body.StableInstanceId} definition tier {definition.tier} is outside {MinimumTier}..{MaximumTier}.");
            Require(Enum.IsDefined(typeof(CollectibleClass), definition.collectibleClass),
                $"{body.StableInstanceId} has an invalid collectible class value.");
            Require(placementMarker != null || definition.wrapperPrefab != null,
                body.StableInstanceId + " curated definition has no saved wrapper prefab.");
            Require(definition.normalizedDimensions.x > 0f && definition.normalizedDimensions.y > 0f &&
                    definition.normalizedDimensions.z > 0f && definition.mass > 0f && definition.value > 0,
                body.StableInstanceId + " definition has invalid dimensions, mass, or value.");
            Require(Mathf.Abs(body.Body.mass - definition.mass) <= 0.001f,
                $"{body.StableInstanceId} Rigidbody mass {body.Body.mass:F4} differs from definition {definition.mass:F4}.");

            var colliders = SolidColliders(body).ToArray();
            Require(colliders.Length > 0, body.StableInstanceId + " has no enabled solid collider.");
            Require(colliders.All(collider => collider.attachedRigidbody == body.Body),
                body.StableInstanceId + " has a collider not owned by its root Rigidbody.");
            Require(body.GetComponentsInChildren<Renderer>(true).Any(renderer => renderer.enabled),
                body.StableInstanceId + " has no enabled renderer.");
            if (requireGroundContact) ValidateGroundContactOrThrow(body, supportCollider);
        }

        private static void ValidateGroundContactOrThrow(RuntimeCollectibleBody body, Collider supportCollider)
        {
            Require(supportCollider != null && supportCollider.enabled,
                "The production support collider is missing or disabled.");
            BodyBounds(body, out var colliderBounds, out var rendererBounds);
            var probeCenter = new Vector3(
                (colliderBounds.center.x + rendererBounds.center.x) * 0.5f,
                Mathf.Max(colliderBounds.max.y, rendererBounds.max.y),
                (colliderBounds.center.z + rendererBounds.center.z) * 0.5f);
            Require(TryGetSupportHeight(supportCollider, probeCenter, probeCenter.y, out var supportY),
                "No arena support was found directly below " + body.StableInstanceId + ".");
            Require(Mathf.Abs(colliderBounds.min.y - supportY) <= GroundTolerance,
                $"{body.StableInstanceId} collider base is {colliderBounds.min.y - supportY:+0.0000;-0.0000;0.0000}m from ground.");
            // Imported visuals may ride visualLift higher (anti z-fighting) and skinned
            // humanoid bounds legitimately dip a little below the opaque floor.
            var marker = body.GetComponent<DownloadedAssetPlacementMarker>();
            var rendererFloor = marker == null ? supportY - GroundTolerance : supportY - 0.12f;
            var rendererCeiling = supportY + (marker == null ? 0f : marker.VisualLift) + GroundTolerance;
            Require(rendererBounds.min.y >= rendererFloor && rendererBounds.min.y <= rendererCeiling,
                $"{body.StableInstanceId} renderer base is {rendererBounds.min.y - supportY:+0.0000;-0.0000;0.0000}m from ground.");
            var supportBounds = supportCollider.bounds;
            Require(Mathf.Abs(colliderBounds.center.x - supportBounds.center.x) + colliderBounds.extents.x <=
                        supportBounds.extents.x + GroundTolerance &&
                    Mathf.Abs(colliderBounds.center.z - supportBounds.center.z) + colliderBounds.extents.z <=
                        supportBounds.extents.z + GroundTolerance,
                body.StableInstanceId + " collider footprint overhangs the support edge.");
        }

        private static void BodyBounds(
            RuntimeCollectibleBody body,
            out Bounds colliderBounds,
            out Bounds rendererBounds)
        {
            var solidColliders = SolidColliders(body).ToArray();
            var renderers = body.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy).ToArray();
            Require(solidColliders.Length > 0 && renderers.Length > 0,
                body.StableInstanceId + " cannot be measured.");
            colliderBounds = CombinedBounds(solidColliders.Select(collider => collider.bounds));
            rendererBounds = CombinedBounds(renderers.Select(renderer => renderer.bounds));
        }

        private static bool TryGetSupportHeight(
            Collider supportCollider,
            Vector3 horizontalProbe,
            float contentTop,
            out float supportY)
        {
            var originY = Mathf.Max(contentTop + 1f, supportCollider.bounds.max.y + 1f);
            var origin = new Vector3(horizontalProbe.x, originY, horizontalProbe.z);
            var distance = originY - supportCollider.bounds.min.y + 10f;
            if (supportCollider.Raycast(new Ray(origin, Vector3.down), out var hit, distance))
            {
                supportY = hit.point.y;
                return true;
            }
            supportY = 0f;
            return false;
        }

        private static IEnumerable<Collider> SolidColliders(RuntimeCollectibleBody body) =>
            body.GetComponentsInChildren<Collider>(true)
                .Where(collider => collider.enabled && !collider.isTrigger && collider.gameObject.activeInHierarchy);

        private static Bounds CombinedBounds(IEnumerable<Bounds> source)
        {
            var items = source.ToArray();
            Require(items.Length > 0, "Cannot combine an empty bounds collection.");
            var result = items[0];
            for (var index = 1; index < items.Length; index++) result.Encapsulate(items[index]);
            return result;
        }

        private static void ValidateUniqueSceneIds(IReadOnlyCollection<RuntimeCollectibleBody> bodies)
        {
            var invalid = bodies.Where(body => body == null || !IsValidStableId(body.StableInstanceId))
                .Select(body => body == null ? "<missing>" : HierarchyPath(body.transform)).ToArray();
            Require(invalid.Length == 0,
                "Scene contains missing or invalid stable IDs: " + string.Join(", ", invalid));
            var duplicates = bodies.GroupBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToArray();
            Require(duplicates.Length == 0, "Scene contains duplicate stable IDs: " + string.Join(", ", duplicates));
        }

        private static string GameplayPrefabPath(RuntimeCollectibleBody body)
        {
            var path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(body.gameObject);
            Require(!string.IsNullOrWhiteSpace(path),
                HierarchyPath(body.transform) + " is not a connected gameplay prefab instance.");
            return Normalize(path);
        }

        private static float HorizontalFootprintArea(RuntimeCollectibleBody body)
        {
            var dimensions = body.Collectible.definition.normalizedDimensions;
            return dimensions.x * dimensions.z;
        }

        private static SceneContext RequireActiveProductionContext()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode,
                "Item-arena authoring tools are disabled in Play Mode.");
            return RequireProductionContext(SceneManager.GetActiveScene());
        }

        private static SceneContext RequireProductionContext(Scene scene)
        {
            Require(scene.IsValid() && scene.isLoaded && Normalize(scene.path) == ScenePath,
                "Open the saved PolarityArena_RC production scene before using this tool.");
            var bindings = scene.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<ArenaSceneBindings>(true)).ToArray();
            var sessions = scene.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<PolarityArenaSession>(true)).ToArray();
            Require(bindings.Length == 1 && sessions.Length == 1,
                "PolarityArena_RC must contain exactly one ArenaSceneBindings and one PolarityArenaSession.");
            Require(bindings[0].session == sessions[0],
                "ArenaSceneBindings points to a different PolarityArenaSession.");
            return new SceneContext(scene, bindings[0], sessions[0]);
        }

        private static List<RuntimeCollectibleBody> FindBodies(Scene scene) => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<RuntimeCollectibleBody>(true))
            .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
            .ThenBy(body => HierarchyPath(body.transform), StringComparer.Ordinal).ToList();

        private static List<ArenaMicroScene> FindGroups(Scene scene) => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true))
            .OrderBy(group => group.ClusterId, StringComparer.Ordinal).ToList();

        private static List<RuntimeCollectibleBody> RequireSelectedBodies(Scene scene)
        {
            var result = SelectedSceneBodies().Where(body => body.gameObject.scene == scene).ToList();
            Require(result.Count > 0, "Select one or more scene objects backed by RuntimeCollectibleBody.");
            return result;
        }

        private static List<RuntimeCollectibleBody> SelectedSceneBodies() => Selection.gameObjects
            .Select(item => item.GetComponentInParent<RuntimeCollectibleBody>(true))
            .Where(item => item != null && item.gameObject.scene.IsValid() && item.gameObject.scene.isLoaded)
            .Distinct().ToList();

        private static bool IsValidStableId(string value)
        {
            try
            {
                _ = new StableId(value);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static string Slug(string value)
        {
            var builder = new StringBuilder();
            var separatorPending = false;
            foreach (var character in value ?? string.Empty)
            {
                if (char.IsLetterOrDigit(character))
                {
                    if (separatorPending && builder.Length > 0) builder.Append('-');
                    builder.Append(char.ToLowerInvariant(character));
                    separatorPending = false;
                }
                else
                {
                    separatorPending = true;
                }
            }
            return builder.Length == 0 ? "collectible" : builder.ToString();
        }

        private static string HierarchyPath(Transform transform)
        {
            var names = new List<string>();
            for (var cursor = transform; cursor != null; cursor = cursor.parent) names.Add(cursor.name);
            names.Reverse();
            return string.Join("/", names);
        }

        private static string Normalize(string path) => (path ?? string.Empty).Replace('\\', '/');

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private readonly struct StableIdChange
        {
            public StableIdChange(RuntimeCollectibleBody body, string previous, string next)
            {
                Body = body;
                Previous = previous;
                Next = next;
            }

            public RuntimeCollectibleBody Body { get; }
            public string Previous { get; }
            public string Next { get; }
        }

        private readonly struct GroundAdjustment
        {
            public GroundAdjustment(RuntimeCollectibleBody body, Vector3 position, float deltaY)
            {
                Body = body;
                Position = position;
                DeltaY = deltaY;
            }

            public RuntimeCollectibleBody Body { get; }
            public Vector3 Position { get; }
            public float DeltaY { get; }
        }

        internal readonly struct AuditSummary
        {
            public AuditSummary(
                int bodyCount,
                int gameplayPrefabCount,
                int definitionCount,
                int sourceGroupCount,
                int splitBodyCount,
                int atomicBodyCount,
                int hubReceiptCount,
                int foodHubMemberCount)
            {
                BodyCount = bodyCount;
                GameplayPrefabCount = gameplayPrefabCount;
                DefinitionCount = definitionCount;
                SourceGroupCount = sourceGroupCount;
                SplitBodyCount = splitBodyCount;
                AtomicBodyCount = atomicBodyCount;
                HubReceiptCount = hubReceiptCount;
                FoodHubMemberCount = foodHubMemberCount;
            }

            public int BodyCount { get; }
            public int GameplayPrefabCount { get; }
            public int DefinitionCount { get; }
            public int SourceGroupCount { get; }
            public int SplitBodyCount { get; }
            public int AtomicBodyCount { get; }
            public int HubReceiptCount { get; }
            public int FoodHubMemberCount { get; }

            public string ToLogMessage() =>
                "PB ATOMIC COLLECTIBLE AUDIT PASS\n" +
                $"savedBodies={BodyCount}\n" +
                $"gameplayPrefabAssets={GameplayPrefabCount}\n" +
                $"definitionAssets={DefinitionCount}\n" +
                $"obsoleteCompositeSources={SourceGroupCount}\n" +
                $"savedIndependentSourceBodies={SplitBodyCount}\n" +
                $"atomicHubBodies={AtomicBodyCount}\n" +
                $"hubReceipts={HubReceiptCount}\n" +
                $"foodHubMembers={FoodHubMemberCount}\n" +
                "runtimeExpansionMarkers=0\n" +
                "uniqueStableIds=true\n" +
                "groundColliderDefinitionTierValidation=true";
        }

        private readonly struct SceneContext
        {
            public SceneContext(Scene scene, ArenaSceneBindings bindings, PolarityArenaSession session)
            {
                Scene = scene;
                Bindings = bindings;
                Session = session;
            }

            public Scene Scene { get; }
            public ArenaSceneBindings Bindings { get; }
            public PolarityArenaSession Session { get; }
        }
    }
}
