using System;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        Collider editingCollider;
        readonly BoxBoundsHandle boxHandle=new();
        readonly SphereBoundsHandle sphereHandle=new();
        readonly CapsuleBoundsHandle capsuleHandle=new();
        void DrawColliderHandles()
        {
            var collider=editingCollider;
            if(collider==null||target==null||!collider.transform.IsChildOf(target.transform)||tab!=1)return;
            if(EditorApplication.isPlaying&&!EditorApplication.isPaused)return;
            try{WorkshopScaleMathForHandle(collider);}catch(Exception e){Handles.Label(collider.transform.position,e.Message);return;}
            var transform=collider.transform;
            var scale=PolarityBrawl.Authoring.WorkshopScaleMath.OrthogonalWorldScale(transform);
            using(new Handles.DrawingScope(Matrix4x4.TRS(transform.position,transform.rotation,Vector3.one)))
            {
                EditorGUI.BeginChangeCheck();Vector3 centre;Action apply;
                if(collider is BoxCollider box)
                {
                    boxHandle.center=Vector3.Scale(box.center,scale);boxHandle.size=Vector3.Scale(box.size,scale);boxHandle.SetColor(Color.green);boxHandle.DrawHandle();
                    centre=boxHandle.center;var size=Divide(boxHandle.size,scale);
                    apply=()=>{box.center=Divide(centre,scale);box.size=size;};
                }
                else if(collider is SphereCollider sphere)
                {
                    float factor=Mathf.Max(scale.x,scale.y,scale.z);
                    sphereHandle.center=Vector3.Scale(sphere.center,scale);sphereHandle.radius=sphere.radius*factor;sphereHandle.SetColor(Color.green);sphereHandle.DrawHandle();
                    centre=sphereHandle.center;float radius=sphereHandle.radius/factor;
                    apply=()=>{sphere.center=Divide(centre,scale);sphere.radius=radius;};
                }
                else if(collider is CapsuleCollider capsule)
                {
                    int axis=capsule.direction;float radial=Mathf.Max(scale[(axis+1)%3],scale[(axis+2)%3]);
                    capsuleHandle.heightAxis=(CapsuleBoundsHandle.HeightAxis)axis;
                    capsuleHandle.center=Vector3.Scale(capsule.center,scale);capsuleHandle.radius=capsule.radius*radial;
                    capsuleHandle.height=Mathf.Max(capsule.height*scale[axis],capsuleHandle.radius*2);capsuleHandle.SetColor(Color.green);capsuleHandle.DrawHandle();
                    centre=capsuleHandle.center;float radius=capsuleHandle.radius/radial,height=capsuleHandle.height/scale[axis];
                    apply=()=>{capsule.center=Divide(centre,scale);capsule.radius=radius;capsule.height=Mathf.Max(height,radius*2);};
                }
                else {EditorGUI.EndChangeCheck();return;}
                if(EditorGUI.EndChangeCheck())Execute(()=>WorkshopCommand.Run("Оболочка мышью",()=>{
                    WorkshopObjects.RequireEditable(target);WorkshopJournal.Edit("Форма коллайдера",collider,apply);
                    var author=WorkshopObjects.Author(target);WorkshopJournal.Edit("Ручная оболочка",author,()=>{author.manualColliders=true;author.revision++;});
                    WorkshopObjects.Invalidate(target);Repaint();
                }));
            }
            Handles.Label(transform.position,"Оболочка: перетащите грани; числа синхронизированы в панели.");
        }
        static Vector3 Divide(Vector3 a,Vector3 b)=>new(a.x/b.x,a.y/b.y,a.z/b.z);
        static void WorkshopScaleMathForHandle(Collider collider)=>PolarityBrawl.Authoring.WorkshopScaleMath.OrthogonalWorldScale(collider.transform);
    }
}
