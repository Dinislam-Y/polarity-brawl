using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Editor.DownloadedAssets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>
    /// Rebinds the saved Harbor/Gardens people to the current humanoid schema in place.
    /// Both districts shipped before the reaction-skin bake existed and were validated as
    /// disabled retained content; with the release roster enabled they must carry the same
    /// baked bindings as Downtown and the source arena.
    /// </summary>
    public static class DistrictsMotionMigration
    {
        public const string ReceiptPath = "Assets/PolarityBrawl/Settings/CityMaps/DistrictsMotionMigration.json";
        private const string SourceCommit = "26fbe5f64898e398daaa4debb29925f4fd045e64";
        private const float SupportTopWorldY = 0.12f;
        private static readonly string[] Scenes = {
            CityMapCollectionBaker.SceneFolder + "/CityHarbor.unity",
            CityMapCollectionBaker.SceneFolder + "/CityGardens.unity" };
        [Serializable] internal sealed class Receipt
        {
            public string schema = "pb-districts-human-migration-v1";
            public string sourceCommit = SourceCommit;
            public SceneReceipt[] scenes;
        }
        [Serializable] internal sealed class SceneReceipt
        {
            public string scene, inputSha256, outputSha256, preservedSnapshotSha256;
            public int bodyCount, vehicleCount;
            public LivingTrafficMotionRigBaker.HumanoidUpgradeResult[] people;
        }

        [MenuItem("Polarity Brawl/City Maps/Upgrade District Human Rigs")]
        public static void UpgradePlayableHumans()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Migration requires Edit Mode.");
            var untouched = new[]
            {
                CityMapCollectionBaker.SceneFolder + "/CityDowntown.unity",
                CityMapCollectionBaker.SourceScene,
                "Assets/PolarityBrawl/Scenes/CityMaps/CityGrandDistricts.unity",
            }.ToDictionary(path => path, CityMapCollectionBaker.HashFile);
            var previous = File.Exists(ReceiptPath) ? JsonUtility.FromJson<Receipt>(File.ReadAllText(ReceiptPath)) : null;
            var originals = Scenes.ToDictionary(path => path, File.ReadAllBytes);
            var originalReceipt = File.Exists(ReceiptPath) ? File.ReadAllBytes(ReceiptPath) : null;
            var receipts = new List<SceneReceipt>();
            try
            {
            foreach (var path in Scenes)
            {
                var input = CityMapCollectionBaker.HashFile(path);
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                var agents = CityMapCollectionBaker.Roots<LivingTrafficAgent>(scene);
                var people = agents.Where(a => a.Role == LivingTrafficRole.Person).OrderBy(a => a.StableInstanceId).ToArray();
                var bodies = CityMapCollectionBaker.Roots<RuntimeCollectibleBody>(scene);
                Require(people.Length == 9 && agents.Length == 66 && bodies.Length >= 300,
                    "Unexpected living roster: " + path + " agents=" + agents.Length +
                    " people=" + people.Length + " bodies=" + bodies.Length);
                var exempt = new HashSet<UnityEngine.Object>();
                foreach (var person in people) { exempt.Add(person.MotionRig); exempt.Add(person.VisualPivot); }
                var before = DowntownMotionMigration.Snapshot(scene, exempt);
                var rows = new List<LivingTrafficMotionRigBaker.HumanoidUpgradeResult>();
                foreach (var person in people)
                {
                    // All saved districts share the baker's 0.12 m support plane.
                    var box = person.GetComponent<BoxCollider>();
                    Require(box != null && Mathf.Abs(box.bounds.min.y - SupportTopWorldY) <= .022f,
                        "Unexpected authored human support: " + person.StableInstanceId);
                    var pivotBefore = person.VisualPivot.position;
                    var pivotRotation = person.VisualPivot.localRotation;
                    var pivotScale = person.VisualPivot.localScale;
                    var row = LivingTrafficMotionRigBaker.UpgradeExistingHumanoid(person, SupportTopWorldY);
                    Require(person.VisualPivot.localRotation.Equals(pivotRotation) &&
                        person.VisualPivot.localScale.Equals(pivotScale) &&
                        Mathf.Abs(person.VisualPivot.position.x - pivotBefore.x) <= .000001f &&
                        Mathf.Abs(person.VisualPivot.position.z - pivotBefore.z) <= .000001f &&
                        Mathf.Abs(person.VisualPivot.position.y - pivotBefore.y + row.appliedCorrectionMetres) <= .000001f,
                        "Human migration changed more than the measured pivot height.");
                    var firstRig = EditorJsonUtility.ToJson(person.MotionRig);
                    var firstPivot = EditorJsonUtility.ToJson(person.VisualPivot);
                    var second = LivingTrafficMotionRigBaker.UpgradeExistingHumanoid(person, SupportTopWorldY);
                    Require(Mathf.Abs(second.appliedCorrectionMetres) <= .001f &&
                        Mathf.Abs(second.totalCorrectionMetres - row.totalCorrectionMetres) <= .000001f,
                        "Migration correction is not idempotent: " + person.StableInstanceId);
                    Require(firstRig == EditorJsonUtility.ToJson(person.MotionRig) &&
                        firstPivot == EditorJsonUtility.ToJson(person.VisualPivot),
                        "Repeated migration changed saved rig data: " + person.StableInstanceId);
                    rows.Add(row);
                    DowntownMotionMigration.AssertSame(before, DowntownMotionMigration.Snapshot(scene, exempt));
                }
                Require(EditorSceneManager.SaveScene(scene), "Failed to save migrated scene.");
                var earlier = previous?.scenes?.SingleOrDefault(r => r.scene == path);
                if (earlier != null)
                    Require(previous.sourceCommit == SourceCommit && earlier.outputSha256 == input,
                        "Existing migration receipt does not bind the current input: " + path);
                receipts.Add(new SceneReceipt { scene = path, inputSha256 = earlier?.inputSha256 ?? input,
                    outputSha256 = CityMapCollectionBaker.HashFile(path),
                    preservedSnapshotSha256 = DowntownMotionMigration.Digest(
                        string.Join("\n", before.Select(p => p.Key + "=" + p.Value))),
                    bodyCount = bodies.Length, vehicleCount = agents.Length - people.Length, people = rows.ToArray() });
                Debug.Log("PB DISTRICT HUMAN MIGRATION PASS " + path + " people=" + people.Length +
                    " preserved=" + before.Count);
            }
            foreach (var pair in untouched)
                Require(pair.Value == CityMapCollectionBaker.HashFile(pair.Key), "Other saved arena changed: " + pair.Key);
            File.WriteAllText(ReceiptPath, JsonUtility.ToJson(new Receipt { scenes = receipts.ToArray() }, true) + "\n");
            AssetDatabase.ImportAsset(ReceiptPath);
            AssetDatabase.SaveAssets();
            }
            catch
            {
                // Roll back only the exact task-owned scene bytes captured at entry. A failed
                // second scene must not leave the first saved without its provenance receipt.
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                foreach (var original in originals) File.WriteAllBytes(original.Key, original.Value);
                if (originalReceipt != null) File.WriteAllBytes(ReceiptPath, originalReceipt);
                else if (File.Exists(ReceiptPath)) File.Delete(ReceiptPath);
                AssetDatabase.Refresh();
                throw;
            }
        }

        public static bool HasCurrentReceipt(string scenePath)
        {
            if (!File.Exists(ReceiptPath)) return false;
            var receipt = JsonUtility.FromJson<Receipt>(File.ReadAllText(ReceiptPath));
            return receipt != null && receipt.schema == "pb-districts-human-migration-v1" &&
                receipt.sourceCommit == SourceCommit && receipt.scenes != null && receipt.scenes.Any(s =>
                    s.scene == scenePath && s.outputSha256 == CityMapCollectionBaker.HashFile(scenePath) &&
                    s.people != null && s.people.Length == 9);
        }

        private static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
    }
}
