using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopWorld
    {
        static string SaveBlockSnapshot(GameObject[] objects, string path)
        {
            RequireEdit(); WorkshopPaths.RequireAssetPath(path, ".prefab");
            if (objects == null || objects.Length == 0 || File.Exists(path))
                throw new InvalidOperationException("Выберите объекты и новое имя участка. Существующий шаблон не перезаписывается.");
            foreach (var root in objects) { RequireContent(root); WorkshopScaleMath.OrthogonalWorldScale(root.transform); }
            WorkshopAnimation.StopPreview();
            var sourceScene = objects[0].scene; var stage = EditorSceneManager.NewPreviewScene();
            var group = new GameObject(Path.GetFileNameWithoutExtension(path)); SceneManager.MoveGameObjectToScene(group, stage);
            bool saved = false;
            try
            {
                WorkshopCommand.Run("Сохранить связанный участок", () => {
                    var copied = WorkshopClone.Copy(objects, stage, group.transform, null, true);
                    var centre = objects.Aggregate(Vector3.zero, (sum, root) => sum + root.transform.position) / objects.Length;
                    for (int i = 0; i < objects.Length; i++)
                    {
                        var source = objects[i].transform; var destination = copied.roots[i].transform;
                        destination.SetLocalPositionAndRotation(source.position - centre, source.rotation);
                        destination.localScale = WorkshopScaleMath.OrthogonalWorldScale(source);
                    }
                    var block = group.AddComponent<WorkshopBlock>(); block.blockId = Guid.NewGuid().ToString("N");
                    var roads = group.GetComponentsInChildren<WorkshopRoadSegment>(true);
                    var ids = new HashSet<string>(roads.Select(r => r.roadId), StringComparer.Ordinal);
                    var network = InScene<WorkshopRoadNetwork>(sourceScene).SingleOrDefault();
                    if (network != null) block.internalTurns = network.turns.Where(rule =>
                        ids.Contains(network.Edge(rule.incoming)?.roadId ?? "") && ids.Contains(network.Edge(rule.outgoing)?.roadId ?? ""))
                        .Select(rule => new WorkshopTurnRule { incoming = rule.incoming, outgoing = rule.outgoing, allowed = rule.allowed }).ToArray();
                    var ports = new List<Vector3>(); var portRoadIds = new List<string>();
                    foreach (var road in roads)
                    {
                        if (road.points.Length < 2) throw new InvalidOperationException("Дорога участка не имеет двух концов.");
                        ports.Add(group.transform.InverseTransformPoint(road.transform.TransformPoint(road.points[0]))); portRoadIds.Add(road.roadId);
                        ports.Add(group.transform.InverseTransformPoint(road.transform.TransformPoint(road.points[^1]))); portRoadIds.Add(road.roadId);
                    }
                    block.ports = ports.ToArray(); block.portRoadIds = portRoadIds.ToArray();
                    WorkshopObjects.Author(group); WorkshopPaths.EnsureFolder(Path.GetDirectoryName(path));
                    using var resources = new WorkshopAssetPromotion(group);
                    var result = PrefabUtility.SaveAsPrefabAsset(group, path, out bool success);
                    if (!success || result == null) throw new IOException("Unity не сохранила участок.");
                    resources.Commit(); saved = true;
                    WorkshopJournal.Note("Сохранён участок: " + path + ". Внутренние ссылки и вложенные prefab сохранены; сценовая сеть не копируется.");
                });
                return path;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(stage);
                if (!saved && AssetDatabase.LoadMainAssetAtPath(path) != null) AssetDatabase.DeleteAsset(path);
            }
        }
    }
}
