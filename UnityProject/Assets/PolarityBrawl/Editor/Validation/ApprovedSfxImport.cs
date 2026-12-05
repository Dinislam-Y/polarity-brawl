using System.IO;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor.Validation
{
    public static class ApprovedSfxImport
    {
        public static void Configure()
        {
            const string folder = "Assets/PolarityBrawl/Audio/ThirdParty/OpenGameArt";
            foreach (var path in Directory.GetFiles(folder))
            {
                if (!path.EndsWith(".wav") && !path.EndsWith(".mp3")) continue;
                var importer = (AudioImporter)AssetImporter.GetAtPath(path);
                var settings = importer.defaultSampleSettings;
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.PCM;
                settings.preloadAudioData = true;
                importer.defaultSampleSettings = settings;
                importer.forceToMono = true;
                importer.loadInBackground = false;
                importer.SaveAndReimport();
                Debug.Log("Approved SFX import configured: " + path);
            }
        }
    }
}
