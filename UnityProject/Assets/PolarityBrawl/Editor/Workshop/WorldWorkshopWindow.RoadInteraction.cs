using System;
using System.Linq;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        [InitializeOnLoadMethod] static void RegisterRoadInteraction()
        { SceneView.duringSceneGui+=DrawRoadInteractions; }
        static void DrawRoadInteractions(SceneView view)
        {
            var window=Resources.FindObjectsOfTypeAll<WorldWorkshopWindow>().FirstOrDefault(w=>w.tab==2);
            if(window==null)return;
            var network=WorkshopRoadEditor.Network(SceneManager.GetActiveScene(),false);
            if(network==null)return;
            foreach(var edge in network.edges)
            {
                var from=network.Node(edge.from);var to=network.Node(edge.to);
                if(from==null||to==null)continue;
                var direction=(to.position-from.position).normalized;
                var at=Vector3.Lerp(from.position,to.position,.58f)+Vector3.Cross(Vector3.up,direction)*edge.width*.25f+Vector3.up*.06f;
                Handles.color=edge.id==window.pickedIncoming?Color.white:edge.major?Color.yellow:Color.cyan;
                float size=Mathf.Clamp(HandleUtility.GetHandleSize(at)*.1f,.15f,1);
                Handles.ArrowHandleCap(0,at,Quaternion.LookRotation(direction),size*2,EventType.Repaint);
                if(EditorApplication.isPlaying)continue;
                if(!Handles.Button(at,Quaternion.identity,size*.5f,size,Handles.CubeHandleCap))continue;
                var incoming=network.Edge(window.pickedIncoming);
                if(incoming==null||incoming.to!=edge.from)
                {window.pickedIncoming=edge.id;window.incomingIndex=Array.IndexOf(network.edges,edge);window.Repaint();continue;}
                window.Execute(()=>WorkshopCommand.Run("Ручной поворот",()=>{
                    bool allowed=network.Allowed(incoming.id,edge.id);
                    Undo.RecordObject(network,"Ручной поворот");
                    network.turns=network.turns.Where(t=>t.incoming!=incoming.id||t.outgoing!=edge.id)
                        .Concat(new[]{new WorkshopTurnRule{incoming=incoming.id,outgoing=edge.id,allowed=!allowed}}).ToArray();
                    network.ValidateOrThrow();network.revision++;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(network);
                    WorkshopJournal.Note((allowed?"Запрещён":"Разрешён")+" поворот со стрелок карты");
                }));
                window.pickedIncoming=null;window.Repaint();
            }
        }
    }
}
