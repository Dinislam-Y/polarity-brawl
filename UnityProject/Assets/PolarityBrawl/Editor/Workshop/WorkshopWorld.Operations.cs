using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopWorld
    {
        static string NewMap(string path, bool empty)
        {
            RequireEdit(); WorkshopPaths.RequireAssetPath(path, ".unity");
            if (File.Exists(path)) throw new IOException("Новая карта не может перезаписать существующий файл.");
            var current = SceneManager.GetActiveScene();
            if (Session(current) == null) throw new InvalidOperationException("Откройте игровую арену-основу.");
            WorkshopAnimation.StopPreview(); WorkshopPaths.EnsureFolder(Path.GetDirectoryName(path));
            Scene template = current; bool closeTemplate = false;
            if (empty && current.path != BaseScene)
            {
                template = SceneManager.GetSceneByPath(BaseScene);
                if (!template.IsValid()) { template = EditorSceneManager.OpenScene(BaseScene, OpenSceneMode.Additive); closeTemplate = true; }
            }
            string sourceGuid = AssetDatabase.AssetPathToGUID(template.path);
            try
            {
                // Serialize the copy outside Assets first. Native Save-As of a scene with inline resources
                // can trigger a scene import while Unity is still serializing the original.
                var bytes=Convert.FromBase64String(WorkshopDocument.CaptureSceneText(template));
                WorkshopPaths.AtomicBytes(path,bytes);AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            }
            finally { if (closeTemplate) EditorSceneManager.CloseScene(template, true); }
            var scene = EditorSceneManager.OpenScene(path); WorkshopDocument.Attach(scene); WorkshopJournal.Clear();
            WorkshopCommand.Run(empty ? "Новая пустая карта" : "Копия карты", () => {
                var contract = Contract(scene); Undo.RecordObject(contract, "Идентичность карты");
                contract.mapId = Guid.NewGuid().ToString("N"); contract.displayName = Path.GetFileNameWithoutExtension(path);
                contract.sourceSceneGuid = sourceGuid;
                foreach (var cityIdentity in InScene<CityMapIdentity>(scene))
                    Undo.DestroyObjectImmediate(cityIdentity);
                if (empty) ClearLayout(scene); else WorkshopIdentity.Reidentify(scene.GetRootGameObjects());
                PrepareSave(scene);
            });
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Новая расстановка не сохранилась.");
            WorkshopDocument.AcceptSavedSource(path); WorkshopJournal.Note(empty ? "Создана пустая карта с игровыми сервисами" : "Создана копия с собственными идентификаторами");
            return path;
        }
        static void ClearLayout(Scene scene)
        {
            var bindings = InScene<ArenaSceneBindings>(scene).Single();
            var keep = new HashSet<Transform>(); var keepNode = new HashSet<Transform>();
            void Preserve(Component value) { if (value != null) keep.Add(value.transform); }
            Preserve(bindings.session); Preserve(bindings.gameplayCamera); Preserve(bindings.sun);
            Preserve(bindings.arenaSupport); Preserve(bindings.supportCollider); Preserve(bindings.curb); Preserve(bindings.lagoonApron);
            Preserve(bindings.aperture); Preserve(bindings.contactModifier); Preserve(bindings.canvas); Preserve(bindings.eventSystem);
            // These containers are referenced by services, but their old contents must not survive a blank map.
            foreach (var coordinator in InScene<LivingTrafficCoordinator>(scene)) keepNode.Add(coordinator.transform);
            foreach (var root in scene.GetRootGameObjects()) if (root.name == "PB_GHOST_RuntimeActors") keepNode.Add(root.transform);
            keepNode.Add(Contract(scene).contentRoot);
            foreach (var root in scene.GetRootGameObjects()) Prune(root.transform);
            void Prune(Transform node)
            {
                if (keep.Contains(node)) return;
                bool ancestor = keep.Any(k => k != null && k.IsChildOf(node)) || keepNode.Any(k => k != null && k.IsChildOf(node));
                if (keepNode.Contains(node) || ancestor)
                { foreach (var child in node.Cast<Transform>().ToArray()) Prune(child); }
                else Undo.DestroyObjectImmediate(node.gameObject);
            }
        }
        static GameObject PlaceCore(GameObject prefab, Vector3 position, Quaternion rotation, Vector3 scale, bool allowOverlap)
        {
            RequireEdit(); WorkshopCommand.RequireFinite(position, "placement"); WorkshopScaleMath.RequirePositive(scale, "placement scale");
            if (prefab == null || !EditorUtility.IsPersistent(prefab)) throw new InvalidOperationException("Выберите существующий prefab.");
            if (prefab.GetComponentsInChildren<Component>(true).Any(c => c == null)) throw new InvalidOperationException("Prefab содержит Missing Script.");
            GameObject instance = null;
            WorkshopCommand.Run("Разместить " + prefab.name, () => {
                var scene = SceneManager.GetActiveScene(); var contract = Contract(scene);
                WorkshopDocument.TrackSource(AssetDatabase.GetAssetPath(prefab));
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                Undo.RegisterCreatedObjectUndo(instance, "Разместить prefab");
                instance.transform.SetParent(contract.contentRoot, false);
                instance.transform.SetPositionAndRotation(position, rotation);
                foreach (var body in instance.GetComponentsInChildren<RuntimeCollectibleBody>(true)) WorkshopObjects.Author(body.gameObject);
                WorkshopIdentity.Reidentify(new[] { instance });
                WorkshopObjects.SetScale(instance, scale); SnapToGround(instance, position.y);
                if (!allowOverlap && Overlapping(instance).Count > 0 &&
                    !WorkshopPaths.Confirm("Пересечение объектов", "Предмет пересекает другую геометрию. Разместить намеренно?"))
                    throw new OperationCanceledException("Размещение отменено, экземпляр не создан.");
                PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
                RebuildRegistries(scene); RefreshRoads(scene); Selection.activeGameObject = instance;
                WorkshopJournal.Note("Размещён " + prefab.name);
            });
            return instance;
        }
        public static GameObject[] DuplicateObjects(GameObject[] roots)
        {
            RequireEdit(); foreach (var root in roots) RequireContent(root);
            GameObject[] copies = null;
            WorkshopCommand.Run("Дублировать выделение", () => {
                var scene = SceneManager.GetActiveScene();
                var result = WorkshopClone.Copy(roots, scene, Contract(scene).contentRoot, value =>
                    value is RuntimeCollectibleBody || value is CargoTruck || value is LivingTrafficAgent ? null : value);
                copies = result.roots.ToArray();
                for (int i = 0; i < roots.Length; i++)
                {
                    copies[i].transform.SetPositionAndRotation(roots[i].transform.position + Vector3.right, roots[i].transform.rotation);
                    copies[i].transform.localScale = WorkshopScaleMath.OrthogonalWorldScale(roots[i].transform);
                }
                WorkshopIdentity.Reidentify(copies); RebuildRegistries(scene); RefreshRoads(scene);
                Selection.objects = copies; WorkshopJournal.Note("Скопировано независимых корней: " + copies.Length);
            });
            return copies;
        }
        public static void DeleteObjects(GameObject[] roots,bool confirmedRoadImpact=false)
        {
            RequireEdit(); if (roots == null || roots.Length == 0) return;
            foreach (var root in roots) RequireContent(root);
            WorkshopDependencyGuard.RequireRemovalSafe(roots);
            string roadImpact=WorkshopRoadEditor.RemovalImpact(roots);
            if(roadImpact!=null&&!confirmedRoadImpact&&!WorkshopPaths.Confirm("Удаление дорог и связей",roadImpact))return;
            WorkshopCommand.Run("Удалить выделение", () => {
                WorkshopRoadEditor.RemoveAssociatedRules(roots);
                var scene = roots[0].scene; foreach (var root in roots) Undo.DestroyObjectImmediate(root);
                RebuildRegistries(scene); RefreshRoads(scene);
                WorkshopJournal.Note("Удалены экземпляры: " + roots.Length + ". Исходные ассеты не менялись.");
            });
        }
        public static void RequireContent(GameObject root)
        {
            if (root == null || EditorUtility.IsPersistent(root) || root.scene != SceneManager.GetActiveScene())
                throw new InvalidOperationException("Выберите экземпляр активной карты.");
            if (root.GetComponentInChildren<PolarityArenaSession>(true) != null || root.GetComponentInChildren<Camera>(true) != null ||
                root.GetComponentInChildren<WorkshopRoadNetwork>(true) != null || root.GetComponentInChildren<LivingTrafficCoordinator>(true) != null)
                throw new InvalidOperationException("Игровые сервисы не являются строительными объектами.");
            foreach (var bindings in InScene<ArenaSceneBindings>(root.scene))
            {
                var protectedNodes = new[] { bindings.arenaSupport, bindings.curb, bindings.lagoonApron, bindings.aperture,
                    bindings.canvas != null ? bindings.canvas.transform : null, bindings.eventSystem != null ? bindings.eventSystem.transform : null };
                if (protectedNodes.Any(t => t != null && (t == root.transform || t.IsChildOf(root.transform))))
                    throw new InvalidOperationException("Опора, отверстие и игровой интерфейс защищены от удаления/копирования.");
            }
        }
        public static void RefreshRoads(Scene scene)
        {
            var roads = InScene<WorkshopRoadSegment>(scene);
            var network = InScene<WorkshopRoadNetwork>(scene).SingleOrDefault();
            if (roads.Length == 0 && network == null) return;
            WorkshopRoadEditor.ApplyPlan(scene, WorkshopRoadEditor.BuildPlan(roads));
        }
    }
}
