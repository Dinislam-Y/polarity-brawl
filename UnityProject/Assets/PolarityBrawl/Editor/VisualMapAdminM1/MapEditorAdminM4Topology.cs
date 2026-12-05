using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static partial class MapEditorAdminM4Controller
    {
        static readonly List<LineRenderer> NetworkArrows = new();
        static GameObject topologyRoot;
        static TMP_Text incomingText, outgoingText, vehicleText, routeEdgeText, routeSummaryText;
        static Button incomingNext, outgoingNext, turnButton, turnReset, vehicleNext, routeEdgeNext,
            routeAdd, routeRemove, routeClear, routeLoop, routeAssign;
        static bool routesSynced;

        static void BuildTopologyUi(RectTransform canvasRoot)
        {
            if(FindOptional<RectTransform>("M4 Topology Context")!=null)return;
            var panel=Panel("M4 Topology Context",canvasRoot,new Color(.025f,.032f,.046f,.94f),
                new Vector2(.675f,.605f),new Vector2(.985f,.91f));
            topologyRoot=panel.gameObject;
            Text(panel,"M4 · СЕТЬ И МАРШРУТЫ",12,FontStyles.Bold,TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f,.88f),new Vector2(.95f,.98f),new Color(.18f,.92f,1));

            incomingText=Text(panel,"ВХОД: —",9,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f,.73f),new Vector2(.74f,.87f),Color.white);
            incomingText.gameObject.name="M4 Incoming Text";
            incomingNext=Button(panel,"ВХОД >",new Vector2(.76f,.74f),new Vector2(.95f,.86f),
                new Color(.13f,.16f,.22f,1)); incomingNext.gameObject.name="M4 Incoming Next";

            outgoingText=Text(panel,"ВЫХОД: —",9,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f,.59f),new Vector2(.74f,.72f),Color.white);
            outgoingText.gameObject.name="M4 Outgoing Text";
            outgoingNext=Button(panel,"ВЫХОД >",new Vector2(.76f,.60f),new Vector2(.95f,.72f),
                new Color(.13f,.16f,.22f,1)); outgoingNext.gameObject.name="M4 Outgoing Next";

            turnButton=Button(panel,"ЗАПРЕТИТЬ ПОВОРОТ",new Vector2(.05f,.48f),new Vector2(.63f,.57f),
                new Color(.44f,.20f,.12f,1)); turnButton.gameObject.name="M4 Turn Rule";
            turnReset=Button(panel,"СБРОС",new Vector2(.65f,.48f),new Vector2(.95f,.57f),
                new Color(.13f,.16f,.22f,1)); turnReset.gameObject.name="M4 Turn Reset";

            vehicleText=Text(panel,"МАШИНА: —",9,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f,.34f),new Vector2(.74f,.46f),new Color(.82f,.88f,.95f));
            vehicleText.gameObject.name="M4 Vehicle Text";
            vehicleNext=Button(panel,"МАШИНА >",new Vector2(.76f,.35f),new Vector2(.95f,.46f),
                new Color(.13f,.16f,.22f,1)); vehicleNext.gameObject.name="M4 Vehicle Next";

            routeEdgeText=Text(panel,"РЕБРО: —",9,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f,.22f),new Vector2(.74f,.33f),new Color(.82f,.88f,.95f));
            routeEdgeText.gameObject.name="M4 Route Edge Text";
            routeEdgeNext=Button(panel,"РЕБРО >",new Vector2(.76f,.23f),new Vector2(.95f,.33f),
                new Color(.13f,.16f,.22f,1)); routeEdgeNext.gameObject.name="M4 Route Edge Next";

            routeSummaryText=Text(panel,"Маршрут: авто",8,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f,.13f),new Vector2(.95f,.21f),new Color(.58f,.68f,.8f));
            routeSummaryText.gameObject.name="M4 Route Summary";

            routeAdd=Button(panel,"+ РЕБРО",new Vector2(.05f,.03f),new Vector2(.19f,.12f),
                new Color(.08f,.39f,.45f,1)); routeAdd.gameObject.name="M4 Route Add";
            routeRemove=Button(panel,"− РЕБРО",new Vector2(.21f,.03f),new Vector2(.35f,.12f),
                new Color(.45f,.24f,.10f,1)); routeRemove.gameObject.name="M4 Route Remove";
            routeClear=Button(panel,"АВТО",new Vector2(.37f,.03f),new Vector2(.49f,.12f),
                new Color(.13f,.16f,.22f,1)); routeClear.gameObject.name="M4 Route Clear";
            routeLoop=Button(panel,"ЦИКЛ",new Vector2(.51f,.03f),new Vector2(.63f,.12f),
                new Color(.13f,.16f,.22f,1)); routeLoop.gameObject.name="M4 Route Loop";
            routeAssign=Button(panel,"НАЗНАЧИТЬ",new Vector2(.65f,.03f),new Vector2(.95f,.12f),
                new Color(.05f,.58f,.65f,1)); routeAssign.gameObject.name="M4 Route Assign";

            topologyRoot.SetActive(false);
        }

        static void EnsureTopologyRuntimeUi(RectTransform canvasRoot)
        {
            var existing=FindOptional<RectTransform>("M4 Topology Context");
            bool complete=existing!=null && FindOptional<Button>("M4 Turn Reset")!=null &&
                FindOptional<Button>("M4 Route Remove")!=null;
            if(complete)return;
            if(existing!=null)
            {
                existing.gameObject.name="[Legacy] M4 Topology Context";
                existing.gameObject.SetActive(false);
                DestroyTransient(existing.gameObject);
            }
            BuildTopologyUi(canvasRoot);
        }

        static void BindTopologyUi()
        {
            topologyRoot=FindRect("M4 Topology Context").gameObject;
            incomingText=Find<TMP_Text>("M4 Incoming Text");
            outgoingText=Find<TMP_Text>("M4 Outgoing Text");
            vehicleText=Find<TMP_Text>("M4 Vehicle Text");
            routeEdgeText=Find<TMP_Text>("M4 Route Edge Text");
            routeSummaryText=Find<TMP_Text>("M4 Route Summary");
            incomingNext=Find<Button>("M4 Incoming Next");
            outgoingNext=Find<Button>("M4 Outgoing Next");
            turnButton=Find<Button>("M4 Turn Rule");
            turnReset=Find<Button>("M4 Turn Reset");
            vehicleNext=Find<Button>("M4 Vehicle Next");
            routeEdgeNext=Find<Button>("M4 Route Edge Next");
            routeAdd=Find<Button>("M4 Route Add");
            routeRemove=Find<Button>("M4 Route Remove");
            routeClear=Find<Button>("M4 Route Clear");
            routeLoop=Find<Button>("M4 Route Loop");
            routeAssign=Find<Button>("M4 Route Assign");

            Hook(incomingNext,CycleIncoming);
            Hook(outgoingNext,CycleOutgoing);
            Hook(turnButton,ToggleTurnRule);
            Hook(vehicleNext,CycleVehicle);
            Hook(routeEdgeNext,CycleRouteEdge);
            Hook(turnReset,ResetTurnRule);
            Hook(routeAdd,AddRouteEdge);
            Hook(routeRemove,RemoveRouteEdge);
            Hook(routeClear,ClearRoute);
            Hook(routeLoop,ToggleRouteLoop);
            Hook(routeAssign,AssignVehicleRoute);
        }

        static void SetTopologyVisible(bool visible)
        {
            if(topologyRoot!=null)topologyRoot.SetActive(visible);
            if(visible)RebuildTopologyArrows();
        }

        static void TickTopology()
        {
            if(!bound || plan==null || !plan.roadMode)return;
            SyncRoutesFromScene();
            RefreshTopologyUi();
        }

        static void UnbindTopology()
        {
            DestroyTopologyArrows();
            topologyRoot=null;
            routesSynced=false;
        }

        static void SyncRoutesFromScene()
        {
            if(routesSynced)return;
            routesSynced=true;
            if(plan.dirty)return;
            var vehicles=Vehicles();
            var routes=new List<MapAdminM4RouteDraft>();
            foreach(var vehicle in vehicles)
            {
                var follower=vehicle.GetComponent<WorkshopRoadFollower>();
                if(follower==null)continue;
                routes.Add(new MapAdminM4RouteDraft
                {
                    vehicleId=vehicle.StableInstanceId,
                    edges=(follower.manualRoute??Array.Empty<string>()).ToArray(),
                    loop=follower.loop,
                    assigned=true
                });
            }
            plan.routes=routes;
            if(string.IsNullOrEmpty(plan.selectedVehicleId))
                plan.selectedVehicleId=routes.Count>0?routes[0].vehicleId
                    :vehicles.FirstOrDefault()?.StableInstanceId;
            SaveDraft();
        }

        static WorkshopRoadNetwork CurrentNetwork()
        {
            return WorkshopRoadEditor.Network(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),false);
        }

        static WorkshopRoadEdge[] OrderedEdges()
        {
            return CurrentNetwork()?.edges?.OrderBy(x=>x.id,StringComparer.Ordinal).ToArray()
                ?? Array.Empty<WorkshopRoadEdge>();
        }

        static void CycleIncoming()
        {
            var edges=OrderedEdges();
            if(edges.Length==0){SetStatus("В сети пока нет направлений.");return;}
            int index=Array.FindIndex(edges,x=>x.id==plan.selectedIncomingEdge);
            index=(index+1)%edges.Length;
            plan.selectedIncomingEdge=edges[index].id;
            var outgoing=OutgoingChoices(edges[index]);
            plan.selectedOutgoingEdge=outgoing.FirstOrDefault()?.id;
            SaveDraft();
            RefreshTopologyUi();
        }

        static void CycleOutgoing()
        {
            var network=CurrentNetwork();
            var incoming=network?.Edge(plan.selectedIncomingEdge);
            if(incoming==null){CycleIncoming();return;}
            var choices=OutgoingChoices(incoming);
            if(choices.Length==0){plan.selectedOutgoingEdge=null;SaveDraft();RefreshTopologyUi();return;}
            int index=Array.FindIndex(choices,x=>x.id==plan.selectedOutgoingEdge);
            index=(index+1)%choices.Length;
            plan.selectedOutgoingEdge=choices[index].id;
            SaveDraft();
            RefreshTopologyUi();
        }

        static WorkshopRoadEdge[] OutgoingChoices(WorkshopRoadEdge incoming)
        {
            var network=CurrentNetwork();
            if(network==null || incoming==null)return Array.Empty<WorkshopRoadEdge>();
            return network.edges.Where(x=>x.from==incoming.to)
                .OrderBy(x=>x.id,StringComparer.Ordinal).ToArray();
        }

        static bool CurrentTurnAllowed()
        {
            if(string.IsNullOrEmpty(plan.selectedIncomingEdge)||string.IsNullOrEmpty(plan.selectedOutgoingEdge))
                return true;
            var state=MapAdminM4RouteOps.TurnOverride(plan.turns,CurrentNetwork(),
                plan.selectedIncomingEdge,plan.selectedOutgoingEdge);
            return state!=MapAdminM4TurnOverride.Forbidden;
        }

        static HashSet<string> RemovingRoadIds()
        {
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var road in plan?.roads??Enumerable.Empty<MapAdminM4RoadDraft>())
                if(road.deleted&&!string.IsNullOrEmpty(road.sourceRoadId))ids.Add(road.sourceRoadId);
            return ids;
        }

        static void ResetTurnRule()
        {
            var network=CurrentNetwork();
            plan.turns??=new List<MapAdminM4TurnDraft>();
            var drafts=plan.turns;
            string incoming=plan.selectedIncomingEdge,outgoing=plan.selectedOutgoingEdge;
            if(MapAdminM4RouteOps.HasResettableOverride(drafts,network,incoming,outgoing))
            {
                string before=Snapshot();
                var draft=drafts.LastOrDefault(x=>x.incoming==incoming&&x.outgoing==outgoing);
                if(draft==null)
                {
                    draft=new MapAdminM4TurnDraft{incoming=incoming,outgoing=outgoing};
                    plan.turns.Add(draft);
                }
                draft.deleted=true;
                draft.allowed=true;
                plan.dirty=true;
                PushHistory("Сброс правила поворота",before);
                SetStatus("Правило сброшено к умолчанию (разрешён): "+incoming+" > "+outgoing);
                return;
            }
            if(network==null){SetStatus("В сети пока нет направлений.");return;}
            var stale=MapAdminM4RouteOps.StaleTurnDrafts(drafts,network,RemovingRoadIds());
            if(stale.Count>0)
            {
                string before=Snapshot();
                foreach(var draft in stale)draft.deleted=true;
                plan.dirty=true;
                PushHistory("Удалить устаревшие правила поворотов",before);
                SetStatus("Явно удалено устаревших правил поворотов: "+stale.Count+".");
                return;
            }
            SetStatus("Для выбранной пары нет явного правила — действует умолчание (разрешён).");
        }

        static void ToggleTurnRule()
        {
            var network=CurrentNetwork();
            var incoming=network?.Edge(plan.selectedIncomingEdge);
            var outgoing=network?.Edge(plan.selectedOutgoingEdge);
            if(incoming==null || outgoing==null || incoming.to!=outgoing.from)
            {
                SetStatus("Выберите связанный вход и выход перекрёстка.");
                return;
            }
            string before=Snapshot();
            bool allowed=!CurrentTurnAllowed();
            var draft=plan.turns.LastOrDefault(x=>x.incoming==incoming.id&&x.outgoing==outgoing.id);
            if(draft==null)
            {
                draft=new MapAdminM4TurnDraft{incoming=incoming.id,outgoing=outgoing.id};
                plan.turns.Add(draft);
            }
            draft.allowed=allowed;
            draft.deleted=false;
            plan.dirty=true;
            PushHistory(allowed?"Разрешить поворот":"Запретить поворот",before);
            SetStatus((allowed?"Разрешён: ":"Запрещён: ")+ShortEdge(incoming)+" > "+ShortEdge(outgoing));
        }

        static LivingTrafficAgent[] Vehicles()
        {
            return WorkshopWorld.InScene<LivingTrafficAgent>(UnityEngine.SceneManagement.SceneManager.GetActiveScene())
                .Where(x=>x.Role==LivingTrafficRole.Vehicle && !string.IsNullOrEmpty(x.StableInstanceId))
                .OrderBy(x=>x.StableInstanceId,StringComparer.Ordinal).ToArray();
        }

        static void CycleVehicle()
        {
            var vehicles=Vehicles();
            if(vehicles.Length==0){SetStatus("На карте нет игровых автомобилей.");return;}
            int index=Array.FindIndex(vehicles,x=>x.StableInstanceId==plan.selectedVehicleId);
            index=(index+1)%vehicles.Length;
            plan.selectedVehicleId=vehicles[index].StableInstanceId;
            SaveDraft();
            RefreshTopologyUi();
        }

        static void CycleRouteEdge()
        {
            var edges=OrderedEdges();
            if(edges.Length==0){SetStatus("В сети пока нет направлений.");return;}
            int index=Array.FindIndex(edges,x=>x.id==plan.selectedRouteEdge);
            index=(index+1)%edges.Length;
            plan.selectedRouteEdge=edges[index].id;
            SaveDraft();
            RefreshTopologyUi();
        }

        static MapAdminM4RouteDraft Route(bool create)
        {
            if(string.IsNullOrEmpty(plan.selectedVehicleId))return null;
            var route=plan.routes.FirstOrDefault(x=>x.vehicleId==plan.selectedVehicleId);
            if(route==null && create)
            {
                route=new MapAdminM4RouteDraft{vehicleId=plan.selectedVehicleId};
                plan.routes.Add(route);
            }
            return route;
        }

        static void AddRouteEdge()
        {
            var network=CurrentNetwork();
            var edge=network?.Edge(plan.selectedRouteEdge);
            if(string.IsNullOrEmpty(plan.selectedVehicleId) || edge==null)
            {
                SetStatus("Выберите машину и ребро маршрута.");
                return;
            }
            var route=Route(true);
            string[] current=route.edges??Array.Empty<string>();
            if(current.Length>0 && !network.Allowed(current[^1],edge.id))
            {
                SetStatus("Ребро не продолжает маршрут или поворот запрещён.");
                return;
            }
            string before=Snapshot();
            route.edges=current.Concat(new[]{edge.id}).ToArray();
            route.assigned=true;
            route.loop=false;
            plan.dirty=true;
            PushHistory("Добавить ребро маршрута",before);
        }

        static void RemoveRouteEdge()
        {
            if(string.IsNullOrEmpty(plan.selectedVehicleId)){SetStatus("Выберите машину.");return;}
            var route=Route(false);
            WorkshopRoadFollower follower=null;
            if(route==null)
            {
                var vehicle=Vehicles().FirstOrDefault(x=>x.StableInstanceId==plan.selectedVehicleId);
                follower=vehicle!=null?vehicle.GetComponent<WorkshopRoadFollower>():null;
            }
            var source=route!=null?route.edges??Array.Empty<string>()
                :follower?.manualRoute??Array.Empty<string>();
            if(source.Length==0)
            {
                SetStatus("У машины нет ручного маршрута — удалять нечего.");
                return;
            }
            if(string.IsNullOrEmpty(plan.selectedRouteEdge))
            {
                SetStatus("Выберите ребро маршрута кнопкой «РЕБРО >».");
                return;
            }
            if(!source.Contains(plan.selectedRouteEdge))
            {
                SetStatus("Выбранное ребро не входит в маршрут — ничего не удалено.");
                return;
            }
            int count=source.Length;
            string before=Snapshot();
            if(route==null)
            {
                route=Route(true);
                route.edges=source.ToArray();
                route.loop=follower!.loop;
            }
            int index=MapAdminM4RouteOps.RemoveEdge(route,plan.selectedRouteEdge);
            route.assigned=true;
            plan.dirty=true;
            PushHistory("Убрать ребро маршрута",before);
            SetStatus(route.edges.Length==0
                ?"Маршрут пуст — машина вернётся к автоматическому выбору после Save."
                :"Убрано последнее вхождение ребра: позиция "+(index+1)+" из "+count+".");
        }

        static void ClearRoute()
        {
            if(string.IsNullOrEmpty(plan.selectedVehicleId)){SetStatus("Выберите машину.");return;}
            string before=Snapshot();
            var route=Route(true);
            route.edges=Array.Empty<string>();
            route.loop=false;
            route.assigned=true;
            plan.dirty=true;
            PushHistory("Автоматический маршрут",before);
        }

        static void ToggleRouteLoop()
        {
            var route=Route(false);
            WorkshopRoadFollower follower=null;
            if(route==null)
            {
                var vehicle=Vehicles().FirstOrDefault(x=>x.StableInstanceId==plan.selectedVehicleId);
                follower=vehicle!=null?vehicle.GetComponent<WorkshopRoadFollower>():null;
            }
            var edges=route!=null?route.edges??Array.Empty<string>()
                :follower?.manualRoute??Array.Empty<string>();
            if(edges.Length==0)
            {
                SetStatus("Сначала соберите ручной маршрут.");
                return;
            }
            var network=CurrentNetwork();
            bool next=route!=null?!route.loop:!(follower!=null&&follower.loop);
            if(next && (network==null || !network.Allowed(edges[^1],edges[0])))
            {
                SetStatus("Маршрут нельзя замкнуть: последний переход не соединён или запрещён.");
                return;
            }
            string before=Snapshot();
            if(route==null)
            {
                route=Route(true);
                route.edges=edges.ToArray();
            }
            route.loop=next;
            route.assigned=true;
            plan.dirty=true;
            PushHistory(next?"Замкнуть маршрут":"Разомкнуть маршрут",before);
        }

        static void AssignVehicleRoute()
        {
            if(string.IsNullOrEmpty(plan.selectedVehicleId)){SetStatus("Выберите машину.");return;}
            var route=Route(false);
            string before=Snapshot();
            if(route==null)
            {
                route=Route(true);
                var vehicle=Vehicles().FirstOrDefault(x=>x.StableInstanceId==plan.selectedVehicleId);
                var follower=vehicle!=null?vehicle.GetComponent<WorkshopRoadFollower>():null;
                if(follower!=null)
                {
                    route.edges=(follower.manualRoute??Array.Empty<string>()).ToArray();
                    route.loop=follower.loop;
                }
            }
            route.assigned=true;
            plan.dirty=true;
            PushHistory(route.edges!=null&&route.edges.Length>0?"Назначить ручной маршрут":"Назначить автоматическую дорогу",before);
        }

        static void RefreshTopologyUi()
        {
            if(topologyRoot==null || plan==null)return;
            var network=CurrentNetwork();
            var incoming=network?.Edge(plan.selectedIncomingEdge);
            var outgoing=network?.Edge(plan.selectedOutgoingEdge);
            incomingText.text=incoming==null?"ВХОД: —":"ВХОД: "+ShortEdge(incoming);
            outgoingText.text=outgoing==null?"ВЫХОД: —":"ВЫХОД: "+ShortEdge(outgoing);
            if(turnButton!=null)
            {
                bool allowed=CurrentTurnAllowed();
                SetButtonText(turnButton,allowed?"ЗАПРЕТИТЬ ПОВОРОТ":"РАЗРЕШИТЬ ПОВОРОТ");
            }

            var vehicle=Vehicles().FirstOrDefault(x=>x.StableInstanceId==plan.selectedVehicleId);
            vehicleText.text=vehicle==null?"МАШИНА: —":"МАШИНА: "+WorkshopCatalogue.DisplayName(vehicle.name);
            var routeEdge=network?.Edge(plan.selectedRouteEdge);
            routeEdgeText.text=routeEdge==null?"РЕБРО: —":"РЕБРО: "+ShortEdge(routeEdge);
            var removing=RemovingRoadIds();
            var route=Route(false);
            var follower=vehicle!=null?vehicle.GetComponent<WorkshopRoadFollower>():null;
            bool live=false;
            if(route==null&&follower!=null)
            {
                route=new MapAdminM4RouteDraft
                {
                    vehicleId=plan.selectedVehicleId,
                    edges=follower.manualRoute??Array.Empty<string>(),
                    loop=follower.loop,
                    assigned=true
                };
                live=true;
            }
            var summary=MapAdminM4RouteOps.DescribeRoute(route,follower,network,removing,out var broken);
            var staleRules=MapAdminM4RouteOps.StaleTurnDrafts(plan.turns,network,removing);
            if(staleRules.Count>0)summary+=" · правил устарело: "+staleRules.Count;
            routeSummaryText.text=(live?"сцена · ":"")+summary;
            routeSummaryText.color=broken?new Color(1f,.45f,.4f):new Color(.58f,.68f,.8f);
            SetButtonText(routeLoop,route?.loop==true?"ЦИКЛ ВКЛ":"ЦИКЛ");
            if(routeRemove!=null)
                routeRemove.interactable=route!=null&&route.assigned&&route.edges!=null&&
                    route.edges.Length>0&&!string.IsNullOrEmpty(plan.selectedRouteEdge)&&
                    route.edges.Contains(plan.selectedRouteEdge);
            if(turnReset!=null)
                turnReset.interactable=staleRules.Count>0||
                    MapAdminM4RouteOps.HasResettableOverride(plan.turns,network,
                        plan.selectedIncomingEdge,plan.selectedOutgoingEdge);
        }

        static string ShortEdge(WorkshopRoadEdge edge)
        {
            var network=CurrentNetwork();
            if(network==null || edge==null)return "—";
            string label=WorkshopRoadEditor.EdgeLabel(network,edge).Replace(" → "," > ").Replace("→",">");
            return label.Length>42?label.Substring(0,39)+"…":label;
        }

        static void RebuildTopologyArrows()
        {
            DestroyTopologyArrows();
            var network=CurrentNetwork();
            if(network==null || network.edges==null)return;
            EnsureLineMaterial();
            foreach(var edge in network.edges)
            {
                var a=network.Node(edge.from);
                var b=network.Node(edge.to);
                if(a==null||b==null)continue;
                var direction=b.position-a.position;
                direction.y=0;
                float length=direction.magnitude;
                if(length<.05f)continue;
                direction/=length;
                var side=Vector3.Cross(Vector3.up,direction);
                var mid=(a.position+b.position)*.5f+Vector3.up*.12f;
                float size=Mathf.Min(1.5f,length*.22f);
                var tail=mid-direction*size;
                var tip=mid+direction*size*.35f;
                var wingBase=tip-direction*size*.55f;
                var go=new GameObject("M4 Edge Arrow "+edge.id);
                var line=go.AddComponent<LineRenderer>();
                line.useWorldSpace=true;
                line.positionCount=5;
                line.SetPositions(new[]{
                    tail,tip,wingBase+side*size*.3f,tip,wingBase-side*size*.3f
                });
                line.widthMultiplier=.14f;
                line.material=lineMaterial;
                Color color=edge.major?new Color(1f,.58f,.15f,.9f):new Color(.25f,1f,.48f,.82f);
                line.startColor=line.endColor=color;
                NetworkArrows.Add(line);
            }
        }

        static void DestroyTopologyArrows()
        {
            foreach(var line in NetworkArrows)
                if(line!=null)DestroyTransient(line.gameObject);
            NetworkArrows.Clear();
        }
    }

    public enum MapAdminM4TurnOverride
    {
        None,
        Allowed,
        Forbidden
    }

    public static class MapAdminM4RouteOps
    {
        public static int RemoveEdge(MapAdminM4RouteDraft route,string edgeId)
        {
            if(route?.edges==null||string.IsNullOrEmpty(edgeId))return -1;
            int index=Array.LastIndexOf(route.edges,edgeId);
            if(index<0)return -1;
            var next=new string[route.edges.Length-1];
            if(index>0)Array.Copy(route.edges,0,next,0,index);
            if(index<route.edges.Length-1)
                Array.Copy(route.edges,index+1,next,index,route.edges.Length-index-1);
            route.edges=next;
            route.loop=false;
            return index;
        }

        public static MapAdminM4TurnOverride TurnOverride(IReadOnlyList<MapAdminM4TurnDraft> drafts,
            WorkshopRoadNetwork network,string incoming,string outgoing)
        {
            if(string.IsNullOrEmpty(incoming)||string.IsNullOrEmpty(outgoing))
                return MapAdminM4TurnOverride.None;
            var draft=drafts?.LastOrDefault(x=>x.incoming==incoming&&x.outgoing==outgoing);
            if(draft!=null)
                return draft.deleted?MapAdminM4TurnOverride.None
                    :draft.allowed?MapAdminM4TurnOverride.Allowed:MapAdminM4TurnOverride.Forbidden;
            var rule=network?.turns?.LastOrDefault(x=>x.incoming==incoming&&x.outgoing==outgoing);
            if(rule!=null)
                return rule.allowed?MapAdminM4TurnOverride.Allowed:MapAdminM4TurnOverride.Forbidden;
            return MapAdminM4TurnOverride.None;
        }

        public static bool HasResettableOverride(IReadOnlyList<MapAdminM4TurnDraft> drafts,
            WorkshopRoadNetwork network,string incoming,string outgoing)
        {
            if(string.IsNullOrEmpty(incoming)||string.IsNullOrEmpty(outgoing))return false;
            var draft=drafts?.LastOrDefault(x=>x.incoming==incoming&&x.outgoing==outgoing);
            if(draft!=null)return !draft.deleted;
            return network?.turns?.Any(x=>x.incoming==incoming&&x.outgoing==outgoing)==true;
        }

        public static List<MapAdminM4TurnDraft> StaleTurnDrafts(IEnumerable<MapAdminM4TurnDraft> drafts,
            WorkshopRoadNetwork network,ISet<string> removingRoadIds)
        {
            var stale=new List<MapAdminM4TurnDraft>();
            if(drafts==null||network==null)return stale;
            foreach(var draft in drafts)
            {
                if(draft==null||draft.deleted)continue;
                var incoming=network.Edge(draft.incoming);
                var outgoing=network.Edge(draft.outgoing);
                if(incoming==null||outgoing==null||incoming.to!=outgoing.from||
                   removingRoadIds!=null&&(removingRoadIds.Contains(incoming.roadId)||
                       removingRoadIds.Contains(outgoing.roadId)))
                    stale.Add(draft);
            }
            return stale;
        }

        public static string DescribeRoute(MapAdminM4RouteDraft route,WorkshopRoadFollower follower,
            WorkshopRoadNetwork network,ISet<string> removingRoadIds,out bool broken)
        {
            broken=false;
            if(route==null||!route.assigned)return "Маршрут: не назначен";
            var edges=route.edges??Array.Empty<string>();
            var problems=new List<string>();
            string notice=follower!=null?follower.validationNotice:null;
            if(edges.Length==0)
            {
                if(network==null)problems.Add("нет дорожной сети");
                else if(follower!=null&&!string.IsNullOrEmpty(follower.startEdgeId)&&
                        network.Edge(follower.startEdgeId)==null)
                    problems.Add("стартовое ребро устарело");
                if(!string.IsNullOrEmpty(notice))problems.Add(notice);
                broken=problems.Count>0;
                return "Маршрут: автоматический"+Suffix(problems);
            }
            if(network==null)
            {
                if(!string.IsNullOrEmpty(notice))problems.Add(notice);
                problems.Insert(0,"нет дорожной сети");
                broken=true;
                return "Маршрут: "+edges.Length+" ребр."+(route.loop?" · цикл":"")+Suffix(problems);
            }
            int missing=0;
            for(int i=0;i<edges.Length;i++)
            {
                var edge=network.Edge(edges[i]);
                if(edge==null){missing++;continue;}
                if(removingRoadIds!=null&&removingRoadIds.Contains(edge.roadId))
                    problems.Add("ребро "+(i+1)+" из удаляемой улицы");
                if(i==0)continue;
                var prior=network.Edge(edges[i-1]);
                if(prior==null)continue;
                if(prior.to!=edge.from)problems.Add("разрыв "+i+">"+(i+1));
                else if(!network.Allowed(prior.id,edge.id))problems.Add("запрет "+i+">"+(i+1));
            }
            if(missing>0)problems.Insert(0,"устаревших рёбер: "+missing);
            if(route.loop)
            {
                var first=network.Edge(edges[0]);
                var last=network.Edge(edges[^1]);
                if(first==null||last==null)problems.Add("цикл не проверить — ребра устарели");
                else if(!network.Allowed(last.id,first.id))problems.Add("цикл не замкнётся");
            }
            if(!string.IsNullOrEmpty(notice))problems.Add(notice);
            broken=problems.Count>0;
            return "Маршрут: "+edges.Length+" ребр."+(route.loop?" · цикл":"")+Suffix(problems);
        }

        static string Suffix(List<string> problems)
        {
            if(problems.Count==0)return "";
            var shown=string.Join(" · ",problems.GetRange(0,Math.Min(2,problems.Count)));
            return " · ОШИБКА: "+shown+(problems.Count>2?" (+"+(problems.Count-2)+")":"");
        }
    }
}
