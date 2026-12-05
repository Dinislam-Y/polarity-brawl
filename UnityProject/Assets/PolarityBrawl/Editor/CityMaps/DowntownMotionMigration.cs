using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Editor.DownloadedAssets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>Rebinds saved people without rebuilding either authored world.</summary>
    public static class DowntownMotionMigration
    {
        public const string ReceiptPath = "Assets/PolarityBrawl/Settings/CityMaps/DowntownMotionMigration.json";
        private const string SourceCommit = "70dff846ffe8008a13c12c74caba039aae672192";
        private static readonly string[] Scenes = {
            CityMapCollectionBaker.SceneFolder + "/CityDowntown.unity", CityMapCollectionBaker.SourceScene };
        [Serializable] internal sealed class Receipt
        {
            public string schema = "pb-in-place-human-migration-v1";
            public string sourceCommit = SourceCommit;
            public SceneReceipt[] scenes;
        }
        [Serializable] internal sealed class SceneReceipt
        {
            public string scene, inputSha256, outputSha256, preservedSnapshotSha256;
            public int bodyCount, vehicleCount;
            public LivingTrafficMotionRigBaker.HumanoidUpgradeResult[] people;
        }

        [MenuItem("Polarity Brawl/City Maps/Upgrade Playable Human Rigs")]
        public static void UpgradePlayableHumans()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Migration requires Edit Mode.");
            var untouched = new[] { "CityHarbor", "CityGardens" }.ToDictionary(
                n => CityMapCollectionBaker.SceneFolder + "/" + n + ".unity",
                n => CityMapCollectionBaker.HashFile(CityMapCollectionBaker.SceneFolder + "/" + n + ".unity"));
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
                Require(people.Length == 9 && agents.Length == 66, "Unexpected living roster: " + path);
                var bodies = CityMapCollectionBaker.Roots<RuntimeCollectibleBody>(scene);
                Require(bodies.Length == (path == Scenes[0] ? 363 : 479), "Unexpected body roster.");
                var exempt = new HashSet<UnityEngine.Object>();
                foreach (var person in people) { exempt.Add(person.MotionRig); exempt.Add(person.VisualPivot); }
                var before = Snapshot(scene, exempt);
                var rows = new List<LivingTrafficMotionRigBaker.HumanoidUpgradeResult>();
                foreach (var person in people)
                {
                    // Both saved worlds use this support top. Confirm against physical geometry
                    // before letting the baker move only a visual child.
                    var box = person.GetComponent<BoxCollider>();
                    Require(box != null && Mathf.Abs(box.bounds.min.y - .12f) <= .022f,
                        "Unexpected authored human support: " + person.StableInstanceId);
                    var pivotBefore = person.VisualPivot.position;
                    var pivotRotation = person.VisualPivot.localRotation;
                    var pivotScale = person.VisualPivot.localScale;
                    var row = LivingTrafficMotionRigBaker.UpgradeExistingHumanoid(person, .12f);
                    Require(person.VisualPivot.localRotation.Equals(pivotRotation) &&
                        person.VisualPivot.localScale.Equals(pivotScale) &&
                        Mathf.Abs(person.VisualPivot.position.x - pivotBefore.x) <= .000001f &&
                        Mathf.Abs(person.VisualPivot.position.z - pivotBefore.z) <= .000001f &&
                        Mathf.Abs(person.VisualPivot.position.y - pivotBefore.y + row.appliedCorrectionMetres) <= .000001f,
                        "Human migration changed more than the measured pivot height.");
                    var firstRig = EditorJsonUtility.ToJson(person.MotionRig);
                    var firstPivot = EditorJsonUtility.ToJson(person.VisualPivot);
                    var second = LivingTrafficMotionRigBaker.UpgradeExistingHumanoid(person, .12f);
                    Require(Mathf.Abs(second.appliedCorrectionMetres) <= .001f &&
                        Mathf.Abs(second.totalCorrectionMetres - row.totalCorrectionMetres) <= .000001f,
                        "Migration correction is not idempotent: " + person.StableInstanceId);
                    Require(firstRig == EditorJsonUtility.ToJson(person.MotionRig) &&
                        firstPivot == EditorJsonUtility.ToJson(person.VisualPivot),
                        "Repeated migration changed saved rig data: " + person.StableInstanceId);
                    rows.Add(row);
                    AssertSame(before, Snapshot(scene, exempt));
                }
                Require(EditorSceneManager.SaveScene(scene), "Failed to save migrated scene.");
                var earlier = previous?.scenes?.SingleOrDefault(r => r.scene == path);
                if (earlier != null)
                    Require(previous.sourceCommit == SourceCommit && earlier.outputSha256 == input,
                        "Existing migration receipt does not bind the current input: " + path);
                receipts.Add(new SceneReceipt { scene = path, inputSha256 = earlier?.inputSha256 ?? input,
                    outputSha256 = CityMapCollectionBaker.HashFile(path),
                    preservedSnapshotSha256 = Digest(string.Join("\n", before.Select(p => p.Key + "=" + p.Value))),
                    bodyCount = bodies.Length, vehicleCount = agents.Length - people.Length, people = rows.ToArray() });
                Debug.Log("PB HUMAN MIGRATION PASS " + path + " people=" + people.Length + " preserved=" + before.Count);
            }
            foreach (var pair in untouched)
                Require(pair.Value == CityMapCollectionBaker.HashFile(pair.Key), "Disabled city changed: " + pair.Key);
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

        public static void ValidatePlayableIntegration()
        {
            foreach (var path in Scenes) Require(HasCurrentReceipt(path), "Missing current migration receipt: " + path);
            CityMapCollectionBaker.ValidateAll();
            DownloadedAssetsProductionArenaValidationRunner.ValidateSavedProductionArena();
        }

        public static bool HasCurrentReceipt(string scenePath)
        {
            if (!File.Exists(ReceiptPath)) return false;
            var receipt = JsonUtility.FromJson<Receipt>(File.ReadAllText(ReceiptPath));
            return receipt != null && receipt.schema == "pb-in-place-human-migration-v1" &&
                receipt.sourceCommit == SourceCommit && receipt.scenes != null && receipt.scenes.Any(s =>
                    s.scene == scenePath && s.outputSha256 == CityMapCollectionBaker.HashFile(scenePath) &&
                    s.people != null && s.people.Length == 9);
        }

        public static bool MatchesHistoricalClassicSource(string historicalSha)
        {
            if (!HasCurrentReceipt(CityMapCollectionBaker.SourceScene)) return false;
            var receipt = JsonUtility.FromJson<Receipt>(File.ReadAllText(ReceiptPath));
            return receipt.scenes.Any(s => s.scene == CityMapCollectionBaker.SourceScene && s.inputSha256 == historicalSha);
        }

        internal static SortedDictionary<string, string> Snapshot(Scene scene, HashSet<UnityEngine.Object> exempt)
        {
            var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var root in scene.GetRootGameObjects())
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            {
                Add(transform.gameObject);
                foreach (var component in transform.GetComponents<Component>())
                {
                    Require(component != null, "Missing component in migration input.");
                    if (!exempt.Contains(component)) Add(component);
                }
            }
            foreach (var definition in CityMapCollectionBaker.Roots<CollectibleAuthoring>(scene)
                .Select(a => a.definition).Distinct())
            {
                Require(definition != null, "Missing collectible definition.");
                Add(definition);
            }
            return result;
            void Add(UnityEngine.Object value)
            {
                var key = GlobalObjectId.GetGlobalObjectIdSlow(value).ToString();
                Require(!result.ContainsKey(key), "Nonunique serialized identity: " + value.name);
                result.Add(key, EditorJsonUtility.ToJson(value));
            }
        }
        internal static void AssertSame(SortedDictionary<string, string> before, SortedDictionary<string, string> after)
        {
            Require(before.Count == after.Count, "Migration created/removed scene components.");
            foreach (var pair in before)
                Require(after.TryGetValue(pair.Key, out var actual) && actual == pair.Value,
                    "Migration changed protected authoring: " + pair.Key);
        }
        internal static string Digest(string text)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
        }
        internal static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
    }
}
