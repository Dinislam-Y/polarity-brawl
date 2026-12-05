using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

public static class PolarityBrawlIosLocalization
{
    [PostProcessBuild(1000)]
    public static void OnPostprocessBuild(BuildTarget target, string outputPath)
    {
        if (target != BuildTarget.iOS) return;

        var path = Path.Combine(outputPath, "Info.plist");
        var plist = new PlistDocument();
        plist.ReadFromFile(path);
        plist.root.SetString("CFBundleDevelopmentRegion", "en");

        // The game localizes its own UI; iOS must know both existing translations.
        // Keep this list aligned with the existing runtime translations.
        var languages = plist.root.CreateArray("CFBundleLocalizations");
        languages.AddString("en");
        languages.AddString("ru");
        plist.WriteToFile(path);
    }
}
