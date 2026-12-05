using System;
using UnityEditor;
using UnityEngine;
using PolarityBrawl.Runtime.Workshop;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopRoadEditor
    {
        public static void EditRoad(WorkshopRoadSegment road,string label,Action change)
        {
            WorkshopWorld.RequireEdit();if(road==null)throw new ArgumentNullException(nameof(road));
            WorkshopCommand.Run(label,()=>{
                Undo.RecordObject(road,label);change();RebuildVisual(road);
                WorkshopWorld.RefreshRoads(road.gameObject.scene);
                PrefabUtility.RecordPrefabInstancePropertyModifications(road);
                WorkshopJournal.Note(label+" · "+road.displayName);
            });
        }
    }
}
