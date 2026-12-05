using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopRoadEditor
    {
        public const float JoinTolerance=.15f;
        sealed class Span
        {public WorkshopRoadSegment road;public Vector3 a,b;public float worldWidth;public int index;public readonly List<float> cuts=new(){0,1};}
        public sealed class Plan
        {public WorkshopRoadNode[] nodes;public WorkshopRoadEdge[] edges;public int Junctions=>nodes.Count(n=>n.junction);}
        public static WorkshopRoadNetwork Network(Scene scene,bool create=true)
        {
            var networks=WorkshopWorld.InScene<WorkshopRoadNetwork>(scene);
            if(networks.Length>1)throw new InvalidOperationException("В карте несколько дорожных сетей.");
            if(networks.Length==1)return networks[0];if(!create)return null;
            var contract=WorkshopWorld.Contract(scene);var n=Undo.AddComponent<WorkshopRoadNetwork>(contract.gameObject);
            n.networkId=Guid.NewGuid().ToString("N");return n;
        }
        public static WorkshopRoadSegment Create(IReadOnlyList<Vector3> worldPoints,float width,bool twoWay,bool major)
        {
            if(!WorkshopCommand.Active){WorkshopRoadSegment created=null;WorkshopCommand.Run("Новая дорога",()=>created=Create(worldPoints,width,twoWay,major));return created;}
            WorkshopWorld.RequireEdit();if(worldPoints.Count<2||!float.IsFinite(width)||width<.25f)throw new ArgumentException("Нужны минимум две точки и положительная ширина.");
            var scene=SceneManager.GetActiveScene();var contract=WorkshopWorld.Contract(scene);
            var go=new GameObject("Дорога");SceneManager.MoveGameObjectToScene(go,scene);go.transform.SetParent(contract.contentRoot,false);
            Undo.RegisterCreatedObjectUndo(go,"Нарисовать дорогу");var road=Undo.AddComponent<WorkshopRoadSegment>(go);
            road.roadId=Guid.NewGuid().ToString("N");road.width=width;road.twoWay=twoWay;road.majorRoad=major;
            road.points=worldPoints.Select(go.transform.InverseTransformPoint).ToArray();
            road.displayName="Улица "+WorkshopWorld.InScene<WorkshopRoadSegment>(scene).Length;RebuildVisual(road);WorkshopWorld.RefreshRoads(scene);WorkshopJournal.Note("Создана дорога · "+worldPoints.Count+" точек");return road;
        }
        public static WorkshopRoadSegment ConvertModule(GameObject go)
        {
            WorkshopWorld.RequireEdit();if(go.GetComponentInChildren<RuntimeCollectibleBody>(true)!=null)throw new InvalidOperationException("Поглощаемый предмет нельзя незаметно превратить в постоянную дорогу.");
            var bounds=WorkshopGeometry.Bounds(WorkshopGeometry.VisualVertices(go));
            var road=WorkshopObjects.Component<WorkshopRoadSegment>(go);
            road.roadId=Guid.NewGuid().ToString("N");road.modular=true;road.width=Mathf.Max(.25f,bounds.size.x*go.transform.lossyScale.x);
            road.points=new[]{new Vector3(bounds.center.x,bounds.min.y,bounds.min.z),new Vector3(bounds.center.x,bounds.min.y,bounds.max.z)};
            foreach(var collider in go.GetComponentsInChildren<Collider>(true)){Undo.RecordObject(collider,"Дорожный модуль: общий пол");collider.enabled=false;}
            WorkshopJournal.Note("Модуль дороги: соединители можно двигать в Scene View");return road;
        }
        public static void RebuildVisual(WorkshopRoadSegment road)
        {
            if(road.modular||road.points.Length<2)return;
            if(!float.IsFinite(road.width)||road.width<.25f)throw new ArgumentException("Ширина дороги должна быть не меньше 0,25 м.");
            var filter=WorkshopObjects.Component<MeshFilter>(road.gameObject);
            var renderer=WorkshopObjects.Component<MeshRenderer>(road.gameObject);
            var points=road.points;var vertices=new Vector3[points.Length*2];var uv=new Vector2[vertices.Length];var triangles=new int[(points.Length-1)*6];
            float distance=0;
            for(int i=0;i<points.Length;i++)
            {
                var previous=points[Mathf.Max(0,i-1)];var next=points[Mathf.Min(points.Length-1,i+1)];
                var direction=(next-previous).normalized;var side=Vector3.Cross(Vector3.up,direction).normalized*road.width*.5f;
                vertices[i*2]=points[i]-side+Vector3.up*.004f;vertices[i*2+1]=points[i]+side+Vector3.up*.004f;
                if(i>0)distance+=Vector3.Distance(points[i-1],points[i]);uv[i*2]=new Vector2(0,distance/road.width);uv[i*2+1]=new Vector2(1,distance/road.width);
                if(i<points.Length-1){int k=i*6,v=i*2;triangles[k]=v;triangles[k+1]=v+2;triangles[k+2]=v+1;triangles[k+3]=v+1;triangles[k+4]=v+2;triangles[k+5]=v+3;}
            }
            var mesh=new Mesh {name="Road_"+road.roadId};mesh.vertices=vertices;mesh.uv=uv;mesh.triangles=triangles;mesh.RecalculateNormals();mesh.RecalculateBounds();
            Undo.RegisterCreatedObjectUndo(mesh,"Геометрия дороги");Undo.RecordObject(filter,"Геометрия дороги");
            filter.sharedMesh=mesh;PrefabUtility.RecordPrefabInstancePropertyModifications(filter);
            // Earlier mesh stays in the Undo graph instead of being destroyed behind a saved reference.
            if(renderer.sharedMaterial==null)
            {
                var shader=Shader.Find("PolarityBrawl/Aperture Masked Lit");
                if(shader==null)shader=Shader.Find("Universal Render Pipeline/Lit");
                if(shader==null)throw new InvalidOperationException("Не найден шейдер дорожного покрытия.");
                Undo.RecordObject(renderer,"Материал дороги");var material=new Material(shader){name="Workshop Road"};Undo.RegisterCreatedObjectUndo(material,"Материал дороги");material.SetColor("_BaseColor",new Color(.22f,.25f,.29f));renderer.sharedMaterial=material;
            }
            road.revision++;EditorUtility.SetDirty(road);
        }
        public static Plan BuildPlan(IEnumerable<WorkshopRoadSegment> source)
        {
            var roads=source.OrderBy(r=>r.roadId,StringComparer.Ordinal).ToArray();var spans=new List<Span>();
            var seenIds=new HashSet<string>();
            foreach(var road in roads)
            {
                if(!float.IsFinite(road.width)||road.width<.25f)throw new InvalidOperationException("Некорректная ширина дороги.");
                if(string.IsNullOrEmpty(road.roadId)||!seenIds.Add(road.roadId))throw new InvalidOperationException("Дубликат ID дороги: "+road.name);
                if(road.points==null||road.points.Length<2)throw new InvalidOperationException("У дороги недостаточно точек.");
                var pairs=road.connections!=null&&road.connections.Length>0?road.connections:
                    Enumerable.Range(0,road.points.Length-1).Select(i=>new WorkshopRoadConnection{from=i,to=i+1}).ToArray();
                for(int i=0;i<pairs.Length;i++)
                {
                    var pair=pairs[i];
                    if(pair==null||pair.from<0||pair.to<0||pair.from>=road.points.Length||pair.to>=road.points.Length||pair.from==pair.to)
                        throw new InvalidOperationException("Некорректный соединитель дорожного модуля.");
                    var a=road.transform.TransformPoint(road.points[pair.from]);var b=road.transform.TransformPoint(road.points[pair.to]);
                    WorkshopCommand.RequireFinite(a,"road point");WorkshopCommand.RequireFinite(b,"road point");
                    if(Vector3.Distance(a,b)<.05f)throw new InvalidOperationException("Слишком короткий участок дороги.");
                    var localDirection=(road.points[pair.to]-road.points[pair.from]).normalized;
                    float worldWidth=road.transform.TransformVector(Vector3.Cross(Vector3.up,localDirection).normalized*road.width).magnitude;
                    if(!float.IsFinite(worldWidth)||worldWidth<.05f)throw new InvalidOperationException("Масштаб дороги задаёт непроходимую ширину.");
                    spans.Add(new Span {road=road,a=a,b=b,index=i,worldWidth=worldWidth});
                }
            }
            for(int i=0;i<spans.Count;i++)for(int j=i+1;j<spans.Count;j++)
            {
                var a=spans[i];var b=spans[j];
                if(!a.road.joinIntersections||!b.road.joinIntersections)continue;
                if(Intersect(a.a,a.b,b.a,b.b,out float t,out float u)&&Mathf.Abs(Mathf.Lerp(a.a.y,a.b.y,t)-Mathf.Lerp(b.a.y,b.b.y,u))<=JoinTolerance)
                {a.cuts.Add(t);b.cuts.Add(u);}
            }
            var nodes=new List<WorkshopRoadNode>();var edges=new List<WorkshopRoadEdge>();
            string Node(Vector3 position)
            {
                var old=nodes.FirstOrDefault(n=>Vector3.Distance(n.position,position)<=JoinTolerance);if(old!=null)return old.id;
                string id="n"+nodes.Count.ToString(CultureInfo.InvariantCulture);nodes.Add(new WorkshopRoadNode{id=id,position=position});return id;
            }
            foreach(var span in spans)
            {
                var cuts=span.cuts.Distinct().OrderBy(v=>v).ToArray();
                for(int i=0;i+1<cuts.Length;i++)
                {
                    string from=Node(Vector3.Lerp(span.a,span.b,cuts[i])),to=Node(Vector3.Lerp(span.a,span.b,cuts[i+1]));if(from==to)continue;
                    string id=span.road.roadId+":"+span.index+":"+i;
                    edges.Add(new WorkshopRoadEdge{id=id+":f",roadId=span.road.roadId,from=from,to=to,width=span.worldWidth,major=span.road.majorRoad});
                    if(span.road.twoWay)edges.Add(new WorkshopRoadEdge{id=id+":r",roadId=span.road.roadId,from=to,to=from,width=span.worldWidth,major=span.road.majorRoad});
                }
            }
            foreach(var node in nodes)node.junction=edges.Where(e=>e.from==node.id||e.to==node.id).Select(e=>e.from==node.id?e.to:e.from).Distinct().Count()>2;
            return new Plan {nodes=nodes.ToArray(),edges=edges.ToArray()};
        }
        public static void ApplyPlan(Scene scene,Plan plan,bool removeInvalidTurns=false)
        {
            if(!WorkshopCommand.Active){WorkshopCommand.Run("Дорожная сеть",()=>ApplyPlan(scene,plan,removeInvalidTurns));return;}
            MergeBlockRules(scene,plan);
            WorkshopWorld.RequireEdit();var network=Network(scene);
            var invalid=network.turns.Where(t=>!plan.edges.Any(e=>e.id==t.incoming)||!plan.edges.Any(e=>e.id==t.outgoing)).ToArray();
            if(invalid.Length>0&&!removeInvalidTurns)throw new InvalidOperationException("Ручные правила устарели: "+invalid.Length+". Удалите их явно в панели маршрутов.");
            Undo.RecordObject(network,"Обновить дорожную сеть");network.nodes=plan.nodes;network.edges=plan.edges;
            if(removeInvalidTurns)network.turns=network.turns.Except(invalid).ToArray();
            ValidateFollowerRoutes(scene,plan);
            network.revision++;network.ResetReservations();network.ValidateOrThrow();
            foreach(var follower in WorkshopWorld.InScene<WorkshopRoadFollower>(scene))
            {Undo.RecordObject(follower,"Обновить сеть маршрута");follower.network=network;}
            WorkshopJournal.Note("Дорожная сеть: "+plan.edges.Length+" направлений, "+plan.Junctions+" соединений");
        }
        public static void AssignVehicle(GameObject root)
        {
            WorkshopWorld.RequireEdit();var agent=root.GetComponent<LivingTrafficAgent>();
            if(agent==null||agent.Role!=LivingTrafficRole.Vehicle)throw new InvalidOperationException("Выберите игровой автомобиль с LivingTrafficAgent.");
            var network=Network(root.scene,false);if(network==null||network.edges.Length==0)throw new InvalidOperationException("Сначала соберите сеть дорог.");
            var follower=WorkshopObjects.Component<WorkshopRoadFollower>(root);
            Undo.RecordObject(follower,"Назначить дорогу");follower.network=network;follower.startEdgeId=network.Nearest(root.transform.position,root.transform.forward)?.id;
            WorkshopJournal.Note("Автомобиль использует существующий мотор и дорожный маршрут");
        }
        public static void PersistMeshes(Scene scene)
        {
            var roads=WorkshopWorld.InScene<WorkshopRoadSegment>(scene);
            if(roads.Length>0)ApplyPlan(scene,BuildPlan(roads));
            foreach(var road in roads)
            {
                RebuildVisual(road);
                var filter=road.GetComponent<MeshFilter>();
                if(filter!=null&&filter.sharedMesh!=null&&!EditorUtility.IsPersistent(filter.sharedMesh))
                    AssetDatabase.CreateAsset(filter.sharedMesh,WorkshopPaths.NewAsset(WorkshopPaths.AssetRoot+"/Roads",road.roadId,".asset"));
                var renderer=road.GetComponent<Renderer>();
                if(renderer!=null&&renderer.sharedMaterial!=null&&!EditorUtility.IsPersistent(renderer.sharedMaterial))
                    AssetDatabase.CreateAsset(renderer.sharedMaterial,WorkshopPaths.NewAsset(WorkshopPaths.AssetRoot+"/Roads","RoadMaterial",".mat"));
            }
        }
        public static bool Intersect(Vector3 a,Vector3 b,Vector3 c,Vector3 d,out float t,out float u)
        {
            var x=new Vector2(b.x-a.x,b.z-a.z);var y=new Vector2(d.x-c.x,d.z-c.z);var q=new Vector2(c.x-a.x,c.z-a.z);
            float cross=x.x*y.y-x.y*y.x;t=u=0;if(Mathf.Abs(cross)<1e-6f)return false;
            t=(q.x*y.y-q.y*y.x)/cross;u=(q.x*x.y-q.y*x.x)/cross;return t>=0&&t<=1&&u>=0&&u<=1;
        }
    }
}
