using System;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopObjects
    {
        static void SetGroupScale(GameObject root, Vector3 scale, RuntimeCollectibleBody[] bodies)
        {
            RequireEditable(root); if (EditorApplication.isPlaying) throw new InvalidOperationException("Масштаб участка меняется до Play.");
            foreach (var body in bodies) Author(body.gameObject);
            var prior = root.transform.localScale;
            try
            {
                root.transform.localScale = scale;
                foreach (var body in bodies)
                {
                    var profile = Author(body.gameObject);
                    WorkshopScaleMath.Evaluate(profile.referenceWorldScale, WorkshopScaleMath.OrthogonalWorldScale(body.transform),
                        profile.referenceMass, profile.referenceValueHalfUnits);
                }
            }
            finally { root.transform.localScale = prior; }
            WorkshopJournal.Edit("Размер участка", root.transform, () => root.transform.localScale = scale);
            foreach (var body in bodies) SetScale(body.gameObject, body.transform.localScale);
            WorkshopWorld.RefreshRoads(root.scene);
        }
        public static void MoveSelection(GameObject[] roots, Vector3 delta)
        {
            WorkshopCommand.RequireFinite(delta, "selection movement");
            foreach (var root in roots) { WorkshopWorld.RequireContent(root); RequireEditable(root); }
            WorkshopCommand.Run("Переместить выделение", () => {
                foreach (var root in roots) WorkshopJournal.Edit("Положение", root.transform, () => root.transform.position += delta);
                RefreshSelection(roots);
            });
        }
        public static void RotateSelection(GameObject[] roots, Vector3 pivot, Quaternion rotation)
        {
            WorkshopCommand.RequireFinite(pivot, "selection pivot");
            if (!float.IsFinite(rotation.x) || !float.IsFinite(rotation.y) || !float.IsFinite(rotation.z) || !float.IsFinite(rotation.w))
                throw new ArgumentException("Некорректный поворот группы.");
            foreach (var root in roots) { WorkshopWorld.RequireContent(root); RequireEditable(root); }
            WorkshopCommand.Run("Повернуть выделение", () => {
                foreach (var root in roots) WorkshopJournal.Edit("Поворот группы", root.transform, () =>
                    root.transform.SetPositionAndRotation(pivot + rotation * (root.transform.position - pivot), rotation * root.transform.rotation));
                RefreshSelection(roots);
            });
        }
        static void RefreshSelection(GameObject[] roots)
        {
            Physics.SyncTransforms();
            foreach (var body in roots.SelectMany(r => r.GetComponentsInChildren<RuntimeCollectibleBody>(true)).Distinct()) Invalidate(body.gameObject);
            if (!EditorApplication.isPlaying && roots.Length > 0) WorkshopWorld.RefreshRoads(roots[0].scene);
            SceneView.RepaintAll();
        }
    }
}
