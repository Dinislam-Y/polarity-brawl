using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [InitializeOnLoad]
    public static class MapEditorAdminM4ActionBridge
    {
        static bool processing, resumeRequested;

        static MapEditorAdminM4ActionBridge()
        {
            EditorApplication.playModeStateChanged += change =>
            {
                if(change==PlayModeStateChange.EnteredEditMode)Arm();
            };
            Arm();
        }

        public static void Arm()
        {
            EditorApplication.update-=Pump;
            EditorApplication.update+=Pump;
        }

        static void Pump()
        {
            if(MapEditorAdminM6BCoordinator.IsHandoffActive)return;
            if(processing||EditorApplication.isCompiling)return;
            var request=MapEditorAdminM4State.LoadAction();
            if(request!=null)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)return;
                EditorApplication.update-=Pump;
                Process(request);
                return;
            }
            if(resumeRequested)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)return;
                resumeRequested=false;
                EditorApplication.update-=Pump;
                MapEditorAdminM1Bootstrap.OpenM1();
                return;
            }
            EditorApplication.update-=Pump;
        }

        static void Process(MapAdminM4ActionRequest request)
        {
            processing=true;
            MapEditorAdminM4State.ClearAction();
            var result=new MapAdminM4ActionResult
            {
                operationId=request.operationId,action=request.action,status="ERROR",
                message="M4 action did not complete."
            };
            try
            {
                switch(request.action)
                {
                    case "SAVE_BLOCK": SaveBlock(request,result); break;
                    case "NEW_COPY": CreateMap(request,result,false); break;
                    case "NEW_EMPTY": CreateMap(request,result,true); break;
                    case "OPEN": OpenMap(request,result); break;
                    default: throw new InvalidOperationException("Неизвестное действие M4: "+request.action);
                }
            }
            catch(Exception e)
            {
                result.status="ERROR";
                result.message=e.Message;
                MapEditorAdminM4State.SaveActionResult(result);
                ResumeCurrentWorkspace();
            }
            finally { processing=false; }
        }

        static void SaveBlock(MapAdminM4ActionRequest request,MapAdminM4ActionResult result)
        {
            RequireSourceHash(request);
            var scene=EditorSceneManager.OpenScene(request.sourceScenePath,OpenSceneMode.Single);
            var roots=(request.selectedIds??new System.Collections.Generic.List<string>())
                .Select(id=>FindRoot(scene,id)??throw new InvalidOperationException("Предмет участка не найден: "+id))
                .ToList();
            if(string.IsNullOrEmpty(request.roadId))
                throw new InvalidOperationException("Для связанного участка нужна сохранённая дорога.");
            var road=WorkshopWorld.InScene<WorkshopRoadSegment>(scene)
                .FirstOrDefault(x=>x.roadId==request.roadId)??
                throw new InvalidOperationException("Дорога участка не найдена: "+request.roadId);
            var roadIds=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal){road.roadId};
            var network=WorkshopRoadEditor.Network(scene,false);
            if(network!=null)
            {
                foreach(var rule in network.turns??Array.Empty<WorkshopTurnRule>())
                {
                    var incoming=network.Edge(rule.incoming)?.roadId;
                    var outgoing=network.Edge(rule.outgoing)?.roadId;
                    if(incoming==road.roadId||outgoing==road.roadId)
                    {
                        if(!string.IsNullOrEmpty(incoming))roadIds.Add(incoming);
                        if(!string.IsNullOrEmpty(outgoing))roadIds.Add(outgoing);
                    }
                }
            }
            roots.AddRange(WorkshopWorld.InScene<WorkshopRoadSegment>(scene)
                .Where(x=>roadIds.Contains(x.roadId)).Select(x=>x.gameObject));
            roots=roots.Distinct().ToList();

            string name=string.IsNullOrWhiteSpace(request.targetPath)?"Связанный участок":request.targetPath.Trim();
            string path=WorkshopPaths.NewAsset(WorkshopPaths.AssetRoot+"/Blocks",name,".prefab");
            EnsureWriter(request.sourceScenePath);
            using(WorkshopWriteLease.AsWriter(MapEditorAdminM1Controller.WriterOwner))
                WorkshopWorld.SaveBlock(roots.ToArray(),path);

            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path)??
                throw new IOException("Сохранённый prefab участка не найден.");
            var block=prefab.GetComponent<WorkshopBlock>()??
                throw new InvalidOperationException("Prefab участка не содержит WorkshopBlock.");
            WorkshopCatalogue.instance.Rescan(false);
            result.status="SAVED";
            result.message="Участок сохранён в каталог; внутренние дороги и порты проверены.";
            result.path=path;
            result.savedHash=WorkshopPaths.FileHash(path);
            result.blockId=block.blockId;
            result.ports=block.ports?.Length??0;
            result.internalTurns=block.internalTurns?.Length??0;
            MapEditorAdminM4State.SaveActionResult(result);
            ResumeCurrentWorkspace();
        }

        static void CreateMap(MapAdminM4ActionRequest request,MapAdminM4ActionResult result,bool empty)
        {
            RequireSourceHash(request);
            EditorSceneManager.OpenScene(request.sourceScenePath,OpenSceneMode.Single);
            string folder=WorkshopPaths.AssetRoot+"/Maps";
            string name=empty?"Новая пустая карта":"Копия карты";
            string path=WorkshopPaths.NewAsset(folder,name,".unity");
            EnsureWriter(request.sourceScenePath);
            string created;
            using(WorkshopWriteLease.AsWriter(MapEditorAdminM1Controller.WriterOwner))
                created=WorkshopWorld.CreateFromCurrent(path,empty);
            var scene=SceneManager.GetActiveScene();
            var contract=WorkshopWorld.Contract(scene);
            result.status="SAVED";
            result.message=empty?"Создана пустая карта с игровыми сервисами.":"Создана независимая копия карты.";
            result.path=created;
            result.savedHash=WorkshopPaths.FileHash(created);
            result.mapId=contract.mapId;
            MapEditorAdminM4State.SaveActionResult(result);
            SelectWorkspaceAndResume(created,null);
        }

        static void OpenMap(MapAdminM4ActionRequest request,MapAdminM4ActionResult result)
        {
            if(string.IsNullOrEmpty(request.targetPath)||AssetDatabase.LoadAssetAtPath<SceneAsset>(request.targetPath)==null)
                throw new FileNotFoundException("Выбранная карта не найдена.",request.targetPath);
            var source=EditorSceneManager.OpenScene(request.targetPath,OpenSceneMode.Single);
            var contract=WorkshopWorld.Contract(source);
            WorkshopWorld.Session(source)?.ValidateOrThrow();
            result.status="SAVED";
            result.message="Source-карта открыта в Visual Admin.";
            result.path=request.targetPath;
            result.savedHash=WorkshopPaths.FileHash(request.targetPath);
            result.mapId=contract.mapId;
            MapEditorAdminM4State.SaveActionResult(result);
            SelectWorkspaceAndResume(request.targetPath,null);
        }

        static void RequireSourceHash(MapAdminM4ActionRequest request)
        {
            if(string.IsNullOrEmpty(request.sourceScenePath))
                throw new InvalidOperationException("M4 action has no source scene.");
            string actual=WorkshopPaths.FileHash(request.sourceScenePath);
            if(actual!=request.sourceHash)
                throw new InvalidOperationException("Source-карта изменилась до действия; операция отменена без записи.");
        }

        static void EnsureWriter(string sourcePath)
        {
            if(WorkshopWriteLease.ActiveOwner==MapEditorAdminM1Controller.WriterOwner)return;
            if(!WorkshopWriteLease.Claim(MapEditorAdminM1Controller.WriterOwner,sourcePath,out var reason))
                throw new InvalidOperationException(reason);
        }

        static GameObject FindRoot(Scene scene,string id)
        {
            var body=WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                .FirstOrDefault(x=>x.StableInstanceId==id);
            if(body!=null)return WorkshopObjects.Root(body.gameObject);
            var author=WorkshopWorld.InScene<WorkshopObjectAuthoring>(scene)
                .FirstOrDefault(x=>x.authoringId==id);
            return author!=null?WorkshopObjects.Root(author.gameObject):null;
        }

        static void ResumeCurrentWorkspace()
        {
            WorkshopWriteLease.Release(MapEditorAdminM1Controller.WriterOwner);
            if(MapEditorAdminM4Workspace.Active)
                MapEditorAdminM4Workspace.RebuildWorkingCopy(MapEditorAdminM1State.LoadVisual()?.targetId);
            resumeRequested=true;
            Arm();
        }

        static void SelectWorkspaceAndResume(string path,string targetId)
        {
            WorkshopWriteLease.Release(MapEditorAdminM1Controller.WriterOwner);
            MapEditorAdminM3State.ClearAll();
            MapEditorAdminM4State.ClearDraft();
            MapEditorAdminM4Workspace.SelectSource(path,targetId);
            resumeRequested=true;
            Arm();
        }
    }
}
