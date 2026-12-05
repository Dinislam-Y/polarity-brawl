using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace PolarityBrawl.Runtime.Workshop
{
    [Serializable] public sealed class WorkshopRoadNode {public string id;public Vector3 position;public bool junction;}
    [Serializable] public sealed class WorkshopRoadEdge
    {public string id,roadId,from,to;public float width,speed=6.5f;public bool major;}
    [Serializable] public sealed class WorkshopTurnRule {public string incoming,outgoing;public bool allowed=true;}
    [DisallowMultipleComponent]
    public sealed class WorkshopRoadNetwork:MonoBehaviour
    {
        public string networkId;
        public int revision;
        public WorkshopRoadNode[] nodes=Array.Empty<WorkshopRoadNode>();
        public WorkshopRoadEdge[] edges=Array.Empty<WorkshopRoadEdge>();
        public WorkshopTurnRule[] turns=Array.Empty<WorkshopTurnRule>();
        readonly Dictionary<string,Gate> gates=new();
        sealed class Request
        {public WorkshopRoadFollower follower;public float arrived,lastSeen;public bool major;}
        sealed class Gate
        {public readonly Dictionary<string,Request> requests=new();public WorkshopRoadFollower owner;public bool entered;public float grantedAt,lastProgressAt,lastDistance;}
        public WorkshopRoadNode Node(string id)=>Array.Find(nodes,n=>n.id==id);
        public WorkshopRoadEdge Edge(string id)=>Array.Find(edges,e=>e.id==id);
        public bool Allowed(string incoming,string outgoing)
        {
            var a=Edge(incoming);var b=Edge(outgoing);if(a==null||b==null||a.to!=b.from)return false;
            var rule=Array.Find(turns,t=>t.incoming==incoming&&t.outgoing==outgoing);return rule==null||rule.allowed;
        }
        public WorkshopRoadEdge Next(string incoming,int ordinal)
        {
            var current=Edge(incoming);if(current==null)return null;
            var choices=edges.Where(e=>e.from==current.to&&Allowed(incoming,e.id)).OrderBy(e=>e.id,StringComparer.Ordinal).ToArray();
            var nonReverse=choices.Where(e=>e.to!=current.from).ToArray();if(nonReverse.Length>0)choices=nonReverse;
            return choices.Length==0?null:choices[Math.Abs(ordinal%choices.Length)];
        }
        public WorkshopRoadEdge Nearest(Vector3 position,Vector3 heading=default)
        {
            WorkshopRoadEdge best=null;float distance=float.PositiveInfinity;
            foreach(var e in edges)
            {
                var a=Node(e.from);var b=Node(e.to);if(a==null||b==null)continue;
                var d=b.position-a.position;float t=d.sqrMagnitude>0?Mathf.Clamp01(Vector3.Dot(position-a.position,d)/d.sqrMagnitude):0;
                float sq=(position-(a.position+t*d)).sqrMagnitude;
                if(heading.sqrMagnitude>.01f)sq+=(1f-Vector3.Dot(Planar(heading).normalized,Planar(d).normalized))*.25f;
                if(sq<distance){distance=sq;best=e;}
            }
            return best;
        }
        public void RequestPassage(WorkshopRoadFollower follower,WorkshopRoadEdge edge,float now)
        {
            if(!gates.TryGetValue(edge.to,out var gate)){gate=new Gate();gates.Add(edge.to,gate);}
            string id=follower.Identity;
            if(!gate.requests.TryGetValue(id,out var request))
            {request=new Request {follower=follower,arrived=now};gate.requests.Add(id,request);}
            request.major=edge.major;request.lastSeen=now;
        }
        public void ResolveRequests(float now)
        {
            foreach(var entry in gates)
            {
                var gate=entry.Value;var node=Node(entry.Key);if(node==null)continue;
                foreach(var id in gate.requests.Where(p=>p.Value.follower==null||!p.Value.follower.CanDrive||now-p.Value.lastSeen>.5f).Select(p=>p.Key).ToArray())gate.requests.Remove(id);
                if(gate.owner!=null)
                {
                    float distance=Vector3.Distance(Planar(gate.owner.transform.position),Planar(node.position));
                    float clearance=gate.owner.Clearance+2;
                    if(distance<clearance)gate.entered=true;
                    if(Mathf.Abs(distance-gate.lastDistance)>.1f){gate.lastDistance=distance;gate.lastProgressAt=now;}
                    bool abandoned=!gate.entered&&(!gate.requests.ContainsKey(gate.owner.Identity)||now-gate.lastProgressAt>5f);
                    if(!gate.owner.CanDrive||abandoned||gate.entered&&distance>clearance+1)
                    {gate.requests.Remove(gate.owner.Identity);gate.owner=null;gate.entered=false;}
                }
                if(gate.owner==null)
                {
                    var next=gate.requests.Values.OrderByDescending(q=>q.major).ThenBy(q=>q.arrived)
                        .ThenBy(q=>q.follower.Identity,StringComparer.Ordinal).FirstOrDefault();
                    if(next!=null){gate.owner=next.follower;gate.entered=false;gate.grantedAt=gate.lastProgressAt=now;gate.lastDistance=Vector3.Distance(Planar(gate.owner.transform.position),Planar(node.position));}
                }
            }
        }
        public bool Granted(WorkshopRoadFollower follower,string nodeId)=>Node(nodeId)!=null && (!Node(nodeId).junction || gates.TryGetValue(nodeId,out var gate)&&gate.owner==follower);
        public void ResetReservations()=>gates.Clear();
        public string ReservationOwner(string nodeId)=>gates.TryGetValue(nodeId,out var gate)&&gate.owner!=null?gate.owner.Identity:null;
        public void Release(WorkshopRoadFollower follower)
        {
            if(follower==null)return;
            foreach(var gate in gates.Values){gate.requests.Remove(follower.Identity);if(gate.owner==follower){gate.owner=null;gate.entered=false;}}
        }
        public void ValidateOrThrow()
        {
            if(string.IsNullOrWhiteSpace(networkId))throw new InvalidOperationException("Road network ID is missing.");
            var ids=new HashSet<string>();
            foreach(var n in nodes)
                if(n==null||string.IsNullOrWhiteSpace(n.id)||!ids.Add(n.id)||!float.IsFinite(n.position.x)||!float.IsFinite(n.position.y)||!float.IsFinite(n.position.z))
                    throw new InvalidOperationException("Invalid or duplicate road node.");
            ids.Clear();
            foreach(var e in edges)
                if(e==null||!ids.Add(e.id)||Node(e.from)==null||Node(e.to)==null||e.from==e.to||!float.IsFinite(e.width)||e.width<=0||!float.IsFinite(e.speed)||e.speed<=0)
                    throw new InvalidOperationException("Invalid road edge.");
            foreach(var turn in turns)
                if(Edge(turn.incoming)==null||Edge(turn.outgoing)==null||Edge(turn.incoming).to!=Edge(turn.outgoing).from)
                    throw new InvalidOperationException("Dangling manual turn rule: "+turn.incoming+" -> "+turn.outgoing);
        }
        static Vector3 Planar(Vector3 p)=>new(p.x,0,p.z);
    }
}
