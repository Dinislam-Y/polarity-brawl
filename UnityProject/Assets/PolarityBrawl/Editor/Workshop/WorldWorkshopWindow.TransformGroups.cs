using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        Vector3 groupMove,groupRotate,groupRatio=Vector3.one;
        void DrawGroupTransform()
        {
            var roots=WorkshopWorld.SelectedRoots();if(roots.Length<2)return;
            var pivot=roots.Aggregate(Vector3.zero,(sum,g)=>sum+g.transform.position)/roots.Length;
            var axes=localAxes?target.transform.rotation:Quaternion.identity;
            EditorGUILayout.LabelField("ГРУППА: "+roots.Length+" объектов",EditorStyles.boldLabel);
            groupMove=EditorGUILayout.Vector3Field("Сдвиг всей группы, м",groupMove);WorkshopUIProbe.Mark("group-move",GUILayoutUtility.GetLastRect());
            if(WorkshopUIProbe.Button("Переместить группу"))Execute(()=>{
                WorkshopObjects.MoveSelection(roots,axes*groupMove);groupMove=Vector3.zero;
            });
            groupRotate=EditorGUILayout.Vector3Field("Поворот группы, °",groupRotate);WorkshopUIProbe.Mark("group-rotate",GUILayoutUtility.GetLastRect());
            if(WorkshopUIProbe.Button("Повернуть вокруг общего центра"))Execute(()=>{
                WorkshopObjects.RotateSelection(roots,pivot,axes*Quaternion.Euler(groupRotate)*Quaternion.Inverse(axes));
                groupRotate=Vector3.zero;
            });
            if(advanced)groupRatio=EditorGUILayout.Vector3Field("Множитель X/Y/Z",groupRatio);
            else {float scale=EditorGUILayout.FloatField("Множитель группы",groupRatio.x);groupRatio=Vector3.one*scale;}
            if(WorkshopUIProbe.Button("Масштабировать группу"))Execute(()=>{
                WorkshopObjects.ScaleSelection(roots,pivot,axes,groupRatio);groupRatio=Vector3.one;
            });
            EditorGUILayout.HelpBox("Группа меняется относительно общего центра. Ниже — параметры активного предмета.",MessageType.None);
        }
    }
}
