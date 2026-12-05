using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    internal sealed class HumanAnimationLibraryImporter : AssetPostprocessor
    {
        internal const string LibraryPath =
            "Assets/PolarityBrawl/Art/Imported/QuaterniusAnimationLibrary/UAL1_Standard.fbx";

        private void OnPreprocessModel()
        {
            if (assetPath != LibraryPath) return;
            var importer = (ModelImporter)assetImporter;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.bakeAxisConversion = true;
            importer.importAnimation = true;
            importer.optimizeGameObjects = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
        }

        private void OnPreprocessAnimation()
        {
            if (assetPath != LibraryPath) return;
            var importer = (ModelImporter)assetImporter;
            var clips = importer.defaultClipAnimations;
            foreach (var clip in clips)
            {
                var separator = clip.name.LastIndexOf('|');
                if (separator >= 0) clip.name = clip.name.Substring(separator + 1);
                clip.loopTime = clip.name.EndsWith("_Loop", StringComparison.Ordinal);
                clip.loopPose = clip.loopTime;
                clip.keepOriginalOrientation = true;
                clip.heightFromFeet = true;
                clip.lockRootRotation = true;
                clip.lockRootPositionXZ = true;
                clip.lockRootHeightY = true;
            }
            importer.clipAnimations = clips;
        }

        public static void ImportLibrary()
        {
            AssetDatabase.ImportAsset(LibraryPath, ImportAssetOptions.ForceUpdate);
            var assets = AssetDatabase.LoadAllAssetsAtPath(LibraryPath);
            var avatar = assets.OfType<Avatar>().SingleOrDefault();
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
                throw new InvalidOperationException("UAL library did not import a valid Humanoid avatar.");
            foreach (var name in new[] { "Idle_Loop", "Walk_Loop", "Jog_Fwd_Loop", "Sprint_Loop" })
            {
                var clip = assets.OfType<AnimationClip>().SingleOrDefault(item => item.name == name);
                if (clip == null || !clip.isHumanMotion || clip.length <= 0f)
                    throw new InvalidOperationException("Missing or invalid Humanoid library clip: " + name);
                Debug.Log("UAL_CLIP " + name + " duration=" + clip.length + " loop=" + clip.isLooping);
            }
            Debug.Log("UAL_IMPORT_VALID clips=" + assets.OfType<AnimationClip>().Count());
            AssetDatabase.SaveAssets();
        }
    }
}
