using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [InitializeOnLoad]
    public static class MapEditorAdminM4SaveBridge
    {
        static bool processing, resumeRequested;

        static MapEditorAdminM4SaveBridge()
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
            if(change==PlayModeStateChange.EnteredEditMode) Arm();
        }

        static void RecoveryPump()
        {
            if(MapEditorAdminM6BCoordinator.IsHandoffActive)return;
            if(processing || EditorApplication.isCompiling)return;
            var pending=MapEditorAdminM4State.LoadPending();
            if(pending!=null)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)return;
                EditorApplication.update-=RecoveryPump;
                TryProcess();
                return;
            }

            if(resumeRequested)
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode)return;
                resumeRequested=false;
                EditorApplication.update-=RecoveryPump;
                if(MapEditorAdminM4Workspace.Active)
                {
                    var visual=MapEditorAdminM1State.LoadVisual();
                    MapEditorAdminM4Workspace.PrepareResumeAfterSourceSave(visual?.targetId);
                }
                EditorApplication.EnterPlaymode();
                return;
            }

            EditorApplication.update-=RecoveryPump;
        }

        static void TryProcess()
        {
            if(processing || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)return;
            var plan=MapEditorAdminM4State.LoadPending();
            if(plan==null)return;
            processing=true;
            MapEditorAdminM4State.ClearPending();
            try { Process(plan); }
            finally { processing=false; }
        }

        static void Process(MapAdminM4Plan plan)
        {
            byte[] sourceBackup=null;
            var result=new MapAdminM4SaveResult
            {
                operationId=plan.operationId,
                status="ERROR",
                message="M4 save did not complete."
            };

            try
            {
                if(string.IsNullOrEmpty(plan.sourceScenePath))
                    throw new InvalidOperationException("M4 road draft has no source scene.");
                string actualHash=WorkshopPaths.FileHash(plan.sourceScenePath);
                if(actualHash!=plan.sourceHash)
                {
                    result.status="CONFLICT";
                    result.message="Источник изменился после начала M4-правки. Черновик сохранён; файл не перезаписан.";
                    result.savedHash=actualHash;
                    MapEditorAdminM4State.SaveResult(result);
                    ScheduleResume();
                    return;
                }

                sourceBackup=File.ReadAllBytes(plan.sourceScenePath);
                var scene=EditorSceneManager.OpenScene(plan.sourceScenePath,OpenSceneMode.Single);
                WorkshopDocument.AcceptSavedSource(plan.sourceScenePath);
                var mapping=new Dictionary<string,string>(StringComparer.Ordinal);

                using(WorkshopWriteLease.AsWriter(MapEditorAdminM1Controller.WriterOwner))
                {
                    RemoveTurnDrafts(scene,plan.turns);
                    foreach(var draft in plan.roads)
                    {
                        if(!string.IsNullOrEmpty(draft.sourceRoadId))
                        {
                            var road=FindRoad(scene,draft.sourceRoadId);
                            if(draft.deleted)
                            {
                                if(road!=null)WorkshopWorld.DeleteObjects(new[]{road.gameObject},true);
                                continue;
                            }
                            if(road==null)
                                throw new InvalidOperationException("Existing road is missing: "+draft.sourceRoadId);
                            WorkshopRoadEditor.EditRoad(road,"Visual Admin M4 — улица",()=>{
                                road.width=draft.width;
                                road.twoWay=draft.twoWay;
                                road.majorRoad=draft.majorRoad;
                                road.displayName=draft.displayName;
                                road.points=draft.points.Select(road.transform.InverseTransformPoint).ToArray();
                            });
                            mapping[draft.token]=road.roadId;
                            continue;
                        }

                        if(draft.deleted)continue;
                        var created=WorkshopRoadEditor.Create(draft.points,draft.width,draft.twoWay,draft.majorRoad);
                        created.displayName=string.IsNullOrWhiteSpace(draft.displayName)?"Улица":draft.displayName;
                        EditorUtility.SetDirty(created);
                        mapping[draft.token]=created.roadId;
                    }

                    ApplyTurnDrafts(scene,plan.turns);
                    ApplyRouteDrafts(scene,plan.routes);
                    ApplyMapDraft(scene,plan.map);
                    WorkshopDocument.SaveSceneSnapshot(scene);
                }

                scene=EditorSceneManager.OpenScene(plan.sourceScenePath,OpenSceneMode.Single);
                foreach(var draft in plan.roads)
                {
                    string id=!string.IsNullOrEmpty(draft.sourceRoadId)
                        ? draft.sourceRoadId
                        : mapping.GetValueOrDefault(draft.token);

                    if(draft.deleted)
                    {
                        if(!string.IsNullOrEmpty(id) && FindRoad(scene,id)!=null)
                            throw new InvalidOperationException("Deleted road returned after reopen: "+id);
                        continue;
                    }

                    if(string.IsNullOrEmpty(id))
                        throw new InvalidOperationException("Saved road has no ID: "+draft.token);
                    var road=FindRoad(scene,id) ??
                        throw new InvalidOperationException("Saved road missing after reopen: "+id);
                    VerifyRoad(road,draft);
                    if(!mapping.ContainsKey(draft.token))mapping[draft.token]=id;
                }

                var network=WorkshopRoadEditor.Network(scene,false);
                if(plan.roads.Any(x=>!x.deleted) && network==null)
                    throw new InvalidOperationException("Road network missing after reopen.");
                network?.ValidateOrThrow();
                VerifyTopology(scene,plan);
                VerifyMapDraft(scene,plan.map);

                string savedHash=WorkshopPaths.FileHash(plan.sourceScenePath);
                result.status="SAVED";
                result.message="M4-черновик сохранён и подтверждён повторным открытием.";
                result.savedHash=savedHash;
                result.roads=mapping.Select(x=>new MapAdminM4RoadMapping{token=x.Key,roadId=x.Value}).ToList();
                if(!string.IsNullOrEmpty(plan.selectedRoadToken) && mapping.TryGetValue(plan.selectedRoadToken,out var selected))
                    result.selectedRoadId=selected;
                else
                {
                    var selectedDraft=plan.roads.FirstOrDefault(x=>x.token==plan.selectedRoadToken);
                    result.selectedRoadId=selectedDraft?.sourceRoadId;
                }

                MapEditorAdminM4State.ClearDraft();
                MapEditorAdminM4State.SaveResult(result);
                ScheduleResume();
            }
            catch(Exception e)
            {
                result.status="ERROR";
                result.message=e.Message;
                try
                {
                    if(sourceBackup!=null)
                    {
                        WorkshopPaths.AtomicBytes(plan.sourceScenePath,sourceBackup);
                        AssetDatabase.ImportAsset(plan.sourceScenePath,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                    }
                    EditorSceneManager.OpenScene(plan.sourceScenePath,OpenSceneMode.Single);
                }
                catch { }
                MapEditorAdminM4State.SaveResult(result);
                ScheduleResume();
            }
        }

        static void ApplyMapDraft(Scene scene,MapAdminM4MapDraft map)
        {
            if(map==null||!map.changed)return;
            var session=WorkshopWorld.Session(scene)??throw new InvalidOperationException("Карта не содержит игровую сессию.");
            var camera=WorkshopWorld.InScene<ArenaFollowCamera>(scene).SingleOrDefault()??
                throw new InvalidOperationException("Карта не содержит игровую камеру.");
            WorkshopMapSettings.SetSpawn(session,map.spawn);
            WorkshopMapSettings.SetCamera(camera,map.customCamera,map.cameraSize,map.cameraAngles,map.cameraOffset,map.cameraDamping);
            ApplyReplenishmentDrafts(scene,map.replenishments);
        }

        static void VerifyMapDraft(Scene scene,MapAdminM4MapDraft map)
        {
            if(map==null||!map.changed)return;
            var session=WorkshopWorld.Session(scene)??throw new InvalidOperationException("Сессия исчезла после reopen.");
            var camera=WorkshopWorld.InScene<ArenaFollowCamera>(scene).SingleOrDefault()??
                throw new InvalidOperationException("Игровая камера исчезла после reopen.");
            if(Vector2.Distance(session.SpawnXZ,map.spawn)>.001f)
                throw new InvalidOperationException("Точка старта не совпала после reopen.");
            if(Mathf.Abs(camera.LandscapeOrthographicSize-map.cameraSize)>.001f||
               Vector3.Distance(camera.FixedEulerAngles,map.cameraAngles)>.001f||
               Vector3.Distance(camera.LandscapeRelativeOffset,map.cameraOffset)>.001f||
               Mathf.Abs(camera.DampingSeconds-map.cameraDamping)>.001f)
                throw new InvalidOperationException("Профиль игровой камеры не совпал после reopen.");
            VerifyReplenishmentDrafts(scene,map.replenishments);
        }

        static void ApplyReplenishmentDrafts(Scene scene,IReadOnlyList<MapAdminM4ReplenishmentDraft> drafts)
        {
            if(drafts==null)return;
            foreach(var draft in drafts)
            {
                var section=WorkshopWorld.InScene<ArenaMicroScene>(scene)
                    .FirstOrDefault(x=>x.ClusterId==draft.clusterId) ??
                    throw new InvalidOperationException("Участок пополнения не найден: "+draft.clusterId);
                var serialized=new SerializedObject(section);
                var independent=serialized.FindProperty("independentSlotReceipt");
                if(independent!=null&&independent.boolValue)
                {
                    if(draft.enabled)throw new InvalidOperationException("Независимый слот нельзя включить в атомарное пополнение: "+draft.clusterId);
                    continue;
                }
                if(section.ReplenishmentEnabled==draft.enabled)continue;
                WorkshopCommand.Run("Пополнение участка",()=>
                {
                    Undo.RecordObject(section,"Пополнение участка");
                    section.ConfigureReplenishment(draft.enabled);
                    section.ValidateOrThrow();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(section);
                    WorkshopJournal.Note("Пополнение "+draft.clusterId+": "+draft.enabled);
                });
            }
        }

        static void VerifyReplenishmentDrafts(Scene scene,IReadOnlyList<MapAdminM4ReplenishmentDraft> drafts)
        {
            if(drafts==null)return;
            foreach(var draft in drafts)
            {
                var section=WorkshopWorld.InScene<ArenaMicroScene>(scene)
                    .FirstOrDefault(x=>x.ClusterId==draft.clusterId) ??
                    throw new InvalidOperationException("Участок пополнения исчез после reopen: "+draft.clusterId);
                if(section.ReplenishmentEnabled!=draft.enabled)
                    throw new InvalidOperationException("Пополнение участка не совпало после reopen: "+draft.clusterId);
                section.ValidateOrThrow();
            }
        }

        static void RemoveTurnDrafts(Scene scene,IReadOnlyList<MapAdminM4TurnDraft> turns)
        {
            if(turns==null)return;
            var deleted=turns.Where(x=>x!=null&&x.deleted).ToList();
            if(deleted.Count==0)return;
            var network=WorkshopRoadEditor.Network(scene,false);
            if(network==null)return;
            Undo.RecordObject(network,"Visual Admin M4 — сброс ручных поворотов");
            var list=(network.turns??Array.Empty<WorkshopTurnRule>()).ToList();
            foreach(var draft in deleted)StripRule(scene,list,draft);
            network.turns=list.ToArray();
            network.revision++;
            network.ResetReservations();
            PrefabUtility.RecordPrefabInstancePropertyModifications(network);
        }

        static void StripRule(Scene scene,List<WorkshopTurnRule> list,MapAdminM4TurnDraft draft)
        {
            list.RemoveAll(x=>x.incoming==draft.incoming&&x.outgoing==draft.outgoing);
            foreach(var block in WorkshopWorld.InScene<WorkshopBlock>(scene))
            {
                if(block.internalTurns==null)continue;
                var kept=block.internalTurns
                    .Where(x=>!(x.incoming==draft.incoming&&x.outgoing==draft.outgoing))
                    .ToArray();
                if(kept.Length==block.internalTurns.Length)continue;
                Undo.RecordObject(block,"Сброс правила участка");
                block.internalTurns=kept;
                PrefabUtility.RecordPrefabInstancePropertyModifications(block);
            }
        }

        static void ApplyTurnDrafts(Scene scene,IReadOnlyList<MapAdminM4TurnDraft> turns)
        {
            if(turns==null||turns.Count==0)return;
            var network=WorkshopRoadEditor.Network(scene,false) ??
                throw new InvalidOperationException("Нет дорожной сети для ручных поворотов.");
            Undo.RecordObject(network,"Visual Admin M4 — ручные повороты");
            var list=(network.turns??Array.Empty<WorkshopTurnRule>()).ToList();
            foreach(var draft in turns)
            {
                var incoming=network.Edge(draft.incoming);
                var outgoing=network.Edge(draft.outgoing);
                if(draft.deleted)
                {
                    StripRule(scene,list,draft);
                    continue;
                }
                if(incoming==null||outgoing==null||incoming.to!=outgoing.from)
                    throw new InvalidOperationException("Ручной поворот больше не связан: "+draft.incoming+" > "+draft.outgoing);
                var old=list.FirstOrDefault(x=>x.incoming==draft.incoming&&x.outgoing==draft.outgoing);
                if(old==null)list.Add(new WorkshopTurnRule{incoming=draft.incoming,outgoing=draft.outgoing,allowed=draft.allowed});
                else old.allowed=draft.allowed;
                foreach(var block in WorkshopWorld.InScene<WorkshopBlock>(scene))
                {
                    var inner=block.internalTurns?.FirstOrDefault(
                        x=>x.incoming==draft.incoming&&x.outgoing==draft.outgoing);
                    if(inner==null||inner.allowed==draft.allowed)continue;
                    Undo.RecordObject(block,"Правило поворота участка");
                    inner.allowed=draft.allowed;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(block);
                }
            }
            network.turns=list.ToArray();
            network.revision++;
            network.ResetReservations();
            network.ValidateOrThrow();
            PrefabUtility.RecordPrefabInstancePropertyModifications(network);
        }

        static void ApplyRouteDrafts(Scene scene,IReadOnlyList<MapAdminM4RouteDraft> routes)
        {
            if(routes==null)return;
            foreach(var draft in routes.Where(x=>x.assigned))
            {
                var agent=WorkshopWorld.InScene<LivingTrafficAgent>(scene)
                    .FirstOrDefault(x=>x.Role==LivingTrafficRole.Vehicle&&x.StableInstanceId==draft.vehicleId)
                    ?? throw new InvalidOperationException("Машина маршрута не найдена: "+draft.vehicleId);
                var wanted=draft.edges??Array.Empty<string>();
                var existing=agent.GetComponent<WorkshopRoadFollower>();
                if(existing!=null&&existing.loop==draft.loop&&
                   (existing.manualRoute??Array.Empty<string>()).SequenceEqual(wanted))
                {
                    if(existing.network==null)WorkshopRoadEditor.AssignVehicle(agent.gameObject);
                    continue;
                }
                WorkshopRoadEditor.AssignVehicle(agent.gameObject);
                var follower=agent.GetComponent<WorkshopRoadFollower>() ??
                    throw new InvalidOperationException("Road follower не добавлен машине: "+draft.vehicleId);
                WorkshopRoadEditor.SetRoute(follower,wanted,draft.loop);
            }
        }

        static void VerifyTopology(Scene scene,MapAdminM4Plan plan)
        {
            var network=WorkshopRoadEditor.Network(scene,false);
            foreach(var draft in plan.turns??new List<MapAdminM4TurnDraft>())
            {
                var rule=network?.turns?.FirstOrDefault(x=>x.incoming==draft.incoming&&x.outgoing==draft.outgoing);
                if(draft.deleted)
                {
                    if(rule!=null)throw new InvalidOperationException("Удалённый ручной поворот вернулся после reopen.");
                }
                else if(rule==null||rule.allowed!=draft.allowed)
                    throw new InvalidOperationException("Ручной поворот не совпал после reopen.");
            }

            foreach(var draft in (plan.routes??new List<MapAdminM4RouteDraft>()).Where(x=>x.assigned))
            {
                var agent=WorkshopWorld.InScene<LivingTrafficAgent>(scene)
                    .FirstOrDefault(x=>x.Role==LivingTrafficRole.Vehicle&&x.StableInstanceId==draft.vehicleId)
                    ?? throw new InvalidOperationException("Машина исчезла после reopen: "+draft.vehicleId);
                var followers=agent.GetComponents<WorkshopRoadFollower>();
                if(followers.Length!=1)
                    throw new InvalidOperationException("У машины должен быть ровно один WorkshopRoadFollower: "+draft.vehicleId);
                var follower=followers[0];
                if(follower.network==null||!ReferenceEquals(follower.network,network))
                    throw new InvalidOperationException("Машина не связана с текущей дорожной сетью.");
                if(!(follower.manualRoute??Array.Empty<string>()).SequenceEqual(draft.edges??Array.Empty<string>())||
                   follower.loop!=draft.loop)
                    throw new InvalidOperationException("Маршрут машины не совпал после reopen: "+draft.vehicleId);
            }
        }

        static WorkshopRoadSegment FindRoad(Scene scene,string roadId)
        {
            return WorkshopWorld.InScene<WorkshopRoadSegment>(scene)
                .FirstOrDefault(x=>x.roadId==roadId);
        }

        static void VerifyRoad(WorkshopRoadSegment road,MapAdminM4RoadDraft draft)
        {
            if(Mathf.Abs(road.width-draft.width)>.0001f ||
               road.twoWay!=draft.twoWay ||
               road.majorRoad!=draft.majorRoad)
                throw new InvalidOperationException("Saved road settings mismatch: "+road.roadId);

            var actual=road.points.Select(road.transform.TransformPoint).ToArray();
            if(actual.Length!=draft.points.Length)
                throw new InvalidOperationException("Saved road point count mismatch: "+road.roadId);
            for(int i=0;i<actual.Length;i++)
                if(Vector3.Distance(actual[i],draft.points[i])>.001f)
                    throw new InvalidOperationException("Saved road geometry mismatch: "+road.roadId+" point "+i);
        }

        static void ScheduleResume()
        {
            resumeRequested=true;
            Arm();
        }
    }
}
