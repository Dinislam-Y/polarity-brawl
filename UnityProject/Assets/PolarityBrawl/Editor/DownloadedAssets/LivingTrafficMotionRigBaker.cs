using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Runtime.DownloadedAssets;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    /// <summary>
    /// Deterministically serializes project-owned motion bindings. Runtime never infers bones or wheels by name.
    /// </summary>
    internal static class LivingTrafficMotionRigBaker
    {
        internal const string GeneratedAssetFolder =
            "Assets/PolarityBrawl/Art/Project/LivingTrafficMotion";
        internal const string ProxyTireMeshPath = GeneratedAssetFolder + "/PB_LTM_ProxyTire.asset";
        internal const string ProxySpokeMeshPath = GeneratedAssetFolder + "/PB_LTM_ProxySpoke.asset";
        internal const string ProxyTireMaterialPath = GeneratedAssetFolder + "/PB_LTM_ProxyTire.mat";
        internal const string ProxySpokeMaterialPath = GeneratedAssetFolder + "/PB_LTM_ProxySpoke.mat";

        private const float MinimumNativeWheelRadius = 0.005f;
        private const float MinimumProxyWheelRadius = 0.035f;
        private const float MaximumWheelRadius = 0.42f;
        private const float GeometryWeldMetres = 0.00001f;
        private const float ProxyHubRadiusFraction = 0.65f;

        private sealed class ProxyMeshGeometry
        {
            public Vector3[] vertices;
            public int[] triangles;
        }

        [Serializable]
        internal sealed class ProxyWheelFit
        {
            public Vector3 localForward;
            public ProxyWheelGeometry[] wheels;
        }

        [Serializable]
        internal sealed class ProxyWheelGeometry
        {
            // Vehicle frame: X right, Y up, Z forward. Geometry is in metres after
            // the existing source scale/grounding and before the wrapper's scene yaw.
            public Vector3 frameCentre;
            public float radiusMetres;
            public float tireWidthMetres;
        }

        [Serializable]
        internal sealed class HumanoidUpgradeResult
        {
            public string stableId;
            public string previousBindingDescription;
            public string currentBindingDescription;
            public float supportTopWorldY;
            public float soleBeforeWorldY;
            public float soleAfterWorldY;
            // Positive correction lowers the visual pivot; metadata is accumulated in world metres.
            public float appliedCorrectionMetres;
            public float previousCorrectionMetres;
            public float totalCorrectionMetres;
            public int boundBoneCount;
            public int gaitBoneCount;
            public int reactionHandBoneCount;
            public int skinRendererCount;
            public int skinSupportPointCount;
            public Vector3 wrapperLocalForward;
            public float restComparisonMaxErrorMetres;
            public float deformedComparisonMaxErrorMetres;
            public float comparisonMaxErrorMetres;
        }

        /// <summary>
        /// Rebind one existing person in Edit Mode. Scene ownership, invariant snapshots, save and receipts
        /// belong to the caller. No agent, world body, collider, source asset or wheel is created/reconfigured.
        /// </summary>
        internal static HumanoidUpgradeResult UpgradeExistingHumanoid(
            LivingTrafficAgent existingAgent, float supportTopWorldY)
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode,
                "Existing humanoid migration requires Edit Mode.");
            Require(existingAgent != null && existingAgent.Role == LivingTrafficRole.Person,
                "Existing humanoid migration requires an existing person agent.");
            Require(IsFinite(supportTopWorldY), "Humanoid support plane is non-finite.");
            var wrapper = existingAgent.gameObject;
            var rig = existingAgent.MotionRig;
            var pivot = existingAgent.VisualPivot;
            Require(wrapper.scene.IsValid() && wrapper.scene.isLoaded &&
                    wrapper.GetComponents<LivingTrafficAgent>().Length == 1 &&
                    wrapper.GetComponents<LivingTrafficMotionRig>().Length == 1 &&
                    wrapper.GetComponent<LivingTrafficMotionRig>() == rig && rig != null &&
                    rig.Kind == LivingTrafficMotionRigKind.PersonHumanoid,
                "Migration requires exactly the existing saved person agent/rig: " + wrapper.name);
            Require(pivot != null && pivot.parent == wrapper.transform && rig.VisualsRoot == pivot,
                "Existing rig VisualsRoot must be the agent's VisualPivot: " + wrapper.name);
            Require(existingAgent.CollectibleBody != null && existingAgent.CollectibleBody.gameObject == wrapper &&
                    !string.IsNullOrWhiteSpace(existingAgent.StableInstanceId) &&
                    existingAgent.Body != null && existingAgent.Body == wrapper.GetComponent<Rigidbody>() &&
                    wrapper.GetComponents<Collider>().Length == 1 && wrapper.GetComponent<BoxCollider>() != null,
                "Migration requires the original body/Rigidbody/BoxCollider graph: " + wrapper.name);
            var scale = wrapper.transform.lossyScale;
            Require(IsFinite(scale) && scale.x > 0f && scale.y > 0f && scale.z > 0f,
                "Existing human world scale must be finite and positive: " + wrapper.name);
            var sources = pivot.Cast<Transform>().Where(child => child.name == "SourceVisual").ToArray();
            Require(sources.Length == 1, "VisualPivot must have one existing SourceVisual child: " + wrapper.name);
            var source = sources[0];
            var marker = wrapper.GetComponent<DownloadedAssetPlacementMarker>();
            Require(marker != null && PrefabUtility.GetPrefabInstanceStatus(source.gameObject) == PrefabInstanceStatus.Connected &&
                    AssetDatabase.AssetPathToGUID(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(source.gameObject)) == marker.SourceGuid,
                "Existing human source must retain its connected marker-bound prefab: " + wrapper.name);

            var serializedRig = new SerializedObject(rig);
            var bindingProperty = serializedRig.FindProperty("humanoidBinding");
            Require(bindingProperty != null, "Existing rig has no serialized humanoid binding.");
            var handFields = new[] { "reactionLeftHand", "reactionRightHand", "reactionLeftHandEnd", "reactionRightHandEnd" };
            var previousHands = handFields.Count(field =>
                bindingProperty.FindPropertyRelative(field)?.objectReferenceValue != null);
            var result = new HumanoidUpgradeResult
            {
                stableId = existingAgent.StableInstanceId,
                supportTopWorldY = supportTopWorldY,
                previousCorrectionMetres = rig.GroundSupportCorrectionMetres,
                previousBindingDescription = "gait=" + rig.HumanoidBoneBindingCount + "; hands/end=" + previousHands +
                    "; skinPoints=" + rig.ReactionSkinSupportPointCount
            };
            Require(IsFinite(result.previousCorrectionMetres), "Existing human correction metadata is non-finite.");
            var boneNames = new[] { "spine", "thigh.L", "thigh.R", "shin.L", "shin.R", "foot.L", "foot.R",
                "toe.L", "toe.R", "upper_arm.L", "upper_arm.R", "forearm.L", "forearm.R",
                "hand.L", "hand.R", "hand.L_end", "hand.R_end" };
            var bones = boneNames.Select(name => FindUnique(source, name)).ToArray();
            Require(bones.Distinct().Count() == 17 && bones.All(bone => bone.IsChildOf(source)),
                "Existing human requires 17 distinct owned gait/hand/end bones: " + wrapper.name);
            var bindingFields = new[] { "pelvis", "leftThigh", "rightThigh", "leftShin", "rightShin",
                "leftFoot", "rightFoot", "leftToe", "rightToe", "leftUpperArm", "rightUpperArm",
                "leftForearm", "rightForearm", "reactionLeftHand", "reactionRightHand",
                "reactionLeftHandEnd", "reactionRightHandEnd" };
            var alreadyBound = bindingFields.Select((field, index) =>
                bindingProperty.FindPropertyRelative(field)?.objectReferenceValue == bones[index]).All(value => value);
            if (alreadyBound && rig.ReactionSkinSupportPointCount > 0 &&
                Mathf.Abs(MeasureHumanoidSoleWorldY(source) - supportTopWorldY) <= 0.000001f)
            {
                // Validate the actual saved geometry against a fresh independent bake, but never
                // recapture the rest pose: Transform quaternion setters can normalize by one ULP.
                rig.ValidateOrThrow(LivingTrafficRole.Person);
                var measuredGeometry = BakeReactionSkinGeometry(source, result);
                var bindingField = typeof(LivingTrafficMotionRig).GetField("humanoidBinding",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var geometryField = typeof(LivingTrafficHumanoidBinding).GetField("reactionSkinGeometry",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Require(bindingField != null && geometryField != null,
                    "Expected saved human binding/geometry fields are missing.");
                var savedGeometry = geometryField.GetValue(bindingField.GetValue(rig));
                Require(savedGeometry != null && JsonUtility.ToJson(savedGeometry) == JsonUtility.ToJson(measuredGeometry),
                    "Existing complete human skin geometry differs from the source bake: " + wrapper.name);
                result.wrapperLocalForward = MeasureHumanoidForward(wrapper.transform, source);
                result.soleBeforeWorldY = result.soleAfterWorldY = MeasureHumanoidSoleWorldY(source);
                result.totalCorrectionMetres = result.previousCorrectionMetres;
                result.gaitBoneCount = rig.HumanoidBoneBindingCount;
                result.reactionHandBoneCount = 4;
                result.boundBoneCount = 17;
                result.skinSupportPointCount = rig.ReactionSkinSupportPointCount;
                result.currentBindingDescription = result.previousBindingDescription;
                return result;
            }

            var savedPoses = pivot.GetComponentsInChildren<Transform>(true)
                .Select(item => new SerializedTransformPose(item)).ToArray();
            var reset = typeof(LivingTrafficMotionRig).GetMethod("ResetVisualPose",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);
            Require(reset != null && reset.ReturnType == typeof(void),
                "Expected parameterless LivingTrafficMotionRig.ResetVisualPose Editor preparation seam is missing.");
            try
            {
                reset.Invoke(rig, null);
                Require(savedPoses.All(pose => pose.MatchesCurrent(0.000001f)),
                    "Existing human must be saved in its authored rest pose before migration: " + wrapper.name);
            }
            catch (TargetInvocationException exception)
            {
                throw new InvalidOperationException("Existing human authored pose could not be restored: " + wrapper.name,
                    exception.InnerException ?? exception);
            }
            finally
            {
                foreach (var pose in savedPoses) pose.Restore();
            }

            var binding = BindHumanoid(source);
            result.wrapperLocalForward = MeasureHumanoidForward(wrapper.transform, source);
            result.soleBeforeWorldY = MeasureHumanoidSoleWorldY(source);
            result.appliedCorrectionMetres = GroundHumanoidVisuals(wrapper, pivot, source, supportTopWorldY);
            result.totalCorrectionMetres = result.previousCorrectionMetres + result.appliedCorrectionMetres;
            Require(IsFinite(result.totalCorrectionMetres), "Accumulated human correction is non-finite.");
            binding.ConfigureReactionSkinGeometry(BakeReactionSkinGeometry(source, result));
            var sourcePoses = source.GetComponentsInChildren<Transform>(true)
                .Select(item => new SerializedTransformPose(item)).ToArray();
            try { rig.ConfigurePerson(pivot, result.wrapperLocalForward, binding, result.totalCorrectionMetres); }
            finally
            {
                // CaptureAuthoredPose measures running arm axes in a temporary pose as well.
                foreach (var pose in sourcePoses) pose.Restore();
            }
            rig.ValidateOrThrow(LivingTrafficRole.Person);
            result.soleAfterWorldY = MeasureHumanoidSoleWorldY(source);
            Require(Mathf.Abs(result.soleAfterWorldY - supportTopWorldY) <= 0.001f,
                "Upgraded humanoid sole no longer agrees with the explicit support plane: " + wrapper.name);
            result.gaitBoneCount = rig.HumanoidBoneBindingCount;
            result.reactionHandBoneCount = 4;
            result.boundBoneCount = result.gaitBoneCount + result.reactionHandBoneCount;
            result.skinSupportPointCount = rig.ReactionSkinSupportPointCount;
            result.currentBindingDescription = "gait=" + result.gaitBoneCount + "; hands/end=4; skinPoints=" + result.skinSupportPointCount;
            Require(result.boundBoneCount == 17, "Upgraded human has an incomplete saved binding.");
            EditorUtility.SetDirty(rig);
            return result;
        }

        internal static RigBakeResult Configure(
            GameObject wrapper,
            Transform visualPivot,
            Transform sourceVisual,
            LivingTrafficRole role,
            string expectedVisualRig,
            Vector3 colliderDimensions,
            float maximumWheelRadius = MaximumWheelRadius)
        {
            Require(wrapper != null && visualPivot != null && sourceVisual != null,
                "Living-traffic rig requires a wrapper, VisualPivot, and SourceVisual.");
            Require(visualPivot.parent == wrapper.transform && sourceVisual.parent == visualPivot,
                "Living-traffic source hierarchy is not wrapper/VisualPivot/SourceVisual.");
            Require(wrapper.GetComponent<LivingTrafficMotionRig>() == null,
                "Living-traffic wrapper already has a motion rig: " + wrapper.name);

            var rig = wrapper.AddComponent<LivingTrafficMotionRig>();
            Transform motionVisuals = null;
            if (role == LivingTrafficRole.Person)
            {
                Require(expectedVisualRig == "humanoid",
                    "Person roster entry does not require the humanoid rig: " + wrapper.name);
                var binding = BindHumanoid(sourceVisual);
                var humanForward = MeasureHumanoidForward(wrapper.transform, sourceVisual);
                var groundSupportCorrection = GroundHumanoidVisuals(wrapper, visualPivot, sourceVisual);
                binding.ConfigureReactionSkinGeometry(BakeReactionSkinGeometry(sourceVisual));
                rig.ConfigurePerson(visualPivot, humanForward, binding, groundSupportCorrection);
                HumanLibraryLocomotionBaker.Configure(rig, sourceVisual);
            }
            else if (expectedVisualRig == "native_wheels")
            {
                var wheels = BindNativeWheels(wrapper.transform, sourceVisual,maximumWheelRadius);
                rig.ConfigureVehicle(LivingTrafficMotionRigKind.VehicleNativeWheels,
                    visualPivot, Vector3.forward, wheels);
            }
            else
            {
                Require(expectedVisualRig == "proxy_wheels",
                    "Unknown vehicle visual-rig authority: " + expectedVisualRig);
                var result = CreateProxyWheels(wrapper.transform, sourceVisual, colliderDimensions,maximumWheelRadius);
                motionVisuals = result.motionVisuals;
                rig.ConfigureVehicle(LivingTrafficMotionRigKind.VehicleProxyWheels,
                    visualPivot, result.localForward, result.bindings);
            }

            rig.ValidateOrThrow(role);
            EditorUtility.SetDirty(rig);
            return new RigBakeResult(rig, expectedVisualRig, motionVisuals);
        }

        private static LivingTrafficWheelBinding[] BindNativeWheels(
            Transform wrapper,
            Transform sourceVisual,float maximumWheelRadius=MaximumWheelRadius)
        {
            var wheels = sourceVisual.GetComponentsInChildren<Transform>(true)
                .Where(item => item != sourceVisual && IsWheelName(item.name) &&
                               item.GetComponents<Renderer>().Any(renderer =>
                                   renderer != null && !(renderer is ParticleSystemRenderer)))
                .OrderBy(item => RelativePath(sourceVisual, item), StringComparer.Ordinal)
                .ToArray();
            Require(wheels.Length >= 4 && wheels.Length <= 12 && wheels.Length % 2 == 0,
                $"Native-wheel vehicle {sourceVisual.name} exposes {wheels.Length} direct wheel renderers; " +
                "expected an even road-vehicle set between 4 and 12.");

            var localZ = wheels.Select(item => wrapper.InverseTransformPoint(item.position).z).ToArray();
            var axleSplit = (localZ.Min() + localZ.Max()) * 0.5f;
            var bindings = new LivingTrafficWheelBinding[wheels.Length];
            for (var index = 0; index < wheels.Length; index++)
            {
                var wheel = wheels[index];
                var directRenderers = wheel.GetComponents<Renderer>()
                    .Where(item => item != null && !(item is ParticleSystemRenderer)).ToArray();
                var wheelBounds = NativeBoundsInWrapper(wrapper, directRenderers);
                var radius = wheelBounds.extents.y;
                Require(radius >= MinimumNativeWheelRadius && radius <= maximumWheelRadius && IsFinite(radius),
                    $"Native wheel radius {radius:R} is outside the production range: {RelativePath(sourceVisual, wheel)}");
                var localRollAxis = wheel.InverseTransformDirection(wrapper.right).normalized;
                var localSteeringAxis = wheel.InverseTransformDirection(wrapper.up).normalized;
                Require(IsFinite(localRollAxis) && IsFinite(localSteeringAxis) &&
                        localRollAxis.sqrMagnitude > 0.99f && localSteeringAxis.sqrMagnitude > 0.99f,
                    "Native wheel axes are non-finite: " + RelativePath(sourceVisual, wheel));
                bindings[index] = new LivingTrafficWheelBinding(
                    wheel, wheel, localRollAxis, localSteeringAxis, radius,
                    // Some native sources also render an entire axle under "front wheels".
                    // It rolls about X but cannot steer as one rigid left/right assembly.
                    localZ[index] > axleSplit && wheelBounds.size.x < radius * 1.5f, 1f,
                    wheel.InverseTransformPoint(wrapper.TransformPoint(wheelBounds.center)));
            }
            var frontBindingCount = bindings.Count(item => item.Steerable);
            Require(frontBindingCount >= 2 && frontBindingCount < bindings.Length,
                "Native-wheel vehicle does not expose distinct front and rear axle bindings: " + sourceVisual.name);
            return bindings;
        }

        private static Bounds NativeBoundsInWrapper(Transform wrapper, Renderer[] renderers)
        {
            var result = default(Bounds);
            var initialized = false;
            foreach (var renderer in renderers)
            {
                var local = renderer.localBounds;
                var toWrapper = wrapper.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                for (var corner = 0; corner < 8; corner++)
                {
                    var sign = new Vector3((corner & 1) == 0 ? -1f : 1f,
                        (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
                    var point = toWrapper.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, sign));
                    if (!initialized) { result = new Bounds(point, Vector3.zero); initialized = true; }
                    else result.Encapsulate(point);
                }
            }
            return result;
        }

        private static LivingTrafficHumanoidBinding BindHumanoid(Transform sourceVisual)
        {
            var binding = new LivingTrafficHumanoidBinding(
                FindUnique(sourceVisual, "spine"),
                FindUnique(sourceVisual, "thigh.L"),
                FindUnique(sourceVisual, "thigh.R"),
                FindUnique(sourceVisual, "shin.L"),
                FindUnique(sourceVisual, "shin.R"),
                FindUnique(sourceVisual, "foot.L"),
                FindUnique(sourceVisual, "foot.R"),
                FindUnique(sourceVisual, "toe.L"),
                FindUnique(sourceVisual, "toe.R"),
                FindUnique(sourceVisual, "upper_arm.L"),
                FindUnique(sourceVisual, "upper_arm.R"),
                FindUnique(sourceVisual, "forearm.L"),
                FindUnique(sourceVisual, "forearm.R"));
            binding.ConfigureReactionHands(FindUnique(sourceVisual, "hand.L"), FindUnique(sourceVisual, "hand.R"),
                FindUnique(sourceVisual, "hand.L_end"), FindUnique(sourceVisual, "hand.R_end"));
            return binding;
        }

        private static LivingTrafficReactionSkinGeometry BakeReactionSkinGeometry(
            Transform sourceVisual, HumanoidUpgradeResult measurements = null)
        {
            var skins = sourceVisual.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(item => item.enabled && item.gameObject.activeInHierarchy && item.sharedMesh != null).ToArray();
            Require(skins.Length == 1, "Human support bake expects the exact one-skin Floreswa model: " + sourceVisual.name);
            if (measurements != null) measurements.skinRendererCount = skins.Length;
            var skin = skins[0];
            var mesh = skin.sharedMesh;
            Require(mesh.blendShapeCount == 0, "Human support binding requires the unmodified Floreswa skin without blend shapes.");
            // Editor bake is outside the game/render loop, where imported mesh
            // read access is allowed even when its runtime Read/Write flag is off.
            // Do not alter the vendor importer or make a runtime-readable copy.
            var vertices = mesh.vertices;
            var weights = mesh.boneWeights;
            var bindPoses = mesh.bindposes;
            var bones = skin.bones;
            Require(vertices.Length > 0 && weights.Length == vertices.Length && bones.Length == bindPoses.Length,
                "Human support mesh has incomplete vertex weights or bind poses: " + sourceVisual.name);
            var feet = new[] { FindUnique(sourceVisual, "foot.L"), FindUnique(sourceVisual, "foot.R") };
            var hands = new[] { FindUnique(sourceVisual, "hand.L"), FindUnique(sourceVisual, "hand.R") };
            var thighs = new[] { FindUnique(sourceVisual, "thigh.L"), FindUnique(sourceVisual, "thigh.R") };
            var arms = new[] { FindUnique(sourceVisual, "upper_arm.L"), FindUnique(sourceVisual, "upper_arm.R") };
            var supportBones = new[] { feet[0], feet[1], hands[0], hands[1], thighs[0], thighs[1] };
            var modelName = sourceVisual.parent.parent.name + "/" + mesh.name;
            var selected = new List<LivingTrafficReactionSkinGeometry.Vertex>();
            var originalIndices = new List<int>();
            var uniqueVertices = new Dictionary<(Vector3, BoneWeight), int>();
            var groups = supportBones.Select(_ => new List<int>()).ToArray();
            var belongs = new bool[supportBones.Length];
            var wrapper = sourceVisual.parent.parent;
            var boxCentre = wrapper.GetComponent<BoxCollider>().center;
            var coreExtents = Vector3.zero;
            var coreCount = 0;
            var snapshot = new Mesh();
            try
            {
                skin.BakeMesh(snapshot, true);
                var rendered = snapshot.vertices;
                Require(rendered.Length == vertices.Length, "Human skin snapshot vertex order changed.");
                for (var index = 0; index < rendered.Length; index++)
                {
                    var worldPoint = skin.localToWorldMatrix.MultiplyPoint3x4(rendered[index]);
                    var limbWeight = WeightUnderBone(weights[index], bones, thighs[0]) +
                        WeightUnderBone(weights[index], bones, thighs[1]) +
                        WeightUnderBone(weights[index], bones, arms[0]) +
                        WeightUnderBone(weights[index], bones, arms[1]);
                    if (limbWeight < 0.501f)
                    {
                        // Chest, pelvis, neck and head must fit the compact body's
                        // physical depth in any fall direction. Exclude articulated
                        // limbs; their entire skin is handled by the bounded IK.
                        var local = wrapper.InverseTransformPoint(worldPoint) - boxCentre;
                        coreExtents = Vector3.Max(coreExtents, new Vector3(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z)));
                        coreCount++;
                    }
                    var selectedByAnyArea = false;
                    for (var area = 0; area < supportBones.Length; area++)
                    {
                        // Import bind weights identify anatomy independently of
                        // mesh pivot, source scale or the authored hand spread.
                        // Keep the complete predominantly foot/toe or hand skin,
                        // including its edge vertices for tilted support poses.
                        belongs[area] = WeightUnderBone(weights[index], bones, supportBones[area]) >= 0.499f;
                        selectedByAnyArea |= belongs[area];
                    }
                    if (!selectedByAnyArea) continue;
                    var weight = weights[index];
                    var sum = weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3;
                    Require(Mathf.Abs(sum - 1f) <= 0.001f, "Human support vertex has non-normalized skin weights.");
                    // Flat normals and UV seams duplicate many imported vertices.
                    // Identical bind position AND all weights have exactly the same
                    // deformed position. Keep that point once without dropping any
                    // distinct sole/palm geometry or relaxing the solver bound.
                    if (!uniqueVertices.TryGetValue((vertices[index], weight), out var selectedIndex))
                    {
                        selectedIndex = selected.Count;
                        uniqueVertices.Add((vertices[index], weight), selectedIndex);
                        selected.Add(new LivingTrafficReactionSkinGeometry.Vertex(vertices[index], weight));
                        originalIndices.Add(index);
                    }
                    for (var area = 0; area < groups.Length; area++)
                        if (belongs[area] && !groups[area].Contains(selectedIndex)) groups[area].Add(selectedIndex);
                }
                var counts = " leftSole=" + groups[0].Count + " rightSole=" + groups[1].Count +
                    " leftPalm=" + groups[2].Count + " rightPalm=" + groups[3].Count +
                    " leftLeg=" + groups[4].Count + " rightLeg=" + groups[5].Count;
                Debug.Log("PB_REACTION_SKIN_SELECTION " + modelName + counts);
                Require(groups.All(group => group.Count >= 3), "Human support bake must find both soles and both palms: " + modelName + counts);
                Require(coreCount >= 3 && coreExtents.x > 0f && coreExtents.z > 0f,
                    "Human support bake must measure the central torso/head envelope: " + modelName);
                var geometry = new LivingTrafficReactionSkinGeometry(bones, bindPoses, selected.ToArray(),
                    groups.Select(group => new LivingTrafficReactionSkinGeometry.Area(group.ToArray())).ToArray(), coreExtents);
                geometry.RefreshMatrices();
                for (var index = 0; index < originalIndices.Count; index++)
                {
                    var actual = skin.localToWorldMatrix.MultiplyPoint3x4(rendered[originalIndices[index]]);
                    var calculated = geometry.WorldPoint(index);
                    var error = Vector3.Distance(calculated, actual);
                    if (measurements != null)
                        measurements.restComparisonMaxErrorMetres = Mathf.Max(measurements.restComparisonMaxErrorMetres, error);
                    Require(error <= 0.001f,
                        "Weighted human support point disagrees with actual BakeMesh: " + modelName +
                        " vertex=" + originalIndices[index] + " calculated=" + calculated.ToString("R") +
                        " actual=" + actual.ToString("R") + " skinScale=" + skin.transform.lossyScale.ToString("R") +
                        " renderer=" + skin.transform.position.ToString("R") + " raw=" + vertices[originalIndices[index]].ToString("R"));
                }
                // The comparison is repeated in a genuinely deformed bone pose so
                // a coincident rest point cannot conceal a bad bind-space formula.
                var leftShin = FindUnique(sourceVisual, "shin.L");
                var leftArm = FindUnique(sourceVisual, "forearm.L");
                var oldShin = leftShin.localRotation;
                var oldArm = leftArm.localRotation;
                var savedShin = new SerializedTransformPose(leftShin);
                var savedArm = new SerializedTransformPose(leftArm);
                try
                {
                    leftShin.localRotation = oldShin * Quaternion.Euler(23f, 7f, -5f);
                    leftArm.localRotation = oldArm * Quaternion.Euler(-31f, 11f, 9f);
                    skin.BakeMesh(snapshot, true); rendered = snapshot.vertices;
                    geometry.RefreshMatrices();
                    for (var index = 0; index < originalIndices.Count; index++)
                    {
                        var error = Vector3.Distance(geometry.WorldPoint(index), skin.localToWorldMatrix.MultiplyPoint3x4(rendered[originalIndices[index]]));
                        if (measurements != null)
                            measurements.deformedComparisonMaxErrorMetres = Mathf.Max(measurements.deformedComparisonMaxErrorMetres, error);
                        Require(error <= 0.001f,
                            "Deformed human support point disagrees with actual BakeMesh: " + sourceVisual.name);
                    }
                }
                finally { savedShin.Restore(); savedArm.Restore(); }
                geometry.RefreshMatrices();
                if (measurements != null)
                    measurements.comparisonMaxErrorMetres = Mathf.Max(measurements.restComparisonMaxErrorMetres,
                        measurements.deformedComparisonMaxErrorMetres);
                Debug.Log("PB_REACTION_SKIN_SUPPORT " + modelName + " points=" + selected.Count + counts +
                    " coreHalfExtents=" + coreExtents.ToString("R"));
                return geometry;
            }
            finally { UnityEngine.Object.DestroyImmediate(snapshot); }
        }

        private sealed class SerializedTransformPose
        {
            private static readonly string[] Fields = { "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z",
                "m_LocalRotation.x", "m_LocalRotation.y", "m_LocalRotation.z", "m_LocalRotation.w",
                "m_LocalScale.x", "m_LocalScale.y", "m_LocalScale.z" };
            private readonly Transform target;
            private readonly float[] values;

            internal SerializedTransformPose(Transform target)
            {
                this.target = target;
                var serialized = new SerializedObject(target);
                values = Fields.Select(field => serialized.FindProperty(field).floatValue).ToArray();
            }

            internal bool MatchesCurrent(float maximumDifference)
            {
                var serialized = new SerializedObject(target);
                return Fields.Select((field, index) =>
                    Mathf.Abs(serialized.FindProperty(field).floatValue - values[index]) <= maximumDifference).All(value => value);
            }

            internal void Restore()
            {
                var serialized = new SerializedObject(target);
                var changed = false;
                for (var index = 0; index < Fields.Length; index++)
                {
                    var property = serialized.FindProperty(Fields[index]);
                    if (property.floatValue.Equals(values[index])) continue;
                    property.floatValue = values[index];
                    changed = true;
                }
                if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static float WeightUnderBone(BoneWeight weight, Transform[] bones, Transform ancestor)
        {
            var result = 0f;
            if (weight.weight0 > 0f && bones[weight.boneIndex0].IsChildOf(ancestor)) result += weight.weight0;
            if (weight.weight1 > 0f && bones[weight.boneIndex1].IsChildOf(ancestor)) result += weight.weight1;
            if (weight.weight2 > 0f && bones[weight.boneIndex2].IsChildOf(ancestor)) result += weight.weight2;
            if (weight.weight3 > 0f && bones[weight.boneIndex3].IsChildOf(ancestor)) result += weight.weight3;
            return result;
        }

        private static float GroundHumanoidVisuals(
            GameObject wrapper, Transform visualPivot, Transform sourceVisual, float? explicitSupportWorldY = null)
        {
            var box = wrapper.GetComponent<BoxCollider>();
            Require(box != null, "Humanoid grounding requires the existing wrapper collider: " + wrapper.name);
            Physics.SyncTransforms();
            var supportY = explicitSupportWorldY ?? box.bounds.min.y;
            Require(IsFinite(supportY), "Humanoid visual support plane is non-finite.");
            var soleY = MeasureHumanoidSoleWorldY(sourceVisual);
            var correction = soleY - supportY;
            Require(IsFinite(correction) && Mathf.Abs(correction) < box.bounds.size.y * 0.5f,
                "Humanoid visible sole is implausibly far from its authored support: " + wrapper.name);
            if (Mathf.Abs(correction) <= 0.000001f) correction = 0f;

            // The imported skin's localBounds is a culling envelope, not the visible
            // bottom of its shoes. Keep collision/capture dimensions and lower only
            // the project-owned visual pivot before the rig captures its rest pose.
            // Convert the measured world residual through the actual parent scale once.
            // Fresh Configure records this correction; in-place migration accumulates it separately.
            if (correction != 0f)
                visualPivot.localPosition -= visualPivot.parent.InverseTransformVector(Vector3.up * correction);
            Physics.SyncTransforms();
            Require(Mathf.Abs(MeasureHumanoidSoleWorldY(sourceVisual) - supportY) <= 0.001f,
                "Humanoid rendered sole did not reach its collider support plane: " + wrapper.name);
            EditorUtility.SetDirty(visualPivot);
            return correction;
        }

        internal static float MeasureHumanoidSoleWorldY(Transform sourceVisual)
        {
            var skins = sourceVisual.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(item => item.enabled && item.gameObject.activeInHierarchy && item.sharedMesh != null)
                .ToArray();
            Require(skins.Length > 0, "Humanoid source has no active skinned geometry: " + sourceVisual.name);
            var minimumY = float.PositiveInfinity;
            var snapshot = new Mesh();
            try
            {
                foreach (var skin in skins)
                {
                    snapshot.Clear();
                    // Unity 6000.3 BakeMesh(true) compensates renderer scale.
                    // Apply the matrix actually used for rendering exactly once.
                    // false already includes scale and would apply it twice here.
                    skin.BakeMesh(snapshot, true);
                    var vertices = snapshot.vertices;
                    Require(vertices.Length > 0, "Humanoid baked mesh is empty: " + sourceVisual.name);
                    foreach (var vertex in vertices)
                    {
                        var point = skin.localToWorldMatrix.MultiplyPoint3x4(vertex);
                        Require(IsFinite(point), "Humanoid baked sole geometry is non-finite: " + sourceVisual.name);
                        minimumY = Mathf.Min(minimumY, point.y);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(snapshot);
            }
            Require(IsFinite(minimumY), "Humanoid rendered support cannot be measured: " + sourceVisual.name);
            return minimumY;
        }

        private static Vector3 MeasureHumanoidForward(Transform wrapper, Transform sourceVisual)
        {
            var left = FindUnique(sourceVisual, "toe.L").position - FindUnique(sourceVisual, "foot.L").position;
            var right = FindUnique(sourceVisual, "toe.R").position - FindUnique(sourceVisual, "foot.R").position;
            left.y = 0f;
            right.y = 0f;
            Require(left.sqrMagnitude > 0.00001f && right.sqrMagnitude > 0.00001f,
                "Humanoid feet do not establish a finite planar facing direction: " + sourceVisual.name);
            var forward = (left.normalized + right.normalized).normalized;
            Require(IsFinite(forward) && forward.sqrMagnitude > 0.99f &&
                    Vector3.Dot(left.normalized, forward) > 0.5f &&
                    Vector3.Dot(right.normalized, forward) > 0.5f,
                "Humanoid feet disagree about forward direction: " + sourceVisual.name);
            var localForward = wrapper.InverseTransformDirection(forward).normalized;
            Require(Vector3.Dot(localForward, Vector3.forward) > 0.98f,
                "Frozen Floreswa source facing changed; inspect its authored face/toes before rebaking: " +
                sourceVisual.name);
            return localForward;
        }

        private static Transform FindUnique(Transform root, string exactName)
        {
            var matches = root.GetComponentsInChildren<Transform>(true)
                .Where(item => item.name == exactName).ToArray();
            Require(matches.Length == 1,
                $"Humanoid source {root.name} has {matches.Length} transforms named {exactName}; expected one.");
            return matches[0];
        }

        private static ProxyWheelResult CreateProxyWheels(
            Transform wrapper, Transform sourceVisual, Vector3 dimensions,float maximumWheelRadius)
        {
            Require(IsFinite(dimensions) && dimensions.x > 0f && dimensions.y > 0f && dimensions.z > 0f,
                "Proxy-wheel collider dimensions are invalid: " + wrapper.name);
            var fit = FitProxyWheels(wrapper, sourceVisual,maximumWheelRadius);
            var assets = EnsureProxyAssets();
            var motionVisualsObject = new GameObject("MotionVisuals");
            var motionVisuals = motionVisualsObject.transform;
            motionVisuals.SetParent(wrapper, false);
            var bindings = new LivingTrafficWheelBinding[fit.wheels.Length];
            var frameRotation = Quaternion.LookRotation(fit.localForward, Vector3.up);
            for (var index = 0; index < bindings.Length; index++)
            {
                var axle = index / 2;
                var axleName = axle == 0 ? "F" : axle == bindings.Length / 2 - 1 ? "R" : "M" + axle;
                bindings[index] = CreateProxyWheel(motionVisuals,
                    axleName + (index % 2 == 0 ? "L" : "R"),
                    frameRotation, fit.wheels[index], axle == 0, assets);
            }
            return new ProxyWheelResult(motionVisuals, bindings, fit.localForward);
        }

        private static LivingTrafficWheelBinding CreateProxyWheel(
            Transform parent,
            string suffix,
            Quaternion frameRotation,
            ProxyWheelGeometry geometry,
            bool steerable,
            ProxyAssets assets)
        {
            // The original tire remains intact. A shallow hub sits on its measured outer
            // face; only the visible hub is smaller, never the rolling radius used by motion.
            var radius = geometry.radiusMetres;
            var hubRadius = radius * ProxyHubRadiusFraction;
            var width = Mathf.Clamp(radius * 0.06f, 0.005f, 0.012f);
            var steeringPivot = new GameObject("Steer_" + suffix).transform;
            steeringPivot.SetParent(parent, false);
            steeringPivot.localPosition = frameRotation * geometry.frameCentre;
            steeringPivot.localRotation = frameRotation;

            var wheelRoll = new GameObject("Wheel_" + suffix).transform;
            wheelRoll.SetParent(steeringPivot, false);
            wheelRoll.localPosition = new Vector3(Mathf.Sign(geometry.frameCentre.x) *
                (geometry.tireWidthMetres * 0.5f + width * 0.5f + 0.0007f), 0f, 0f);
            AddMeshVisual(wheelRoll, "Tire", assets.tireMesh, assets.tireMaterial,
                new Vector3(width, hubRadius, hubRadius));
            AddMeshVisual(wheelRoll, "Spoke", assets.spokeMesh, assets.spokeMaterial,
                new Vector3(width * 1.12f, hubRadius * 0.17f, hubRadius * 1.25f));
            return new LivingTrafficWheelBinding(wheelRoll, steeringPivot,
                Vector3.right, Vector3.up, radius, steerable, 1f);
        }

        internal static ProxyWheelFit FitProxyWheels(Transform wrapper, Transform sourceVisual,float maximumWheelRadius=MaximumWheelRadius)
        {
            var marker = wrapper.GetComponent<DownloadedAssetPlacementMarker>();
            Require(marker != null && LivingTrafficBakeContract.TryGetBySourceGuid(marker.SourceGuid,
                        out var roster, out _) && LivingTrafficBakeContract.ExpectedVisualRig(roster) == "proxy_wheels",
                "Proxy-wheel fit requires a frozen source identity: " + wrapper.name);
            Require(AssetDatabase.AssetPathToGUID(
                        PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(sourceVisual.gameObject)) == marker.SourceGuid,
                "Proxy-wheel source does not match its frozen marker: " + wrapper.name);

            // The three Skyden cars are authored along +X: the hood, grille and headlights
            // occupy that end. Other frozen proxy sources face +Z. This is GUID-bound bake
            // authority, not a runtime name or longest-dimension guess.
            var localForward = ProxyLocalForward(marker.SourceGuid);
            var frameRotation = Quaternion.LookRotation(localForward, Vector3.up);
            var toFrame = Matrix4x4.Rotate(Quaternion.Inverse(frameRotation)) * wrapper.worldToLocalMatrix;
            var filters = sourceVisual.GetComponentsInChildren<MeshFilter>(true)
                .Where(item => item.sharedMesh != null)
                .OrderBy(item => RelativePath(sourceVisual, item.transform), StringComparer.Ordinal).ToArray();
            Require(filters.Length > 0, "Proxy-wheel source exposes no readable geometry: " + wrapper.name);
            var meshes = filters.Select(filter => new ProxyMeshGeometry
            {
                vertices = filter.sharedMesh.vertices.Select(
                    (toFrame * filter.transform.localToWorldMatrix).MultiplyPoint3x4).ToArray(),
                triangles = filter.sharedMesh.triangles
            }).ToArray();
            var supportY = meshes.SelectMany(item => item.vertices).Min(item => item.y);
            var wheels = new List<ProxyWheelGeometry>();
            foreach (var mesh in meshes)
            foreach (var component in WeldedComponents(mesh.vertices, mesh.triangles))
            {
                if (TryFitWheelComponent(component, supportY, out var wheel,maximumWheelRadius)) wheels.Add(wheel);
            }

            var expectedCount = ExpectedProxyWheelCount(marker.SourceGuid);
            Require(wheels.Count == expectedCount,
                $"Source geometry exposes {wheels.Count} grounded circular wheel components; " +
                $"expected {expectedCount} for {wrapper.name}. Refusing a collider-dimension fallback.");
            wheels.Sort((left, right) => right.frameCentre.z.CompareTo(left.frameCentre.z));
            for (var index = 0; index < wheels.Count; index += 2)
            {
                var first = wheels[index];
                var second = wheels[index + 1];
                Require(Mathf.Abs(first.frameCentre.z - second.frameCentre.z) <= 0.002f &&
                        Mathf.Abs(first.frameCentre.y - second.frameCentre.y) <= 0.002f &&
                        Mathf.Abs(first.radiusMetres - second.radiusMetres) <= 0.002f &&
                        first.frameCentre.x * second.frameCentre.x < 0f,
                    "Proxy-wheel geometry does not expose a matched left/right axle: " + wrapper.name);
                if (first.frameCentre.x > second.frameCentre.x)
                {
                    wheels[index] = second;
                    wheels[index + 1] = first;
                }
                if (index > 0)
                    Require(wheels[index - 2].frameCentre.z - wheels[index].frameCentre.z >
                            wheels[index - 2].radiusMetres + wheels[index].radiusMetres,
                        "Proxy-wheel axle geometry overlaps or is ambiguous: " + wrapper.name);
            }
            return new ProxyWheelFit { localForward = localForward, wheels = wheels.ToArray() };
        }

        private static Vector3 ProxyLocalForward(string sourceGuid)
        {
            switch (sourceGuid)
            {
                case "163210dddc5038c469594285e970e3f0": // Skyden Car 1
                case "097f938ab30dad44eb0996f9121199a9": // Skyden Car 2
                case "7de8886ae0ce24341aa407c8e3ec460a": // Skyden Car 3
                    return Vector3.right;
                default:
                    return Vector3.forward;
            }
        }

        private static int ExpectedProxyWheelCount(string sourceGuid)
        {
            switch (sourceGuid)
            {
                case "979de0ac65f6d2b48a89e9088986637f": // Container colors 1/2/3
                case "6fa2aa0a1d56aba4a8884471618de9e4":
                case "d20839e362efa3d4baa3d2ce1b4f2df4":
                case "cffe1734bc43bcb47b6433ebca05c04c": // Truck colors 1/2/3
                case "e218686c5655fad46a02ebfb004972ee":
                case "993432d7809c9bf489a5a96006618fef":
                    return 6;
                default:
                    return 4;
            }
        }

        private static IEnumerable<Vector3[]> WeldedComponents(Vector3[] vertices, int[] triangles)
        {
            // Imported flat shading duplicates vertices along normals/UV seams. Welding
            // coincident positions reconnects each original tire without touching the asset.
            var parents = Enumerable.Range(0, vertices.Length).ToArray();
            var positions = new Dictionary<Vector3Int, int>();
            for (var index = 0; index < vertices.Length; index++)
            {
                var vertex = vertices[index];
                var key = new Vector3Int(Mathf.RoundToInt(vertex.x / GeometryWeldMetres),
                    Mathf.RoundToInt(vertex.y / GeometryWeldMetres),
                    Mathf.RoundToInt(vertex.z / GeometryWeldMetres));
                if (positions.TryGetValue(key, out var other)) JoinComponents(parents, index, other);
                else positions.Add(key, index);
            }
            for (var index = 0; index < triangles.Length; index += 3)
            {
                JoinComponents(parents, triangles[index], triangles[index + 1]);
                JoinComponents(parents, triangles[index], triangles[index + 2]);
            }
            var groups = new SortedDictionary<int, List<Vector3>>();
            for (var index = 0; index < vertices.Length; index++)
            {
                var root = ComponentRoot(parents, index);
                if (!groups.TryGetValue(root, out var group))
                    groups.Add(root, group = new List<Vector3>());
                group.Add(vertices[index]);
            }
            return groups.Values.Select(group => group.ToArray());
        }

        private static int ComponentRoot(int[] parents, int index)
        {
            while (parents[index] != index)
            {
                parents[index] = parents[parents[index]];
                index = parents[index];
            }
            return index;
        }

        private static void JoinComponents(int[] parents, int left, int right)
        {
            parents[ComponentRoot(parents, left)] = ComponentRoot(parents, right);
        }

        private static bool TryFitWheelComponent(
            Vector3[] component, float supportY, out ProxyWheelGeometry wheel,float maximumWheelRadius=MaximumWheelRadius)
        {
            wheel = null;
            if (component.Length < 24) return false;
            var bounds = new Bounds(component[0], Vector3.zero);
            foreach (var vertex in component) bounds.Encapsulate(vertex);
            var radius = Mathf.Max(bounds.extents.y, bounds.extents.z);
            if (!IsFinite(bounds.center) || !IsFinite(bounds.size) ||
                radius < MinimumProxyWheelRadius || radius > maximumWheelRadius ||
                Mathf.Abs(bounds.size.y - bounds.size.z) > radius * 0.02f ||
                bounds.size.x < radius * 0.15f || bounds.size.x > radius * 1.2f ||
                Mathf.Abs(bounds.min.y - supportY) > Mathf.Max(0.002f, radius * 0.02f) ||
                Mathf.Abs(bounds.center.x) < bounds.size.x) return false;

            // Bounds alone could select a square decal or body panel. A tire must fit inside
            // its measured circle and reach the circumference in every angular octant.
            var circumferenceMask = 0;
            foreach (var vertex in component)
            {
                var offset = vertex - bounds.center;
                var distance = Mathf.Sqrt(offset.y * offset.y + offset.z * offset.z);
                if (distance > radius * 1.02f) return false;
                if (distance < radius * 0.92f) continue;
                var turn = Mathf.Repeat(Mathf.Atan2(offset.z, offset.y) / (Mathf.PI * 2f), 1f);
                circumferenceMask |= 1 << (Mathf.FloorToInt(turn * 8f) % 8);
            }
            if (circumferenceMask != 255) return false;
            wheel = new ProxyWheelGeometry
            {
                frameCentre = bounds.center,
                radiusMetres = radius,
                tireWidthMetres = bounds.size.x
            };
            return true;
        }

        private static void AddMeshVisual(
            Transform parent,
            string name,
            Mesh mesh,
            Material material,
            Vector3 scale)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent, false);
            child.transform.localScale = scale;
            var filter = child.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
        }

        private static ProxyAssets EnsureProxyAssets()
        {
            EnsureFolder(GeneratedAssetFolder);
            var tireMesh = AssetDatabase.LoadAssetAtPath<Mesh>(ProxyTireMeshPath);
            if (tireMesh == null)
            {
                tireMesh = CreateUnitCylinder(12);
                tireMesh.name = "PB_LTM_ProxyTire";
                AssetDatabase.CreateAsset(tireMesh, ProxyTireMeshPath);
            }
            var spokeMesh = AssetDatabase.LoadAssetAtPath<Mesh>(ProxySpokeMeshPath);
            if (spokeMesh == null)
            {
                spokeMesh = CreateUnitBox();
                spokeMesh.name = "PB_LTM_ProxySpoke";
                AssetDatabase.CreateAsset(spokeMesh, ProxySpokeMeshPath);
            }
            var tireMaterial = GetOrCreateMaterial(ProxyTireMaterialPath,
                new Color(0.045f, 0.055f, 0.065f, 1f), 0.02f, 0.24f);
            var spokeMaterial = GetOrCreateMaterial(ProxySpokeMaterialPath,
                new Color(0.78f, 0.69f, 0.48f, 1f), 0.08f, 0.32f);
            return new ProxyAssets(tireMesh, spokeMesh, tireMaterial, spokeMaterial);
        }

        private static Material GetOrCreateMaterial(
            string path,
            Color color,
            float metallic,
            float smoothness)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null, "Universal Render Pipeline/Lit shader is unavailable.");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = System.IO.Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Mesh CreateUnitCylinder(int sides)
        {
            var vertices = new List<Vector3>(sides * 2 + 2);
            for (var side = 0; side < sides; side++)
            {
                var angle = side * Mathf.PI * 2f / sides;
                var y = Mathf.Cos(angle);
                var z = Mathf.Sin(angle);
                vertices.Add(new Vector3(-0.5f, y, z));
                vertices.Add(new Vector3(0.5f, y, z));
            }
            var leftCentre = vertices.Count;
            vertices.Add(new Vector3(-0.5f, 0f, 0f));
            var rightCentre = vertices.Count;
            vertices.Add(new Vector3(0.5f, 0f, 0f));
            var triangles = new List<int>(sides * 12);
            for (var side = 0; side < sides; side++)
            {
                var next = (side + 1) % sides;
                var left = side * 2;
                var right = left + 1;
                var nextLeft = next * 2;
                var nextRight = nextLeft + 1;
                triangles.Add(left); triangles.Add(nextLeft); triangles.Add(right);
                triangles.Add(right); triangles.Add(nextLeft); triangles.Add(nextRight);
                triangles.Add(leftCentre); triangles.Add(nextLeft); triangles.Add(left);
                triangles.Add(rightCentre); triangles.Add(right); triangles.Add(nextRight);
            }
            var mesh = new Mesh { vertices = vertices.ToArray(), triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateUnitBox()
        {
            var vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, 0.5f, -0.5f), new Vector3(-0.5f, 0.5f, -0.5f),
                new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f),
                new Vector3(0.5f, 0.5f, 0.5f), new Vector3(-0.5f, 0.5f, 0.5f)
            };
            var triangles = new[]
            {
                0, 2, 1, 0, 3, 2, 1, 2, 6, 1, 6, 5,
                5, 6, 7, 5, 7, 4, 4, 7, 3, 4, 3, 0,
                3, 7, 6, 3, 6, 2, 4, 0, 1, 4, 1, 5
            };
            var mesh = new Mesh { vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static bool IsWheelName(string name) =>
            name.IndexOf("wheel", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("tire", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("tyre", StringComparison.OrdinalIgnoreCase) >= 0;

        private static string RelativePath(Transform root, Transform item)
        {
            var parts = new Stack<string>();
            while (item != null && item != root)
            {
                parts.Push(item.name);
                item = item.parent;
            }
            Require(item == root, "Motion binding is outside SourceVisual.");
            return string.Join("/", parts);
        }

        private static void EnsureFolder(string folder)
        {
            var parts = folder.Split('/');
            var current = parts[0];
            for (var index = 1; index < parts.Length; index++)
            {
                var next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[index]);
                current = next;
            }
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(Vector3 value) =>
            IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal readonly struct RigBakeResult
        {
            internal readonly LivingTrafficMotionRig rig;
            internal readonly string visualRig;
            internal readonly Transform motionVisuals;

            internal RigBakeResult(LivingTrafficMotionRig rig, string visualRig, Transform motionVisuals)
            {
                this.rig = rig;
                this.visualRig = visualRig;
                this.motionVisuals = motionVisuals;
            }
        }

        private readonly struct ProxyWheelResult
        {
            internal readonly Transform motionVisuals;
            internal readonly LivingTrafficWheelBinding[] bindings;
            internal readonly Vector3 localForward;

            internal ProxyWheelResult(
                Transform motionVisuals, LivingTrafficWheelBinding[] bindings, Vector3 localForward)
            {
                this.motionVisuals = motionVisuals;
                this.bindings = bindings;
                this.localForward = localForward;
            }
        }

        private readonly struct ProxyAssets
        {
            internal readonly Mesh tireMesh;
            internal readonly Mesh spokeMesh;
            internal readonly Material tireMaterial;
            internal readonly Material spokeMaterial;

            internal ProxyAssets(Mesh tireMesh, Mesh spokeMesh, Material tireMaterial, Material spokeMaterial)
            {
                this.tireMesh = tireMesh;
                this.spokeMesh = spokeMesh;
                this.tireMaterial = tireMaterial;
                this.spokeMaterial = spokeMaterial;
            }
        }
    }
}
