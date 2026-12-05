using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [InitializeOnLoad]
    public static class MapEditorAdminM3SaveBridge
    {
        static bool processing, resumeRequested;

        static MapEditorAdminM3SaveBridge()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Arm();
        }

        public static void Arm()
        {
            EditorApplication.update -= RecoveryPump;
            EditorApplication.update += RecoveryPump;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode)
                Arm();
        }

        static void RecoveryPump()
        {
            if (MapEditorAdminM6BCoordinator.IsHandoffActive) return;
            if (processing || EditorApplication.isCompiling) return;
            var pending = MapEditorAdminM3State.LoadPending();
            if (pending != null)
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                EditorApplication.update -= RecoveryPump;
                TryProcessPending();
                return;
            }

            if (resumeRequested)
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                resumeRequested = false;
                EditorApplication.update -= RecoveryPump;
                if (MapEditorAdminM4Workspace.Active)
                {
                    var result = MapEditorAdminM3State.LoadResult();
                    MapEditorAdminM4Workspace.PrepareResumeAfterSourceSave(result?.selectedIds?.FirstOrDefault());
                }
                EditorApplication.EnterPlaymode();
                return;
            }

            EditorApplication.update -= RecoveryPump;
        }

        static void TryProcessPending()
        {
            if (processing || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            var pending = MapEditorAdminM3State.LoadPending();
            if (pending == null) return;
            processing = true;
            MapEditorAdminM3State.ClearPending();
            try { Process(pending); }
            finally { processing = false; }
        }

        static void Process(MapAdminM3Plan plan)
        {
            byte[] sourceBackup = null;
            var result = new MapAdminM3SaveResult
            {
                operationId = plan.operationId,
                status = "ERROR",
                message = "M3 save did not complete."
            };
            try
            {
                if (string.IsNullOrEmpty(plan.scenePath))
                    throw new InvalidOperationException("M3 draft has no source scene.");
                string actualHash = WorkshopPaths.FileHash(plan.scenePath);
                if (actualHash != plan.sourceHash)
                {
                    Refresh(plan.scenePath);
                    result.status = "CONFLICT";
                    result.message = "Источник изменился после начала визуальной правки. Draft сохранён; файл не перезаписан.";
                    result.savedHash = actualHash;
                    result.selectedIds = new List<string>(plan.selectedIds);
                    MapEditorAdminM3State.SaveResult(result);
                    ScheduleResume();
                    return;
                }

                sourceBackup = File.ReadAllBytes(plan.scenePath);
                var scene = Refresh(plan.scenePath);
                WorkshopDocument.AcceptSavedSource(plan.scenePath);
                var draftToSaved = new Dictionary<string, string>(StringComparer.Ordinal);
                using (WorkshopWriteLease.AsWriter(MapEditorAdminM1Controller.WriterOwner))
                {
                    WorkshopCommand.Run("Visual Admin M3 — применить draft", () =>
                    {
                        foreach (var state in plan.existing.Where(x => !x.deleted))
                        {
                            var root = Find(scene, state.id) ??
                                throw new InvalidOperationException("M3 existing target is missing: " + state.id);
                            ApplyTransform(root, state.position, state.rotation, state.scale);
                        }

                        foreach (var group in plan.drafts
                            .Where(x => x.kind == "duplicate" && !string.IsNullOrEmpty(x.duplicateGroupId))
                            .GroupBy(x => x.duplicateGroupId))
                        {
                            var items = group.ToArray();
                            var sources = items.Select(x => Find(scene, x.sourceId) ??
                                throw new InvalidOperationException("Duplicate source is missing: " + x.sourceId)).ToArray();
                            var copies = WorkshopWorld.DuplicateObjects(sources);
                            if (copies.Length != items.Length)
                                throw new InvalidOperationException("Duplicate count mismatch.");
                            for (int i = 0; i < items.Length; i++)
                            {
                                ApplyTransform(copies[i], items[i].position, items[i].rotation, items[i].scale);
                                draftToSaved[items[i].draftId] = Identity(copies[i]);
                                if (!items[i].active)
                                    WorkshopWorld.DeleteObjects(new[] { copies[i] }, true);
                            }
                        }

                        foreach (var item in plan.drafts.Where(x => x.kind == "place" && x.active))
                        {
                            string path = AssetDatabase.GUIDToAssetPath(item.sourceGuid);
                            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                            if (prefab == null)
                                throw new InvalidOperationException("Placement source is missing: " + item.sourceGuid);
                            var placed = WorkshopWorld.Place(prefab, item.position, item.rotation, item.scale, true);
                            // Place() interprets Y as support height. The visual draft stores the
                            // root pose after ground alignment, so restore that exact root pose.
                            ApplyTransform(placed, item.position, item.rotation, item.scale);
                            if (!item.allowOverlap && WorkshopWorld.Overlapping(placed).Count > 0)
                                throw new InvalidOperationException("Placement became intersecting before Save. Draft preserved.");
                            draftToSaved[item.draftId] = Identity(placed);
                        }

                        var deleteRoots = plan.existing.Where(x => x.deleted)
                            .Select(x => Find(scene, x.id))
                            .Where(x => x != null)
                            .ToArray();
                        if (deleteRoots.Length > 0)
                            WorkshopWorld.DeleteObjects(deleteRoots, true);
                    });

                    WorkshopDocument.SaveSceneSnapshot(scene);
                }

                scene = Refresh(plan.scenePath);
                var verifiedIds = new List<string>();
                foreach (var state in plan.existing)
                {
                    var root = Find(scene, state.id);
                    if (state.deleted)
                    {
                        if (root != null) throw new InvalidOperationException("Deleted object returned after reopen: " + state.id);
                        continue;
                    }
                    if (root == null) throw new InvalidOperationException("Existing object disappeared after reopen: " + state.id);
                    VerifyTransform(root, state.position, state.rotation, state.scale);
                }

                foreach (var item in plan.drafts.Where(x => x.active))
                {
                    if (!draftToSaved.TryGetValue(item.draftId, out var id) || string.IsNullOrEmpty(id))
                        throw new InvalidOperationException("Draft object has no saved stable ID: " + item.draftId);
                    var root = Find(scene, id) ?? throw new InvalidOperationException("Saved draft object missing after reopen: " + id);
                    VerifyTransform(root, item.position, item.rotation, item.scale);
                }

                foreach (var id in plan.selectedIds)
                {
                    if (draftToSaved.TryGetValue(id, out var mapped)) verifiedIds.Add(mapped);
                    else if (Find(scene, id) != null) verifiedIds.Add(id);
                }

                string savedHash = WorkshopPaths.FileHash(plan.scenePath);
                result.status = "SAVED";
                result.message = "M3 draft сохранён и подтверждён повторным открытием.";
                result.savedHash = savedHash;
                result.selectedIds = verifiedIds;
                result.created = draftToSaved.Select(x => new MapAdminM3Created
                {
                    draftId = x.Key,
                    savedId = x.Value,
                    sourceId = plan.drafts.FirstOrDefault(d => d.draftId == x.Key)?.sourceId
                }).ToList();

                string visualId = verifiedIds.FirstOrDefault();
                if (string.IsNullOrEmpty(visualId))
                    visualId = plan.existing.FirstOrDefault(x => !x.deleted && Find(scene, x.id) != null)?.id;
                if (!string.IsNullOrEmpty(visualId))
                {
                    var root = Find(scene, visualId);
                    var visual = MapEditorAdminM1State.LoadVisual() ?? new MapAdminVisualState();
                    visual.scenePath = plan.scenePath;
                    visual.targetId = visualId;
                    visual.targetName = root != null ? root.name : visual.targetName;
                    visual.desiredPosition = root != null ? root.transform.position : visual.desiredPosition;
                    visual.sourceHash = savedHash;
                    visual.dirty = false;
                    visual.revision++;
                    MapEditorAdminM1State.SaveVisual(visual);
                }

                MapEditorAdminM3State.ClearDraft();
                MapEditorAdminM3State.SaveResult(result);
                ScheduleResume();
            }
            catch (Exception e)
            {
                try
                {
                    if (sourceBackup != null)
                    {
                        WorkshopPaths.AtomicBytes(plan.scenePath, sourceBackup);
                        AssetDatabase.ImportAsset(plan.scenePath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                    }
                    Refresh(plan.scenePath);
                }
                catch { }
                result.status = "ERROR";
                result.message = e.Message;
                result.selectedIds = new List<string>(plan.selectedIds);
                MapEditorAdminM3State.SaveResult(result);
                ScheduleResume();
            }
        }

        static void ApplyTransform(GameObject root, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            WorkshopCommand.RequireFinite(position, "M3 position");
            WorkshopScaleMath.RequirePositive(scale, "M3 scale");
            var delta = position - root.transform.position;
            if (delta.sqrMagnitude > .0000001f)
                WorkshopObjects.MoveSelection(new[] { root }, delta);
            var turn = rotation * Quaternion.Inverse(root.transform.rotation);
            if (Quaternion.Angle(Quaternion.identity, turn) > .0001f)
                WorkshopObjects.RotateSelection(new[] { root }, root.transform.position, turn);
            if ((root.transform.localScale - scale).sqrMagnitude > .0000001f)
                WorkshopObjects.SetScale(root, scale);
        }

        static void VerifyTransform(GameObject root, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if ((root.transform.position - position).sqrMagnitude > .00001f)
                throw new InvalidOperationException("Saved position mismatch: " + root.name);
            if (Quaternion.Angle(root.transform.rotation, rotation) > .01f)
                throw new InvalidOperationException("Saved rotation mismatch: " + root.name);
            if ((root.transform.localScale - scale).sqrMagnitude > .00001f)
                throw new InvalidOperationException("Saved scale mismatch: " + root.name);
        }

        static Scene Refresh(string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new InvalidOperationException("M3 scene path is empty.");
            return EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        }

        static GameObject Find(Scene scene, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var body = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).FirstOrDefault(x => x.StableInstanceId == id);
            if (body != null) return body.gameObject;
            var author = WorkshopWorld.InScene<WorkshopObjectAuthoring>(scene).FirstOrDefault(x => x.authoringId == id);
            return author != null ? author.gameObject : null;
        }

        static string Identity(GameObject root) =>
            root.GetComponent<RuntimeCollectibleBody>()?.StableInstanceId ??
            root.GetComponent<WorkshopObjectAuthoring>()?.authoringId;

        static void ScheduleResume()
        {
            resumeRequested = true;
            Arm();
        }
    }
}
