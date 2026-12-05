using UnityEngine;

namespace PolarityBrawl.Authoring
{
    /// <summary>Serialized per-instance authoring overrides. No editor, filesystem or runtime regeneration.</summary>
    [DisallowMultipleComponent]
    public sealed class WorkshopObjectAuthoring : MonoBehaviour
    {
        public bool hasBalanceOverride;
        public Vector3 referenceWorldScale = Vector3.one;
        public float referenceMass = 1;
        public int referenceValueHalfUnits = 1;
        public Vector3 referenceDimensions = Vector3.one;
        public float mass = 1;
        public int valueHalfUnits = 1;
        public double rawValueHalfUnits = 1;
        public Vector3 dimensions = Vector3.one;
        public float placementRadius;
        public float captureDiameter;
        public bool manualColliders;
        public int revision;
        public string authoringId;
        public string category = "Без категории";
    }
    public static class WorkshopAuthoringValues
    {
        static WorkshopObjectAuthoring Override(CollectibleAuthoring a) =>
            a != null && a.TryGetComponent<WorkshopObjectAuthoring>(out var p) && p.hasBalanceOverride ? p : null;
        public static float Mass(CollectibleAuthoring a) => Override(a) is var p && p != null ? p.mass : a.definition.mass;
        public static int Value(CollectibleAuthoring a) => Override(a) is var p && p != null ? p.valueHalfUnits : a.definition.value;
        public static Vector3 Dimensions(CollectibleAuthoring a) => Override(a) is var p && p != null ? p.dimensions : a.definition.normalizedDimensions;
        public static float Clearance(CollectibleAuthoring a) => Override(a) is var p && p != null ? p.placementRadius : a.definition.placementClearanceRadius;
        public static float CaptureDiameter(CollectibleAuthoring a) => Override(a) is var p && p != null ? p.captureDiameter : a.definition.requiredCaptureDiameter;
    }
}
