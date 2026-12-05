using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopSaveScopeVerification
    {
        static void PrefabBoundaryChecks()
        {
            Test("Nested prefab instances retain their links; inner source asset stays byte-identical", () => {
                Fresh("NestedPrefabs"); var inner = new GameObject("Inner"); inner.AddComponent<BoxCollider>();
                string innerPath = folder + "/Inner.prefab"; PrefabUtility.SaveAsPrefabAsset(inner, innerPath); Object.DestroyImmediate(inner);
                var outer = new GameObject("Outer");
                for (int i = 0; i < 2; i++) {
                    var nested = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(innerPath), scene);
                    nested.transform.SetParent(outer.transform, false); nested.name = "Nested " + i;
                }
                var setup = Template(outer, "Outer"); string hash = WorkshopPaths.FileHash(innerPath);
                setup.live.transform.GetChild(0).name = "Renamed inner"; setup.live.transform.GetChild(0).SetSiblingIndex(1);
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                Require(WorkshopPaths.FileHash(innerPath) == hash, "Inner asset changed");
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(setup.path);
                Require(asset.transform.GetChild(1).name == "Renamed inner" && setup.live.transform.childCount == 2, "Nested order/identity lost");
                foreach (Transform child in asset.transform)
                    Require(PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject) == AssetDatabase.LoadAssetAtPath<GameObject>(innerPath), "Nested prefab connection lost");
            });
            Test("Prefab variant structural save does not change the base prefab", () => {
                Fresh("Variant"); var original = Template(Cube("Base", Vector3.zero), "Base");
                string path = folder + "/Variant.prefab", hash = WorkshopPaths.FileHash(original.path);
                PrefabUtility.SaveAsPrefabAsset(original.live, path); Object.DestroyImmediate(original.live);
                var variant = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Require(PrefabUtility.GetPrefabAssetType(variant) == PrefabAssetType.Variant, "Not a variant fixture");
                var live = (GameObject)PrefabUtility.InstantiatePrefab(variant, scene); WorkshopObjects.NewIds(live);
                var child = new GameObject("Variant addition"); child.transform.SetParent(live.transform, false); child.AddComponent<SphereCollider>();
                WorkshopDocument.TrackSource(path); WorkshopSave.SavePrefabSnapshot(live, path);
                Require(WorkshopPaths.FileHash(original.path) == hash, "Variant save rewrote base");
                Require(live.transform.childCount == 1 && AssetDatabase.LoadAssetAtPath<GameObject>(path).transform.Find("Variant addition") != null, "Variant addition missing/duplicated");
            });
            Test("Added world-anchored joint and removed collider are saved, not silently dropped", () => {
                Fresh("ComponentChanges"); var setup = Template(Cube("Components", Vector3.zero), "Components");
                Object.DestroyImmediate(setup.live.GetComponent<BoxCollider>());
                setup.live.AddComponent<SphereCollider>().radius = .8f;
                var joint = setup.live.AddComponent<FixedJoint>(); joint.connectedBody = null; joint.breakForce = 246;
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                var saved = AssetDatabase.LoadAssetAtPath<GameObject>(setup.path);
                Require(saved.GetComponent<BoxCollider>() == null && saved.GetComponent<SphereCollider>() != null, "Collider structure not applied");
                Require(saved.GetComponent<FixedJoint>() != null && saved.GetComponent<FixedJoint>().connectedBody == null, "Null/world joint was rejected or dropped");
                Near(saved.GetComponent<FixedJoint>().breakForce, 246);
            });
            Test("Scene parent is not mistaken for a forbidden prefab dependency", () => {
                Fresh("SceneParent"); var setup = Template(Cube("Parented", Vector3.zero), "Parented");
                var parent = new GameObject("Scene-only content root"); parent.transform.position = Vector3.right * 10;
                setup.live.transform.SetParent(parent.transform, false); setup.live.transform.localPosition = new Vector3(2, 3, 4);
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                Require(setup.live.transform.parent == parent.transform, "Parent detached during save");
                Near(setup.live.transform.localPosition.x, 2); Near(setup.live.transform.position.x, 12);
                Near(AssetDatabase.LoadAssetAtPath<GameObject>(setup.path).transform.localPosition.x, 0);
            });
            Test("Repeated save reuses persisted private material without producing duplicate resource files", () => {
                Fresh("MaterialRepeat"); var setup = Template(Cube("Material", Vector3.zero), "MaterialRepeat");
                setup.live.GetComponent<Collider>().sharedMaterial = new PhysicsMaterial("Private") { dynamicFriction = .27f };
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                var material = setup.live.GetComponent<Collider>().sharedMaterial;
                Require(EditorUtility.IsPersistent(material), "Source reverted to transient material after apply");
                string path = AssetDatabase.GetAssetPath(material); int before = Directory.GetFiles(WorkshopPaths.AssetRoot + "/OwnedData", "*.asset").Length;
                WorkshopSave.SavePrefabSnapshot(setup.live, setup.path);
                Require(Directory.GetFiles(WorkshopPaths.AssetRoot + "/OwnedData", "*.asset").Length == before, "Repeated save created duplicate resource files");
                Require(AssetDatabase.GetAssetPath(setup.live.GetComponent<Collider>().sharedMaterial) == path, "Material identity changed on repeat");
            });
        }
    }
}
