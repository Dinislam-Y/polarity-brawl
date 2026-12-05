using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopKeyData
    {
        public float time, value, inTangent, outTangent, inWeight, outWeight;
        public bool stepIn, stepOut;
        public int weightedMode, leftMode, rightMode;
    }
    [Serializable] public sealed class WorkshopCurveData
    {
        public string path, property;
        public int before, after;
        public WorkshopKeyData[] keys;
    }
    [Serializable] public sealed class WorkshopClipData
    {
        public string name;
        public float frameRate = 30;
        public bool loop;
        public List<WorkshopCurveData> curves = new();
    }
    [Serializable] sealed class WorkshopAnimationEntry
    {
        public string identity, sourcePath, savedPath;
        public float time, duration;
        public WorkshopClipData clip;
    }
    [Serializable] sealed class WorkshopAnimationBank { public List<WorkshopAnimationEntry> entries = new(); }
    public static partial class WorkshopAnimation
    {
        const string BankKey = "Workshop.Animation.Drafts.v2";
        static WorkshopAnimationBank bank = new();
        static void InitializePersistence()
        {
            string json = SessionState.GetString(BankKey, "");
            if (!string.IsNullOrEmpty(json)) bank = JsonUtility.FromJson<WorkshopAnimationBank>(json) ?? new();
            AssemblyReloadEvents.beforeAssemblyReload += () => SessionState.SetString(BankKey, ExportDraft());
        }
        static string Identity(GameObject root)
        {
            if (root == null) return null;
            var body = root.GetComponent<RuntimeCollectibleBody>();
            if (body != null) return body.StableInstanceId;
            var profile = root.GetComponent<WorkshopObjectAuthoring>();
            return profile != null ? profile.authoringId : GlobalObjectId.GetGlobalObjectIdSlow(root).ToString();
        }
        public static WorkshopClipData CaptureClip(AnimationClip clip)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            var result = new WorkshopClipData { name = clip.name, frameRate = clip.frameRate,
                loop = AnimationUtility.GetAnimationClipSettings(clip).loopTime };
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                if (binding.type != typeof(Transform)) throw new InvalidOperationException("Сначала преобразуйте клип в позы костей.");
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                var data = new WorkshopCurveData { path = binding.path, property = binding.propertyName,
                    before = (int)curve.preWrapMode, after = (int)curve.postWrapMode, keys = new WorkshopKeyData[curve.length] };
                for (int i = 0; i < curve.length; i++)
                {
                    var key = curve[i]; data.keys[i] = new WorkshopKeyData { time = key.time, value = key.value,
                        stepIn = float.IsInfinity(key.inTangent), stepOut = float.IsInfinity(key.outTangent),
                        inTangent = float.IsFinite(key.inTangent) ? key.inTangent : 0,
                        outTangent = float.IsFinite(key.outTangent) ? key.outTangent : 0,
                        inWeight = key.inWeight, outWeight = key.outWeight, weightedMode = (int)key.weightedMode,
                        leftMode = (int)AnimationUtility.GetKeyLeftTangentMode(curve, i),
                        rightMode = (int)AnimationUtility.GetKeyRightTangentMode(curve, i) };
                }
                result.curves.Add(data);
            }
            return result;
        }
        public static AnimationClip RestoreClip(WorkshopClipData data)
        {
            if (data == null || !float.IsFinite(data.frameRate) || data.frameRate <= 0 || data.curves == null)
                throw new InvalidOperationException("Некорректный снимок клипа.");
            var clip = new AnimationClip { name = data.name, frameRate = data.frameRate };
            try
            {
                foreach (var item in data.curves)
                {
                    if (item == null || string.IsNullOrEmpty(item.path) || string.IsNullOrEmpty(item.property) || item.keys == null)
                        throw new InvalidOperationException("Повреждена кривая анимации.");
                    var keys = new List<Keyframe>();
                    foreach (var k in item.keys)
                    {
                        if (k == null || !float.IsFinite(k.time) || k.time < 0 || !float.IsFinite(k.value))
                            throw new InvalidOperationException("Некорректное время или значение ключа.");
                        keys.Add(new Keyframe(k.time, k.value, k.stepIn ? float.PositiveInfinity : k.inTangent,
                            k.stepOut ? float.PositiveInfinity : k.outTangent, k.inWeight, k.outWeight) { weightedMode = (WeightedMode)k.weightedMode });
                    }
                    var curve = new AnimationCurve(keys.ToArray()) { preWrapMode = (WrapMode)item.before, postWrapMode = (WrapMode)item.after };
                    for (int i = 0; i < curve.length; i++)
                    {
                        AnimationUtility.SetKeyLeftTangentMode(curve, i, (AnimationUtility.TangentMode)item.keys[i].leftMode);
                        AnimationUtility.SetKeyRightTangentMode(curve, i, (AnimationUtility.TangentMode)item.keys[i].rightMode);
                    }
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(item.path, typeof(Transform), item.property), curve);
                }
                var settings = AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime = data.loop;
                AnimationUtility.SetAnimationClipSettings(clip, settings); return clip;
            }
            catch { UnityEngine.Object.DestroyImmediate(clip); throw; }
        }
        static void CacheWorking()
        {
            string id = Identity(selected); if (string.IsNullOrEmpty(id) || working == null) return;
            var entry = bank.entries.FirstOrDefault(e => e.identity == id);
            if (entry == null) { entry = new WorkshopAnimationEntry { identity = id }; bank.entries.Add(entry); }
            entry.clip = CaptureClip(working); entry.time = time; entry.duration = duration;
            entry.sourcePath = source != null ? AssetDatabase.GetAssetPath(source) : "";
            entry.savedPath = saved != null ? AssetDatabase.GetAssetPath(saved) : "";
        }
        static void RestoreWorking()
        {
            var entry = bank.entries.FirstOrDefault(e => e.identity == Identity(selected)); if (entry == null) return;
            working = RestoreClip(entry.clip); time = entry.time; duration = entry.duration;
            source = AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.sourcePath); saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.savedPath);
        }
        public static string ExportDraft()
        {
            CacheWorking(); return JsonUtility.ToJson(bank);
        }
        public static void ImportDraft(string json)
        {
            if (string.IsNullOrEmpty(json)) return;
            var replacement = JsonUtility.FromJson<WorkshopAnimationBank>(json);
            if (replacement?.entries == null) throw new InvalidOperationException("Повреждён черновик анимации.");
            foreach (var entry in replacement.entries)
            {
                var check = RestoreClip(entry.clip); UnityEngine.Object.DestroyImmediate(check);
            }
            StopPreview(); if (working != null && !EditorUtility.IsPersistent(working)) UnityEngine.Object.DestroyImmediate(working);
            working = null; selected = null; bank = replacement; SessionState.SetString(BankKey, json);
        }
        public static IEnumerable<string> SourcePaths()
        {
            CacheWorking(); return bank.entries.SelectMany(e => new[] { e.sourcePath, e.savedPath })
                .Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.Ordinal).ToArray();
        }
        public static void ClearDraft()
        {
            StopPreview(); if (working != null && !EditorUtility.IsPersistent(working)) UnityEngine.Object.DestroyImmediate(working);
            working = null; selected = null; bank = new(); SessionState.EraseString(BankKey);
        }
    }
}
