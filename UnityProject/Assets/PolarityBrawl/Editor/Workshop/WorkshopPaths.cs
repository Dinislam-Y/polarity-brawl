using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopPaths
    {
        public const string AssetRoot = "Assets/PolarityBrawl/WorkshopContent";
        public const string Menu = "Polarity Brawl/World Workshop";
        public static string DraftRoot => Path.GetFullPath("UserSettings/PolarityBrawlWorkshop");
        public static string EvidenceRoot => Path.GetFullPath("../artifacts/world-workshop");
        public static string Hash(string text)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""))).Replace("-", "").ToLowerInvariant();
        }
        public static string FileHash(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "missing";
            using var sha = SHA256.Create();
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
        public static void RequireAssetPath(string path, string extension=null)
        {
            if(string.IsNullOrWhiteSpace(path)||!path.Replace('\\','/').StartsWith("Assets/",StringComparison.Ordinal))
                throw new ArgumentException("Путь должен быть внутри Assets.");
            var root=Path.GetFullPath("Assets")+Path.DirectorySeparatorChar;
            if(!Path.GetFullPath(path).StartsWith(root,StringComparison.Ordinal)||
                extension!=null&&!path.EndsWith(extension,StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Недопустимый путь или тип ассета: "+path);
        }
        public static void EnsureFolder(string folder)
        {
            if(folder=="Assets")return;
            RequireAssetPath(folder);
            folder = folder.Replace('\\', '/');
            if (!folder.StartsWith("Assets/", StringComparison.Ordinal)) throw new ArgumentException("Asset folder must be inside Assets.");
            var parts = folder.Split('/'); var current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                if (!AssetDatabase.IsValidFolder(current + "/" + parts[i])) AssetDatabase.CreateFolder(current, parts[i]);
                current += "/" + parts[i];
            }
        }
        public static string NewAsset(string folder, string name, string extension)
        {
            EnsureFolder(folder);
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Replace('/', '_').Replace('\\', '_');
            return AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + extension);
        }
        public static bool Confirm(string title, string detail) => EditorUtility.DisplayDialog(title, detail, "Применить", "Отмена");
        public static void AtomicText(string path,string text) => AtomicBytes(path,Encoding.UTF8.GetBytes(text));
    }
}
