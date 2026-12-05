using System;
using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>Optional framing for city scenes; leaves the original RC profile intact.</summary>
    [DisallowMultipleComponent]
    public sealed class CityMapCameraProfile : MonoBehaviour
    {
        [SerializeField] private PolarityArenaSession session;
        private float sizeVelocity;
        private float tallestTargetHeight;
        public const float LandscapeBaseSize = 6.8f;
        public const float PortraitBaseSize = 9.2f;

        public void Configure(PolarityArenaSession value) => session = value;
        public void ValidateOrThrow()
        {
            if (session == null || GetComponent<ArenaFollowCamera>() == null || GetComponent<Camera>() == null)
                throw new InvalidOperationException("City framing requires a saved session and follow camera.");
        }

        public float ResolveSize(bool landscape, float current, bool snap)
        {
            var diameter = session != null ? session.VisualDiameter : GrowthCurve.BaseDiameter;
            var extra = Mathf.Max(0f, diameter - GrowthCurve.BaseDiameter) * 1.35f;
            var extended = session != null && session.GrowthProfile == GrowthProfileId.GrandDistricts;
            var targetSize = Mathf.Min((landscape ? LandscapeBaseSize : PortraitBaseSize) + extra,
                extended ? 180f : landscape ? 40f : 44f);
            if (snap || !Application.isPlaying)
            {
                sizeVelocity = 0f;
                return targetSize;
            }
            return Mathf.SmoothDamp(current, targetSize, ref sizeVelocity, .35f, Mathf.Infinity, Time.unscaledDeltaTime);
        }

        public float ResolveDistance(float authoredDistance, float orthographicSize, float targetVerticalOffset = 0f)
        {
            if (session == null || session.GrowthProfile != GrowthProfileId.GrandDistricts)
                return authoredDistance;
            if (tallestTargetHeight <= 0f)
                foreach (var body in session.CollectibleBodies)
                    if (body != null)
                        tallestTargetHeight = Mathf.Max(tallestTargetHeight,
                            body.WorldBounds.max.y - session.AperturePosition.y);

            var camera = GetComponent<Camera>();
            var sine = Mathf.Max(.01f, -transform.forward.y);
            var cosine = Vector3.ProjectOnPlane(transform.forward, Vector3.up).magnitude;
            // The bottom of an orthographic view reaches towards the camera.
            // A tall foreground roof reaches further by height / sin(pitch).
            // Moving only along forward preserves all projected sizes/positions.
            var distance = Mathf.Max(authoredDistance, orthographicSize * 2f,
                (orthographicSize + Mathf.Abs(targetVerticalOffset)) * cosine / sine +
                tallestTargetHeight / sine + camera.nearClipPlane + 2f);
            camera.farClipPlane = Mathf.Max(camera.farClipPlane,
                distance + (orthographicSize + Mathf.Abs(targetVerticalOffset)) * cosine / sine + 2f);
            return distance;
        }

        public void PreserveDepthClearance(Vector3 desiredPosition)
        {
            if (session == null || session.GrowthProfile != GrowthProfileId.GrandDistricts) return;
            // Follow smoothing may lag behind a newly enlarged view. Correct
            // depth immediately without changing the smooth screen-space follow.
            var forward = transform.forward;
            var deficit = Vector3.Dot(transform.position - desiredPosition, forward);
            if (deficit > 0f) transform.position -= forward * deficit;
        }
    }
}
