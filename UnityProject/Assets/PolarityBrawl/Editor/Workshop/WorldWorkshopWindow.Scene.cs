using System;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        void SceneGUI(SceneView view)
        {
            var e=Event.current;if(e==null)return;
            WorkshopUIProbe.Mark("scene-projection",new Rect(HandleUtility.WorldToGUIPoint(WorkshopUIProbe.ScenePoint)-Vector2.one*3,Vector2.one*6));
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape)
            {roadPoints.Clear();editingCollider=null;SetTool(WorkshopTool.Select);e.Use();Repaint();}
            if(e.rawType==EventType.MouseDown&&e.button==0&&(tool!=WorkshopTool.Select||editingCollider!=null||tab==3)){Undo.IncrementCurrentGroup();dragGroup=Undo.GetCurrentGroup();}
            if(e.rawType==EventType.MouseUp&&dragGroup>=0){Undo.CollapseUndoOperations(dragGroup);dragGroup=-1;}
            if((tool==WorkshopTool.Place||tool==WorkshopTool.Road)&&!EditorApplication.isPlaying)
            {
                HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
                float y=WorkshopWorld.Session(SceneManager.GetActiveScene())?.WorkshopSupportY??0;
                var plane=new Plane(Vector3.up,new Vector3(0,y,0));var ray=HandleUtility.GUIPointToWorldRay(e.mousePosition);
                if(plane.Raycast(ray,out float distance))
                {
                    var point=ray.GetPoint(distance);if(grid&&float.IsFinite(gridSize)&&gridSize>0){point.x=Mathf.Round(point.x/gridSize)*gridSize;point.z=Mathf.Round(point.z/gridSize)*gridSize;}
                    if(tool==WorkshopTool.Road)
                    {
                        Handles.color=new Color(.2f,.8f,1);var pts=roadPoints.Concat(new[]{point}).ToArray();
                        if(pts.Length>1)Handles.DrawAAPolyLine(5,pts);
                        foreach(var p in roadPoints)Handles.DrawSolidDisc(p,Vector3.up,.15f);
                    }
                    else if(selectedPrefab!=null)DrawPlacementPreview(view,point);
                    if(e.type==EventType.MouseDown&&e.button==0&&!e.alt)
                    {
                        if(tool==WorkshopTool.Road){roadPoints.Add(point);Repaint();}
                        else if(selectedPrefab!=null)Execute(()=>WorkshopWorld.Place(selectedPrefab,point,Quaternion.Euler(0,placementYaw,0),placementScale));
                        e.Use();
                    }
                    if(e.type==EventType.MouseMove)view.Repaint();
                }
            }
            if(tool==WorkshopTool.Select&&tab!=2&&tab!=3&&e.type==EventType.MouseDown&&e.button==0&&!e.alt)
            {
                var picked=HandleUtility.PickGameObject(e.mousePosition,false);
                if(picked!=null&&!e.shift&&GUIUtility.hotControl==0&&editingCollider==null){Selection.activeGameObject=WorkshopObjects.Root(picked);e.Use();}
            }
            if(target==null||EditorUtility.IsPersistent(target))return;
            if(!EditorApplication.isPlaying||EditorApplication.isPaused)DrawObjectHandles();
            WorkshopUIProbe.Mark("scene-target",new Rect(HandleUtility.WorldToGUIPoint(target.transform.position)-Vector2.one*3,Vector2.one*6));
            DrawColliderHandles();
            DrawLayers();DrawExtraLayers();
            if(tab==2)DrawRoadHandles();
            if(tab==3)WorkshopAnimation.SceneHandles(target);
        }
        void DrawPlacementPreview(SceneView view,Vector3 point)
        {
            var matrix=Matrix4x4.TRS(point,Quaternion.Euler(0,placementYaw,0),placementScale)*selectedPrefab.transform.worldToLocalMatrix;
            Handles.color=new Color(.2f,1,.65f,.9f);
            using(new Handles.DrawingScope(matrix))Handles.DrawWireCube(WorkshopGeometry.WorldBounds(selectedPrefab).center,WorkshopGeometry.WorldBounds(selectedPrefab).size);
            if(Event.current.type!=EventType.Repaint)return;
            foreach(var f in selectedPrefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var renderer=f.GetComponent<Renderer>();if(f.sharedMesh==null||renderer==null)continue;
                for(int s=0;s<Math.Min(f.sharedMesh.subMeshCount,renderer.sharedMaterials.Length);s++)
                    if(renderer.sharedMaterials[s]!=null)Graphics.DrawMesh(f.sharedMesh,matrix*f.transform.localToWorldMatrix,renderer.sharedMaterials[s],0,view.camera,s);
            }
            Handles.Label(point+Vector3.up,selectedPrefab.name+" · щелчок: поставить · Esc: отменить");
        }
        void DrawObjectHandles()
        {
            var roots=WorkshopWorld.SelectedRoots();if(roots.Length==0)return;
            var pivot=roots.Aggregate(Vector3.zero,(p,g)=>p+g.transform.position)/roots.Length;
            if(tool==WorkshopTool.Move)
            {
                WorkshopUIProbe.Mark("move-x-handle",new Rect(HandleUtility.WorldToGUIPoint(pivot+(localAxes?target.transform.right:Vector3.right)*HandleUtility.GetHandleSize(pivot)*.7f)-Vector2.one*3,Vector2.one*6));
                EditorGUI.BeginChangeCheck();var position=Handles.PositionHandle(pivot,localAxes?target.transform.rotation:Quaternion.identity);
                if(EditorGUI.EndChangeCheck())Execute(()=>{
                    WorkshopObjects.MoveSelection(roots,position-pivot);
                });
            }
            if(tool==WorkshopTool.Rotate)
            {
                var original=localAxes?target.transform.rotation:Quaternion.identity;EditorGUI.BeginChangeCheck();var rotation=Handles.RotationHandle(original,pivot);
                if(EditorGUI.EndChangeCheck())Execute(()=>{
                    var delta=rotation*Quaternion.Inverse(original);
                    WorkshopObjects.RotateSelection(roots,pivot,delta);
                });
            }
            if(tool==WorkshopTool.Scale)
            {
                WorkshopUIProbe.Mark("uniform-scale-handle",new Rect(HandleUtility.WorldToGUIPoint(pivot+SceneView.currentDrawingSceneView.camera.transform.up*HandleUtility.GetHandleSize(pivot))-Vector2.one*3,Vector2.one*6));
                EditorGUI.BeginChangeCheck();Vector3 scale;
                if(advanced)scale=Handles.ScaleHandle(target.transform.localScale,pivot,target.transform.rotation,HandleUtility.GetHandleSize(pivot));
                else
                {
                    float size=HandleUtility.GetHandleSize(pivot);
                    var cap=pivot+SceneView.currentDrawingSceneView.camera.transform.up*size;
                    Handles.DrawLine(pivot,cap);
                    float x=Handles.ScaleValueHandle(target.transform.localScale.x,cap,Quaternion.identity,size,Handles.CubeHandleCap,0);
                    scale=target.transform.localScale*(x/target.transform.localScale.x);
                }
                if(EditorGUI.EndChangeCheck())Execute(()=>{
                    var old=target.transform.localScale;var ratio=new Vector3(scale.x/old.x,scale.y/old.y,scale.z/old.z);
                    WorkshopObjects.ScaleSelection(roots,pivot,localAxes?target.transform.rotation:Quaternion.identity,ratio);
                });
            }
        }
        void DrawLayers()
        {
            if(visualLayer){Handles.color=Color.cyan;var b=WorkshopGeometry.WorldBounds(target);Handles.DrawWireCube(b.center,b.size);}
            if(colliderLayer)
                foreach(var collider in target.GetComponentsInChildren<Collider>(true))WorkshopColliderOverlay.Draw(collider);
            if(colliderProposal.HasValue)
                using(new Handles.DrawingScope(new Color(1,.65f,.15f),target.transform.localToWorldMatrix))
                    Handles.DrawWireCube(colliderProposal.Value.center,colliderProposal.Value.size);
            if(captureLayer && target.TryGetComponent<RuntimeCollectibleBody>(out var body))
            {
                try
                {
                    body.WorkshopCopyCaptureVertices(captureVertices);Handles.color=new Color(1,.25f,.7f);
                    int step=Math.Max(1,captureVertices.Count/1200);
                    for(int i=0;i<captureVertices.Count;i+=step)
                        Handles.DotHandleCap(0,captureVertices[i],Quaternion.identity,Mathf.Min(.025f,HandleUtility.GetHandleSize(captureVertices[i])*.025f),EventType.Repaint);
                }
                catch(Exception ex){Handles.Label(target.transform.position,"Capture недоступна: "+ex.Message);}
            }
            if(observation.HasValue)
            {
                var o=observation.Value;
                if(supportLayer)foreach(var p in o.Supports)
                {Handles.color=Color.red;Handles.DrawSolidDisc(p.point,p.normal,.05f);Handles.DrawLine(p.point,p.point+p.normal*.4f);}
            }
            if(skeletonLayer)
                foreach(var skin in target.GetComponentsInChildren<SkinnedMeshRenderer>(true))foreach(var bone in skin.bones)
                {if(bone==null||bone.parent==null)continue;Handles.color=Color.white;Handles.DrawLine(bone.position,bone.parent.position);}
        }
        void DrawRoadHandles()
        {
            var road=target.GetComponent<WorkshopRoadSegment>();if(road==null||EditorApplication.isPlaying)return;
            for(int i=0;i<road.points.Length;i++)
            {
                int index=i;var point=road.transform.TransformPoint(road.points[i]);EditorGUI.BeginChangeCheck();var next=Handles.PositionHandle(point,Quaternion.identity);
                if(EditorGUI.EndChangeCheck())Execute(()=>WorkshopRoadEditor.EditRoad(road,"Точка дороги",()=>road.points[index]=road.transform.InverseTransformPoint(next)));
            }
        }
    }
}
