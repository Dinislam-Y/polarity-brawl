using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopVerification
    {
        static void RunIntegrationSafetyChecks()
        {
            CheckIt("Compound rejection restores every changed Unity property", () => {
                var go = Cube(); int revision = WorkshopJournal.Revision;
                try
                {
                    Throws(() => WorkshopCommand.Run("Rejected scale", () => {
                        WorkshopObjects.SetScale(go, Vector3.one * 2); throw new InvalidOperationException("Injected rejection");
                    }));
                    Near(go.transform.localScale.x, 1); Near(go.GetComponent<Rigidbody>().mass, 10);
                    Require(WorkshopJournal.Revision == revision, "Rejected edit leaked into journal");
                }
                finally { Object.DestroyImmediate(go); }
            });
            RunCloneSafetyChecks(); RunClipSafetyChecks(); RunDraftSafetyChecks();
        }
        static void RunCloneSafetyChecks()
        {
            CheckIt("Multi-root clone remaps cross-object Rigidbody references", () => {
                var a = Cube("Connected A"); var b = Cube("Connected B");
                var joint = a.AddComponent<FixedJoint>(); joint.connectedBody = b.GetComponent<Rigidbody>();
                WorkshopClone.Result copy = null;
                try
                {
                    WorkshopCommand.Run("Clone connected group", () => copy = WorkshopClone.Copy(new[] { a, b }, scene, null));
                    Require(copy.roots[0].GetComponent<FixedJoint>().connectedBody == copy.roots[1].GetComponent<Rigidbody>(), "Joint still refers to source");
                    Require(joint.connectedBody == b.GetComponent<Rigidbody>(), "Source joint changed");
                    Require(copy.roots[0].GetComponent<RuntimeCollectibleBody>().Body == copy.roots[0].GetComponent<Rigidbody>(), "Body binding not remapped");
                }
                finally { if (copy != null) foreach (var g in copy.roots) Object.DestroyImmediate(g); Object.DestroyImmediate(a); Object.DestroyImmediate(b); }
            });
            CheckIt("Clone refuses an omitted external gameplay connection atomically", () => {
                var a = Cube("Incomplete A"); var b = Cube("Incomplete B");
                a.AddComponent<FixedJoint>().connectedBody = b.GetComponent<Rigidbody>();
                int count = scene.GetRootGameObjects().Length;
                try
                {
                    Throws(() => WorkshopCommand.Run("Reject partial group", () => WorkshopClone.Copy(new[] { a }, scene, null)));
                    Require(scene.GetRootGameObjects().Length == count, "Rejected clone left scene objects");
                }
                finally { Object.DestroyImmediate(a); Object.DestroyImmediate(b); }
            });
            CheckIt("Prefab clone retains connection and authored overrides", () => {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Prop_Crate_Tier01.prefab");
                var source = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene); WorkshopClone.Result copy = null;
                source.transform.localScale = Vector3.one * 1.7f; PrefabUtility.RecordPrefabInstancePropertyModifications(source.transform);
                try
                {
                    WorkshopCommand.Run("Clone prefab", () => copy = WorkshopClone.Copy(new[] { source }, scene, null));
                    Require(PrefabUtility.GetCorrespondingObjectFromSource(copy.roots[0]) == asset, "Prefab connection lost");
                    Near(copy.roots[0].transform.localScale.x, 1.7);
                    Require(copy.roots[0].GetComponent<RuntimeCollectibleBody>().Body.gameObject == copy.roots[0], "Wrong Rigidbody owner");
                }
                finally { if (copy != null) foreach (var g in copy.roots) Object.DestroyImmediate(g); Object.DestroyImmediate(source); }
            });
            CheckIt("Authoring copy preserves referenced collider identity", () => {
                var a = Cube(); var b = Cube(); var collider = b.GetComponent<BoxCollider>();
                try
                {
                    a.GetComponent<BoxCollider>().size = new Vector3(2, 3, 4); WorkshopCopyAuthored.Copy(a, b, false);
                    Require(b.GetComponent<BoxCollider>() == collider, "Collider was destroyed and recreated");
                    Require(collider.size == new Vector3(2, 3, 4), "Collider properties were not copied");
                }
                finally { Object.DestroyImmediate(a); Object.DestroyImmediate(b); }
            });
        }
        static void RunClipSafetyChecks()
        {
            CheckIt("Three animation poses support copy, move, interpolation and Undo", () => {
                var root = new GameObject("Key rig"); var bone = new GameObject("Bone"); bone.transform.SetParent(root.transform);
                var clip = new AnimationClip();
                try
                {
                    for (int i = 0; i < 3; i++) { bone.transform.localPosition = Vector3.up * i; WorkshopAnimation.SetBoneKey(clip, root, bone.transform, i); }
                    Undo.IncrementCurrentGroup(); WorkshopAnimation.TransferKeys(clip, 1, 3, false);
                    var binding = EditorCurveBinding.FloatCurve("Bone", typeof(Transform), "m_LocalPosition.y");
                    Require(AnimationUtility.GetEditorCurve(clip, binding).length == 4, "Copied moment missing");
                    Undo.FlushUndoRecordObjects(); Undo.PerformUndo();
                    Require(AnimationUtility.GetEditorCurve(clip, binding).length == 3, "Undo did not restore key count");
                    WorkshopAnimation.TransferKeys(clip, 1, 1.5f, true);
                    var curve = AnimationUtility.GetEditorCurve(clip, binding);
                    Require(curve.keys.Any(k => Mathf.Abs(k.time - 1.5f) < .0001f) && !curve.keys.Any(k => k.time == 1), "Move left original key");
                    WorkshopAnimation.SetInterpolation(clip, AnimationUtility.TangentMode.Constant);
                    clip.SampleAnimation(root, 1); Near(bone.transform.localPosition.y, 0);
                    WorkshopAnimation.SetInterpolation(clip, AnimationUtility.TangentMode.Linear);
                    clip.SampleAnimation(root, .75f); Near(bone.transform.localPosition.y, .5f, .001);
                }
                finally { Object.DestroyImmediate(root); Object.DestroyImmediate(clip); }
            });
            CheckIt("Animation key collision rejects all curves before mutation", () => {
                var root = new GameObject("Collision rig"); var bone = new GameObject("Bone"); bone.transform.SetParent(root.transform);
                var clip = new AnimationClip();
                try
                {
                    WorkshopAnimation.SetBoneKey(clip, root, bone.transform, 0);
                    bone.transform.localPosition = Vector3.up; WorkshopAnimation.SetBoneKey(clip, root, bone.transform, 1);
                    string before = JsonUtility.ToJson(WorkshopAnimation.CaptureClip(clip));
                    Throws(() => WorkshopAnimation.TransferKeys(clip, 0, 1, true));
                    Require(before == JsonUtility.ToJson(WorkshopAnimation.CaptureClip(clip)), "Rejected operation mutated curves");
                }
                finally { Object.DestroyImmediate(root); Object.DestroyImmediate(clip); }
            });
            CheckIt("Clip draft roundtrip preserves stepped keys and sampled poses", () => {
                var root = new GameObject("Draft rig"); var bone = new GameObject("Bone"); bone.transform.SetParent(root.transform);
                var clip = new AnimationClip(); AnimationClip restored = null;
                try
                {
                    WorkshopAnimation.SetBoneKey(clip, root, bone.transform, 0);
                    bone.transform.localPosition = Vector3.up * 2; WorkshopAnimation.SetBoneKey(clip, root, bone.transform, 1);
                    WorkshopAnimation.SetInterpolation(clip, AnimationUtility.TangentMode.Constant);
                    string json = JsonUtility.ToJson(WorkshopAnimation.CaptureClip(clip));
                    restored = WorkshopAnimation.RestoreClip(JsonUtility.FromJson<WorkshopClipData>(json));
                    restored.SampleAnimation(root, .5f); Near(bone.transform.localPosition.y, 0);
                    restored.SampleAnimation(root, 1); Near(bone.transform.localPosition.y, 2);
                    Require(json == JsonUtility.ToJson(WorkshopAnimation.CaptureClip(restored)), "Clip payload changed");
                }
                finally { Object.DestroyImmediate(root); Object.DestroyImmediate(clip); if (restored != null) Object.DestroyImmediate(restored); }
            });
            CheckIt("Saved pose validates the whole skeleton before applying", () => {
                var root = new GameObject("Pose rig"); var bone = new GameObject("Bone"); bone.transform.SetParent(root.transform);
                try
                {
                    bone.transform.localPosition = Vector3.up * 3;
                    var pose = WorkshopAnimation.CapturePose(root, new[] { bone.transform }, "QA");
                    bone.transform.localPosition = Vector3.zero;
                    WorkshopAnimation.ApplyPose(JsonUtility.FromJson<WorkshopSavedPose>(JsonUtility.ToJson(pose)), root);
                    Near(bone.transform.localPosition.y, 3);
                    pose.bones.Add(new WorkshopBonePose { path = "Missing", scale = Vector3.one, rotation = Quaternion.identity });
                    bone.transform.localPosition = Vector3.zero; Throws(() => WorkshopAnimation.ApplyPose(pose, root));
                    Near(bone.transform.localPosition.y, 0);
                }
                finally { Object.DestroyImmediate(root); }
            });
        }
        static void RunDraftSafetyChecks()
        {
            CheckIt("Atomic binary write preserves every byte including zero and invalid UTF8", () => {
                string path = Path.Combine(WorkshopPaths.DraftRoot, "verification-bytes.bin");
                var bytes = Enumerable.Range(0, 1024).Select(i => (byte)(i % 256)).ToArray();
                try
                { WorkshopPaths.AtomicBytes(path, bytes); Require(File.ReadAllBytes(path).SequenceEqual(bytes), "Binary bytes corrupted"); }
                finally { if (File.Exists(path)) File.Delete(path); }
            });
            CheckIt("Native binary scene draft restores object, inline definition and capture geometry", () => {
                Undo.FlushUndoRecordObjects(); Undo.ClearAll();
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                string original = testFolder + "/BinarySource.unity"; string recovered = testFolder + "/BinaryRecovered.unity";
                Require(EditorSceneManager.SaveScene(scene, original), "Cannot establish named authoring scene");
                var body = Cube("Binary recovery body").GetComponent<RuntimeCollectibleBody>();
                WorkshopGeometry.EnsureCaptureLibrary(new[] { body });
                Undo.FlushUndoRecordObjects();
                Require(EditorSceneManager.SaveScene(scene), "Cannot save binary source");
                WorkshopDocument.Attach(scene); WorkshopDocument.AcceptSavedSource(original);
                string sourceHash = WorkshopPaths.FileHash(original); string id = body.StableInstanceId;
                body.transform.position = new Vector3(7, 8, 9); WorkshopJournal.Clear(); WorkshopJournal.Note("Binary draft verification");
                WorkshopDocument.SaveDraft(); var draft = WorkshopDocument.ReadDraft();
                Require(draft.sceneEncoding == "base64", "Scene encoding not explicit");
                Require(WorkshopPaths.HashBytes(WorkshopDocument.SceneBytes(draft)) == draft.sceneHash, "Scene checksum mismatch");
                scene = WorkshopDocument.RestoreDraft(draft, recovered);
                var loaded = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).Single(b => b.StableInstanceId == id);
                Require(loaded.transform.position == new Vector3(7, 8, 9), "Unsaved placement not recovered");
                Require(loaded.Collectible.definition != null && loaded.MapCaptureGeometry != null, "Inline data lost");
                Require(loaded.MapCaptureGeometry.entries.Length > 0 && loaded.MapCaptureGeometry.entries[0].vertices.Length > 0, "Capture mesh lost");
                Require(WorkshopPaths.FileHash(original) == sourceHash, "Recovery overwrote original scene");
            });
            CheckIt("Draft integrity rejects modified payload instead of reporting recovery success", () => {
                string text = File.ReadAllText(WorkshopDocument.DraftPath); bool rejected = false;
                try { WorkshopDocument.ParseDraft(text.Replace("BinarySource", "CorruptSource")); }
                catch (InvalidDataException) { rejected = true; }
                Require(rejected, "Modified payload accepted");
            });
        }
    }
}
