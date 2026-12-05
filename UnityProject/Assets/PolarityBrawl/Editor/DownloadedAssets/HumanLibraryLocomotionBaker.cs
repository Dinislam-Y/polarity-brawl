using System;
using System.Linq;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.DownloadedAssets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    public static class HumanLibraryLocomotionBaker
    {
        internal static void Configure(LivingTrafficMotionRig rig, Transform sourceVisual)
        {
            var prefab = PrefabUtility.GetCorrespondingObjectFromSource(sourceVisual.gameObject);
            if (prefab == null)
            {
                // Expanded Downtown stores unpacked copies of the same authored people.
                // Their placement marker still binds the original imported source.
                var marker = rig.GetComponent<DownloadedAssetPlacementMarker>();
                prefab = marker != null ? marker.SourcePrefab : null;
                if (prefab == null || AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab)) != marker.SourceGuid ||
                    !sourceVisual.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(renderer => renderer.sharedMesh)
                        .SequenceEqual(prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(renderer => renderer.sharedMesh)))
                    throw new InvalidOperationException("Unpacked person does not match its bound source prefab: " + rig.name);
            }
            var avatar = HumanAnimationAvatarBaker.GetOrCreateAvatar(prefab);
            var allClips = AssetDatabase.LoadAllAssetsAtPath(HumanAnimationLibraryImporter.LibraryPath)
                .OfType<AnimationClip>().ToArray();
            var names = new[] { "Idle_Loop", "Walk_Loop", "Jog_Fwd_Loop", "Sprint_Loop" };
            var clips = names.Select(name => allClips.Single(clip => clip.name == name)).ToArray();
            var strides = MeasureStrides(prefab, avatar, clips);
            var animator = sourceVisual.GetComponent<Animator>();
            if (animator == null) animator = sourceVisual.gameObject.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.enabled = false;
            rig.ConfigureLibraryLocomotion(new LivingTrafficHumanClipPlayer(animator, clips, strides));
            EditorUtility.SetDirty(animator);
            EditorUtility.SetDirty(rig);
            PrefabUtility.RecordPrefabInstancePropertyModifications(sourceVisual.gameObject);
            Debug.Log("UAL_BIND " + rig.name + " avatar=" + avatar.name + " strides=" + string.Join(",", strides));
        }

        private static float[] MeasureStrides(GameObject prefab, Avatar avatar, AnimationClip[] clips)
        {
            var clone = Object.Instantiate(prefab);
            clone.name = "SourceVisual";
            clone.hideFlags = HideFlags.HideAndDontSave;
            clone.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            clone.transform.localScale = Vector3.one;
            var animator = clone.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var graph = PlayableGraph.Create("Bake library stride");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            try
            {
                var output = AnimationPlayableOutput.Create(graph, "Stride", animator);
                var result = new float[4];
                for (var index = 1; index < clips.Length; index++)
                {
                    var playable = AnimationClipPlayable.Create(graph, clips[index]);
                    playable.SetSpeed(0);
                    playable.SetApplyFootIK(false);
                    output.SetSourcePlayable(playable);
                    graph.Play();
                    var minimum = float.PositiveInfinity;
                    var maximum = float.NegativeInfinity;
                    for (var frame = 0; frame < 60; frame++)
                    {
                        playable.SetTime(clips[index].length * frame / 60.0);
                        graph.Evaluate(0f);
                        var foot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                        if (foot == null) throw new InvalidOperationException("Avatar has no left foot: " + prefab.name);
                        var forward = clone.transform.InverseTransformPoint(foot.position).z;
                        minimum = Mathf.Min(minimum, forward);
                        maximum = Mathf.Max(maximum, forward);
                    }
                    // Half of a full cycle is stance. Its complete forward/backward
                    // foot excursion therefore corresponds to half the travel cycle.
                    result[index] = (maximum - minimum) * 2f;
                    if (!float.IsFinite(result[index]) || result[index] < 0.1f)
                        throw new InvalidOperationException("Cannot measure retargeted stride: " + prefab.name + "/" + clips[index].name);
                    graph.DestroyPlayable(playable);
                }
                return result;
            }
            finally
            {
                graph.Destroy();
                Object.DestroyImmediate(clone);
            }
        }

        public static void UpgradeProductionScene()
        {
            var scene = EditorSceneManager.OpenScene("Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity", OpenSceneMode.Single);
            var people = Object.FindObjectsByType<LivingTrafficAgent>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(agent => agent.Role == LivingTrafficRole.Person).ToArray();
            if (people.Length != 18) throw new InvalidOperationException("Expected the accepted 18 Downtown people before locomotion upgrade.");
            foreach (var person in people)
            {
                var source = person.MotionRig.VisualsRoot.Find("SourceVisual");
                if (source == null) throw new InvalidOperationException("Missing SourceVisual: " + person.name);
                Configure(person.MotionRig, source);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("UAL_SCENE_UPGRADED people=" + people.Length);
        }
    }
}
