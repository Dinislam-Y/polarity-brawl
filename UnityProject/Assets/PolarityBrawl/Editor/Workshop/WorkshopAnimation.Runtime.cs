using System;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopAnimation
    {
        static void DrawRuntimeSettings(GameObject root,Action<Action> execute)
        {
            var pose=root.GetComponent<WorkshopPoseAnimation>();if(pose==null)return;
            EditorGUILayout.LabelField("ПРИМЕНЁННАЯ АНИМАЦИЯ",EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            bool enabled=EditorGUILayout.Toggle("Использовать мой клип",pose.overrideEnabled);
            bool fixedPose=EditorGUILayout.Toggle("Фиксированная поза в тесте",pose.fixedPose);
            float at=EditorGUILayout.Slider("Момент позы, с",pose.fixedTime,0,pose.clip!=null?Mathf.Max(.001f,pose.clip.length):1);
            bool loop=EditorGUILayout.Toggle("Повторять движение",pose.loop);
            bool sync=EditorGUILayout.Toggle("Синхронизировать с ходьбой",pose.syncToMovement);
            float speed=EditorGUILayout.Slider("Скорость анимации",pose.speed,0,3);
            if(EditorGUI.EndChangeCheck())execute(()=>{
                WorkshopWorld.RequireEdit();WorkshopJournal.Edit("Настройки анимации",pose,()=>{
                    pose.overrideEnabled=enabled;pose.fixedPose=fixedPose;pose.fixedTime=at;pose.loop=loop;pose.speed=speed;pose.syncToMovement=sync;
                });
            });
            EditorGUILayout.HelpBox("Фиксированная поза и движение проверяются отдельно. Корень персонажа остаётся под управлением игровой физики.",MessageType.None);
        }
    }
}
