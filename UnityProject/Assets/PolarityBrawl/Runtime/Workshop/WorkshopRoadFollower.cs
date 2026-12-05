using System;
using System.Collections.Generic;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
namespace PolarityBrawl.Runtime.Workshop
{
    /// <summary>Supplies intent to the existing motor. Never moves a Transform or creates a second physics loop.</summary>
    [DisallowMultipleComponent]
    public sealed class WorkshopRoadFollower:MonoBehaviour
    {
        public WorkshopRoadNetwork network;
        public string startEdgeId;
        public string[] manualRoute=Array.Empty<string>();
        public bool loop=true;
        public float speedLimit=6.5f;
        public string validationNotice="";
        public string Status {get;private set;}="Не запущено";
        LivingTrafficAgent agent;
        string currentEdge;
        int generation=-1,ordinal,routeIndex;
        bool routeFinished;
        public string CurrentEdgeId=>currentEdge;
        void OnDisable(){if(network!=null)network.Release(this);}
        readonly RaycastHit[] hits=new RaycastHit[64];
        public string Identity=>Agent!=null?Agent.StableInstanceId:name;
        LivingTrafficAgent Agent=>agent!=null?agent:agent=GetComponent<LivingTrafficAgent>();
        public bool CanDrive=>isActiveAndEnabled&&Agent!=null&&Agent.IsMotorEligible&&network!=null&&!routeFinished;
        public float Clearance=>Agent!=null?Mathf.Max(.5f,Agent.CollectibleBody.WorldBounds.extents.magnitude):1;
        WorkshopRoadEdge Current=>network!=null?network.Edge(currentEdge):null;
        void ResetIfNeeded()
        {
            if(Agent==null||network==null)return;
            if(generation==Agent.CollectibleBody.Generation&&currentEdge!=null)return;
            generation=Agent.CollectibleBody.Generation;ordinal=0;routeIndex=0;routeFinished=false;
            currentEdge=manualRoute.Length>0?manualRoute[0]:network.Edge(startEdgeId)!=null?startEdgeId:network.Nearest(transform.position)?.id;
        }
        public void ResetRoute(){if(network!=null)network.Release(this);generation=-1;currentEdge=null;routeFinished=false;Status="Сброшено";}
        public static void PrepareAll(IReadOnlyList<LivingTrafficAgent> agents,float now)
        {
            var networks=new HashSet<WorkshopRoadNetwork>();
            foreach(var a in agents)
            {
                if(a==null||!a.TryGetComponent<WorkshopRoadFollower>(out var f)||!f.enabled||f.network==null)continue;
                networks.Add(f.network);f.ResetIfNeeded();var edge=f.Current;
                if(!f.CanDrive||edge==null)continue;var end=f.network.Node(edge.to);if(end==null||!end.junction)continue;
                if(Vector3.Distance(Planar(a.Body.position),Planar(end.position))<=f.Clearance+10)f.network.RequestPassage(f,edge,now);
            }
            foreach(var network in networks)network.ResolveRequests(now);
        }
        public bool TryIntent(out Vector3 heading,out float speed)
        {
            heading=transform.forward;speed=0;
            if(!enabled)return false;
            if(!CanDrive){if(!routeFinished)Status="Нет активного мотора или сети";return true;}
            if(!string.IsNullOrEmpty(validationNotice)){Status=validationNotice;return true;}
            ResetIfNeeded();var edge=Current;
            if(edge==null){Status="Маршрут отсутствует или устарел";return true;}
            var from=network.Node(edge.from);var to=network.Node(edge.to);
            if(from==null||to==null){Status="Разорванное соединение";return true;}
            var direction=Planar(to.position-from.position).normalized;
            var delta=Planar(Agent.Body.position-from.position);
            float length=Planar(to.position-from.position).magnitude;
            float progress=Vector3.Dot(delta,direction);
            bool reverseExists=Array.Exists(network.edges,e=>e.from==edge.to&&e.to==edge.from&&e.roadId==edge.roadId);
            var side=reverseExists?Vector3.Cross(Vector3.up,direction)*edge.width*.25f:Vector3.zero;
            var target=from.position+direction*Mathf.Min(length,Mathf.Max(0,progress)+Mathf.Max(2,Clearance))+side;
            heading=Planar(target-Agent.Body.position).normalized;
            if(heading.sqrMagnitude<.01f)heading=direction;
            var hull=Agent.CollectibleBody.WorldBounds;
            var sideAxis=Vector3.Cross(Vector3.up,direction);
            float requiredWidth=2f*(Mathf.Abs(sideAxis.x)*hull.extents.x+Mathf.Abs(sideAxis.z)*hull.extents.z)+.15f;
            float laneWidth=reverseExists?edge.width*.5f:edge.width;
            if(requiredWidth>laneWidth){Status="Транспорт шире полосы: "+requiredWidth.ToString("F2")+" > "+laneWidth.ToString("F2");return true;}
            bool granted=network.Granted(this,edge.to);
            if(progress>=length-.5f&&granted)
            {
                WorkshopRoadEdge next=null;
                if(manualRoute.Length>0)
                {
                    int index=routeIndex+1;if(index>=manualRoute.Length&&loop)index=0;
                    if(index<manualRoute.Length)next=network.Edge(manualRoute[index]);
                    if(next!=null&&!network.Allowed(edge.id,next.id)){Status="Ручной маршрут нарушает соединение/запрет";return true;}
                    routeIndex=index;
                }
                else next=network.Next(edge.id,ordinal++);
                if(next==null){routeFinished=true;network.Release(this);Status="Конец маршрута";return true;}
                currentEdge=next.id;Status="Поворот";
            }
            speed=Mathf.Min(speedLimit,edge.speed);
            if(length-progress<Clearance+4&&!granted)
            {speed=0;Status="Уступает на перекрёстке";}
            else Status="Движение по дороге";
            // Stop for a solid obstacle; capture owns the body as soon as Grounded ends.
            var bounds=Agent.CollectibleBody.WorldBounds;
            var ext=Vector3.Max(bounds.extents*.75f,Vector3.one*.05f);ext.y=Mathf.Max(.05f,ext.y*.6f);
            int count=Physics.BoxCastNonAlloc(bounds.center,ext,heading,hits,Quaternion.identity,Mathf.Max(1,speed*.6f),~0,QueryTriggerInteraction.Ignore);
            if(count==hits.Length){speed=0;Status="Буфер препятствий заполнен";}
            for(int i=0;i<count;i++)
            {
                var c=hits[i].collider;if(c==null||c.transform.IsChildOf(transform)||c.bounds.max.y<=bounds.min.y+.04f)continue;
                speed=0;Status="Препятствие на полосе";break;
            }
            return true;
        }
        static Vector3 Planar(Vector3 p)=>new(p.x,0,p.z);
    }
}
