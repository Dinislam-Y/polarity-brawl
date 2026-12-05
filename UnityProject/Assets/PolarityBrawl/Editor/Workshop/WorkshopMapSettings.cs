using System;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static class WorkshopMapSettings
    {
        public static void SetCamera(ArenaFollowCamera camera,bool custom,float size,Vector3 angles,Vector3 offset,float damping)
        {
            WorkshopWorld.RequireEdit();if(camera==null)throw new ArgumentNullException(nameof(camera));
            WorkshopCommand.RequireFinite(angles,"camera angles");WorkshopCommand.RequireFinite(offset,"camera offset");
            if(!float.IsFinite(size)||size<=0||!float.IsFinite(damping)||damping<.01f||damping>2||angles.x<5||angles.x>85)
                throw new ArgumentException("Камера: положительный размер, наклон 5–85°, сглаживание 0,01–2 с.");
            WorkshopWorld.Contract(camera.gameObject.scene);
            WorkshopCommand.Run("Профиль игровой камеры",()=>{
                WorkshopJournal.Edit("Профиль игровой камеры",camera,()=>{
                    var so=new SerializedObject(camera);so.FindProperty("workshopCustomFraming").boolValue=custom;
                    if(custom)
                    {
                        so.FindProperty("landscapeOrthographicSize").floatValue=size;
                        so.FindProperty("portraitOrthographicSize").floatValue=size*17.5f/15f;
                        so.FindProperty("fixedEulerAngles").vector3Value=angles;
                        so.FindProperty("landscapeRelativeOffset").vector3Value=offset;so.FindProperty("portraitRelativeOffset").vector3Value=offset;
                        so.FindProperty("dampingSeconds").floatValue=damping;
                    }
                    else
                    {
                        so.FindProperty("landscapeOrthographicSize").floatValue=15;so.FindProperty("portraitOrthographicSize").floatValue=17.5f;
                        so.FindProperty("fixedEulerAngles").vector3Value=new Vector3(40,60,0);
                        so.FindProperty("landscapeRelativeOffset").vector3Value=new Vector3(-30,29.862f,-18);
                        so.FindProperty("portraitRelativeOffset").vector3Value=new Vector3(-30,29.862f,-18);so.FindProperty("dampingSeconds").floatValue=.2f;
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();camera.ValidateOrThrow();
                });
            });
        }
        public static void SetSpawn(PolarityArenaSession game,Vector2 point)
        {
            WorkshopWorld.RequireEdit();if(game==null||!float.IsFinite(point.x)||!float.IsFinite(point.y))throw new ArgumentException("Некорректная точка старта.");
            var so=new SerializedObject(game);var boundary=so.FindProperty("boundaryVertices");
            if(boundary==null||boundary.arraySize<3)throw new InvalidOperationException("Граница карты не определена.");
            float sign=0;float inset=GrowthCurve.BaseDiameter*.5f+.08f;
            for(int i=0;i<boundary.arraySize;i++)
            {
                var a=boundary.GetArrayElementAtIndex(i).vector2Value;var b=boundary.GetArrayElementAtIndex((i+1)%boundary.arraySize).vector2Value;
                var d=b-a;var p=point-a;float cross=d.x*p.y-d.y*p.x;
                if(d.magnitude<.001f||Mathf.Abs(cross)/d.magnitude<inset||sign!=0&&Mathf.Sign(cross)!=sign)
                    throw new InvalidOperationException("Старт должен быть внутри границы с запасом для отверстия.");
                sign=Mathf.Sign(cross);
            }
            WorkshopCommand.Run("Точка старта",()=>{
                var before=so.FindProperty("spawnXZ").vector2Value;
                Undo.RecordObject(game,"Точка старта");so.FindProperty("spawnXZ").vector2Value=point;so.ApplyModifiedProperties();
                foreach(var bindings in WorkshopWorld.InScene<ArenaSceneBindings>(game.gameObject.scene))
                    if(bindings.aperture!=null)
                    {
                        Undo.RecordObject(bindings.aperture,"Положение стартового отверстия");var position=bindings.aperture.position;
                        bindings.aperture.position=new Vector3(point.x,position.y,point.y);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(bindings.aperture);
                    }
                PrefabUtility.RecordPrefabInstancePropertyModifications(game);
                WorkshopJournal.Note("Старт: "+before.ToString("F2")+" → "+point.ToString("F2"));
            });
        }
    }
}
