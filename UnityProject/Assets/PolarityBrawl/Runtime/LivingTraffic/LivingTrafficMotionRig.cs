using System;
using UnityEngine;

namespace PolarityBrawl.Runtime.LivingTraffic
{
    public enum LivingTrafficMotionRigKind
    {
        VehicleNativeWheels = 0,
        VehicleProxyWheels = 1,
        PersonHumanoid = 2
    }

    /// <summary>
    /// Explicit bake-time wheel binding. All axes are expressed in the bound transform's authored
    /// local space, so runtime motion never searches imported hierarchies by name.
    /// </summary>
    [Serializable]
    public sealed class LivingTrafficWheelBinding
    {
        [SerializeField] private Transform wheelTransform;
        [SerializeField] private Transform steeringPivot;
        [SerializeField] private Vector3 localRollAxis = Vector3.right;
        [SerializeField] private Vector3 localSteeringAxis = Vector3.up;
        [SerializeField, Min(0.01f)] private float radiusMetres = 0.25f;
        [SerializeField] private bool steerable;
        [SerializeField] private float rollDirection = 1f;
        [SerializeField] private Vector3 wheelLocalCentre;
        [SerializeField, HideInInspector] private Vector3 authoredWheelLocalPosition;
        [SerializeField, HideInInspector] private Quaternion authoredWheelLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Vector3 authoredSteeringLocalPosition;
        [SerializeField, HideInInspector] private Quaternion authoredSteeringLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private bool authoredPoseCaptured;

        [NonSerialized] private float accumulatedRollDegrees;

        public LivingTrafficWheelBinding(
            Transform wheelTransform,
            Transform steeringPivot,
            Vector3 localRollAxis,
            Vector3 localSteeringAxis,
            float radiusMetres,
            bool steerable,
            float rollDirection = 1f,
            Vector3 wheelLocalCentre = default)
        {
            this.wheelTransform = wheelTransform;
            this.steeringPivot = steeringPivot;
            this.localRollAxis = localRollAxis;
            this.localSteeringAxis = localSteeringAxis;
            this.radiusMetres = radiusMetres;
            this.steerable = steerable;
            this.rollDirection = rollDirection;
            this.wheelLocalCentre = wheelLocalCentre;
            authoredWheelLocalPosition = Vector3.zero;
            authoredWheelLocalRotation = Quaternion.identity;
            authoredSteeringLocalPosition = Vector3.zero;
            authoredSteeringLocalRotation = Quaternion.identity;
            authoredPoseCaptured = false;
            accumulatedRollDegrees = 0f;
            CaptureAuthoredPose();
        }

        public Transform WheelTransform => wheelTransform;
        public Transform SteeringPivot => steeringPivot;
        public float RadiusMetres => radiusMetres;
        public bool Steerable => steerable;
        internal Vector3 WorldCentre => wheelTransform.TransformPoint(wheelLocalCentre);

        internal void CaptureAuthoredPose()
        {
            if (wheelTransform == null) return;
            authoredWheelLocalPosition = wheelTransform.localPosition;
            authoredWheelLocalRotation = wheelTransform.localRotation;
            if (steeringPivot != null)
            {
                authoredSteeringLocalPosition = steeringPivot.localPosition;
                authoredSteeringLocalRotation = steeringPivot.localRotation;
            }
            authoredPoseCaptured = true;
            accumulatedRollDegrees = 0f;
        }

        internal void EnsureAuthoredPoseCaptured()
        {
            if (!authoredPoseCaptured) CaptureAuthoredPose();
        }

        internal void ValidateOrThrow(Transform wrapper, string ownerName)
        {
            if (wheelTransform == null || !wheelTransform.IsChildOf(wrapper))
                throw new InvalidOperationException($"Living-traffic wheel is outside its wrapper: {ownerName}");
            if (steerable && (steeringPivot == null || !steeringPivot.IsChildOf(wrapper)))
                throw new InvalidOperationException($"Living-traffic front wheel lacks a steering pivot: {ownerName}");
            if (!IsFinite(localRollAxis) || localRollAxis.sqrMagnitude < 0.5f)
                throw new InvalidOperationException($"Living-traffic wheel roll axis is invalid: {ownerName}");
            if (steerable && (!IsFinite(localSteeringAxis) || localSteeringAxis.sqrMagnitude < 0.5f))
                throw new InvalidOperationException($"Living-traffic wheel steering axis is invalid: {ownerName}");
            if (!float.IsFinite(radiusMetres) || radiusMetres < 0.004f || radiusMetres > 2f)
                throw new InvalidOperationException($"Living-traffic wheel radius is invalid: {ownerName}");
            if (!float.IsFinite(rollDirection) || Mathf.Abs(rollDirection) < 0.5f)
                throw new InvalidOperationException($"Living-traffic wheel roll direction is invalid: {ownerName}");
        }

        internal void Apply(float signedDistanceMetres, float steeringDegrees)
        {
            accumulatedRollDegrees = WrapDegrees(
                accumulatedRollDegrees + signedDistanceMetres / radiusMetres * Mathf.Rad2Deg * rollDirection);

            var roll = Quaternion.AngleAxis(accumulatedRollDegrees, localRollAxis.normalized);
            if (steerable && steeringPivot == wheelTransform)
            {
                var steer = Quaternion.AngleAxis(steeringDegrees, localSteeringAxis.normalized);
                wheelTransform.localRotation = authoredWheelLocalRotation * steer * roll;
                PlaceWheelAroundAuthoredCentre();
                return;
            }

            if (steerable)
            {
                steeringPivot.localPosition = authoredSteeringLocalPosition;
                steeringPivot.localRotation = authoredSteeringLocalRotation *
                                              Quaternion.AngleAxis(steeringDegrees, localSteeringAxis.normalized);
            }
            wheelTransform.localRotation = authoredWheelLocalRotation * roll;
            PlaceWheelAroundAuthoredCentre();
        }

        private void PlaceWheelAroundAuthoredCentre()
        {
            var centre = Vector3.Scale(wheelLocalCentre, wheelTransform.localScale);
            wheelTransform.localPosition = authoredWheelLocalPosition +
                                           authoredWheelLocalRotation * centre - wheelTransform.localRotation * centre;
        }

        internal void ResetVisualPose()
        {
            accumulatedRollDegrees = 0f;
            if (!authoredPoseCaptured || wheelTransform == null) return;
            if (steeringPivot != null && steeringPivot != wheelTransform)
            {
                steeringPivot.localPosition = authoredSteeringLocalPosition;
                steeringPivot.localRotation = authoredSteeringLocalRotation;
            }
            wheelTransform.localPosition = authoredWheelLocalPosition;
            wheelTransform.localRotation = authoredWheelLocalRotation;
        }

        private static float WrapDegrees(float degrees)
        {
            return Mathf.Repeat(degrees + 180f, 360f) - 180f;
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }

    // Small bake-selected pieces of the original mesh. Their weighted points
    // follow the SAME bone deformation as the renderer; bone pivots are not soles.
    // Runtime only evaluates cached matrices: no BakeMesh, mesh readback, searches
    // or allocation in the reaction solve.
    [Serializable]
    public sealed class LivingTrafficReactionSkinGeometry
    {
        [Serializable]
        public struct Vertex
        {
            public Vector3 position;
            public Vector4 weights;
            public int bone0, bone1, bone2, bone3;

            public Vertex(Vector3 point, BoneWeight weight)
            {
                position = point;
                weights = new Vector4(weight.weight0, weight.weight1, weight.weight2, weight.weight3);
                bone0 = weight.boneIndex0; bone1 = weight.boneIndex1;
                bone2 = weight.boneIndex2; bone3 = weight.boneIndex3;
            }
        }

        [Serializable]
        public sealed class Area
        {
            public int[] vertices;
            public Area(int[] indices) { vertices = indices; }
        }

        [SerializeField] private Transform[] bones;
        [SerializeField] private Matrix4x4[] bindPoses;
        [SerializeField] private Vertex[] vertices;
        // Left sole, right sole, left palm, right palm, complete left/right leg.
        // No other body region can
        // masquerade as a successfully planted hand or foot.
        [SerializeField] private Area[] areas;
        [SerializeField] private Vector3 centralWrapperHalfExtents;
        [NonSerialized] private Matrix4x4[] matrices;
        public int PointCount => vertices != null ? vertices.Length : 0;
        public Vector3 CentralWrapperHalfExtents => centralWrapperHalfExtents;

        public LivingTrafficReactionSkinGeometry(Transform[] bones, Matrix4x4[] bindPoses,
            Vertex[] vertices, Area[] areas, Vector3 centralHalfExtents)
        {
            this.bones = bones; this.bindPoses = bindPoses;
            this.vertices = vertices; this.areas = areas;
            centralWrapperHalfExtents = centralHalfExtents;
            Prepare();
        }

        public void Prepare()
        {
            if (bones == null || bindPoses == null || bones.Length != bindPoses.Length ||
                vertices == null || vertices.Length == 0 || vertices.Length > 1024 ||
                areas == null || areas.Length != 6 ||
                centralWrapperHalfExtents.x <= 0f || centralWrapperHalfExtents.z <= 0f)
                throw new InvalidOperationException("Human reaction requires baked skin support geometry.");
            if (matrices == null || matrices.Length != bones.Length) matrices = new Matrix4x4[bones.Length];
        }

        public void RefreshMatrices()
        {
            for (var index = 0; index < bones.Length; index++)
                matrices[index] = bones[index].localToWorldMatrix * bindPoses[index];
        }

        public Vector3 WorldPoint(int index)
        {
            var vertex = vertices[index];
            var result = matrices[vertex.bone0].MultiplyPoint3x4(vertex.position) * vertex.weights.x;
            if (vertex.weights.y > 0f) result += matrices[vertex.bone1].MultiplyPoint3x4(vertex.position) * vertex.weights.y;
            if (vertex.weights.z > 0f) result += matrices[vertex.bone2].MultiplyPoint3x4(vertex.position) * vertex.weights.z;
            if (vertex.weights.w > 0f) result += matrices[vertex.bone3].MultiplyPoint3x4(vertex.position) * vertex.weights.w;
            return result;
        }

        public Vector3 LowestPoint(int area)
        {
            var indices = areas[area].vertices;
            var result = new Vector3(0f, float.PositiveInfinity, 0f);
            for (var index = 0; index < indices.Length; index++)
            {
                var point = WorldPoint(indices[index]);
                if (point.y < result.y) result = point;
            }
            return result;
        }
    }

    /// <summary>
    /// Explicit Floreswa bone binding retained for physical reactions and support geometry.
    /// </summary>
    [Serializable]
    public sealed class LivingTrafficHumanoidBinding
    {
        [Serializable]
        private sealed class LegGaitGeometry
        {
            public float upperLengthMetres;
            public float lowerLengthMetres;
            public Vector3 authoredFootWrapperPosition;
            public Quaternion authoredFootWrapperRotation;
            public float pelvisDropMetres;
        }

        [SerializeField] private Transform pelvis;
        [SerializeField] private Transform leftThigh;
        [SerializeField] private Transform rightThigh;
        [SerializeField] private Transform leftShin;
        [SerializeField] private Transform rightShin;
        [SerializeField] private Transform leftFoot;
        [SerializeField] private Transform rightFoot;
        [SerializeField] private Transform leftToe;
        [SerializeField] private Transform rightToe;
        [SerializeField] private Transform leftUpperArm;
        [SerializeField] private Transform rightUpperArm;
        [SerializeField] private Transform leftForearm;
        [SerializeField] private Transform rightForearm;
        [SerializeField] private Transform reactionLeftHand;
        [SerializeField] private Transform reactionRightHand;
        [SerializeField] private Transform reactionLeftHandEnd;
        [SerializeField] private Transform reactionRightHandEnd;
        [SerializeField, HideInInspector] private Quaternion authoredReactionLeftHand = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredReactionRightHand = Quaternion.identity;
        public float ReactionSupportReachErrorMetres { get; private set; }
        [SerializeField] private LivingTrafficReactionSkinGeometry reactionSkinGeometry;
        [NonSerialized] private RaycastHit[] reactionSurfaceHits;
        [NonSerialized] private Collider witnessedVehicleSupport;
        public int ReactionSkinSupportPointCount => reactionSkinGeometry != null ? reactionSkinGeometry.PointCount : 0;
        public float ReactionLeftSoleGapMetres { get; private set; }
        public float ReactionRightSoleGapMetres { get; private set; }
        public float ReactionLeftPalmGapMetres { get; private set; }
        public float ReactionRightPalmGapMetres { get; private set; }

        public void ConfigureReactionSkinGeometry(LivingTrafficReactionSkinGeometry geometry)
        {
            reactionSkinGeometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
            reactionSkinGeometry.Prepare();
        }

        [SerializeField, HideInInspector] private Vector3 authoredPelvisLocalPosition;
        [SerializeField, HideInInspector] private Quaternion authoredPelvisLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredLeftThighLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredRightThighLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredLeftShinLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredRightShinLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredLeftFootLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredRightFootLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredLeftToeLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredRightToeLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredLeftUpperArmLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredRightUpperArmLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredLeftForearmLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion authoredRightForearmLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion runningLeftUpperArmLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Quaternion runningRightUpperArmLocalRotation = Quaternion.identity;

        [SerializeField, HideInInspector] private Vector3 pelvisLocalUpAxis = Vector3.up;
        [SerializeField, HideInInspector] private Vector3 pelvisLocalForwardAxis = Vector3.forward;
        [SerializeField, HideInInspector] private Vector3 leftThighBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 rightThighBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 leftShinBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 rightShinBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 leftFootBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 rightFootBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 leftToeBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 rightToeBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 leftUpperArmBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 rightUpperArmBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 leftForearmBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private Vector3 rightForearmBendAxis = Vector3.right;
        [SerializeField, HideInInspector] private bool authoredPoseCaptured;
        [SerializeField, HideInInspector] private Transform wrapperRoot;
        [SerializeField, HideInInspector] private Vector3 gaitWrapperLocalForward = Vector3.forward;
        [SerializeField, HideInInspector] private Vector3 pelvisParentUpPerMetre;
        [SerializeField, HideInInspector] private LegGaitGeometry leftLegGeometry;
        [SerializeField, HideInInspector] private LegGaitGeometry rightLegGeometry;

        public LivingTrafficHumanoidBinding(
            Transform pelvis,
            Transform leftThigh,
            Transform rightThigh,
            Transform leftShin,
            Transform rightShin,
            Transform leftFoot,
            Transform rightFoot,
            Transform leftToe,
            Transform rightToe,
            Transform leftUpperArm,
            Transform rightUpperArm,
            Transform leftForearm,
            Transform rightForearm)
        {
            this.pelvis = pelvis;
            this.leftThigh = leftThigh;
            this.rightThigh = rightThigh;
            this.leftShin = leftShin;
            this.rightShin = rightShin;
            this.leftFoot = leftFoot;
            this.rightFoot = rightFoot;
            this.leftToe = leftToe;
            this.rightToe = rightToe;
            this.leftUpperArm = leftUpperArm;
            this.rightUpperArm = rightUpperArm;
            this.leftForearm = leftForearm;
            this.rightForearm = rightForearm;

            authoredPelvisLocalPosition = Vector3.zero;
            authoredPelvisLocalRotation = Quaternion.identity;
            authoredLeftThighLocalRotation = Quaternion.identity;
            authoredRightThighLocalRotation = Quaternion.identity;
            authoredLeftShinLocalRotation = Quaternion.identity;
            authoredRightShinLocalRotation = Quaternion.identity;
            authoredLeftFootLocalRotation = Quaternion.identity;
            authoredRightFootLocalRotation = Quaternion.identity;
            authoredLeftToeLocalRotation = Quaternion.identity;
            authoredRightToeLocalRotation = Quaternion.identity;
            authoredLeftUpperArmLocalRotation = Quaternion.identity;
            authoredRightUpperArmLocalRotation = Quaternion.identity;
            authoredLeftForearmLocalRotation = Quaternion.identity;
            authoredRightForearmLocalRotation = Quaternion.identity;
            pelvisLocalUpAxis = Vector3.up;
            pelvisLocalForwardAxis = Vector3.forward;
            leftThighBendAxis = Vector3.right;
            rightThighBendAxis = Vector3.right;
            leftShinBendAxis = Vector3.right;
            rightShinBendAxis = Vector3.right;
            leftFootBendAxis = Vector3.right;
            rightFootBendAxis = Vector3.right;
            leftToeBendAxis = Vector3.right;
            rightToeBendAxis = Vector3.right;
            leftUpperArmBendAxis = Vector3.right;
            rightUpperArmBendAxis = Vector3.right;
            leftForearmBendAxis = Vector3.right;
            rightForearmBendAxis = Vector3.right;
            authoredPoseCaptured = false;
        }

        public int BoundBoneCount =>
            pelvis != null && leftThigh != null && rightThigh != null && leftShin != null && rightShin != null &&
            leftFoot != null && rightFoot != null && leftToe != null && rightToe != null &&
            leftUpperArm != null && rightUpperArm != null && leftForearm != null && rightForearm != null
                ? 13
                : CountBoundBones();

        public void ConfigureReactionHands(Transform left, Transform right, Transform leftEnd, Transform rightEnd)
        {
            reactionLeftHand = left; reactionRightHand = right;
            reactionLeftHandEnd = leftEnd; reactionRightHandEnd = rightEnd;
            authoredReactionLeftHand = left.localRotation;
            authoredReactionRightHand = right.localRotation;
        }

        internal void CaptureAuthoredPose(Transform wrapper, Vector3 wrapperLocalForward)
        {
            if (BoundBoneCount != 13) return;
            reactionSkinGeometry?.Prepare();
            if (reactionSurfaceHits == null) reactionSurfaceHits = new RaycastHit[24];
            var worldForward = wrapper.TransformDirection(wrapperLocalForward.normalized);
            worldForward.y = 0f;
            if (worldForward.sqrMagnitude < 0.5f) worldForward = wrapper.forward;
            worldForward.Normalize();
            var worldRight = Vector3.Cross(Vector3.up, worldForward).normalized;
            wrapperRoot = wrapper;
            gaitWrapperLocalForward = wrapperLocalForward.normalized;
            pelvisParentUpPerMetre = pelvis.parent.InverseTransformVector(Vector3.up);
            leftLegGeometry = CaptureLegGeometry(wrapper, leftThigh, leftShin, leftFoot, worldForward);
            rightLegGeometry = CaptureLegGeometry(wrapper, rightThigh, rightShin, rightFoot, worldForward);

            authoredPelvisLocalPosition = pelvis.localPosition;
            authoredPelvisLocalRotation = pelvis.localRotation;
            authoredLeftThighLocalRotation = leftThigh.localRotation;
            authoredRightThighLocalRotation = rightThigh.localRotation;
            authoredLeftShinLocalRotation = leftShin.localRotation;
            authoredRightShinLocalRotation = rightShin.localRotation;
            authoredLeftFootLocalRotation = leftFoot.localRotation;
            authoredRightFootLocalRotation = rightFoot.localRotation;
            authoredLeftToeLocalRotation = leftToe.localRotation;
            authoredRightToeLocalRotation = rightToe.localRotation;
            authoredLeftUpperArmLocalRotation = leftUpperArm.localRotation;
            authoredRightUpperArmLocalRotation = rightUpperArm.localRotation;
            authoredLeftForearmLocalRotation = leftForearm.localRotation;
            authoredRightForearmLocalRotation = rightForearm.localRotation;

            pelvisLocalUpAxis = pelvis.InverseTransformDirection(Vector3.up).normalized;
            pelvisLocalForwardAxis = pelvis.InverseTransformDirection(worldForward).normalized;
            leftThighBendAxis = leftThigh.InverseTransformDirection(worldRight).normalized;
            rightThighBendAxis = rightThigh.InverseTransformDirection(worldRight).normalized;
            leftShinBendAxis = leftShin.InverseTransformDirection(worldRight).normalized;
            rightShinBendAxis = rightShin.InverseTransformDirection(worldRight).normalized;
            leftFootBendAxis = leftFoot.InverseTransformDirection(worldRight).normalized;
            rightFootBendAxis = rightFoot.InverseTransformDirection(worldRight).normalized;
            leftToeBendAxis = leftToe.InverseTransformDirection(worldRight).normalized;
            rightToeBendAxis = rightToe.InverseTransformDirection(worldRight).normalized;
            // The source is in an A-pose. Bring the upper arms alongside the torso before
            // binding sagittal swing and elbow flex; rotating the A-pose alone leaves wings.
            runningLeftUpperArmLocalRotation = RunningArmPose(leftUpperArm, leftForearm, -worldRight);
            runningRightUpperArmLocalRotation = RunningArmPose(rightUpperArm, rightForearm, worldRight);
            leftUpperArm.localRotation = runningLeftUpperArmLocalRotation;
            rightUpperArm.localRotation = runningRightUpperArmLocalRotation;
            leftUpperArmBendAxis = leftUpperArm.InverseTransformDirection(worldRight).normalized;
            rightUpperArmBendAxis = rightUpperArm.InverseTransformDirection(worldRight).normalized;
            leftForearmBendAxis = leftForearm.InverseTransformDirection(worldRight).normalized;
            rightForearmBendAxis = rightForearm.InverseTransformDirection(worldRight).normalized;
            leftUpperArm.localRotation = authoredLeftUpperArmLocalRotation;
            rightUpperArm.localRotation = authoredRightUpperArmLocalRotation;
            authoredPoseCaptured = true;
        }

        private static Quaternion RunningArmPose(Transform upperArm, Transform forearm, Vector3 outward)
        {
            var direction = forearm.position - upperArm.position;
            var restingDirection = (Vector3.down + outward * 0.16f).normalized;
            var rotation = Quaternion.FromToRotation(direction, restingDirection) * upperArm.rotation;
            return Quaternion.Inverse(upperArm.parent.rotation) * rotation;
        }

        internal void EnsureAuthoredPoseCaptured(Transform wrapper, Vector3 wrapperLocalForward)
        {
            // Unity serializes an empty inline binding for vehicle rigs as well.
            // Only an actual human binding owns baked hand/sole geometry.
            if (BoundBoneCount != 13) return;
            reactionSkinGeometry?.Prepare();
            if (reactionSurfaceHits == null) reactionSurfaceHits = new RaycastHit[24];
            if (!authoredPoseCaptured || wrapperRoot == null || leftLegGeometry == null || rightLegGeometry == null)
                CaptureAuthoredPose(wrapper, wrapperLocalForward);
        }

        private static LegGaitGeometry CaptureLegGeometry(
            Transform wrapper, Transform thigh, Transform shin, Transform foot, Vector3 worldForward)
        {
            var upper = shin.position - thigh.position;
            var lower = foot.position - shin.position;
            var ankle = foot.position - thigh.position;
            // Use the sagittal lengths rather than assuming identical imported limb axes.
            var upperLength = new Vector2(Vector3.Dot(upper, worldForward), upper.y).magnitude;
            var lowerLength = new Vector2(Vector3.Dot(lower, worldForward), lower.y).magnitude;
            var maximumReach = (upperLength + lowerLength) * 0.985f;
            var maximumForward = Mathf.Abs(Vector3.Dot(ankle, worldForward)) +
                                 LivingTrafficProfile.PersonGaitCycleMetres * 0.25f;
            var stanceDown = Mathf.Sqrt(Mathf.Max(0.01f,
                maximumReach * maximumReach - maximumForward * maximumForward));
            return new LegGaitGeometry
            {
                upperLengthMetres = upperLength,
                lowerLengthMetres = lowerLength,
                authoredFootWrapperPosition = wrapper.InverseTransformPoint(foot.position),
                authoredFootWrapperRotation = Quaternion.Inverse(wrapper.rotation) * foot.rotation,
                pelvisDropMetres = Mathf.Max(0f, -ankle.y - stanceDown)
            };
        }

        internal void ValidateOrThrow(Transform wrapper, string ownerName)
        {
            if (BoundBoneCount != 13)
                throw new InvalidOperationException($"Living person requires all 13 locomotion/reaction bones: {ownerName}");
            ValidateBone(pelvis, wrapper, ownerName);
            ValidateBone(leftThigh, wrapper, ownerName);
            ValidateBone(rightThigh, wrapper, ownerName);
            ValidateBone(leftShin, wrapper, ownerName);
            ValidateBone(rightShin, wrapper, ownerName);
            ValidateBone(leftFoot, wrapper, ownerName);
            ValidateBone(rightFoot, wrapper, ownerName);
            ValidateBone(leftToe, wrapper, ownerName);
            ValidateBone(rightToe, wrapper, ownerName);
            ValidateBone(leftUpperArm, wrapper, ownerName);
            ValidateBone(rightUpperArm, wrapper, ownerName);
            ValidateBone(leftForearm, wrapper, ownerName);
            ValidateBone(rightForearm, wrapper, ownerName);
            if (reactionSkinGeometry == null)
                throw new InvalidOperationException($"Living person requires rendered skin support points: {ownerName}");
            reactionSkinGeometry.Prepare();
        }

        internal void ApplyGait(float phaseRadians, float blend, float activePoseBlend)
        {
            var stride = Mathf.Sin(phaseRadians);
            var oppositeStride = -stride;
            // An active pedestrian rests with arms alongside the torso and a relaxed
            // elbow. Movement weight controls the run cycle, not whether the character
            // returns to the imported modelling A-pose during every brake/turn.
            var leftForearmDegrees = -Mathf.Lerp(12f * activePoseBlend, 65f + stride * 15f, blend);
            var rightForearmDegrees = -Mathf.Lerp(12f * activePoseBlend, 65f + oppositeStride * 15f, blend);

            var pelvisDrop = Mathf.Max(leftLegGeometry.pelvisDropMetres, rightLegGeometry.pelvisDropMetres);
            pelvis.localPosition = authoredPelvisLocalPosition - pelvisParentUpPerMetre * (pelvisDrop * blend);
            pelvis.localRotation = authoredPelvisLocalRotation *
                                   Quaternion.AngleAxis(stride * 2f * blend, pelvisLocalUpAxis);
            var phase = Mathf.Repeat(phaseRadians / (Mathf.PI * 2f), 1f);
            var leftThighDegrees = ApplyLegGait(phase, blend, leftLegGeometry,
                leftThigh, leftShin, leftFoot, leftThighBendAxis, leftShinBendAxis,
                authoredLeftThighLocalRotation, authoredLeftShinLocalRotation, authoredLeftFootLocalRotation);
            var rightThighDegrees = ApplyLegGait(Mathf.Repeat(phase + 0.5f, 1f), blend, rightLegGeometry,
                rightThigh, rightShin, rightFoot, rightThighBendAxis, rightShinBendAxis,
                authoredRightThighLocalRotation, authoredRightShinLocalRotation, authoredRightFootLocalRotation);
            leftToe.localRotation = authoredLeftToeLocalRotation;
            rightToe.localRotation = authoredRightToeLocalRotation;
            var leftArmDegrees = Mathf.Clamp(-leftThighDegrees, -LivingTrafficProfile.PersonArmSwingDegrees,
                LivingTrafficProfile.PersonArmSwingDegrees);
            var rightArmDegrees = Mathf.Clamp(-rightThighDegrees, -LivingTrafficProfile.PersonArmSwingDegrees,
                LivingTrafficProfile.PersonArmSwingDegrees);
            SetBoneRotation(leftUpperArm,
                Quaternion.Slerp(authoredLeftUpperArmLocalRotation, runningLeftUpperArmLocalRotation, activePoseBlend),
                leftUpperArmBendAxis, leftArmDegrees);
            SetBoneRotation(rightUpperArm,
                Quaternion.Slerp(authoredRightUpperArmLocalRotation, runningRightUpperArmLocalRotation, activePoseBlend),
                rightUpperArmBendAxis, rightArmDegrees);
            SetBoneRotation(leftForearm, authoredLeftForearmLocalRotation, leftForearmBendAxis, leftForearmDegrees);
            SetBoneRotation(rightForearm, authoredRightForearmLocalRotation, rightForearmBendAxis,
                rightForearmDegrees);
        }

        internal Vector3 CompactReactionColliderSize(Vector3 original)
        {
            var scale = wrapperRoot.lossyScale;
            var shoulders = Vector3.Distance(leftUpperArm.position, rightUpperArm.position);
            var hips = Vector3.Distance(leftThigh.position, rightThigh.position);
            var width = Mathf.Clamp(Mathf.Max(shoulders * 1.45f, hips * 2.1f) + 0.03f, 0.42f, 0.68f);
            var depth = Mathf.Clamp(hips * 1.30f, 0.26f, 0.38f);
            // Bone distances alone missed the chest/head surface by up to 56 mm.
            // The same enabled box must physically support that central skin when
            // prone. Its x/z envelope was measured after grounding in the baker.
            var core = reactionSkinGeometry.CentralWrapperHalfExtents;
            return new Vector3(Mathf.Min(original.x, Mathf.Max(core.x * 2f + 0.014f,
                    width / Mathf.Max(0.001f, Mathf.Abs(scale.x)))),
                original.y, Mathf.Min(original.z, Mathf.Max(core.z * 2f + 0.014f,
                    depth / Mathf.Max(0.001f, Mathf.Abs(scale.z)))));
        }

        internal void ApplyReactionPose(LivingTrafficPersonReactionState state, float phase,
            Quaternion uprightRotation, float supportY, float crouchMetres, Collider vehicleSupport)
        {
            ResetVisualPose();
            witnessedVehicleSupport = vehicleSupport;
            ReactionSupportReachErrorMetres = 0f;
            var actualTilt = Vector3.Angle(wrapperRoot.up, Vector3.up);
            var down = Mathf.Clamp01(actualTilt / 80f);
            var rise = state == LivingTrafficPersonReactionState.GettingUp;
            var physicalProgress = 1f - Mathf.Clamp01(actualTilt / 84f);
            var gather = rise ? Mathf.Sin(physicalProgress * Mathf.PI) : 0f;
            pelvis.localPosition = authoredPelvisLocalPosition - pelvisParentUpPerMetre * crouchMetres;
            var localRight = Vector3.Cross(pelvisLocalUpAxis, pelvisLocalForwardAxis).normalized;
            // Extra torso lean must not add 25 degrees to an already near-prone
            // Rigidbody and pitch the head through the floor.
            var extraTorsoLean = Mathf.Min(25f * gather, Mathf.Max(0f, 82f - actualTilt));
            pelvis.localRotation = authoredPelvisLocalRotation * Quaternion.AngleAxis(extraTorsoLean, localRight);
            // These are limb poses only. The one existing Rigidbody provides all
            // global rotation/translation; PersonReaction owns the reversible shape of its enabled collider.
            SetBoneRotation(leftThigh, authoredLeftThighLocalRotation, leftThighBendAxis, -10f * down - 32f * gather);
            SetBoneRotation(rightThigh, authoredRightThighLocalRotation, rightThighBendAxis, -6f * down - 50f * gather);
            SetBoneRotation(leftShin, authoredLeftShinLocalRotation, leftShinBendAxis, 16f * down + 50f * gather);
            SetBoneRotation(rightShin, authoredRightShinLocalRotation, rightShinBendAxis, 12f * down + 70f * gather);
            SetBoneRotation(leftUpperArm, runningLeftUpperArmLocalRotation, leftUpperArmBendAxis, -65f * down);
            SetBoneRotation(rightUpperArm, runningRightUpperArmLocalRotation, rightUpperArmBendAxis, -60f * down);
            SetBoneRotation(leftForearm, authoredLeftForearmLocalRotation, leftForearmBendAxis, -24f * down);
            SetBoneRotation(rightForearm, authoredRightForearmLocalRotation, rightForearmBendAxis, -28f * down);

            var forward = uprightRotation * gaitWrapperLocalForward;
            forward.y = 0f; forward.Normalize();
            var right = Vector3.Cross(Vector3.up, forward);
            var handWeight = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(actualTilt / 65f));
            // Braced palms release as physical pitch returns upright. An unreachable
            // support target is measured honestly; this solver never moves the body
            // or stretches bones to fake a planted hand.
            BraceHand(leftUpperArm, leftForearm, reactionLeftHand, reactionLeftHandEnd,
                -right, forward, supportY, handWeight);
            BraceHand(rightUpperArm, rightForearm, reactionRightHand, reactionRightHandEnd,
                right, forward, supportY, handWeight);
            // A state transition is not a physical step. Keep the supported Down
            // feet until the body actually begins rising, then blend foot targets
            // and orientation together instead of snapping both feet on entry.
            var footPlantWeight = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01((physicalProgress - 0.02f) / 0.20f));
            if (rise && footPlantWeight > 0f)
            {
                var enter = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((physicalProgress - 0.10f) / 0.30f));
                var leave = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((physicalProgress - 0.65f) / 0.25f));
                // A 0.426 m thigh cannot kneel naturally while its hip is still
                // only 0.15 m above the floor. Wait until the real pelvis has risen.
                var hipSupportHeight = rightThigh.position.y - supportY;
                var heightGate = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((hipSupportHeight - 0.34f) / 0.08f));
                var kneeWeight = enter * heightGate * (1f - leave);
                var leftTarget = leftFoot.position;
                var basePoint = pelvis.position;
                var lateral = uprightRotation * Vector3.right;
                var legSide = Vector3.Dot(leftThigh.position - basePoint, lateral);
                var planted = basePoint + lateral * legSide + forward * 0.28f;
                // The authored ankle offset is wrapper-local; supportY is in world metres.
                // Use scale without the falling body's tilt to preserve the upright height.
                var authoredLeftAnkleHeightMetres = leftLegGeometry.authoredFootWrapperPosition.y *
                    Mathf.Abs(wrapperRoot.lossyScale.y);
                planted.y = supportY + authoredLeftAnkleHeightMetres;
                leftTarget = Vector3.Lerp(leftTarget, planted, kneeWeight);
                leftTarget.y = Mathf.Lerp(leftTarget.y,
                    supportY + authoredLeftAnkleHeightMetres, footPlantWeight);
                var leftPole = Vector3.Lerp(leftShin.position - leftThigh.position, forward, kneeWeight);
                SolveReactionChain(leftThigh, leftShin, leftFoot, leftTarget, leftPole);
                leftFoot.rotation = Quaternion.Slerp(leftFoot.rotation,
                    uprightRotation * leftLegGeometry.authoredFootWrapperRotation, footPlantWeight);
                ReactionSupportReachErrorMetres = Mathf.Max(ReactionSupportReachErrorMetres, Vector3.Distance(leftFoot.position, leftTarget));
                if (kneeWeight > 0.01f)
                {
                    // A real kneeling support: upper leg places its knee near the
                    // measured floor, lower leg folds backwards, sole remains low.
                    var length = rightLegGeometry.upperLengthMetres;
                    var downDistance = Mathf.Clamp(rightThigh.position.y - (supportY + 0.075f), 0.03f, length * 0.98f);
                    var kneeTarget = rightThigh.position - Vector3.up * downDistance +
                        forward * Mathf.Sqrt(Mathf.Max(0f, length * length - downDistance * downDistance));
                    var thighRotation = Quaternion.FromToRotation(rightShin.position - rightThigh.position, kneeTarget - rightThigh.position) * rightThigh.rotation;
                    rightThigh.rotation = Quaternion.Slerp(rightThigh.rotation, thighRotation, kneeWeight);
                    var shinDirection = -forward + Vector3.up * 0.10f;
                    var shinRotation = Quaternion.FromToRotation(rightFoot.position - rightShin.position, shinDirection) * rightShin.rotation;
                    rightShin.rotation = Quaternion.Slerp(rightShin.rotation, shinRotation, kneeWeight);
                    rightFoot.rotation = Quaternion.Slerp(rightFoot.rotation, uprightRotation * rightLegGeometry.authoredFootWrapperRotation, kneeWeight);
                    ReactionSupportReachErrorMetres = Mathf.Max(ReactionSupportReachErrorMetres,
                        Mathf.Max(0f, rightShin.position.y - (supportY + 0.075f)) * kneeWeight);
                }
                // Solve the complete foot target after the knee blend. Blending
                // the solved rotations left the toe up to 0.14 m below the floor.
                GroundReactionFoot(rightThigh, rightShin, rightFoot, rightLegGeometry,
                    uprightRotation, forward, supportY, footPlantWeight);
            }
            // Every state protects against penetration. Only physically supported
            // Down/rise poses seek contact; an airborne Impact is never pulled down.
            var seekFootContact = state == LivingTrafficPersonReactionState.Down || rise;
            for (var refine = 0; refine < 2; refine++)
            {
                SolveSkinSupport(leftThigh, leftShin, leftFoot, 0, supportY,
                    leftShin.position - leftThigh.position, seekFootContact);
                ProtectReactionLeg(leftThigh, leftShin, leftFoot, 4, supportY);
                SolveSkinSupport(rightThigh, rightShin, rightFoot, 1, supportY,
                    rightShin.position - rightThigh.position, seekFootContact);
                ProtectReactionLeg(rightThigh, rightShin, rightFoot, 5, supportY);
            }
            var seekHandContact = seekFootContact && handWeight >= 0.90f;
            SolveSkinSupport(leftUpperArm, leftForearm, reactionLeftHand, 2, supportY,
                -right - forward * 0.4f, seekHandContact);
            SolveSkinSupport(rightUpperArm, rightForearm, reactionRightHand, 3, supportY,
                right - forward * 0.4f, seekHandContact);
            MeasureSkinSupportGaps(supportY);
            witnessedVehicleSupport = null;
        }

        private void SolveSkinSupport(Transform upper, Transform lower, Transform end,
            int area, float supportY, Vector3 pole, bool seekContact)
        {
            const float contactSkin = 0.001f;
            var endRotation = end.rotation;
            var first = Vector3.Distance(upper.position, lower.position);
            var second = Vector3.Distance(lower.position, end.position);
            // A few bounded IK refinements also account for a sole vertex weighted
            // partly to the shin. Pure ankle-height targets miss that deformation.
            for (var iteration = 0; iteration < 6; iteration++)
            {
                reactionSkinGeometry.RefreshMatrices();
                var lowest = reactionSkinGeometry.LowestPoint(area);
                if (!TryReactionSurface(lowest, supportY, out var surfaceY)) break;
                var gap = lowest.y - surfaceY - contactSkin;
                if (!float.IsFinite(gap) || Mathf.Abs(gap) <= 0.0005f || (!seekContact && gap > 0f)) break;
                var target = end.position - Vector3.up * Mathf.Clamp(gap, -0.08f, 0.08f);
                // Let the planted limb come slightly toward its joint when needed
                // for reach. Clamping only the 3-D distance silently lifts the sole.
                var offset = target - upper.position;
                var planar = Vector3.ProjectOnPlane(offset, Vector3.up);
                var reach = first + second - 0.001f;
                var availablePlanar = Mathf.Sqrt(Mathf.Max(0f, reach * reach - offset.y * offset.y));
                if (planar.magnitude > availablePlanar)
                    target = upper.position + Vector3.up * offset.y + Vector3.ClampMagnitude(planar, availablePlanar);
                SolveReactionChain(upper, lower, end, target, pole);
                end.rotation = endRotation;
            }
        }

        private bool TryReactionSurface(Vector3 point, float supportY, out float surfaceY)
        {
            // A contacted low ledge is not an infinite floor underneath every limb.
            // Query the actual top at this endpoint. Only the one currently
            // witnessed vehicle contact is permitted in addition to static ground;
            // other dynamic bodies cannot become support from a ray alone.
            var origin = new Vector3(point.x, Mathf.Max(point.y, supportY) + 1.5f, point.z);
            var count = Physics.RaycastNonAlloc(origin, Vector3.down, reactionSurfaceHits,
                4f, ~0, QueryTriggerInteraction.Ignore);
            surfaceY = supportY;
            if (count == reactionSurfaceHits.Length) return false;
            var nearest = float.PositiveInfinity;
            for (var index = 0; index < count; index++)
            {
                var hit = reactionSurfaceHits[index];
                if (hit.collider == null || hit.collider.transform.IsChildOf(wrapperRoot) ||
                    (hit.collider.attachedRigidbody != null && hit.collider != witnessedVehicleSupport) || hit.normal.y < 0.90f ||
                    hit.distance >= nearest) continue;
                nearest = hit.distance; surfaceY = hit.point.y;
            }
            return float.IsFinite(nearest);
        }

        private void ProtectReactionLeg(Transform upper, Transform lower, Transform end, int area, float supportY)
        {
            reactionSkinGeometry.RefreshMatrices();
            var lowest = reactionSkinGeometry.LowestPoint(area);
            if (!TryReactionSurface(lowest, supportY, out var floorY) || lowest.y >= floorY + 0.0005f) return;
            var target = end.position;
            var direction = (target - upper.position).normalized;
            var currentPole = Vector3.ProjectOnPlane(lower.position - upper.position, direction).normalized;
            var raisedPole = Vector3.ProjectOnPlane(Vector3.up, direction).normalized;
            if (currentPole.sqrMagnitude < 0.5f || raisedPole.sqrMagnitude < 0.5f) return;
            var upperRotation = upper.rotation;
            var lowerRotation = lower.rotation;
            var endRotation = end.rotation;
            // Rotate the knee around the fixed hip/ankle axis. This preserves both
            // segment lengths and the planted ankle, choosing the least change that
            // clears the complete thigh/shin skin rather than merely its bone pivot.
            SolveReactionChain(upper, lower, end, target, raisedPole);
            end.rotation = endRotation;
            reactionSkinGeometry.RefreshMatrices();
            if (reactionSkinGeometry.LowestPoint(area).y < floorY + 0.0005f) return;
            var low = 0f; var high = 1f;
            for (var iteration = 0; iteration < 6; iteration++)
            {
                var fraction = (low + high) * 0.5f;
                upper.rotation = upperRotation; lower.rotation = lowerRotation; end.rotation = endRotation;
                SolveReactionChain(upper, lower, end, target, Vector3.Slerp(currentPole, raisedPole, fraction));
                end.rotation = endRotation;
                reactionSkinGeometry.RefreshMatrices();
                if (reactionSkinGeometry.LowestPoint(area).y >= floorY + 0.0005f) high = fraction;
                else low = fraction;
            }
            upper.rotation = upperRotation; lower.rotation = lowerRotation; end.rotation = endRotation;
            SolveReactionChain(upper, lower, end, target, Vector3.Slerp(currentPole, raisedPole, high));
            end.rotation = endRotation;
        }

        private void MeasureSkinSupportGaps(float supportY)
        {
            reactionSkinGeometry.RefreshMatrices();
            ReactionLeftSoleGapMetres = reactionSkinGeometry.LowestPoint(0).y - supportY;
            ReactionRightSoleGapMetres = reactionSkinGeometry.LowestPoint(1).y - supportY;
            ReactionLeftPalmGapMetres = reactionSkinGeometry.LowestPoint(2).y - supportY;
            ReactionRightPalmGapMetres = reactionSkinGeometry.LowestPoint(3).y - supportY;
        }

        private void BraceHand(Transform upper, Transform lower, Transform hand, Transform handEnd,
            Vector3 side, Vector3 forward, float floorY, float weight)
        {
            if (hand == null || handEnd == null || weight <= 0f) return;
            var target = upper.position + side * 0.06f + forward * 0.04f;
            if (!TryReactionSurface(target, floorY, out floorY)) return;
            // This is the wrist pivot, not the rendered palm. The previous
            // 65 mm wrist target visibly suspended both palms above the plane.
            target.y = floorY + 0.025f;
            target = Vector3.Lerp(hand.position, target, weight);
            SolveReactionChain(upper, lower, hand, target, side - forward * 0.4f);
            var flat = Quaternion.FromToRotation(handEnd.position - hand.position, forward) * hand.rotation;
            hand.rotation = Quaternion.Slerp(hand.rotation, flat, weight);
            ReactionSupportReachErrorMetres = Mathf.Max(ReactionSupportReachErrorMetres, Vector3.Distance(hand.position, target));
        }

        private void GroundReactionFoot(Transform upper, Transform lower, Transform foot, LegGaitGeometry geometry,
            Quaternion upright, Vector3 forward, float floorY, float weight)
        {
            var target = foot.position;
            if (!TryReactionSurface(target, floorY, out floorY)) return;
            // Convert the wrapper-local ankle offset once before adding the world support plane.
            var authoredAnkleHeightMetres = geometry.authoredFootWrapperPosition.y *
                Mathf.Abs(wrapperRoot.lossyScale.y);
            target.y = Mathf.Lerp(target.y, floorY + authoredAnkleHeightMetres, weight);
            // Retain the current knee bending side rather than choosing an
            // arbitrary up/down fallback when a prone leg is parallel to forward.
            var pole = lower.position - upper.position;
            SolveReactionChain(upper, lower, foot, target, pole);
            foot.rotation = Quaternion.Slerp(foot.rotation, upright * geometry.authoredFootWrapperRotation, weight);
            ReactionSupportReachErrorMetres = Mathf.Max(ReactionSupportReachErrorMetres, Vector3.Distance(foot.position, target));
        }

        private static void SolveReactionChain(Transform upper, Transform lower, Transform end, Vector3 target, Vector3 pole)
        {
            var first = Vector3.Distance(upper.position, lower.position);
            var second = Vector3.Distance(lower.position, end.position);
            var delta = target - upper.position;
            if (delta.sqrMagnitude < 0.000001f) return;
            var distance = Mathf.Clamp(delta.magnitude, Mathf.Abs(first - second) + 0.001f, first + second - 0.001f);
            var direction = delta.normalized;
            var along = (first * first - second * second + distance * distance) / (2f * distance);
            var bend = Vector3.ProjectOnPlane(pole, direction).normalized;
            if (bend.sqrMagnitude < 0.01f) bend = Vector3.Cross(direction, Vector3.right).normalized;
            var joint = upper.position + direction * along + bend * Mathf.Sqrt(Mathf.Max(0f, first * first - along * along));
            upper.rotation = Quaternion.FromToRotation(lower.position - upper.position, joint - upper.position) * upper.rotation;
            lower.rotation = Quaternion.FromToRotation(end.position - lower.position, target - lower.position) * lower.rotation;
        }

        private float ApplyLegGait(
            float phase, float blend, LegGaitGeometry geometry,
            Transform thigh, Transform shin, Transform foot, Vector3 thighAxis, Vector3 shinAxis,
            Quaternion authoredThigh, Quaternion authoredShin, Quaternion authoredFoot)
        {
            thigh.localRotation = authoredThigh;
            shin.localRotation = authoredShin;
            foot.localRotation = authoredFoot;
            if (blend <= 0f) return 0f;

            var halfStride = LivingTrafficProfile.PersonGaitCycleMetres * 0.25f;
            float footForward;
            float footLift;
            if (phase < 0.5f)
            {
                // The body travels half a cycle during stance. Moving the foot back by
                // exactly the same distance keeps the support foot fixed on straight runs.
                footForward = Mathf.Lerp(halfStride, -halfStride, phase * 2f);
                footLift = 0f;
            }
            else
            {
                var swing = (phase - 0.5f) * 2f;
                footForward = Mathf.Lerp(-halfStride, halfStride, Mathf.SmoothStep(0f, 1f, swing));
                footLift = Mathf.Sin(swing * Mathf.PI) * LivingTrafficProfile.PersonSwingFootLiftMetres;
            }

            var forward = wrapperRoot.TransformDirection(gaitWrapperLocalForward).normalized;
            var target = wrapperRoot.TransformPoint(geometry.authoredFootWrapperPosition) +
                         forward * (footForward * blend) + Vector3.up * (footLift * blend);
            var offset = target - thigh.position;
            var targetForward = Vector3.Dot(offset, forward);
            var targetDown = -offset.y;
            var distance = Mathf.Clamp(new Vector2(targetForward, targetDown).magnitude,
                Mathf.Abs(geometry.upperLengthMetres - geometry.lowerLengthMetres) + 0.001f,
                geometry.upperLengthMetres + geometry.lowerLengthMetres - 0.001f);
            var upperLength = geometry.upperLengthMetres;
            var lowerLength = geometry.lowerLengthMetres;
            var hipCosine = Mathf.Clamp((upperLength * upperLength + distance * distance -
                                         lowerLength * lowerLength) / (2f * upperLength * distance), -1f, 1f);
            var kneeCosine = Mathf.Clamp((distance * distance - upperLength * upperLength -
                                          lowerLength * lowerLength) / (2f * upperLength * lowerLength), -1f, 1f);
            var targetUpperPitch = Mathf.Atan2(targetForward, targetDown) + Mathf.Acos(hipCosine);
            var kneeFlex = Mathf.Acos(kneeCosine);
            var authoredUpper = shin.position - thigh.position;
            var authoredLower = foot.position - shin.position;
            var upperPitch = Mathf.Atan2(Vector3.Dot(authoredUpper, forward), -authoredUpper.y);
            var lowerPitch = Mathf.Atan2(Vector3.Dot(authoredLower, forward), -authoredLower.y);
            // Blend the foot target, then solve the entire leg against the already
            // blended pelvis. Blending the solved joint angles a second time leaves
            // the transitional leg too long and drives the sole through the floor.
            var thighDegrees = (upperPitch - targetUpperPitch) * Mathf.Rad2Deg;
            var kneeDegrees = (lowerPitch - upperPitch + kneeFlex) * Mathf.Rad2Deg;
            SetBoneRotation(thigh, authoredThigh, thighAxis, thighDegrees);
            SetBoneRotation(shin, authoredShin, shinAxis, kneeDegrees);
            // The target is expressed in the wrapper frame, so root bob/lean does not
            // lift a planted foot. Restore the authored sole orientation in that frame.
            foot.rotation = wrapperRoot.rotation * geometry.authoredFootWrapperRotation;
            return thighDegrees;
        }

        internal void ResetVisualPose()
        {
            if (!authoredPoseCaptured || BoundBoneCount != 13) return;
            pelvis.localPosition = authoredPelvisLocalPosition;
            pelvis.localRotation = authoredPelvisLocalRotation;
            leftThigh.localRotation = authoredLeftThighLocalRotation;
            rightThigh.localRotation = authoredRightThighLocalRotation;
            leftShin.localRotation = authoredLeftShinLocalRotation;
            rightShin.localRotation = authoredRightShinLocalRotation;
            leftFoot.localRotation = authoredLeftFootLocalRotation;
            rightFoot.localRotation = authoredRightFootLocalRotation;
            leftToe.localRotation = authoredLeftToeLocalRotation;
            rightToe.localRotation = authoredRightToeLocalRotation;
            leftUpperArm.localRotation = authoredLeftUpperArmLocalRotation;
            rightUpperArm.localRotation = authoredRightUpperArmLocalRotation;
            leftForearm.localRotation = authoredLeftForearmLocalRotation;
            rightForearm.localRotation = authoredRightForearmLocalRotation;
            if (reactionLeftHand != null) reactionLeftHand.localRotation = authoredReactionLeftHand;
            if (reactionRightHand != null) reactionRightHand.localRotation = authoredReactionRightHand;
            ReactionSupportReachErrorMetres = 0f;
            ReactionLeftSoleGapMetres = ReactionRightSoleGapMetres = 0f;
            ReactionLeftPalmGapMetres = ReactionRightPalmGapMetres = 0f;
        }

        private int CountBoundBones()
        {
            var count = 0;
            if (pelvis != null) count++;
            if (leftThigh != null) count++;
            if (rightThigh != null) count++;
            if (leftShin != null) count++;
            if (rightShin != null) count++;
            if (leftFoot != null) count++;
            if (rightFoot != null) count++;
            if (leftToe != null) count++;
            if (rightToe != null) count++;
            if (leftUpperArm != null) count++;
            if (rightUpperArm != null) count++;
            if (leftForearm != null) count++;
            if (rightForearm != null) count++;
            return count;
        }

        private static void ValidateBone(Transform bone, Transform wrapper, string ownerName)
        {
            if (bone == null || !bone.IsChildOf(wrapper))
                throw new InvalidOperationException($"Living-person gait bone is outside its wrapper: {ownerName}");
        }

        private static void SetBoneRotation(Transform bone, Quaternion authored, Vector3 axis, float degrees)
        {
            bone.localRotation = authored * Quaternion.AngleAxis(degrees, axis);
        }
    }

    /// <summary>
    /// Bake-bound visual motion for a living-traffic wrapper. The coordinator drives the owning
    /// agent; this component has no Update loop and performs no hierarchy searches at runtime.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LivingTrafficMotionRig : MonoBehaviour
    {
        [SerializeField] private LivingTrafficMotionRigKind kind;
        [SerializeField] private Transform visualsRoot;
        [SerializeField] private Vector3 wrapperLocalForward = Vector3.forward;
        [SerializeField] private LivingTrafficWheelBinding[] wheelBindings = Array.Empty<LivingTrafficWheelBinding>();
        [SerializeField] private LivingTrafficHumanoidBinding humanoidBinding;
        [SerializeField] private LivingTrafficHumanClipPlayer humanClipPlayer;
        [SerializeField] private float groundSupportCorrectionMetres;
        [SerializeField, HideInInspector] private Vector3 authoredVisualsRootLocalPosition;
        [SerializeField, HideInInspector] private Quaternion authoredVisualsRootLocalRotation = Quaternion.identity;
        [SerializeField, HideInInspector] private Vector3 visualsRootLocalLeanAxis = Vector3.right;
        [SerializeField, HideInInspector] private bool authoredPoseCaptured;

        private float currentSteeringDegrees;
        private float gaitPhaseRadians;
        private float gaitBlend;
        private float activePersonPoseBlend;
        private bool initialized;
        private float wheelbaseMetres = 0.3f;

        public LivingTrafficMotionRigKind Kind => kind;
        public Transform VisualsRoot => visualsRoot;
        // Positive means the authored human renderer envelope stood below its actual
        // sole, so the bake lowered the visual pivot by this measured world distance.
        public float GroundSupportCorrectionMetres => groundSupportCorrectionMetres;
        public int WheelBindingCount => wheelBindings != null ? wheelBindings.Length : 0;
        internal float WheelbaseMetres => wheelbaseMetres;
        public int FrontWheelBindingCount
        {
            get
            {
                if (wheelBindings == null) return 0;
                var count = 0;
                for (var index = 0; index < wheelBindings.Length; index++)
                    if (wheelBindings[index] != null && wheelBindings[index].Steerable) count++;
                return count;
            }
        }
        public int HumanoidBoneBindingCount => humanoidBinding != null ? humanoidBinding.BoundBoneCount : 0;
        public float ReactionSupportReachErrorMetres => humanoidBinding != null ? humanoidBinding.ReactionSupportReachErrorMetres : 0f;
        public int ReactionSkinSupportPointCount => humanoidBinding != null ? humanoidBinding.ReactionSkinSupportPointCount : 0;
        public float ReactionLeftSoleGapMetres => humanoidBinding != null ? humanoidBinding.ReactionLeftSoleGapMetres : 0f;
        public float ReactionRightSoleGapMetres => humanoidBinding != null ? humanoidBinding.ReactionRightSoleGapMetres : 0f;
        public float ReactionLeftPalmGapMetres => humanoidBinding != null ? humanoidBinding.ReactionLeftPalmGapMetres : 0f;
        public float ReactionRightPalmGapMetres => humanoidBinding != null ? humanoidBinding.ReactionRightPalmGapMetres : 0f;

        public void ConfigureVehicle(
            LivingTrafficMotionRigKind vehicleKind,
            Transform existingVisualsRoot,
            Vector3 localForward,
            LivingTrafficWheelBinding[] configuredWheelBindings)
        {
            if (vehicleKind != LivingTrafficMotionRigKind.VehicleNativeWheels &&
                vehicleKind != LivingTrafficMotionRigKind.VehicleProxyWheels)
                throw new ArgumentOutOfRangeException(nameof(vehicleKind));
            kind = vehicleKind;
            visualsRoot = existingVisualsRoot;
            wrapperLocalForward = localForward;
            wheelBindings = configuredWheelBindings ?? throw new ArgumentNullException(nameof(configuredWheelBindings));
            humanoidBinding = null;
            groundSupportCorrectionMetres = 0f;
            CaptureAuthoredPose();
            initialized = false;
            if (Application.isPlaying) InitializeIfNeeded();
        }

        public void ConfigurePerson(
            Transform existingVisualsRoot,
            Vector3 localForward,
            LivingTrafficHumanoidBinding configuredHumanoidBinding,
            float measuredGroundSupportCorrectionMetres = 0f)
        {
            if (!float.IsFinite(measuredGroundSupportCorrectionMetres))
                throw new ArgumentOutOfRangeException(nameof(measuredGroundSupportCorrectionMetres));
            kind = LivingTrafficMotionRigKind.PersonHumanoid;
            visualsRoot = existingVisualsRoot;
            wrapperLocalForward = localForward;
            wheelBindings = Array.Empty<LivingTrafficWheelBinding>();
            humanoidBinding = configuredHumanoidBinding ?? throw new ArgumentNullException(nameof(configuredHumanoidBinding));
            groundSupportCorrectionMetres = measuredGroundSupportCorrectionMetres;
            CaptureAuthoredPose();
            initialized = false;
            if (Application.isPlaying) InitializeIfNeeded();
        }

        public void ConfigureLibraryLocomotion(LivingTrafficHumanClipPlayer player)
        {
            humanClipPlayer = player ?? throw new ArgumentNullException(nameof(player));
            humanClipPlayer.ValidateOrThrow();
        }

        public bool UsesLibraryLocomotionForWorkshop => HasLibraryLocomotionBinding;
        private bool HasLibraryLocomotionBinding => humanClipPlayer != null && humanClipPlayer.HasConfiguration;

        public double LibraryGaitPhase => humanClipPlayer != null ? humanClipPlayer.CyclePhase : 0;
        public float LibraryGaitWeight => humanClipPlayer != null ? humanClipPlayer.MovementWeight : 0;

        private void OnDestroy()
        {
            humanClipPlayer?.Dispose();
        }

        public Vector3 WorldPlanarForward(Quaternion wrapperRotation)
        {
            var localForward = wrapperLocalForward.normalized;
            if (kind == LivingTrafficMotionRigKind.PersonHumanoid)
            {
                // Remove only sub-0.006-degree import noise on cardinal facing.
                // Otherwise a nominally straight person creeps sideways into an
                // adjacent padded body plane and the continuous probe rejects it.
                if (Mathf.Abs(localForward.x) < 0.0001f && Mathf.Abs(localForward.z) > 0.9999f)
                    localForward = Vector3.forward * Mathf.Sign(localForward.z);
                else if (Mathf.Abs(localForward.z) < 0.0001f && Mathf.Abs(localForward.x) > 0.9999f)
                    localForward = Vector3.right * Mathf.Sign(localForward.x);
            }
            var forward = wrapperRotation * localForward;
            forward.y = 0f;
            return forward.sqrMagnitude > 0.000001f ? forward.normalized : Vector3.forward;
        }

        public void ValidateOrThrow(LivingTrafficRole role)
        {
            if (visualsRoot == null || !visualsRoot.IsChildOf(transform))
                throw new InvalidOperationException($"Living-traffic rig requires its wrapper visual root: {name}");
            if (!IsFinite(wrapperLocalForward) || wrapperLocalForward.sqrMagnitude < 0.5f)
                throw new InvalidOperationException($"Living-traffic rig has an invalid local forward: {name}");
            if (!float.IsFinite(groundSupportCorrectionMetres))
                throw new InvalidOperationException($"Living-traffic ground support correction is invalid: {name}");

            if (role == LivingTrafficRole.Vehicle)
            {
                if (kind != LivingTrafficMotionRigKind.VehicleNativeWheels &&
                    kind != LivingTrafficMotionRigKind.VehicleProxyWheels)
                    throw new InvalidOperationException($"Living vehicle has a non-vehicle motion rig: {name}");
                if (wheelBindings == null || wheelBindings.Length < 4)
                    throw new InvalidOperationException($"Living vehicle requires at least four wheel bindings: {name}");
                for (var index = 0; index < wheelBindings.Length; index++)
                {
                    if (wheelBindings[index] == null)
                        throw new InvalidOperationException($"Living vehicle has a null wheel binding: {name}");
                    wheelBindings[index].ValidateOrThrow(transform, name);
                }
                if (FrontWheelBindingCount < 2)
                    throw new InvalidOperationException($"Living vehicle requires two steerable front wheels: {name}");
                return;
            }

            if (role != LivingTrafficRole.Person || kind != LivingTrafficMotionRigKind.PersonHumanoid ||
                humanoidBinding == null)
                throw new InvalidOperationException($"Living person has a non-humanoid motion rig: {name}");
            humanoidBinding.ValidateOrThrow(transform, name);
            if (HasLibraryLocomotionBinding) humanClipPlayer.ValidateOrThrow();
        }

        internal void InitializeIfNeeded()
        {
            if (initialized) return;
            CaptureAuthoredPoseIfNeeded();
            if (wheelBindings != null && wheelBindings.Length > 0)
            {
                var forward = WorldPlanarForward(transform.rotation);
                var front = float.NegativeInfinity;
                var rear = float.PositiveInfinity;
                for (var index = 0; index < wheelBindings.Length; index++)
                {
                    var offset = Vector3.Dot(wheelBindings[index].WorldCentre - transform.position, forward);
                    front = Mathf.Max(front, offset);
                    rear = Mathf.Min(rear, offset);
                }
                wheelbaseMetres = Mathf.Max(0.3f, front - rear);
            }
            initialized = true;
            ResetVisualPose();
        }

        internal void ApplyVehicleVisuals(
            float signedLongitudinalDistanceMetres,
            float requestedSteeringDegrees,
            float planarSpeed,
            float fixedDeltaTime)
        {
            InitializeIfNeeded();
            if (kind == LivingTrafficMotionRigKind.PersonHumanoid) return;
            var targetSteering = planarSpeed > 0.08f
                ? Mathf.Clamp(requestedSteeringDegrees, -LivingTrafficProfile.VehicleMaximumFrontSteerDegrees,
                    LivingTrafficProfile.VehicleMaximumFrontSteerDegrees)
                : 0f;
            currentSteeringDegrees = Mathf.MoveTowards(
                currentSteeringDegrees,
                targetSteering,
                LivingTrafficProfile.VehicleSteeringSettleDegreesPerSecond * fixedDeltaTime);
            for (var index = 0; index < wheelBindings.Length; index++)
                wheelBindings[index].Apply(signedLongitudinalDistanceMetres, currentSteeringDegrees);
        }

        internal void ApplyPersonVisuals(
            float measuredPlanarDistanceMetres,
            float planarSpeed,
            float fleeSpeed,
            float fixedDeltaTime)
        {
            InitializeIfNeeded();
            if (kind != LivingTrafficMotionRigKind.PersonHumanoid) return;
            if (!HasLibraryLocomotionBinding)
            {
                activePersonPoseBlend = Mathf.MoveTowards(activePersonPoseBlend, 1f,
                    fixedDeltaTime / LivingTrafficProfile.PersonGaitBlendSeconds);
                if (float.IsFinite(measuredPlanarDistanceMetres) && measuredPlanarDistanceMetres > 0f)
                {
                    gaitPhaseRadians = Mathf.Repeat(
                        gaitPhaseRadians + measuredPlanarDistanceMetres / LivingTrafficProfile.PersonGaitCycleMetres *
                        Mathf.PI * 2f,
                        Mathf.PI * 2f);
                }

                var targetBlend = planarSpeed > LivingTrafficProfile.PersonMovingSpeedThreshold
                    ? Mathf.Clamp01(planarSpeed / Mathf.Max(0.1f, fleeSpeed * 0.65f))
                    : 0f;
                gaitBlend = Mathf.MoveTowards(
                    gaitBlend,
                    targetBlend,
                    fixedDeltaTime / LivingTrafficProfile.PersonGaitBlendSeconds);

                var bob = (1f - Mathf.Cos(gaitPhaseRadians * 2f)) * 0.5f *
                          LivingTrafficProfile.PersonGaitBobMetres * gaitBlend;
                var lean = LivingTrafficProfile.PersonGaitLeanDegrees *
                           Mathf.Clamp01(planarSpeed / Mathf.Max(0.1f, fleeSpeed)) * gaitBlend;
                visualsRoot.localPosition = authoredVisualsRootLocalPosition + Vector3.up * bob;
                visualsRoot.localRotation = authoredVisualsRootLocalRotation *
                                            Quaternion.AngleAxis(lean, visualsRootLocalLeanAxis);
                humanoidBinding.ApplyGait(gaitPhaseRadians, gaitBlend, activePersonPoseBlend);
                var workshopPose=GetComponent<Workshop.WorkshopPoseAnimation>();
                if(workshopPose!=null&&workshopPose.isActiveAndEnabled)workshopPose.SampleOwned(gaitPhaseRadians/(Mathf.PI*2f));
                return;
            }
            visualsRoot.localPosition = authoredVisualsRootLocalPosition;
            visualsRoot.localRotation = authoredVisualsRootLocalRotation;
            humanClipPlayer.Evaluate(measuredPlanarDistanceMetres, planarSpeed, fleeSpeed, fixedDeltaTime);
        }

        internal Vector3 PersonReactionCompactColliderSize(Vector3 original)
        {
            InitializeIfNeeded();
            return humanoidBinding != null ? humanoidBinding.CompactReactionColliderSize(original) : original;
        }

        internal void ApplyPersonReactionVisuals(LivingTrafficPersonReactionState state, float phase,
            Quaternion uprightRotation, float supportY, float crouchMetres = 0f, Collider vehicleSupport = null)
        {
            InitializeIfNeeded();
            if (kind != LivingTrafficMotionRigKind.PersonHumanoid || humanoidBinding == null) return;
            if (HasLibraryLocomotionBinding) humanClipPlayer.RestoreAuthoredSkeleton();
            else
            {
                gaitBlend = 0f;
                activePersonPoseBlend = 1f;
            }
            visualsRoot.localPosition = authoredVisualsRootLocalPosition;
            visualsRoot.localRotation = authoredVisualsRootLocalRotation;
            humanoidBinding.ApplyReactionPose(state, phase, uprightRotation, supportY, crouchMetres, vehicleSupport);
        }

        internal void HoldVisualPose()
        {
            // Capture owns the physical body. Freeze the existing visible pose,
            // clear animation drive, and defer authored restoration to full reset.
            currentSteeringDegrees = 0f;
            if (HasLibraryLocomotionBinding) humanClipPlayer.Suspend();
            else
            {
                gaitBlend = 0f;
                activePersonPoseBlend = 0f;
            }
        }

        internal void ResetVisualPose()
        {
            currentSteeringDegrees = 0f;
            if (HasLibraryLocomotionBinding) humanClipPlayer.Reset();
            else
            {
                gaitPhaseRadians = 0f;
                gaitBlend = 0f;
                activePersonPoseBlend = 0f;
            }
            if (!authoredPoseCaptured) return;
            visualsRoot.localPosition = authoredVisualsRootLocalPosition;
            visualsRoot.localRotation = authoredVisualsRootLocalRotation;
            if (wheelBindings != null)
            {
                for (var index = 0; index < wheelBindings.Length; index++)
                    wheelBindings[index]?.ResetVisualPose();
            }
            humanoidBinding?.ResetVisualPose();
        }

        private void CaptureAuthoredPoseIfNeeded()
        {
            if (authoredPoseCaptured)
            {
                if (wheelBindings != null)
                {
                    for (var index = 0; index < wheelBindings.Length; index++)
                        wheelBindings[index]?.EnsureAuthoredPoseCaptured();
                }
                humanoidBinding?.EnsureAuthoredPoseCaptured(transform, wrapperLocalForward);
                return;
            }
            CaptureAuthoredPose();
        }

        private void CaptureAuthoredPose()
        {
            if (visualsRoot == null) return;
            authoredVisualsRootLocalPosition = visualsRoot.localPosition;
            authoredVisualsRootLocalRotation = visualsRoot.localRotation;
            var worldForward = transform.TransformDirection(wrapperLocalForward.normalized);
            worldForward.y = 0f;
            if (worldForward.sqrMagnitude < 0.5f) worldForward = transform.forward;
            var worldRight = Vector3.Cross(Vector3.up, worldForward.normalized).normalized;
            visualsRootLocalLeanAxis = visualsRoot.InverseTransformDirection(worldRight).normalized;
            if (wheelBindings != null)
            {
                for (var index = 0; index < wheelBindings.Length; index++)
                    wheelBindings[index]?.CaptureAuthoredPose();
            }
            humanoidBinding?.CaptureAuthoredPose(transform, wrapperLocalForward);
            authoredPoseCaptured = true;
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
