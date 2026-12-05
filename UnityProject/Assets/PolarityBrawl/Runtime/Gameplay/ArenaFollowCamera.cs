using UnityEngine;
using PolarityBrawl.Runtime.CityMaps;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class ArenaFollowCamera : MonoBehaviour
    {
        [SerializeField] private Camera gameplayCamera;
        [SerializeField] private Transform target;
        [SerializeField] private Vector3 portraitRelativeOffset = new Vector3(-30f, 29.862f, -18f);
        [SerializeField] private Vector3 landscapeRelativeOffset = new Vector3(-30f, 29.862f, -18f);
        [SerializeField] private Vector3 fixedEulerAngles = new Vector3(40f, 60f, 0f);
        [SerializeField, Range(0.18f, 0.25f)] private float dampingSeconds = 0.20f;
        [SerializeField] private float portraitOrthographicSize = 17.5f;
        [SerializeField] private float landscapeOrthographicSize = 15f;
        [SerializeField] private float portraitRestViewportY = 0.46f;
        [SerializeField] private float landscapeRestViewportY = 0.46f;

        private static readonly Vector2 MovingSafeMin = new Vector2(0.35f, 0.45f);
        private static readonly Vector2 MovingSafeMax = new Vector2(0.65f, 0.70f);
        private const float SafeRetentionInset = 0.005f;

        private Vector3 velocity;
        private Vector3 relativeOffset = new Vector3(-30f, 29.862f, -18f);
        private Quaternion fixedRotation;
        private Vector3 anchorCorrection;
        private int appliedViewportWidth;
        private int appliedViewportHeight;
        private float activeRestViewportY;
        [SerializeField] private bool workshopCustomFraming;
        private CityMapCameraProfile cityProfile;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private bool validationViewportOverride;
#endif

        public Camera GameplayCamera => gameplayCamera;
        public Transform Target => target;
        public Vector3 RelativeOffset => relativeOffset;
        public Vector3 PortraitRelativeOffset => portraitRelativeOffset;
        public Vector3 LandscapeRelativeOffset => landscapeRelativeOffset;
        public Vector3 FixedEulerAngles => fixedEulerAngles;
        public float DampingSeconds => dampingSeconds;
        public float RestViewportY => activeRestViewportY;
        public float PortraitOrthographicSize => portraitOrthographicSize;
        public float LandscapeOrthographicSize => landscapeOrthographicSize;
        public float PortraitRestViewportY => portraitRestViewportY;
        public float LandscapeRestViewportY => landscapeRestViewportY;
        public Vector2 SafeViewportMin => MovingSafeMin;
        public Vector2 SafeViewportMax => MovingSafeMax;

        private void Awake()
        {
            cityProfile = workshopCustomFraming ? null : GetComponent<CityMapCameraProfile>();
            ApplyResponsiveFraming(Screen.width, Screen.height, true);
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (validationViewportOverride) return;
#endif
            if (Screen.width != appliedViewportWidth || Screen.height != appliedViewportHeight)
                ApplyResponsiveFraming(Screen.width, Screen.height, true);
        }

        private void LateUpdate()
        {
            if (target == null) return;
            if (cityProfile != null)
            {
                gameplayCamera.orthographicSize = cityProfile.ResolveSize(
                    appliedViewportWidth > appliedViewportHeight, gameplayCamera.orthographicSize, false);
                RecalculatePose();
            }
            var desired = target.position + relativeOffset + anchorCorrection;
            transform.position = Vector3.SmoothDamp(transform.position, desired, ref velocity, dampingSeconds, Mathf.Infinity, Time.unscaledDeltaTime);
            transform.rotation = fixedRotation;
            RetainTargetInsideMovingSafeRect();
            cityProfile?.PreserveDepthClearance(desired);
        }

        public void Configure(Camera camera, Transform followTarget, Vector3 offset, float damping, float viewportY)
        {
            gameplayCamera = camera;
            target = followTarget;
            portraitRelativeOffset = offset;
            landscapeRelativeOffset = offset;
            relativeOffset = offset;
            dampingSeconds = damping;
            portraitRestViewportY = viewportY;
            landscapeRestViewportY = viewportY;
            activeRestViewportY = viewportY;
            RecalculatePose();
        }

        public void ConfigureAspectOffsets(Vector3 portraitOffset, Vector3 landscapeOffset)
        {
            portraitRelativeOffset = portraitOffset;
            landscapeRelativeOffset = landscapeOffset;
            relativeOffset = appliedViewportWidth > appliedViewportHeight ? landscapeRelativeOffset : portraitRelativeOffset;
            RecalculatePose();
        }

        public void ConfigureResponsiveContract(float portraitSize, float landscapeSize, float portraitAnchorY, float landscapeAnchorY)
        {
            portraitOrthographicSize = portraitSize;
            landscapeOrthographicSize = landscapeSize;
            portraitRestViewportY = portraitAnchorY;
            landscapeRestViewportY = landscapeAnchorY;
            ApplyResponsiveFraming(Mathf.Max(1, appliedViewportWidth), Mathf.Max(1, appliedViewportHeight), true);
        }

        public void ApplyResponsiveFraming(int viewportWidth, int viewportHeight, bool snap)
        {
            if (gameplayCamera == null) gameplayCamera = GetComponent<Camera>();
            appliedViewportWidth = Mathf.Max(1, viewportWidth);
            appliedViewportHeight = Mathf.Max(1, viewportHeight);
            var landscape = appliedViewportWidth > appliedViewportHeight;
            relativeOffset = landscape ? landscapeRelativeOffset : portraitRelativeOffset;
            gameplayCamera.orthographicSize = landscape ? landscapeOrthographicSize : portraitOrthographicSize;
            if (cityProfile == null) cityProfile = workshopCustomFraming ? null : GetComponent<CityMapCameraProfile>();
            if (cityProfile != null)
                gameplayCamera.orthographicSize = cityProfile.ResolveSize(landscape, gameplayCamera.orthographicSize, true);
            activeRestViewportY = landscape ? landscapeRestViewportY : portraitRestViewportY;
            RecalculatePose();
            if (snap) Snap();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public void SetResponsiveViewportForValidation(int viewportWidth, int viewportHeight)
        {
            validationViewportOverride = true;
            ApplyResponsiveFraming(viewportWidth, viewportHeight, true);
        }

        public void ClearResponsiveViewportForValidation()
        {
            validationViewportOverride = false;
            ApplyResponsiveFraming(Screen.width, Screen.height, true);
        }
#endif

        public void Snap()
        {
            if (target == null) return;
            RecalculatePose();
            velocity = Vector3.zero;
            transform.SetPositionAndRotation(target.position + relativeOffset + anchorCorrection, fixedRotation);
        }

        public void ValidateOrThrow()
        {
            var savedCityProfile = GetComponent<CityMapCameraProfile>();
            if (savedCityProfile != null) savedCityProfile.ValidateOrThrow();
            if (gameplayCamera == null || gameplayCamera.gameObject != gameObject)
                throw new System.InvalidOperationException("ArenaFollowCamera requires its root Camera reference.");
            if (target == null) throw new System.InvalidOperationException("ArenaFollowCamera target is missing.");
            if (workshopCustomFraming)
            {
                bool isWorkshopMap = false;
                foreach (var root in gameObject.scene.GetRootGameObjects())
                    if (root.GetComponentInChildren<Workshop.WorkshopMapContract>(true) != null) { isWorkshopMap = true; break; }
                if (!isWorkshopMap || !gameplayCamera.orthographic || !float.IsFinite(landscapeOrthographicSize) ||
                    landscapeOrthographicSize <= 0 || !float.IsFinite(portraitOrthographicSize) || portraitOrthographicSize <= 0 ||
                    !float.IsFinite(dampingSeconds) || dampingSeconds < .01f || dampingSeconds > 2 ||
                    !float.IsFinite(fixedEulerAngles.sqrMagnitude) || fixedEulerAngles.x < 5 || fixedEulerAngles.x > 85 ||
                    !float.IsFinite(landscapeRelativeOffset.sqrMagnitude) || !float.IsFinite(portraitRelativeOffset.sqrMagnitude) ||
                    !float.IsFinite(landscapeRestViewportY) || landscapeRestViewportY < .1f || landscapeRestViewportY > .9f)
                    throw new System.InvalidOperationException("Invalid custom Workshop camera profile.");
                return;
            }
            if (!gameplayCamera.orthographic ||
                Mathf.Abs(portraitOrthographicSize - 17.5f) > 0.001f ||
                Mathf.Abs(landscapeOrthographicSize - 15f) > 0.001f)
                throw new System.InvalidOperationException("RC gameplay camera must retain the authored portrait 17.5 / landscape 15 framing contract.");
            if (Mathf.Abs(portraitRestViewportY - 0.46f) > 0.001f ||
                Mathf.Abs(landscapeRestViewportY - 0.46f) > 0.001f)
                throw new System.InvalidOperationException("RC gameplay camera anchors must remain 0.46 in both aspect families.");
            if (dampingSeconds < 0.18f || dampingSeconds > 0.25f)
                throw new System.InvalidOperationException("RC follow damping must remain within 0.18-0.25 seconds.");
            if (Vector3.Distance(portraitRelativeOffset, new Vector3(-30f, 29.862f, -18f)) > 0.01f ||
                Vector3.Distance(landscapeRelativeOffset, new Vector3(-30f, 29.862f, -18f)) > 0.01f)
                throw new System.InvalidOperationException("RC camera follow offset drifted from the authored composition.");
            if (Quaternion.Angle(Quaternion.Euler(fixedEulerAngles), Quaternion.Euler(40f, 60f, 0f)) > 0.01f)
                throw new System.InvalidOperationException("RC camera rotation drifted from the authored composition.");
        }

        private void RecalculatePose()
        {
            if (gameplayCamera == null) gameplayCamera = GetComponent<Camera>();
            fixedRotation = Quaternion.Euler(fixedEulerAngles);
            var cameraRight = fixedRotation * Vector3.right;
            var cameraUp = fixedRotation * Vector3.up;
            var targetFromUncorrectedCamera = -relativeOffset;
            var desiredVertical = (activeRestViewportY - 0.5f) * gameplayCamera.orthographicSize * 2f;
            var horizontalCorrection = Vector3.Dot(targetFromUncorrectedCamera, cameraRight);
            var verticalCorrection = Vector3.Dot(targetFromUncorrectedCamera, cameraUp) - desiredVertical;
            anchorCorrection = cameraRight * horizontalCorrection + cameraUp * verticalCorrection;
            if (cityProfile != null)
            {
                var forward = fixedRotation * Vector3.forward;
                var originalDistance = Vector3.Dot(-relativeOffset, forward);
                anchorCorrection -= forward * (cityProfile.ResolveDistance(originalDistance,
                    gameplayCamera.orthographicSize, desiredVertical) - originalDistance);
            }
        }

        private void RetainTargetInsideMovingSafeRect()
        {
            if (gameplayCamera == null || target == null) return;
            var viewport = gameplayCamera.WorldToViewportPoint(target.position);
            if (viewport.z <= 0f || !float.IsFinite(viewport.x) || !float.IsFinite(viewport.y)) return;
            var retained = new Vector2(
                Mathf.Clamp(viewport.x, MovingSafeMin.x + SafeRetentionInset, MovingSafeMax.x - SafeRetentionInset),
                Mathf.Clamp(viewport.y, MovingSafeMin.y + SafeRetentionInset, MovingSafeMax.y - SafeRetentionInset));
            var delta = retained - new Vector2(viewport.x, viewport.y);
            if (delta.sqrMagnitude <= 0f) return;
            var verticalSpan = gameplayCamera.orthographicSize * 2f;
            transform.position -= transform.right * (delta.x * verticalSpan * gameplayCamera.aspect);
            transform.position -= transform.up * (delta.y * verticalSpan);
        }
    }
}
