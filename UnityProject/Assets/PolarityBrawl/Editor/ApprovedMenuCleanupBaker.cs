using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor
{
    public static class ApprovedMenuCleanupBaker
    {
        public static void Bake()
        {
            HomeSurfaceBaker.Bake();
            const string path = "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var menu = root.GetComponent<FriendlyPauseMenuController>();
                var pause = menu.PauseView.transform;
                var settings = menu.SettingsView.transform;
                var controls = new[] { menu.ResumeButton, menu.SettingsButton, menu.ExitToMenuButton,
                    menu.SettingsBackButton, menu.MuteButton };
                foreach (var button in controls)
                {
                    button.transform.SetParent(button == menu.SettingsBackButton || button == menu.MuteButton
                        ? settings : pause, false);
                    Strip(button.gameObject);
                }
                var slider = menu.MasterVolumeSlider;
                slider.transform.SetParent(settings, false);
                Strip(slider.gameObject);
                foreach (var view in new[] { pause, settings })
                    foreach (var child in view.Cast<Transform>().ToArray())
                        if (!controls.Any(b => b.transform == child) && child != slider.transform)
                            Object.DestroyImmediate(child.gameObject);
                if (menu.MainMenuView != null) Object.DestroyImmediate(menu.MainMenuView);
                var serialized = new SerializedObject(menu);
                var context = serialized.FindProperty("matchContextRoot").objectReferenceValue as GameObject;
                if (context != null) Object.DestroyImmediate(context);
                var localizer = new SerializedObject(root.GetComponent<UiLocalizationController>());
                var bindings = localizer.FindProperty("staticBindings");
                for (var i = bindings.arraySize - 1; i >= 0; i--)
                    if (bindings.GetArrayElementAtIndex(i).FindPropertyRelative("target").objectReferenceValue == null)
                        bindings.DeleteArrayElementAtIndex(i);
                localizer.ApplyModifiedPropertiesWithoutUndo();
                root.GetComponent<UiAccessibilityController>().Configure(
                    root.GetComponentsInChildren<FriendlyPauseSelectableFeedback>(true));
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            AssetDatabase.SaveAssets();
        }

        private static void Strip(GameObject control)
        {
            foreach (var child in control.transform.Cast<Transform>().ToArray())
                Object.DestroyImmediate(child.gameObject);
            foreach (var graphic in control.GetComponents<UnityEngine.UI.Graphic>())
                Object.DestroyImmediate(graphic);
            foreach (var feedback in control.GetComponents<FriendlyPauseSelectableFeedback>())
                Object.DestroyImmediate(feedback);
            control.SetActive(true);
        }
    }
}
