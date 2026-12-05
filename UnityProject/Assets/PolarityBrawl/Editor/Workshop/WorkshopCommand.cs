using System;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    /// <summary>A compound edit is one Undo transaction. A rejection restores both Unity data and the journal.</summary>
    public static class WorkshopCommand
    {
        static int depth;
        public static bool RollingBack { get; private set; }
        public static bool Active => depth > 0;

        public static void Run(string label, Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (depth > 0) { action(); return; }
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            string journal = WorkshopJournal.ExportState();
            Undo.SetCurrentGroupName(label);
            depth++;
            try
            {
                action();
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                RollingBack = true;
                try
                {
                    Undo.FlushUndoRecordObjects();
                    Undo.RevertAllDownToGroup(group);
                    WorkshopJournal.RestoreState(journal);
                    RefreshCaches();
                }
                finally { RollingBack = false; }
                throw;
            }
            finally { depth--; }
        }

        public static void RequireFinite(Vector3 value, string name)
        {
            if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || !float.IsFinite(value.z))
                throw new ArgumentException("Нечисловые/бесконечные координаты: " + name);
        }

        public static void RefreshCaches()
        {
            foreach (var body in Resources.FindObjectsOfTypeAll<RuntimeCollectibleBody>())
            {
                if (body == null || EditorUtility.IsPersistent(body) || !body.gameObject.scene.IsValid()) continue;
                if (!EditorApplication.isPlaying) body.WorkshopInvalidateAuthoring();
                else if (EditorApplication.isPaused && body.State == PolarityBrawl.Core.CaptureLifecycleState.Grounded &&
                    !body.IsRevealInProgress && !body.IsTransportCarried) body.WorkshopInvalidateAuthoring(true);
            }
            if (EditorApplication.isPlaying && EditorApplication.isPaused)
            {
                var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                var session=scene.IsValid()?WorkshopWorld.Session(scene):null;
                if(session!=null&&session.GameplaySimulationActive)session.WorkshopRefreshAuthoring();
            }
            SceneView.RepaintAll();
        }
    }
}
