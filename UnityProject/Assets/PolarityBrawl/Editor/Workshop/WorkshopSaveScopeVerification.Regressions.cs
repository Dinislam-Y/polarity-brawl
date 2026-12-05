using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopSaveScopeVerification
    {
        static void PrefabRegressionChecks()
        {
            Test("Added subtree joint connects to retained sibling without cross-scene writes", () => {
                Fresh("AddedSubtreeJoint"); var root = new GameObject("Assembly");
                var member = Cube("Retained member", Vector3.zero); member.transform.SetParent(root.transform, false);
                var setup = Template(root, "SubtreeJoint");
                var subtree = new GameObject("New subtree"); subtree.transform.SetParent(setup.live.transform, false);
                var child = new GameObject("Linked node"); child.transform.SetParent(subtree.transform, false);
                child.AddComponent<Rigidbody>(); child.AddComponent<BoxCollider>();
                var joint = child.AddComponent<FixedJoint>();
                joint.connectedBody = setup.live.transform.Find("Retained member").GetComponent<Rigidbody>();
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(setup.path);
                var saved = asset.transform.Find("New subtree/Linked node").GetComponent<FixedJoint>();
                Require(saved.connectedBody == asset.transform.Find("Retained member").GetComponent<Rigidbody>(), "Link not remapped");
                Require(setup.live.transform.childCount == 2 && child != null, "Live subtree changed identity or duplicated");
            });
            Test("Deleting one of two same-type colliders preserves the surviving native fileID", () => {
                Fresh("SameTypeColliders"); var root = Cube("Two colliders", Vector3.zero);
                root.AddComponent<BoxCollider>().size = Vector3.one * .4f;
                var setup = Template(root, "TwoColliders");
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(setup.path);
                long retained = FileId(asset.GetComponents<BoxCollider>()[1]);
                Object.DestroyImmediate(setup.live.GetComponents<BoxCollider>()[0]);
                setup.live.GetComponent<BoxCollider>().size = Vector3.one * .7f;
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                asset = AssetDatabase.LoadAssetAtPath<GameObject>(setup.path);
                Require(asset.GetComponents<BoxCollider>().Length == 1, "Removed collider survived");
                Require(FileId(asset.GetComponent<BoxCollider>()) == retained, "Surviving collider got a different identity");
                Near(asset.GetComponent<BoxCollider>().size.x, .7f);
            });
            Test("Disabled child external joint is rejected without new resource files", () => {
                Fresh("InactiveExternal"); var setup = Template(new GameObject("Disabled dependency assembly"), "InactiveExternal");
                var outside = Cube("Outside disabled dependency", Vector3.right * 4);
                var child = new GameObject("Inactive joint"); child.transform.SetParent(setup.live.transform, false);
                child.AddComponent<Rigidbody>(); var joint = child.AddComponent<FixedJoint>();
                joint.connectedBody = outside.GetComponent<Rigidbody>(); child.SetActive(false);
                string hash = WorkshopPaths.FileHash(setup.path), message = "";
                int assets = Directory.GetFiles(WorkshopPaths.AssetRoot + "/OwnedData", "*.asset").Length;
                try { WorkshopSave.SavePrefabSnapshot(setup.live, setup.path); } catch (InvalidOperationException e) { message = e.Message; }
                Require(message.Contains("FixedJoint") && message.Contains(outside.name), "Expected external joint diagnostic; actual rejection: " + message);
                Require(WorkshopPaths.FileHash(setup.path) == hash && joint.connectedBody == outside.GetComponent<Rigidbody>(), "Rejected save changed data");
                Require(Directory.GetFiles(WorkshopPaths.AssetRoot + "/OwnedData", "*.asset").Length == assets, "Rejected save leaked assets");
            });
            Test("External scene reference inside an inline definition is diagnosed before persistence", () => {
                Fresh("DeepExternal"); var setup = Template(Cube("Inline dependency", Vector3.zero), "DeepExternal");
                var outside = new GameObject("External definition target");
                var author = setup.live.GetComponent<CollectibleAuthoring>();
                author.definition = Object.Instantiate(author.definition); author.definition.wrapperPrefab = outside;
                string hash = WorkshopPaths.FileHash(setup.path), message = "";
                try { WorkshopSave.SavePrefabSnapshot(setup.live, setup.path); } catch (InvalidOperationException e) { message = e.Message; }
                Require(message.Contains("wrapperPrefab") && message.Contains(outside.name), "Deep external reference not explained");
                Require(WorkshopPaths.FileHash(setup.path) == hash && author.definition.wrapperPrefab == outside, "Rejected deep reference changed data");
            });
            Test("Late source conflict refuses save without discarding live structural changes", () => {
                Fresh("SourceConflict"); var setup = Template(Cube("Conflict", Vector3.zero), "SourceConflict");
                var added = new GameObject("Unsaved child"); added.transform.SetParent(setup.live.transform, false);
                byte[] original = File.ReadAllBytes(setup.path);
                try {
                    File.AppendAllText(setup.path, "\n"); string changed = WorkshopPaths.FileHash(setup.path);
                    bool refused = false; try { WorkshopSave.SavePrefabSnapshot(setup.live, setup.path); } catch (InvalidOperationException) { refused = true; }
                    Require(refused && WorkshopPaths.FileHash(setup.path) == changed, "Conflicting source was overwritten");
                    Require(added != null && added.transform.parent == setup.live.transform, "Live structural edit discarded");
                } finally { File.WriteAllBytes(setup.path, original); AssetDatabase.ImportAsset(setup.path); }
            });
        }
    }
}
