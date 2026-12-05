using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    // CPU-only capture data; original imported meshes retain their import settings.
    [PreferBinarySerialization]
    public sealed class CaptureGeometryLibrary : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public Mesh source;
            public Vector3[] vertices;
            public int[] triangles;
        }

        public Entry[] entries = Array.Empty<Entry>();
        private static CaptureGeometryLibrary loaded;
        private Dictionary<Mesh, Entry> lookup;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => loaded = null;

        public static bool TryGet(Mesh mesh, out Entry entry)
        {
            entry = null;
            if (loaded == null) loaded = Resources.Load<CaptureGeometryLibrary>("PolarityBrawl/CaptureGeometry");
            if (loaded == null) return false;
            return loaded.TryGetEntry(mesh, out entry);
        }

        public bool TryGetEntry(Mesh mesh, out Entry entry)
        {
            if (lookup == null)
            {
                lookup = new Dictionary<Mesh, Entry>(entries.Length);
                foreach (var item in entries)
                    if (item.source != null) lookup.Add(item.source, item);
            }
            return lookup.TryGetValue(mesh, out entry);
        }

#if UNITY_EDITOR
        public void WorkshopReplaceEntries(Entry[] values)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Capture data is authored before Play.");
            entries = values ?? throw new ArgumentNullException(nameof(values));
            lookup = null;
        }
#endif
        private void OnValidate() => lookup = null;
    }
}
