using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsCourtPaletteBaker
    {
        [Serializable] private class Row { public string id, sourceGuid, templateId, palette; public float[] baseTint; }
        [Serializable] private class Plan { public Row[] rows; }

        public static object Bake(string path)
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.isDirty || scene.path != "Assets/PolarityBrawl/Scenes/CityMaps/CityGrandDistricts.unity")
                throw new InvalidOperationException("Open the clean saved Grand Districts scene outside Play Mode.");
            var layout = UnityEngine.Object.FindFirstObjectByType<GrandDistrictsWorldLayout>();
            var plan = JsonUtility.FromJson<Plan>(File.ReadAllText(path));
            if (layout == null || layout.Instances.Count != 3401 || plan.rows.Length != 16 || plan.rows.Select(r => r.id).Distinct().Count() != 16)
                throw new InvalidOperationException("Unexpected court palette roster.");
            var by = layout.Instances.ToDictionary(i => i.body.StableInstanceId);
            var assignments = new List<(Renderer renderer, Material[] sources, Row row)>();
            foreach (var row in plan.rows)
            {
                if (!row.id.StartsWith("gd-court-", StringComparison.Ordinal) || by[row.id].sourceGuid != row.sourceGuid || by[row.templateId].sourceGuid != row.sourceGuid ||
                    row.baseTint.Length != 4 || row.baseTint[3] != 1 || row.baseTint.Any(v => v <= 0 || v > 1) ||
                    !new[] { "sage", "rose", "sky", "sand" }.Contains(row.palette))
                    throw new InvalidOperationException("Invalid palette row: " + row.id);
                var targets = by[row.id].body.GetComponentsInChildren<Renderer>(true);
                var templates = by[row.templateId].body.GetComponentsInChildren<Renderer>(true);
                if (targets.Length != templates.Length) throw new InvalidOperationException("Template hierarchy changed.");
                for (int i = 0; i < targets.Length; i++)
                {
                    var sources = templates[i].sharedMaterials;
                    if (sources.Length != targets[i].sharedMaterials.Length || sources.Any(m => m == null || !m.HasProperty("_BaseColor") || Mathf.Abs(m.GetColor("_BaseColor").a - 1) > .001f || !AssetDatabase.GetAssetPath(m).StartsWith("Assets/PolarityBrawl/Art/Project/GrandDistricts/", StringComparison.Ordinal)))
                        throw new InvalidOperationException("Expected opaque map-owned source materials.");
                    assignments.Add((targets[i], sources, row));
                }
            }
            const string folder = "Assets/PolarityBrawl/Art/Project/GrandDistricts/FullMap/Materials";
            if (!AssetDatabase.IsValidFolder(folder)) throw new InvalidOperationException("Map material folder missing.");
            var variants = new Dictionary<string, Material>();
            foreach (var item in assignments)
            {
                var materials = new Material[item.sources.Length];
                for (int i = 0; i < materials.Length; i++)
                {
                    var source = item.sources[i];
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId);
                    var key = guid + "_" + localId + "_" + item.row.palette;
                    if (!variants.TryGetValue(key, out var material))
                    {
                        var assetPath = folder + "/CourtPalette_" + key + ".mat";
                        material = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                        if (material == null) { material = new Material(source); AssetDatabase.CreateAsset(material, assetPath); }
                        else material.CopyPropertiesFromMaterial(source);
                        var tint = item.row.baseTint;
                        var color = source.GetColor("_BaseColor") * new Color(tint[0], tint[1], tint[2], 1);
                        color.a = 1;
                        material.SetColor("_BaseColor", color);
                        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
                        EditorUtility.SetDirty(material);
                        variants.Add(key, material);
                    }
                    materials[i] = material;
                }
                item.renderer.sharedMaterials = materials;
                EditorUtility.SetDirty(item.renderer);
            }
            foreach (var row in plan.rows) by[row.id].colorVariant = "court-palette-" + row.palette;
            EditorUtility.SetDirty(layout);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Scene save failed.");
            return new { houses = plan.rows.Length, renderers = assignments.Count, materials = variants.Count, roots = layout.Instances.Count };
        }
    }
}
