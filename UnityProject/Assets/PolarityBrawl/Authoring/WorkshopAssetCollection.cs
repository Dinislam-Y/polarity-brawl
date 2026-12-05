using UnityEngine;
namespace PolarityBrawl.Authoring
{
    // Owns generated mesh/material/physics/definition sub-assets used by a saved prefab or block.
    public sealed class WorkshopAssetCollection : ScriptableObject
    {
        public Object[] assets = System.Array.Empty<Object>();
    }
}
