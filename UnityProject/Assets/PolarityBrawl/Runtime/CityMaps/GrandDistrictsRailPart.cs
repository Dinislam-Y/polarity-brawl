using UnityEngine;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>One independently capturable slot of a saved consist.</summary>
    [DisallowMultipleComponent]
    public sealed class GrandDistrictsRailPart : MonoBehaviour
    {
        [SerializeField] private GrandDistrictsRailway railway;
        public GrandDistrictsRailway Railway => railway;
        public void Configure(GrandDistrictsRailway owner) => railway = owner;

        // Called only after the capture gate confirms fit and loss of COM support.
        // Extra gravity acts through the actual centre of mass; rim contacts
        // still determine the pivot and rotation, with no scripted tilt.
        internal void AccelerateUnsupportedFall(Rigidbody body) =>
            body.AddForce(Physics.gravity * .75f, ForceMode.Acceleration);
    }
}
