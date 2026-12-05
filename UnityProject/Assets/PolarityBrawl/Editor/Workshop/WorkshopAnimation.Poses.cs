using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopBonePose
    { public string path; public Vector3 position, scale; public Quaternion rotation; }
    [Serializable] public sealed class WorkshopSavedPose
    { public string name; public List<WorkshopBonePose> bones = new(); }
    [Serializable] sealed class WorkshopPoseLibrary
    { public List<WorkshopSavedPose> poses = new(); }
    public static partial class WorkshopAnimation
    {
        static string poseName = "Новая поза";
        static int poseIndex;
        static string PoseLibraryPath => Path.Combine(WorkshopPaths.DraftRoot, "pose-library.json");
        public static WorkshopSavedPose CapturePose(GameObject root, IEnumerable<Transform> targets, string name)
        {
            if (root == null || string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Позе нужны имя и корень скелета.");
            var pose = new WorkshopSavedPose { name = name.Trim() };
            foreach (var bone in targets.Distinct())
            {
                if (bone == null || bone == root.transform || !bone.IsChildOf(root.transform)) continue;
                pose.bones.Add(new WorkshopBonePose { path = AnimationUtility.CalculateTransformPath(bone, root.transform),
                    position = bone.localPosition, rotation = bone.localRotation, scale = bone.localScale });
            }
            if (pose.bones.Count == 0 || pose.bones.Select(b => b.path).Distinct().Count() != pose.bones.Count)
                throw new InvalidOperationException("Нет однозначных дочерних костей для сохранения позы.");
            return pose;
        }
        public static void ApplyPose(WorkshopSavedPose pose, GameObject root)
        {
            if (pose?.bones == null || root == null) throw new ArgumentException("Нет позы или скелета.");
            foreach (var savedBone in pose.bones)
            {
                if (string.IsNullOrEmpty(savedBone.path) || root.transform.Find(savedBone.path) == null)
                    throw new InvalidOperationException("Поза несовместима со скелетом: " + savedBone.path);
                WorkshopCommand.RequireFinite(savedBone.position, "bone position");
                PolarityBrawl.Authoring.WorkshopScaleMath.RequirePositive(savedBone.scale, "bone scale");
                var q = savedBone.rotation;
                if (!float.IsFinite(q.x) || !float.IsFinite(q.y) || !float.IsFinite(q.z) || !float.IsFinite(q.w) || Quaternion.Dot(q, q) < .00001f)
                    throw new InvalidOperationException("Невалидный поворот кости.");
            }
            foreach (var savedBone in pose.bones)
            {
                var bone = root.transform.Find(savedBone.path);
                bone.SetLocalPositionAndRotation(savedBone.position, savedBone.rotation.normalized); bone.localScale = savedBone.scale;
            }
        }
        static WorkshopPoseLibrary ReadPoseLibrary()
        {
            if (!File.Exists(PoseLibraryPath)) return new();
            var library = JsonUtility.FromJson<WorkshopPoseLibrary>(File.ReadAllText(PoseLibraryPath));
            if (library?.poses == null) throw new InvalidDataException("Повреждена библиотека поз. Файл не перезаписан.");
            return library;
        }
        public static void SavePose(WorkshopSavedPose pose, bool replace = false)
        {
            var library = ReadPoseLibrary(); int old = library.poses.FindIndex(p => p.name == pose.name);
            if (old >= 0 && !replace) throw new InvalidOperationException("Поза с таким именем уже существует.");
            if (old >= 0) library.poses[old] = pose; else library.poses.Add(pose);
            WorkshopPaths.AtomicText(PoseLibraryPath, JsonUtility.ToJson(library, true));
        }
        static void DrawPoseLibrary(Action<Action> execute)
        {
            EditorGUILayout.Space(); EditorGUILayout.LabelField("БИБЛИОТЕКА ПОЗ", EditorStyles.boldLabel);
            poseName = EditorGUILayout.TextField("Имя позы", poseName);
            if (WorkshopUIProbe.Button("Сохранить текущую позу в библиотеку")) execute(() => {
                RequireWorking(); var pose = CapturePose(animationRoot, bones, poseName);
                bool exists = ReadPoseLibrary().poses.Any(p => p.name == pose.name);
                if (exists && !WorkshopPaths.Confirm("Заменить позу?", pose.name)) return;
                SavePose(pose, exists); WorkshopJournal.Note("Сохранена поза: " + pose.name);
            });
            var library = ReadPoseLibrary();
            if (library.poses.Count == 0) { EditorGUILayout.LabelField("Сохранённых поз пока нет."); return; }
            poseIndex = EditorGUILayout.Popup("Сохранённая поза", Mathf.Clamp(poseIndex, 0, library.poses.Count - 1), library.poses.Select(p => p.name).ToArray());
            using (new EditorGUILayout.HorizontalScope())
            {
                if (WorkshopUIProbe.Button("Примерить позу")) execute(() => {
                    RequireWorking(); CaptureOriginals(); ApplyPose(library.poses[poseIndex], animationRoot); SceneView.RepaintAll();
                });
                if (WorkshopUIProbe.Button("Поза → ключи")) execute(() => {
                    RequireWorking(); CaptureOriginals(); ApplyPose(library.poses[poseIndex], animationRoot);
                    Undo.RecordObject(working, "Ключи из библиотеки поз"); foreach (var bone in bones) SetBoneKey(working, animationRoot, bone, time);
                    WorkshopJournal.Note("Поза библиотеки записана в клип"); CacheWorking();
                });
            }
        }
        public static T WithAuthoredPose<T>(Func<T> action)
        {
            if (!preview) return action();
            var current = originals.Where(p => p.bone != null).Select(p => new Pose {
                bone = p.bone, position = p.bone.localPosition, rotation = p.bone.localRotation, scale = p.bone.localScale }).ToArray();
            try
            {
                foreach (var p in originals) if (p.bone != null)
                { p.bone.SetLocalPositionAndRotation(p.position, p.rotation); p.bone.localScale = p.scale; }
                foreach (var pair in previewAnimators) if (pair.Key != null) pair.Key.enabled = pair.Value;
                return action();
            }
            finally
            {
                foreach (var pair in previewAnimators) if (pair.Key != null) pair.Key.enabled = false;
                foreach (var p in current) if (p.bone != null)
                { p.bone.SetLocalPositionAndRotation(p.position, p.rotation); p.bone.localScale = p.scale; }
            }
        }
    }
}
