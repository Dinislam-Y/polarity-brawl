using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    /// <summary>Draw native primitive dimensions without visually stretching a sphere into an ellipsoid.</summary>
    public static class WorkshopColliderOverlay
    {
        public static float SphereRadius(SphereCollider collider)
        {
            var scale=collider.transform.lossyScale;
            return collider.radius*Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.y),Mathf.Abs(scale.z));
        }
        public static void CapsuleDimensions(CapsuleCollider collider,out Vector3 center,out Vector3 axis,out float radius,out float height)
        {
            var scale=collider.transform.lossyScale;int index=collider.direction;
            center=collider.transform.TransformPoint(collider.center);
            axis=collider.transform.rotation*(index==0?Vector3.right:index==1?Vector3.up:Vector3.forward);
            radius=collider.radius*Mathf.Max(Mathf.Abs(scale[(index+1)%3]),Mathf.Abs(scale[(index+2)%3]));
            height=Mathf.Max(collider.height*Mathf.Abs(scale[index]),radius*2);
        }
        public static void Draw(Collider collider)
        {
            Handles.color=collider.enabled?Color.green:Color.gray;
            if(collider is BoxCollider box)
            {
                using(new Handles.DrawingScope(box.transform.localToWorldMatrix))Handles.DrawWireCube(box.center,box.size);
                return;
            }
            using(new Handles.DrawingScope(Matrix4x4.identity))
            {
                if(collider is SphereCollider sphere)
                {
                    var center=sphere.transform.TransformPoint(sphere.center);float radius=SphereRadius(sphere);
                    Handles.DrawWireDisc(center,Vector3.up,radius);Handles.DrawWireDisc(center,Vector3.right,radius);
                    Handles.DrawWireDisc(center,Vector3.forward,radius);return;
                }
                if(collider is CapsuleCollider capsule)
                {
                    CapsuleDimensions(capsule,out var center,out var axis,out float radius,out float height);
                    var extent=axis*(height*.5f-radius);
                    var radial=Vector3.Cross(axis,Mathf.Abs(Vector3.Dot(axis,Vector3.up))<.9f?Vector3.up:Vector3.right).normalized;
                    Handles.DrawWireDisc(center+extent,axis,radius);Handles.DrawWireDisc(center-extent,axis,radius);
                    foreach(var direction in new[]{radial,Vector3.Cross(axis,radial)})
                    {
                        Handles.DrawLine(center+extent+direction*radius,center-extent+direction*radius);
                        Handles.DrawLine(center+extent-direction*radius,center-extent-direction*radius);
                        Handles.DrawWireArc(center+extent,Vector3.Cross(direction,axis),direction,180,radius);
                        Handles.DrawWireArc(center-extent,Vector3.Cross(axis,direction),direction,180,radius);
                    }
                    return;
                }
                Handles.DrawWireCube(collider.bounds.center,collider.bounds.size);
            }
        }
    }
}
