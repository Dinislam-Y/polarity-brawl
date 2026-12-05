using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        bool centreLayer=true,contactLayer,sectionLayer=true,openingLayer=true,rimLayer;
        readonly List<Vector3> sectionSegments=new();
        WorkshopContactProbe contactProbe;
        double nextSectionSample;
        float sectionY;
        void DrawExtraDiagnosticOptions()
        {
            using(new EditorGUILayout.HorizontalScope())
            {
                centreLayer=WorkshopUIProbe.Toggle(centreLayer,"Центр масс");contactLayer=WorkshopUIProbe.Toggle(contactLayer,"Контакты");
                sectionLayer=WorkshopUIProbe.Toggle(sectionLayer,"Сечение");openingLayer=WorkshopUIProbe.Toggle(openingLayer,"Отверстие");rimLayer=WorkshopUIProbe.Toggle(rimLayer,"Бортик");
            }
            if(sectionLayer)EditorGUILayout.LabelField("Плоскость сечения, м",sectionY.ToString("F3"));
            EditorGUILayout.HelpBox("Линии сечения получены из геометрии поглощения. Красные участки выходят за отверстие. Контакты — последние данные Rigidbody, а не дополнительные коллайдеры.",MessageType.None);
        }
        void DrawOwnership()
        {
            if(target==null||!target.TryGetComponent<Rigidbody>(out var rb))return;
            var body=target.GetComponent<RuntimeCollectibleBody>();var author=target.GetComponent<WorkshopObjectAuthoring>();
            EditorGUILayout.LabelField("АВТОРСКОЕ → ДЕЙСТВУЮЩЕЕ",EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Масса, кг",(author!=null?author.mass:rb.mass).ToString("G6")+" → "+rb.mass.ToString("G6"));
            if(body!=null)
            {
                EditorGUILayout.LabelField("Ограничения",body.WorkshopAuthoredConstraints+" → "+rb.constraints);
                EditorGUILayout.LabelField("Гравитация",body.WorkshopAuthoredGravity+" → "+rb.useGravity);
                EditorGUILayout.LabelField("Кинематика",body.WorkshopAuthoredKinematic+" → "+rb.isKinematic);
                EditorGUILayout.LabelField("Владелец политики",EditorApplication.isPlaying?body.State+" / "+body.Mobility:"Авторские данные, симуляция выключена");
            }
            if(author!=null)EditorGUILayout.LabelField("Оболочка / ревизия",(author.manualColliders?"Manual":"Auto")+" / "+author.revision);
        }
        void DrawExtraLayers()
        {
            if(contactProbe!=null&&(!contactLayer||!EditorApplication.isPlaying||target==null||contactProbe.gameObject!=target))
            {contactProbe.Dispose();contactProbe=null;}
            if(target==null)return;
            var game=WorkshopWorld.Session(SceneManager.GetActiveScene());
            float y=game!=null?game.WorkshopSupportY:0;
            if(game!=null)
            {
                var p=game.AperturePosition;p.y=y;
                if(openingLayer){Handles.color=Color.yellow;Handles.DrawWireDisc(p,Vector3.up,game.VisibleOpeningDiameter*.5f);}
                if(rimLayer){Handles.color=Color.white;Handles.DrawWireDisc(p,Vector3.up,game.VisualDiameter*.5f);}
            }
            if(centreLayer&&target.TryGetComponent<Rigidbody>(out var massBody))
            {
                Handles.color=Color.yellow;
                Handles.SphereHandleCap(0,massBody.worldCenterOfMass,Quaternion.identity,Mathf.Min(.08f,HandleUtility.GetHandleSize(massBody.worldCenterOfMass)*.10f),EventType.Repaint);
            }
            if(contactLayer&&EditorApplication.isPlaying&&target.TryGetComponent<Rigidbody>(out var contactsBody))
            {
                if(contactProbe==null||contactProbe.gameObject!=target)
                {if(contactProbe!=null)contactProbe.Dispose();contactProbe=WorkshopContactProbe.Attach(target);}
                int count=contactProbe!=null?contactProbe.Count:0;
                Handles.color=contactProbe!=null&&Time.fixedTime-contactProbe.ObservedAt<.1f?Color.cyan:Color.gray;
                for(int i=0;i<count;i++)
                {
                    var point=contactProbe.points[i];
                    Handles.DrawLine(point.point,point.point+point.normal*.35f);
                    Handles.DrawWireDisc(point.point,point.normal,.04f);
                }
            }
            if(sectionLayer&&target.TryGetComponent<RuntimeCollectibleBody>(out var body))
            {
                if(EditorApplication.timeSinceStartup>=nextSectionSample)
                {
                    nextSectionSample=EditorApplication.timeSinceStartup+.1;
                    try{sectionY=body.WorkshopCopySection(y,sectionSegments);}
                    catch{sectionSegments.Clear();}
                }
                var centre=game!=null?game.AperturePosition:Vector3.zero;
                float radius=game!=null?game.VisibleOpeningDiameter*.5f:0;
                for(int i=0;i+1<sectionSegments.Count;i+=2)
                {
                    var a=sectionSegments[i];var b=sectionSegments[i+1];
                    float distanceA=new Vector2(a.x-centre.x,a.z-centre.z).magnitude;
                    float distanceB=new Vector2(b.x-centre.x,b.z-centre.z).magnitude;
                    Handles.color=radius>0&&distanceA<=radius&&distanceB<=radius?Color.green:Color.red;
                    Handles.DrawLine(a,b);
                }
            }
        }
    }
}
