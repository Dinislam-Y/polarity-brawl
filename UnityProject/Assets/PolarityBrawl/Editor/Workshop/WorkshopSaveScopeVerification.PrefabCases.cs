using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopSaveScopeVerification
    {
        static (GameObject live, string path) Template(GameObject root, string filename)
        {
            string path = folder + "/" + filename + ".prefab";
            using (var resources = new WorkshopAssetPromotion(root))
            { PrefabUtility.SaveAsPrefabAsset(root, path); resources.Commit(); }
            Object.DestroyImmediate(root);
            var live = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path), scene);
            WorkshopObjects.NewIds(live); WorkshopDocument.TrackSource(path);
            return (live, path);
        }
        static long FileId(Object value)
        { Require(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out string _, out long id), "Missing asset fileID"); return id; }
        static void AdditionalPrefabChecks()
        {
            Test("New internal FixedJoint persists and remains connected after native reload", () => {
                Fresh("InternalJoint"); var assembly = new GameObject("Internal assembly");
                var member = Cube("Member", Vector3.zero); member.transform.SetParent(assembly.transform, false);
                var setup = Template(assembly, "Internal");
                var child = new GameObject("Connected inside"); child.transform.SetParent(setup.live.transform, false);
                child.AddComponent<BoxCollider>(); var body = child.AddComponent<Rigidbody>();
                var joint = setup.live.transform.Find("Member").gameObject.AddComponent<FixedJoint>(); joint.connectedBody = body; joint.breakForce = 123;
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                var reloaded = PrefabUtility.LoadPrefabContents(setup.path);
                try {
                    var saved = reloaded.transform.Find("Member").GetComponent<FixedJoint>();
                    Require(saved != null && saved.connectedBody == reloaded.transform.Find("Connected inside").GetComponent<Rigidbody>(), "Internal connection lost");
                    Near(saved.breakForce, 123);
                    Require(!AssetDatabase.GetDependencies(setup.path, true).Any(p => p.EndsWith(".unity", StringComparison.Ordinal)), "Scene dependency leaked");
                } finally { PrefabUtility.UnloadPrefabContents(reloaded); }
            });
            Test("External rejection names the exact joint and field without changing source or scene", () => {
                Fresh("ExternalMessage"); var setup = Template(new GameObject("External assembly"), "ExternalMessage");
                var outside = Cube("Outside dependency", Vector3.right * 5);
                var child = new GameObject("New joint node"); child.transform.SetParent(setup.live.transform, false);
                child.AddComponent<Rigidbody>(); child.AddComponent<FixedJoint>().connectedBody = outside.GetComponent<Rigidbody>();
                string before = WorkshopPaths.FileHash(setup.path), message = ""; int id = child.GetInstanceID();
                try { WorkshopSave.SavePrefabSnapshot(setup.live, setup.path); } catch (InvalidOperationException e) { message = e.Message; }
                Require(message.Contains("FixedJoint") && message.Contains("ConnectedBody") && message.Contains("Outside dependency"), "Incomplete diagnostic: " + message);
                Require(WorkshopPaths.FileHash(setup.path) == before && child != null && child.GetInstanceID() == id, "Rejected operation changed data");
                Require(child.GetComponent<FixedJoint>().connectedBody == outside.GetComponent<Rigidbody>(), "Live joint disconnected");
            });
            Test("Repeated structural save does not duplicate live children or change identities", () => {
                Fresh("RepeatSave"); var setup = Template(Cube("Repeat", Vector3.zero), "Repeat");
                string liveId = setup.live.GetComponent<RuntimeCollectibleBody>().StableInstanceId;
                var child = new GameObject("Added once"); child.transform.SetParent(setup.live.transform, false); child.AddComponent<SphereCollider>();
                int instanceId = child.GetInstanceID();
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                Require(setup.live.transform.childCount == 1, "First save duplicated added child in live instance");
                Require(child != null && child.GetInstanceID() == instanceId, "Live child identity was replaced");
                Require(setup.live.GetComponent<RuntimeCollectibleBody>().StableInstanceId == liveId, "Live gameplay ID was replaced");
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(setup.path);
                Require(asset.transform.childCount == 1 && setup.live.transform.childCount == 1, "Second save duplicated child");
            });
            Test("Same-name children and multiple colliders retain individual asset fileIDs", () => {
                Fresh("DuplicateNames"); var initial = Cube("Duplicates", Vector3.zero);
                for (int i = 0; i < 2; i++) {
                    var child = new GameObject("Same"); child.transform.SetParent(initial.transform, false);
                    child.AddComponent<BoxCollider>().size = Vector3.one * (i + 1);
                }
                var setup = Template(initial, "Duplicates"); var asset = AssetDatabase.LoadAssetAtPath<GameObject>(setup.path);
                long first = FileId(asset.transform.GetChild(0).GetComponent<BoxCollider>()), second = FileId(asset.transform.GetChild(1).GetComponent<BoxCollider>());
                setup.live.transform.GetChild(0).SetSiblingIndex(1);
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path); asset = AssetDatabase.LoadAssetAtPath<GameObject>(setup.path);
                Require(FileId(asset.transform.GetChild(0).GetComponent<BoxCollider>()) == second && FileId(asset.transform.GetChild(1).GetComponent<BoxCollider>()) == first, "Name matching replaced native identities");
            });
        }
    }
}
