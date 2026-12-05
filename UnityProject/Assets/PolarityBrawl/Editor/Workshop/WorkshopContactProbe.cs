using System;
using UnityEngine;
using PolarityBrawl.Runtime;
namespace PolarityBrawl.Workshop.Editor
{
    // A managed subscription to Editor-only callbacks. Adds no GameObject or component to the scene.
    public sealed class WorkshopContactProbe:IDisposable
    {
        RuntimeCollectibleBody body;
        public GameObject gameObject=>body!=null?body.gameObject:null;
        public readonly ContactPoint[] points=new ContactPoint[64];
        public int Count{get;private set;}
        public float ObservedAt{get;private set;}=float.NegativeInfinity;
        void Capture(Collision collision)
        {
            if(ObservedAt!=Time.fixedTime){ObservedAt=Time.fixedTime;Count=0;}
            for(int i=0;i<collision.contactCount&&Count<points.Length;i++)points[Count++]=collision.GetContact(i);
        }
        public static WorkshopContactProbe Attach(GameObject target)
        {
            if(!Application.isPlaying||target==null)return null;
            var body=target.GetComponent<RuntimeCollectibleBody>();if(body==null)return null;
            var probe=new WorkshopContactProbe{body=body};body.WorkshopCollisionObserved+=probe.Capture;return probe;
        }
        public void Dispose(){if(body!=null)body.WorkshopCollisionObserved-=Capture;body=null;Count=0;}
    }
}
