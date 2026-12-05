using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopAnimation
    {
        static float keyDestination;
        static int interpolation = 1;
        static bool replaceKeys;
        // Copy or move the selected animation keyframes in the editable clip.
        public static void TransferKeys(AnimationClip clip, float from, float to, bool move, bool replace = false)
        {
            if (clip == null || EditorUtility.IsPersistent(clip))
                throw new InvalidOperationException("Изменять можно только рабочий клип.");
            if (!float.IsFinite(from) || !float.IsFinite(to) || from < 0 || to < 0 || Mathf.Abs(from - to) < .00001f)
                throw new ArgumentException("Нужно другое конечное неотрицательное время ключа.");
            var updates = new List<(EditorCurveBinding binding, AnimationCurve curve)>();
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                int index = Array.FindIndex(curve.keys, k => Mathf.Abs(k.time - from) < .0001f);
                if (index < 0) continue;
                int existing = Array.FindIndex(curve.keys, k => Mathf.Abs(k.time - to) < .0001f);
                if (existing >= 0 && !replace)
                    throw new InvalidOperationException("В новом моменте уже есть ключ. Включите явную замену.");
                var key = curve[index]; key.time = to;
                var left = AnimationUtility.GetKeyLeftTangentMode(curve, index);
                var right = AnimationUtility.GetKeyRightTangentMode(curve, index);
                if (existing >= 0) { curve.RemoveKey(existing); if (existing < index) index--; }
                if (move) curve.RemoveKey(index);
                int added = curve.AddKey(key);
                AnimationUtility.SetKeyLeftTangentMode(curve, added, left);
                AnimationUtility.SetKeyRightTangentMode(curve, added, right);
                updates.Add((binding, curve));
            }
            if (updates.Count == 0) throw new InvalidOperationException("В выбранном моменте нет ключей.");
            Undo.RecordObject(clip, move ? "Переместить ключи" : "Копировать ключи");
            foreach (var update in updates) AnimationUtility.SetEditorCurve(clip, update.binding, update.curve);
            clip.EnsureQuaternionContinuity();
        }
        public static void SetInterpolation(AnimationClip clip, AnimationUtility.TangentMode mode)
        {
            if (clip == null || EditorUtility.IsPersistent(clip)) throw new InvalidOperationException("Нужен рабочий клип.");
            Undo.RecordObject(clip, "Интерполяция анимации");
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                for (int i = 0; i < curve.length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, mode);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, mode);
                }
                AnimationUtility.SetEditorCurve(clip, binding, curve);
            }
        }
        static void DrawKeyTools(Action<Action> execute)
        {
            EditorGUILayout.Space(); EditorGUILayout.LabelField("ОПЕРАЦИИ НАД КЛЮЧАМИ", EditorStyles.boldLabel);
            if (working == null) return;
            var times = AnimationUtility.GetCurveBindings(working).SelectMany(b => AnimationUtility.GetEditorCurve(working, b).keys)
                .Select(k => k.time).Distinct().OrderBy(t => t).ToArray();
            EditorGUILayout.LabelField("Ключевых моментов", string.Join(" · ", times.Take(24).Select(t => t.ToString("F3"))));
            keyDestination = EditorGUILayout.FloatField("Новое время, с", keyDestination);
            replaceKeys = EditorGUILayout.Toggle("Разрешить замену ключей", replaceKeys);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (WorkshopUIProbe.Button("Копировать момент")) execute(() => Transfer(false));
                if (WorkshopUIProbe.Button("Переместить момент")) execute(() => Transfer(true));
            }
            interpolation = EditorGUILayout.Popup("Между ключами", interpolation, new[] { "Ступенька", "Линейно", "Плавно" });
            if (WorkshopUIProbe.Button("Применить интерполяцию")) execute(() => {
                RequireWorking(); SetInterpolation(working, interpolation == 0 ? AnimationUtility.TangentMode.Constant :
                    interpolation == 1 ? AnimationUtility.TangentMode.Linear : AnimationUtility.TangentMode.ClampedAuto);
                WorkshopJournal.Note("Изменена интерполяция рабочего клипа"); CacheWorking();
            });
            void Transfer(bool move)
            {
                RequireWorking(); TransferKeys(working, time, keyDestination, move, replaceKeys);
                time = keyDestination; duration = Mathf.Max(duration, time + .001f);
                WorkshopJournal.Note(move ? "Перемещены ключи позы" : "Скопированы ключи позы"); CacheWorking(); Sample();
            }
        }
    }
}
