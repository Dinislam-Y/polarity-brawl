using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>
    /// Edit-mode boundary for M5. Game View only owns disposable drafts. Every source
    /// mutation crosses this bridge, validates the source hash, uses the canonical
    /// Workshop writer once, reopens the scene and verifies the saved result.
    /// </summary>
    [InitializeOnLoad]
    public static class MapEditorAdminM5SaveBridge
    {
        const string StandaloneWorkingFolder = "Assets/PolarityBrawl/Editor/VisualMapAdminM5/Working";
        const string StandaloneWorkingScene = StandaloneWorkingFolder + "/MapEditorAdmin_M5_Working.unity";
        const string WorkshopReplayFolder = "Assets/PolarityBrawl/Editor/Workshop/Replays/";

        static bool processing;
        static bool resumeRequested;
        static string resumeTargetId;

        static MapEditorAdminM5SaveBridge()
        {
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredEditMode) Arm();
            };
            Arm();
        }

        public static void Arm()
        {
            EditorApplication.update -= RecoveryPump;
            EditorApplication.update += RecoveryPump;
        }

        static void RecoveryPump()
        {
            if (MapEditorAdminM6BCoordinator.IsHandoffActive) return;
            if (processing || EditorApplication.isCompiling) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            var pending = MapEditorAdminM5State.LoadPending();
            if (pending != null)
            {
                EditorApplication.update -= RecoveryPump;
                ProcessPending(pending);
                return;
            }

            var trial = MapEditorAdminM5State.LoadTrialRequest();
            if (trial != null)
            {
                EditorApplication.update -= RecoveryPump;
                ProcessTrialRequest(trial);
                return;
            }

            if (resumeRequested)
            {
                resumeRequested = false;
                EditorApplication.update -= RecoveryPump;
                ResumeAuthoring();
                return;
            }

            EditorApplication.update -= RecoveryPump;
        }

        static void ProcessPending(MapAdminM5Plan pending)
        {
            if (processing || EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) return;
            processing = true;
            MapEditorAdminM5State.ClearPending();
            byte[] sourceBackup = null;
            string generatedClipPath = null;
            var result = new MapAdminM5SaveResult
            {
                operationId = pending?.operationId,
                status = "ERROR",
                message = "M5 save did not complete.",
                targetId = pending?.targetId
            };

            try
            {
                ValidatePending(pending);
                string actualHash = WorkshopPaths.FileHash(pending.sourceScenePath);
                if (!string.Equals(actualHash, pending.sourceHash, StringComparison.Ordinal))
                {
                    result.status = "CONFLICT";
                    result.message = "Источник изменился после начала M5 draft. Файл не перезаписан; draft сохранён.";
                    result.savedHash = actualHash;
                    MapEditorAdminM5State.SaveResult(result);
                    MapEditorAdminM5State.SavePlan(pending);
                    ScheduleResume(pending.targetId);
                    return;
                }

                sourceBackup = File.ReadAllBytes(pending.sourceScenePath);
                var scene = EditorSceneManager.OpenScene(pending.sourceScenePath, OpenSceneMode.Single);
                WorkshopDocument.AcceptSavedSource(pending.sourceScenePath);
                var root = Find(scene, pending.targetId) ??
                    throw new InvalidOperationException("M5 target not found by stable ID.");
                if (!SourceClipUnchanged(pending))
                    throw new InvalidOperationException("Source animation clip changed before Save; commit blocked.");

                EnsureWriterLease(pending.sourceScenePath);
                using (WorkshopWriteLease.AsWriter(MapEditorAdminM1Controller.WriterOwner))
                {
                    WorkshopCommand.Run("Visual Admin M5 — apply", () =>
                    {
                        if (pending.physicsDirty)
                            WorkshopObjects.SetPhysics(root, pending.physicsDraft);

                        if (pending.colliderDirty)
                        {
                            if (pending.colliderAutofit)
                            {
                                if (pending.colliderDraft == null || pending.colliderDraft.kind != "Box")
                                    throw new InvalidOperationException("Autofit draft must be a validated Box proposal.");
                                WorkshopObjects.ApplyColliderProposalProtected(root,
                                    new Bounds(pending.colliderDraft.center, pending.colliderDraft.size),
                                    pending.confirmManualReplacement);
                            }
                            else
                            {
                                if (pending.colliderDraft == null)
                                    throw new InvalidOperationException("Manual collider draft is missing.");
                                WorkshopObjects.ConfigureCollider(root, pending.colliderDraft);
                            }
                        }

                        if (pending.animationDirty)
                        {
                            generatedClipPath = WorkshopAnimation.ApplyVisualAdminClip(root,
                                pending.animationClip,
                                pending.fixedPose,
                                pending.fixedTime,
                                pending.loop,
                                pending.speed,
                                root.name + "_VisualAdminM5");
                        }
                    });

                    // This is the existing selective scene writer. Unrelated instances are
                    // restored from the saved baseline before Unity serializes the source.
                    WorkshopSave.SaveInstanceSnapshot(root);
                }

                scene = EditorSceneManager.OpenScene(pending.sourceScenePath, OpenSceneMode.Single);
                root = Find(scene, pending.targetId) ??
                    throw new InvalidOperationException("M5 target disappeared after reopen.");
                Verify(pending, root, generatedClipPath);
                if (!SourceClipUnchanged(pending))
                    throw new InvalidOperationException("Original/vendor clip hash changed during M5 save.");

                string savedHash = WorkshopPaths.FileHash(pending.sourceScenePath);
                var catalogue = MapEditorAdminM5SourceScanner.Capture(scene, pending.sourceScenePath, savedHash,
                    MapEditorAdminM4Workspace.ActiveWorkingScenePath ?? StandaloneWorkingScene);
                MapEditorAdminM5State.SaveCatalogue(catalogue);
                var snapshot = catalogue.Find(pending.targetId) ??
                    throw new InvalidOperationException("Reopen catalogue did not contain the saved target.");
                UpdatePlanAfterSave(pending, snapshot, savedHash);

                result.status = "SAVED";
                result.message = "M5 physics/collider/animation saved through Workshop writer and verified after reopen.";
                result.savedHash = savedHash;
                result.targetId = pending.targetId;
                result.objectFingerprint = snapshot.objectFingerprint;
                result.cacheRevision = snapshot.cacheRevision;
                result.clipPath = generatedClipPath;
                result.profileRevision = snapshot.profileRevision;
                MapEditorAdminM5State.SaveResult(result);
                ScheduleResume(pending.targetId);
            }
            catch (Exception e)
            {
                Rollback(pending, sourceBackup, generatedClipPath);
                result.status = "ERROR";
                result.message = e.Message;
                MapEditorAdminM5State.SaveResult(result);
                if (pending != null) MapEditorAdminM5State.SavePlan(pending);
                ScheduleResume(pending?.targetId);
            }
            finally
            {
                processing = false;
            }
        }

        static void ProcessTrialRequest(MapAdminM5TrialRequest request)
        {
            if (processing || EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) return;
            processing = true;
            MapEditorAdminM5State.ClearTrialRequest();
            try
            {
                ValidateTrialRequest(request);
                if (string.Equals(request.action, "RETURN", StringComparison.Ordinal))
                {
                    ScheduleResume(request.targetId);
                    return;
                }
                if (string.Equals(request.action, "REPLAY", StringComparison.Ordinal))
                {
                    StartReplay(request);
                    return;
                }

                string currentHash = WorkshopPaths.FileHash(request.sourceScenePath);
                if (!string.Equals(currentHash, request.sourceHash, StringComparison.Ordinal))
                    throw new InvalidOperationException("TRIAL CONFLICT: source changed after the M5 plan was captured.");

                var scene = PrepareVisualTrialScene(request);
                var roots = ResolveTrialRoots(scene, request);
                ConfigureTrialPose(roots, request.fixedPose, request.fixedTime);
                PreparePlanForTrial(request, roots[0]);
                MapEditorAdminM5State.ClearResult();
                MapEditorAdminM5State.TrialPresentation = true;
                Selection.objects = roots.Cast<UnityEngine.Object>().ToArray();

                if (string.Equals(request.action, "MANUAL", StringComparison.Ordinal))
                {
                    WorkshopTrials.ConfigureVisualAdmin(request.scenarios,
                        request.seed,
                        request.limit,
                        request.openingOverride);
                    WorkshopTrials.EnterManual();
                }
                else
                {
                    var sourceCatalogue = MapEditorAdminM5State.LoadCatalogue() ??
                        throw new InvalidOperationException("M5 source catalogue disappeared before trial start.");
                    var sourceFingerprints = roots.ToDictionary(root =>
                    {
                        string id = root.GetComponent<RuntimeCollectibleBody>()?.StableInstanceId;
                        if (string.IsNullOrEmpty(id))
                            throw new InvalidOperationException("Trial target has no stable RuntimeCollectibleBody ID.");
                        return id;
                    }, root =>
                    {
                        string id = root.GetComponent<RuntimeCollectibleBody>().StableInstanceId;
                        return sourceCatalogue.Find(id)?.objectFingerprint ??
                               throw new InvalidOperationException("Authoritative source fingerprint is missing: " + id);
                    }, StringComparer.Ordinal);
                    WorkshopTrials.StartVisualAdmin(roots,
                        request.scenarios,
                        request.isolated,
                        request.seed,
                        request.limit,
                        request.openingOverride,
                        request.sourceScenePath,
                        request.sourceHash,
                        sourceFingerprints);
                }
            }
            catch (Exception e)
            {
                WorkshopTrials.VisualReplayPrepared = null;
                MapEditorAdminM5State.TrialPresentation = false;
                MapEditorAdminM5State.VisualSceneOverride = null;
                MapEditorAdminM5State.SaveResult(new MapAdminM5SaveResult
                {
                    operationId = request?.operationId,
                    status = "TRIAL_BLOCKED",
                    message = e.Message,
                    targetId = request?.targetId,
                    savedHash = request?.sourceHash
                });
                ScheduleResume(request?.targetId);
            }
            finally
            {
                processing = false;
            }
        }

        static void StartReplay(MapAdminM5TrialRequest request)
        {
            if (request.replayResultIndex < 0 || request.replayResultIndex >= WorkshopTrials.Results.Count)
                throw new InvalidOperationException("Replay result index is no longer available.");
            var result = WorkshopTrials.Results[request.replayResultIndex];
            if (result == null) throw new InvalidOperationException("Replay result is missing.");

            MapEditorAdminM5State.TrialPresentation = true;
            WorkshopTrials.VisualReplayPrepared = (scene, body) =>
            {
                try
                {
                    string id = body?.GetComponent<RuntimeCollectibleBody>()?.StableInstanceId;
                    if (string.IsNullOrEmpty(id))
                        throw new InvalidOperationException("Replay target has no stable ID.");
                    MapEditorAdminM5State.VisualSceneOverride = scene.path;
                    EnsureWriterLease(scene.path);
                    MapEditorAdminM1Bootstrap.PrepareWorkingScene(scene, id);
                    var plan = MapEditorAdminM5State.LoadPlan();
                    if (plan != null)
                    {
                        plan.active = true;
                        plan.tab = MapAdminM5Tab.Trials;
                        plan.targetId = id;
                        plan.targetName = body.name;
                        plan.dirty = false;
                        MapEditorAdminM5State.SavePlan(plan);
                    }
                }
                finally
                {
                    WorkshopTrials.VisualReplayPrepared = null;
                }
            };

            int cleared = PrepareDisposableScenesForReplay();
            if (cleared > 0)
                Debug.Log("M5_REPLAY_DISPOSABLE_DIRTY_SCENES_CLEARED count=" + cleared);
            WorkshopTrials.ReplayVisualAdmin(result);
        }

        internal static bool IsDisposableReplayScenePath(string path)
        {
            string normalized = (path ?? string.Empty).Replace('\\', '/');
            return string.Equals(normalized, StandaloneWorkingScene, StringComparison.Ordinal) ||
                   string.Equals(normalized, MapEditorAdminM4Workspace.WorkingScenePath, StringComparison.Ordinal) ||
                   normalized.StartsWith(WorkshopReplayFolder, StringComparison.Ordinal);
        }

        internal static int PrepareDisposableScenesForReplay()
        {
            var dirtyScenes = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .ToArray();
            if (dirtyScenes.Length == 0) return 0;

            var unexpected = dirtyScenes.FirstOrDefault(scene => !IsDisposableReplayScenePath(scene.path));
            if (unexpected.IsValid())
                throw new InvalidOperationException(
                    "Replay blocked: source scene has unsaved changes: " + unexpected.path);

            var m5Plan = MapEditorAdminM5State.LoadPlan();
            if (m5Plan?.dirty == true)
                throw new InvalidOperationException(
                    "Replay blocked: save or cancel the M5 authoring draft first.");

            if (dirtyScenes.Any(scene => string.Equals(scene.path,
                    MapEditorAdminM4Workspace.WorkingScenePath, StringComparison.Ordinal)) &&
                MapEditorAdminM4State.LoadDraft()?.dirty == true)
                throw new InvalidOperationException(
                    "Replay blocked: save or cancel the M4 authoring draft first.");

            foreach (var scene in dirtyScenes)
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException(
                        "Replay could not save the disposable working scene: " + scene.path);
            return dirtyScenes.Length;
        }

        static Scene PrepareVisualTrialScene(MapAdminM5TrialRequest request)
        {
            if (MapEditorAdminM4Workspace.Active &&
                string.Equals(MapEditorAdminM4Workspace.AuthoringSourceScenePath, request.sourceScenePath,
                    StringComparison.Ordinal))
            {
                MapEditorAdminM5State.VisualSceneOverride = null;
                EnsureWriterLease(request.sourceScenePath);
                return MapEditorAdminM4Workspace.RebuildWorkingCopy(request.targetId);
            }

            return PrepareStandaloneVisualCopy(request.sourceScenePath, request.sourceHash, request.targetId);
        }

        static Scene PrepareStandaloneVisualCopy(string sourcePath, string sourceHash, string targetId)
        {
            WorkshopPaths.RequireAssetPath(sourcePath, ".unity");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(sourcePath) == null)
                throw new FileNotFoundException("Visual Admin source scene is missing.", sourcePath);
            if (!string.Equals(WorkshopPaths.FileHash(sourcePath), sourceHash, StringComparison.Ordinal))
                throw new InvalidOperationException("Standalone Visual Admin source hash changed.");

            var sourceScene = EditorSceneManager.OpenScene(sourcePath, OpenSceneMode.Single);
            var sourceCatalogue = MapEditorAdminM5SourceScanner.Capture(sourceScene, sourcePath, sourceHash,
                StandaloneWorkingScene);
            WorkshopPaths.EnsureFolder(StandaloneWorkingFolder);
            File.Copy(sourcePath, StandaloneWorkingScene, true);
            AssetDatabase.ImportAsset(StandaloneWorkingScene,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            MapEditorAdminM5State.VisualSceneOverride = StandaloneWorkingScene;
            var working = EditorSceneManager.OpenScene(StandaloneWorkingScene, OpenSceneMode.Single);
            MapEditorAdminM1Bootstrap.PrepareWorkingScene(working, targetId);
            MapEditorAdminM5State.SaveCatalogue(sourceCatalogue);

            var visual = MapEditorAdminM1State.LoadVisual();
            if (visual != null)
            {
                visual.scenePath = StandaloneWorkingScene;
                visual.sourceHash = sourceHash;
                visual.targetId = targetId;
                visual.dirty = false;
                visual.revision++;
                MapEditorAdminM1State.SaveVisual(visual);
            }
            EnsureWriterLease(sourcePath);
            return working;
        }

        static GameObject[] ResolveTrialRoots(Scene scene, MapAdminM5TrialRequest request)
        {
            var ids = request.targetIds != null && request.targetIds.Count > 0
                ? request.targetIds.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.Ordinal).Take(64).ToArray()
                : new[] { request.targetId };
            if (ids.Length == 0) throw new InvalidOperationException("Trial target list is empty.");
            var roots = ids.Select(id => Find(scene, id) ??
                    throw new InvalidOperationException("Trial target is missing from the working scene: " + id))
                .ToArray();
            foreach (var root in roots)
                if (root.GetComponent<RuntimeCollectibleBody>() == null)
                    throw new InvalidOperationException("Trial target is not a production RuntimeCollectibleBody: " + root.name);
            return roots;
        }

        static void ConfigureTrialPose(IEnumerable<GameObject> roots, bool fixedPose, float fixedTime)
        {
            if (!float.IsFinite(fixedTime) || fixedTime < 0)
                throw new InvalidOperationException("Trial fixed pose time must be finite and non-negative.");
            var array = roots.ToArray();
            if (fixedPose && array.Any(x => x.GetComponent<WorkshopPoseAnimation>()?.clip == null))
                throw new InvalidOperationException("FIXED POSE requires a saved M5 animation clip on every selected object.");
            if (!array.Any(x => x.GetComponent<WorkshopPoseAnimation>() != null)) return;

            EnsureWriterLease(MapEditorAdminM4Workspace.Active
                ? MapEditorAdminM4Workspace.AuthoringSourceScenePath
                : (MapEditorAdminM5State.LoadPlan()?.sourceScenePath ?? array[0].scene.path));
            using (WorkshopWriteLease.AsWriter(MapEditorAdminM1Controller.WriterOwner))
            {
                WorkshopCommand.Run("Visual Admin M5 — trial pose mode", () =>
                {
                    foreach (var root in array)
                        if (root.GetComponent<WorkshopPoseAnimation>() != null)
                            WorkshopAnimation.ConfigureVisualAdminPoseMode(root, fixedPose, fixedTime);
                });
            }
        }

        static void PreparePlanForTrial(MapAdminM5TrialRequest request, GameObject primary)
        {
            var plan = MapEditorAdminM5State.LoadPlan();
            if (plan == null) return;
            plan.active = true;
            plan.tab = MapAdminM5Tab.Trials;
            plan.targetId = request.targetId;
            plan.targetName = primary != null ? WorkshopCatalogue.DisplayName(primary.name) : plan.targetName;
            plan.fixedPose = request.fixedPose;
            plan.fixedTime = request.fixedTime;
            plan.dirty = false;
            plan.physicsDirty = false;
            plan.colliderDirty = false;
            plan.colliderPreview = false;
            plan.animationDirty = false;
            MapEditorAdminM5State.SavePlan(plan);
        }

        internal static bool SourceClipUnchanged(MapAdminM5Plan pending)
        {
            if (pending == null) return false;
            bool hasPath = !string.IsNullOrEmpty(pending.sourceClipPath);
            bool hasHash = !string.IsNullOrEmpty(pending.sourceClipHash);
            if (!hasPath && !hasHash) return true;
            if (!hasPath || !hasHash) return false;
            return string.Equals(WorkshopPaths.FileHash(pending.sourceClipPath), pending.sourceClipHash,
                StringComparison.Ordinal);
        }

        static void ValidatePending(MapAdminM5Plan pending)
        {
            if (pending == null) throw new ArgumentNullException(nameof(pending));
            if (string.IsNullOrEmpty(pending.operationId)) throw new InvalidOperationException("M5 operation ID is missing.");
            WorkshopPaths.RequireAssetPath(pending.sourceScenePath, ".unity");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(pending.sourceScenePath) == null)
                throw new FileNotFoundException("M5 source scene is missing.", pending.sourceScenePath);
            if (string.IsNullOrEmpty(pending.sourceHash) || string.IsNullOrEmpty(pending.targetId))
                throw new InvalidOperationException("M5 source hash/target ID is missing.");
            if (!pending.dirty || !(pending.physicsDirty || pending.colliderDirty || pending.animationDirty))
                throw new InvalidOperationException("M5 pending save has no authored changes.");
            if (pending.colliderPreview)
                throw new InvalidOperationException("Collider PREVIEW cannot be saved. Apply or Cancel it first.");
            if (pending.physicsDirty && pending.physicsDraft == null)
                throw new InvalidOperationException("Physics draft is missing.");
            if (pending.colliderDirty && pending.colliderDraft == null)
                throw new InvalidOperationException("Collider draft is missing.");
            if (pending.animationDirty && pending.animationClip == null)
                throw new InvalidOperationException("Animation draft is missing.");
        }

        internal static void ValidateTrialRequest(MapAdminM5TrialRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrEmpty(request.operationId)) throw new InvalidOperationException("Trial operation ID is missing.");
            if (request.action != "RUN" && request.action != "MANUAL" && request.action != "REPLAY" &&
                request.action != "RETURN")
                throw new InvalidOperationException("Unknown M5 trial action: " + request.action);
            if (request.action == "RETURN")
            {
                if (string.IsNullOrEmpty(request.targetId))
                    throw new InvalidOperationException("M5 return target is missing.");
                return;
            }
            if (request.action == "REPLAY") return;
            WorkshopPaths.RequireAssetPath(request.sourceScenePath, ".unity");
            if (string.IsNullOrEmpty(request.sourceHash) || string.IsNullOrEmpty(request.targetId))
                throw new InvalidOperationException("Trial source/target is incomplete.");
            if (request.action == "RUN" && (request.scenarios == null || request.scenarios.Count == 0))
                throw new InvalidOperationException("Scenario trial requires at least one scenario.");
            if (!float.IsFinite(request.limit) || request.limit < .25f || request.limit > 120f)
                throw new InvalidOperationException("Trial limit must be between 0.25 and 120 seconds.");
            if (!float.IsFinite(request.openingOverride) || request.openingOverride < 0)
                throw new InvalidOperationException("Trial opening must be zero (auto) or positive and finite.");
        }

        static void Verify(MapAdminM5Plan pending, GameObject root, string generatedClipPath)
        {
            if (pending.physicsDirty && !PhysicsEqual(WorkshopObjects.DescribePhysics(root), pending.physicsDraft))
                throw new InvalidOperationException("Reopen verification failed for Rigidbody values.");

            if (pending.colliderDirty)
            {
                var saved = WorkshopObjects.DescribeColliders(root);
                WorkshopColliderDescriptor match;
                if (pending.colliderAutofit)
                {
                    match = saved.SingleOrDefault(x => x.kind == "Box" && string.IsNullOrEmpty(x.childPath));
                    if (saved.Count != 1 || match == null || !ColliderShapeEqual(match, pending.colliderDraft))
                        throw new InvalidOperationException("Reopen verification failed for autofit collider replacement.");
                }
                else
                {
                    match = saved.FirstOrDefault(x => x.kind == pending.colliderDraft.kind &&
                                                      x.componentIndex == pending.colliderDraft.componentIndex &&
                                                      string.Equals(x.childPath, pending.colliderDraft.childPath,
                                                          StringComparison.Ordinal));
                    if (match == null || !ColliderEqual(match, pending.colliderDraft))
                        throw new InvalidOperationException("Reopen verification failed for manual collider values.");
                }
                var author = root.GetComponent<WorkshopObjectAuthoring>();
                if (author == null || !author.manualColliders)
                    throw new InvalidOperationException("Saved collider was not protected as a Manual profile.");
            }

            if (pending.animationDirty)
            {
                if (string.IsNullOrEmpty(generatedClipPath) ||
                    AssetDatabase.LoadAssetAtPath<AnimationClip>(generatedClipPath) == null)
                    throw new InvalidOperationException("Generated M5 animation clip was not saved as an asset.");
                var pose = root.GetComponent<WorkshopPoseAnimation>() ??
                           throw new InvalidOperationException("WorkshopPoseAnimation was not saved on the target.");
                if (pose.clip == null || !string.Equals(AssetDatabase.GetAssetPath(pose.clip), generatedClipPath,
                        StringComparison.Ordinal))
                    throw new InvalidOperationException("Saved object does not reference the generated M5 clip.");
                if (!pose.overrideEnabled || pose.fixedPose != pending.fixedPose || pose.loop != pending.loop ||
                    !Near(pose.speed, pending.speed) ||
                    !Near(pose.fixedTime, Mathf.Clamp(pending.fixedTime, 0, pose.clip.length)))
                    throw new InvalidOperationException("Reopen verification failed for animation playback/pose mode.");
            }
        }

        static void UpdatePlanAfterSave(MapAdminM5Plan pending, MapAdminM5SourceSnapshot snapshot, string savedHash)
        {
            pending.operationId = null;
            pending.sourceHash = savedHash;
            pending.targetName = snapshot.displayName;
            pending.dirty = false;
            pending.physicsDirty = false;
            pending.physicsDraft = Clone(snapshot.physics);
            pending.colliderDirty = false;
            pending.colliderPreview = false;
            pending.colliderAutofit = false;
            pending.colliderPreviewBaseline = null;
            pending.colliderPreviewWasDirty = false;
            pending.confirmManualReplacement = false;
            pending.colliderIndex = 0;
            pending.colliderDraft = snapshot.colliders?.FirstOrDefault()?.Clone();
            pending.animationDirty = false;
            pending.animationClip = null;
            pending.sourceClipPath = snapshot.sourceClipPath;
            pending.sourceClipHash = snapshot.sourceClipHash;
            pending.selectedBonePath = snapshot.bonePaths?.FirstOrDefault();
            pending.fixedPose = snapshot.fixedPose;
            pending.fixedTime = snapshot.fixedTime;
            pending.loop = snapshot.loop;
            pending.speed = snapshot.speed;
            pending.revision++;
            MapEditorAdminM5State.SavePlan(pending);
        }

        static void Rollback(MapAdminM5Plan pending, byte[] sourceBackup, string generatedClipPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(generatedClipPath) &&
                    AssetDatabase.LoadAssetAtPath<AnimationClip>(generatedClipPath) != null)
                    AssetDatabase.DeleteAsset(generatedClipPath);

                if (pending != null && sourceBackup != null && !string.IsNullOrEmpty(pending.sourceScenePath))
                {
                    WorkshopPaths.AtomicBytes(pending.sourceScenePath, sourceBackup);
                    AssetDatabase.ImportAsset(pending.sourceScenePath,
                        ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                    EditorSceneManager.OpenScene(pending.sourceScenePath, OpenSceneMode.Single);
                    WorkshopDocument.AcceptSavedSource(pending.sourceScenePath);
                }
            }
            catch (Exception rollbackError)
            {
                Debug.LogError("M5 rollback failed: " + rollbackError);
            }
        }

        static void ScheduleResume(string targetId)
        {
            resumeTargetId = targetId;
            resumeRequested = true;
            MapEditorAdminM5State.TrialPresentation = false;
            MapEditorAdminM5State.VisualSceneOverride = null;
            Arm();
        }

        static void ResumeAuthoring()
        {
            var plan = MapEditorAdminM5State.LoadPlan();
            string targetId = !string.IsNullOrEmpty(resumeTargetId) ? resumeTargetId : plan?.targetId;
            resumeTargetId = null;
            MapEditorAdminM5State.TrialPresentation = false;
            MapEditorAdminM5State.VisualSceneOverride = null;

            if (MapEditorAdminM4Workspace.Active)
            {
                MapEditorAdminM4Workspace.PrepareResumeAfterSourceSave(targetId);
                EnsureWriterLease(MapEditorAdminM4Workspace.AuthoringSourceScenePath);
            }
            else if (plan != null && !string.IsNullOrEmpty(plan.sourceScenePath))
            {
                string hash = WorkshopPaths.FileHash(plan.sourceScenePath);
                PrepareStandaloneVisualCopy(plan.sourceScenePath, hash, targetId);
            }
            EditorApplication.EnterPlaymode();
        }

        static void EnsureWriterLease(string sourcePath)
        {
            if (!WorkshopWriteLease.Claim(MapEditorAdminM1Controller.WriterOwner, sourcePath, out var reason))
                throw new InvalidOperationException(reason);
        }

        static GameObject Find(Scene scene, string id)
        {
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(id)) return null;
            return WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                       .FirstOrDefault(x => x.StableInstanceId == id)?.gameObject ??
                   WorkshopWorld.InScene<WorkshopObjectAuthoring>(scene)
                       .FirstOrDefault(x => x.authoringId == id)?.gameObject;
        }

        static bool PhysicsEqual(WorkshopPhysicsDescriptor a, WorkshopPhysicsDescriptor b)
        {
            if (a == null || b == null) return a == b;
            return Near(a.mass, b.mass) && Near(a.linearDamping, b.linearDamping) &&
                   Near(a.angularDamping, b.angularDamping) && a.useGravity == b.useGravity &&
                   a.isKinematic == b.isKinematic && a.constraints == b.constraints &&
                   a.collisionDetectionMode == b.collisionDetectionMode &&
                   a.interpolation == b.interpolation &&
                   a.automaticCenterOfMass == b.automaticCenterOfMass &&
                   (a.automaticCenterOfMass || Near(a.centerOfMass, b.centerOfMass));
        }

        static bool ColliderEqual(WorkshopColliderDescriptor a, WorkshopColliderDescriptor b)
        {
            return a != null && b != null && a.enabled == b.enabled && a.trigger == b.trigger &&
                   ColliderShapeEqual(a, b);
        }

        static bool ColliderShapeEqual(WorkshopColliderDescriptor a, WorkshopColliderDescriptor b)
        {
            if (a == null || b == null || !string.Equals(a.kind, b.kind, StringComparison.Ordinal)) return false;
            if (!Near(a.center, b.center)) return false;
            return a.kind switch
            {
                "Box" => Near(a.size, b.size),
                "Sphere" => Near(a.radius, b.radius),
                "Capsule" => Near(a.radius, b.radius) && Near(a.height, b.height) &&
                             a.direction == b.direction,
                _ => false
            };
        }

        static bool Near(float a, float b, float epsilon = .0001f) => Mathf.Abs(a - b) <= epsilon;
        static bool Near(Vector3 a, Vector3 b, float epsilon = .0001f) => (a - b).sqrMagnitude <= epsilon * epsilon;
        static T Clone<T>(T value) where T : class => value == null
            ? null
            : JsonUtility.FromJson<T>(JsonUtility.ToJson(value));
    }
}
