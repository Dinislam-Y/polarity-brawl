using System;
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
    public static class MapEditorAdminM1SaveBridge
    {
        static MapEditorAdminM1SaveBridge()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        public static void ExitForCommit()
        {
            if (!EditorApplication.isPlaying) throw new InvalidOperationException("Save bridge expects the visual session to be running.");
            EditorApplication.ExitPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredEditMode) return;
            if (MapEditorAdminM6BCoordinator.IsHandoffActive) return;
            var legacyScene = MapEditorAdminM1State.ConsumeLegacy();
            if (!string.IsNullOrEmpty(legacyScene))
            {
                WorkshopWriteLease.Release(MapEditorAdminM1Controller.WriterOwner);
                EditorApplication.delayCall += WorldWorkshopWindow.Open;
                return;
            }
            var pending = MapEditorAdminM1State.LoadPending();
            if (pending == null) return;
            MapEditorAdminM1State.ClearPending();
            EditorApplication.delayCall += () => ProcessPending(pending);
        }

        static void ProcessPending(MapAdminPendingCommit pending)
        {
            try
            {
                string actualHash = WorkshopPaths.FileHash(pending.scenePath);
                if (actualHash != pending.sourceHash)
                {
                    RefreshScene(pending.scenePath);
                    MapEditorAdminM1State.SaveResult(new MapAdminSaveResult
                    {
                        operationId = pending.operationId,
                        status = "CONFLICT",
                        message = "Источник изменился после начала визуальной правки.",
                        savedHash = actualHash,
                        targetId = pending.targetId,
                        position = pending.desiredPosition
                    });
                    ScheduleResume();
                    return;
                }

                var scene = RefreshScene(pending.scenePath);
                // The visual session already proved the file hash is exactly the baseline the
                // user edited. Synchronize the legacy writer to that independently validated
                // revision; a different on-disk hash was rejected above before any mutation.
                WorkshopDocument.AcceptSavedSource(pending.scenePath);
                var target = FindTarget(scene, pending.targetId);
                if (target == null) throw new InvalidOperationException("Объект визуальной правки не найден по устойчивому ID.");
                var delta = pending.desiredPosition - target.transform.position;
                using (WorkshopWriteLease.AsWriter(MapEditorAdminM1Controller.WriterOwner))
                {
                    WorkshopObjects.MoveSelection(new[] { target }, delta);
                    WorkshopSave.SaveInstanceSnapshot(target);
                }

                scene = RefreshScene(pending.scenePath);
                target = FindTarget(scene, pending.targetId);
                if (target == null) throw new InvalidOperationException("Сохранённый объект исчез после повторного открытия.");
                if ((target.transform.position - pending.desiredPosition).sqrMagnitude > .000001f)
                    throw new InvalidOperationException("Повторное открытие не подтвердило сохранённую позицию.");

                string savedHash = WorkshopPaths.FileHash(pending.scenePath);
                var visual = MapEditorAdminM1State.LoadVisual() ?? new MapAdminVisualState();
                visual.scenePath = pending.scenePath;
                visual.targetId = pending.targetId;
                visual.desiredPosition = target.transform.position;
                visual.sourceHash = savedHash;
                visual.dirty = false;
                visual.revision++;
                MapEditorAdminM1State.SaveVisual(visual);
                MapEditorAdminM1State.SaveResult(new MapAdminSaveResult
                {
                    operationId = pending.operationId,
                    status = "SAVED",
                    message = "Сохранено и подтверждено повторным открытием.",
                    savedHash = savedHash,
                    targetId = pending.targetId,
                    position = target.transform.position
                });
                ScheduleResume();
            }
            catch (Exception e)
            {
                try { RefreshScene(pending.scenePath); } catch { }
                MapEditorAdminM1State.SaveResult(new MapAdminSaveResult
                {
                    operationId = pending.operationId,
                    status = "ERROR",
                    message = e.Message,
                    targetId = pending.targetId,
                    position = pending.desiredPosition
                });
                ScheduleResume();
            }
        }

        static Scene RefreshScene(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Нет пути авторской сцены.");
            return EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        }

        static GameObject FindTarget(Scene scene, string id)
        {
            var body = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).FirstOrDefault(b => b.StableInstanceId == id);
            if (body != null) return body.gameObject;
            var author = WorkshopWorld.InScene<WorkshopObjectAuthoring>(scene).FirstOrDefault(a => a.authoringId == id);
            return author != null ? author.gameObject : null;
        }

        static void ScheduleResume()
        {
            EditorApplication.delayCall += () =>
            {
                if (!EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.EnterPlaymode();
            };
        }
    }
}
