using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Owner.EditorTools
{
    // Built-in entries are protected by Unity's own Game view menu.
    // This assembly is Editor-only and never enters a Player build.
    [InitializeOnLoad]
    internal static class RequiredGameViewSizes
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly string[] Groups = { "Standalone", "iOS", "Android", "HMD" };
        private static readonly string[] Names =
        {
            "iPhone 17 Pro - Portrait", "iPhone 17 Pro - Landscape",
            "iPhone 17 Pro Max - Portrait", "iPhone 17 Pro Max - Landscape",
            "iPad A16 11-inch - Portrait", "iPad A16 11-inch - Landscape",
            "Full HD - Portrait", "Full HD - Landscape",
            "2K QHD - Portrait", "2K QHD - Landscape",
            "4K UHD - Portrait", "4K UHD - Landscape"
        };
        private static readonly int[] Widths =
            { 1206, 2622, 1320, 2868, 1640, 2360, 1080, 1920, 1440, 2560, 2160, 3840 };
        private static readonly int[] Heights =
            { 2622, 1206, 2868, 1320, 2360, 1640, 1920, 1080, 2560, 1440, 3840, 2160 };

        static RequiredGameViewSizes()
        {
            try { Register(); }
            catch (Exception exception)
            {
                Debug.LogError("Shared Game View Sizes could not initialize. " + exception);
            }
        }

        internal static void Register()
        {
            Assembly editor = typeof(Editor).Assembly;
            Type sizesType = editor.GetType("UnityEditor.GameViewSizes", true);
            Type groupType = editor.GetType("UnityEditor.GameViewSizeGroupType", true);
            Type sizeType = editor.GetType("UnityEditor.GameViewSize", true);
            Type kindType = editor.GetType("UnityEditor.GameViewSizeType", true);
            object fixedResolution = Enum.Parse(kindType, "FixedResolution");
            object sizes = sizesType.GetProperty("instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .GetValue(null);
            MethodInfo getGroup = sizesType.GetMethod("GetGroup", Members);
            ConstructorInfo createSize = sizeType.GetConstructor(Members, null,
                new[] { kindType, typeof(int), typeof(int), typeof(string) }, null);
            PropertyInfo text = sizeType.GetProperty("baseText", Members);
            PropertyInfo width = sizeType.GetProperty("width", Members);
            PropertyInfo height = sizeType.GetProperty("height", Members);
            PropertyInfo kind = sizeType.GetProperty("sizeType", Members);
            var offsets = new Dictionary<int, int[]>();

            foreach (string name in Groups)
            {
                object groupId = Enum.Parse(groupType, name);
                object group = getGroup.Invoke(sizes, new[] { groupId });
                Type type = group.GetType();
                MethodInfo count = type.GetMethod("GetBuiltinCount", Members);
                MethodInfo item = type.GetMethod("GetGameViewSize", Members);
                MethodInfo add = type.GetMethod("AddBuiltinSize", Members);
                int before = (int)count.Invoke(group, null);
                for (int preset = 0; preset < Names.Length; preset++)
                {
                    bool exists = false;
                    int current = (int)count.Invoke(group, null);
                    for (int index = 0; index < current; index++)
                    {
                        object size = item.Invoke(group, new object[] { index });
                        if ((string)text.GetValue(size) == Names[preset] &&
                            (int)width.GetValue(size) == Widths[preset] &&
                            (int)height.GetValue(size) == Heights[preset] &&
                            kind.GetValue(size).Equals(fixedResolution))
                        { exists = true; break; }
                    }
                    if (!exists)
                        add.Invoke(group, new[] { createSize.Invoke(new[]
                            { fixedResolution, (object)Widths[preset], Heights[preset], Names[preset] }) });
                }
                offsets.Add((int)groupId, new[] { before, (int)count.Invoke(group, null) - before });
            }

            // On the first installation, custom entries move behind the new built-ins.
            // Migrate existing window selections once, without creating/focusing a window.
            // EditorPrefs survives reload/restart, so later saved indices are not shifted twice.
            string migrationKey = "Owner.GameViewPresets.Selection.v1:" + Application.dataPath;
            if (!EditorPrefs.GetBool(migrationKey, false))
                EditorApplication.delayCall += () => MigrateSelections(editor, offsets, migrationKey);
        }

        private static void MigrateSelections(Assembly editor, Dictionary<int, int[]> offsets, string key)
        {
            if (EditorPrefs.GetBool(key, false)) return;
            Type gameView = editor.GetType("UnityEditor.GameView", true);
            UnityEngine.Object[] views = Resources.FindObjectsOfTypeAll(gameView);
            if (views.Length == 0) return;
            FieldInfo selected = gameView.GetField("m_SelectedSizes", Members);
            if (selected == null)
            {
                Debug.LogWarning("Shared Game View Sizes: could not preserve the previous custom-size selection.");
                return;
            }
            foreach (UnityEngine.Object view in views)
            {
                int[] indices = (int[])selected.GetValue(view);
                if (indices == null) continue;
                foreach (KeyValuePair<int, int[]> pair in offsets)
                {
                    int group = pair.Key;
                    if (group < indices.Length && indices[group] >= pair.Value[0])
                        indices[group] += pair.Value[1];
                }
            }
            EditorPrefs.SetBool(key, true);
        }
    }
}
