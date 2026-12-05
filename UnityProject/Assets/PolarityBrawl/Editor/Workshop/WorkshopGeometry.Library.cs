using System;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopGeometry
    {
        static void RefreshCaptureLibrary(IEnumerable<RuntimeCollectibleBody> bodies, string assetPath)
        {
            var roster = bodies.ToArray(); if (roster.Length == 0) return;
            var meshes = new HashSet<Mesh>();
            foreach (var body in roster)
            {
                foreach (var filter in body.GetComponentsInChildren<MeshFilter>(true))
                    if (filter.sharedMesh != null) meshes.Add(filter.sharedMesh);
                foreach (var skin in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (skin.sharedMesh != null) meshes.Add(skin.sharedMesh);
            }
            var existing = roster[0].MapCaptureGeometry;
            bool shared = existing != null && roster.All(b => b.MapCaptureGeometry == existing);
            if (shared && existing.entries.Length == meshes.Count && existing.entries.All(e => e != null && meshes.Contains(e.source))) return;
            bool reuse = shared && !EditorUtility.IsPersistent(existing) && existing.name == "Workshop capture geometry";
            var library = reuse ? existing : ScriptableObject.CreateInstance<CaptureGeometryLibrary>();
            if (reuse) Undo.RegisterCompleteObjectUndo(library, "Update capture geometry");
            else Undo.RegisterCreatedObjectUndo(library, "Capture geometry");
            library.name = "Workshop capture geometry";
            library.WorkshopReplaceEntries(meshes.Select(ReadMesh).ToArray());
            if (!string.IsNullOrEmpty(assetPath)) AssetDatabase.CreateAsset(library, assetPath);
            foreach (var body in roster)
            {
                Undo.RecordObject(body, "Capture library"); body.ConfigureCaptureGeometry(library);
                PrefabUtility.RecordPrefabInstancePropertyModifications(body);
            }
        }
    }
}
