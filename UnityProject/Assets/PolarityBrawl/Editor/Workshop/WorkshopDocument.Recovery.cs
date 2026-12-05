using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopSourceStamp { public string path, hash; }
    [Serializable] sealed class WorkshopDraftEnvelope { public int schemaVersion = 2; public string payload, payloadHash; }
    public static partial class WorkshopDocument
    {
        public static string CaptureSceneText(Scene scene)
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Нельзя снимать авторскую сцену из Play.");
            Directory.CreateDirectory(WorkshopPaths.DraftRoot);
            string temporary = Path.Combine(WorkshopPaths.DraftRoot, "author-" + Guid.NewGuid().ToString("N") + ".unity");
            try
            {
                if (!EditorSceneManager.SaveScene(scene, temporary, true)) throw new IOException("Unity не сохранила снимок сцены.");
                return Convert.ToBase64String(File.ReadAllBytes(temporary));
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        public static WorkshopSourceStamp[] CaptureSourceStamps()
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(SourcePath)) paths.Add(SourcePath);
            foreach (var change in WorkshopJournal.Changes)
                if (!string.IsNullOrEmpty(change.sourcePath)) paths.Add(change.sourcePath);
            if (!string.IsNullOrEmpty(SourcePath) && File.Exists(SourcePath))
                foreach (var dependency in AssetDatabase.GetDependencies(SourcePath, true))
                    if (dependency.StartsWith("Assets/", StringComparison.Ordinal)) paths.Add(dependency);
            // Include persistent references of unsaved additions as well as the saved scene's dependencies.
            var active=SceneManager.GetActiveScene();
            if(active.IsValid()&&active.path==SourcePath)
                foreach(var root in active.GetRootGameObjects())
                    foreach(var component in root.GetComponentsInChildren<Component>(true))
                    {
                        if(component==null)continue;var so=new SerializedObject(component);var property=so.GetIterator();
                        while(property.Next(true))if(property.propertyType==SerializedPropertyType.ObjectReference&&property.objectReferenceValue!=null)
                        {string asset=AssetDatabase.GetAssetPath(property.objectReferenceValue);if(asset.StartsWith("Assets/",StringComparison.Ordinal)&&!asset.EndsWith(".unity",StringComparison.Ordinal))paths.Add(asset);}
                    }
            foreach (string dependency in WorkshopAnimation.SourcePaths()) paths.Add(dependency);
            return paths.OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => new WorkshopSourceStamp { path = p, hash = SourceHash(p) }).ToArray();
        }
        public static void WriteDraft(WorkshopDraft draft)
        {
            if (draft == null || string.IsNullOrEmpty(draft.sceneText) || WorkshopPaths.HashBytes(SceneBytes(draft)) != draft.sceneHash)
                throw new InvalidDataException("Снимок сцены не прошёл проверку целостности.");
            string payload = JsonUtility.ToJson(draft);
            var envelope = new WorkshopDraftEnvelope { payload = payload, payloadHash = WorkshopPaths.Hash(payload) };
            string text = JsonUtility.ToJson(envelope, true);
            ParseDraft(text); // Validate the complete document before replacing the previous complete recovery point.
            WorkshopPaths.AtomicText(DraftPath, text);
        }
        public static WorkshopDraft ParseDraft(string text)
        {
            var envelope = JsonUtility.FromJson<WorkshopDraftEnvelope>(text);
            WorkshopDraft draft;
            if (envelope != null && !string.IsNullOrEmpty(envelope.payload))
            {
                if (envelope.schemaVersion != 2 || WorkshopPaths.Hash(envelope.payload) != envelope.payloadHash)
                    throw new InvalidDataException("Контрольная сумма черновика не совпала.");
                draft = JsonUtility.FromJson<WorkshopDraft>(envelope.payload);
            }
            else draft = JsonUtility.FromJson<WorkshopDraft>(text);
            if (draft == null || draft.schemaVersion < 1 || draft.schemaVersion > 2 ||
                string.IsNullOrEmpty(draft.sourcePath) || string.IsNullOrEmpty(draft.sceneText) ||
                WorkshopPaths.HashBytes(SceneBytes(draft)) != draft.sceneHash)
                throw new InvalidDataException("Черновик повреждён или имеет неподдерживаемую схему.");
            draft.changes ??= new(); draft.journal ??= new(); draft.sources ??= Array.Empty<WorkshopSourceStamp>();
            return draft;
        }
        public static void ValidateDraftSources(WorkshopDraft draft)
        {
            if (WorkshopPaths.FileHash(draft.sourcePath) != draft.sourceHash)
                throw new InvalidOperationException("Исходная карта изменилась. Черновик оставлен без изменений.");
            foreach (var source in draft.sources)
                if (source == null || WorkshopPaths.FileHash(source.path) != source.hash)
                    throw new InvalidOperationException("Исходный ассет изменился: " + source?.path + ". Восстановление остановлено до записи.");
        }
        public static Scene RestoreDraft(WorkshopDraft draft, string destination)
        {
            WorkshopWorld.RequireEdit(); ValidateDraftSources(draft); WorkshopPaths.RequireAssetPath(destination, ".unity");
            if (File.Exists(destination)) throw new IOException("Восстановление требует нового имени карты.");
            WorkshopAnimation.StopPreview();
            WorkshopPaths.AtomicBytes(destination, SceneBytes(draft)); AssetDatabase.ImportAsset(destination);
            var scene = EditorSceneManager.OpenScene(destination); SourcePath = null; Attach(scene);
            WorkshopJournal.Clear();
            WorkshopJournal.Changes.AddRange(draft.changes); WorkshopJournal.Operations.AddRange(draft.journal);
            foreach (var change in WorkshopJournal.Changes) change.sourcePath = destination;
            WorkshopCommand.Run("Восстановить явные правки", () => {
                foreach (var change in WorkshopJournal.Changes.Where(c => c.fromPlay)) WorkshopJournal.Apply(change, true);
                foreach (var change in WorkshopJournal.Changes) change.fromPlay = false;
                WorkshopCommand.RefreshCaches();
            });
            WorkshopAnimation.ImportDraft(draft.animationState);
            WorkshopJournal.Note("Восстановлена отдельная копия, включая клип и журнал. История Unity Undo до перезапуска не восстанавливается.");
            return scene;
        }
        public static void ApplyPlayChanges()
        {
            if(WorkshopWriteGuard.IsHandoffActive)
                throw new InvalidOperationException("Изменения из Play не применяются во время операции M6B.");
            WorkshopWorld.RequireEdit();
            var changes = WorkshopJournal.Changes.Where(c => c.fromPlay).ToArray();
            foreach (var change in changes)
            {
                RequireUnchanged(change.sourcePath);
                if (WorkshopJournal.Resolve(change) == null) throw new InvalidOperationException("Авторская цель больше не существует: " + change.label);
            }
            WorkshopCommand.Run("Перенести авторские правки из Play", () => {
                foreach (var change in changes) WorkshopJournal.Apply(change, true);
                WorkshopCommand.RefreshCaches();
                foreach (var change in changes) change.fromPlay = false;
                WorkshopJournal.Note("Перенесены только явные авторские параметры; скорости, счёт и физические падения исключены.");
            });
        }
        public static void SaveSceneSnapshot(Scene scene)
        {
            WorkshopWriteLease.Require();
            WorkshopWorld.RequireEdit(); Attach(scene); RequireUnchanged(scene.path); WorkshopAnimation.StopPreview();
            byte[] previous = File.ReadAllBytes(scene.path);
            WorkshopCommand.Run("Подготовить карту к сохранению", () => WorkshopWorld.PrepareSave(scene));
            RequireUnchanged(scene.path);
            // Unity owns scene serialization and its object identifiers; no text-level scene mutation.
            try
            {
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Unity не сохранила карту.");
            }
            catch
            {
                WorkshopPaths.AtomicBytes(Path.Combine(WorkshopPaths.DraftRoot, "last-save-before.unity"), previous);
                throw; // Preserve the recovery image; never blindly overwrite a concurrent external writer.
            }
            AcceptSavedSource(scene.path); WorkshopJournal.AcceptChanges(scene.path);
            WorkshopJournal.Note("Сохранена карта: " + scene.path);
            cachedSceneText = null; SaveDraft();
        }
        public static void DiscardDraftAndReload()
        {
            WorkshopWorld.RequireEdit();
            string path = SceneManager.GetActiveScene().path;
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("У карты нет сохранённого источника.");
            if (!WorkshopPaths.Confirm("Отбросить правки и черновик?", "Будут удалены несохранённые изменения и текущий recovery-черновик. Сохранённая карта останется.")) return;
            WorkshopAnimation.ClearDraft();
            EditorSceneManager.OpenScene(path); WorkshopJournal.Clear(); AcceptSavedSource(path);
            if (File.Exists(DraftPath)) File.Delete(DraftPath);
            cachedSceneText = null; savedRevision = WorkshopJournal.Revision;
        }
    }
}
