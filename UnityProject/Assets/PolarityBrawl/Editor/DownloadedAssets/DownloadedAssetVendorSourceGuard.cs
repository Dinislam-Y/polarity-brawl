using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    /// <summary>
    /// Prevents Unity from reserializing the five frozen vendor inputs while allowing
    /// project-owned scene overrides, definitions, receipts, and adapters to be saved.
    /// </summary>
    public sealed class DownloadedAssetVendorSourceGuard : AssetModificationProcessor
    {
        internal static readonly string[] ImmutableRoots =
        {
            "Assets/Skyden_Games",
            "Assets/Palmov Island",
            "Assets/SimplePoly City - Low Poly Assets",
            "Assets/Awbmecreations",
            "Assets/Floreswa"
        };

        private static string[] OnWillSaveAssets(string[] paths)
        {
            if (paths == null || paths.Length == 0) return Array.Empty<string>();
            var blocked = paths.Where(IsImmutableVendorPath).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            if (blocked.Length > 0)
                Debug.LogWarning($"PB DAPA VENDOR SAVE GUARD: skipped {blocked.Length} immutable vendor source saves.");
            return paths.Where(path => !IsImmutableVendorPath(path)).ToArray();
        }

        internal static bool IsImmutableVendorPath(string path)
        {
            return !string.IsNullOrEmpty(path) && ImmutableRoots.Any(root =>
                path == root || path == root + ".meta" ||
                path.StartsWith(root + "/", StringComparison.Ordinal));
        }
    }
}
