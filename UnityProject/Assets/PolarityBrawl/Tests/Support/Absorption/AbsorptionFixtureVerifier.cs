using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>Immutable fixture contract: what a scenario requires to be proven before mechanics.</summary>
    public sealed class AbsorptionFixtureContract
    {
        public string ScenarioId;
        public string ScenePath;
        public string StableId;
        public string Family;
        public float? RequiredYawDegrees;
        public Vector2? RequiredOffsetXZ;
        public bool RequireProxyNegativeControl;
        public float MinimumVisibleVertices = 4;

        public static AbsorptionFixtureContract Body(string scenario, string scene, string stableId,
            string family)
        {
            return new AbsorptionFixtureContract
            {
                ScenarioId = scenario,
                ScenePath = scene,
                StableId = stableId,
                Family = family
            };
        }
    }

    /// <summary>
    /// Proves a fixture contract against the live production session before any
    /// mechanic is asserted. Every failure is reported as a bad fixture, never as
    /// a gameplay verdict.
    /// </summary>
    public sealed class AbsorptionFixtureVerifier
    {
        public sealed class Proof
        {
            public RuntimeCollectibleBody Body;
            public Bounds VisibleBounds;
            public List<Vector3> VisiblePoints;
            public float SolidRadius;
            public float SurfaceSectionRadius;
            public Vector3 CentreOfMass;
            public int SupportPointCount;
            public bool CentreSupported;
            public int Generation;
            public float RequiredCaptureDiameter;
            public float BroadProxyDiameter;
            public bool ProxyRejectsOpening;
            public float ApertureRadius;
            public float SurfaceY;
            public float YawDegrees;
            public Vector2 OffsetXZ;
            public string ScenePath;
            public string SceneGuid;

            public string ToJson()
            {
                var c = CultureInfo.InvariantCulture;
                var b = new StringBuilder(512);
                b.Append('{');
                b.Append("\"scene\":\"").Append(ScenePath ?? string.Empty).Append("\",");
                b.Append("\"sceneGuid\":\"").Append(SceneGuid ?? string.Empty).Append("\",");
                b.Append("\"stableId\":\"").Append(Body.StableInstanceId).Append("\",");
                b.Append("\"generation\":").Append(Generation).Append(',');
                b.Append("\"state\":\"").Append(Body.State).Append("\",");
                b.Append("\"visibleVertices\":").Append(VisiblePoints.Count).Append(',');
                b.AppendFormat(c, "\"visibleBoundsMin\":[{0:R},{1:R},{2:R}],",
                    VisibleBounds.min.x, VisibleBounds.min.y, VisibleBounds.min.z);
                b.AppendFormat(c, "\"visibleBoundsMax\":[{0:R},{1:R},{2:R}],",
                    VisibleBounds.max.x, VisibleBounds.max.y, VisibleBounds.max.z);
                b.AppendFormat(c, "\"solidRadius\":{0:R},", SolidRadius);
                b.AppendFormat(c, "\"surfaceSectionRadius\":{0:R},", SurfaceSectionRadius);
                b.AppendFormat(c, "\"centreOfMass\":[{0:R},{1:R},{2:R}],",
                    CentreOfMass.x, CentreOfMass.y, CentreOfMass.z);
                b.Append("\"supportPoints\":").Append(SupportPointCount).Append(',');
                b.Append("\"centreSupported\":").Append(CentreSupported ? "true" : "false").Append(',');
                b.AppendFormat(c, "\"requiredCaptureDiameter\":{0:R},", RequiredCaptureDiameter);
                b.AppendFormat(c, "\"broadProxyDiameter\":{0:R},", BroadProxyDiameter);
                b.Append("\"proxyRejectsOpening\":").Append(ProxyRejectsOpening ? "true" : "false").Append(',');
                b.AppendFormat(c, "\"apertureRadius\":{0:R},", ApertureRadius);
                b.AppendFormat(c, "\"surfaceY\":{0:R},", SurfaceY);
                b.AppendFormat(c, "\"yawDegrees\":{0:R},", YawDegrees);
                b.AppendFormat(c, "\"offsetXZ\":[{0:R},{1:R}]", OffsetXZ.x, OffsetXZ.y);
                b.Append('}');
                return b.ToString();
            }
        }

        private static string SceneGuidOf(string scenePath)
        {
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.AssetPathToGUID(scenePath);
#else
            return string.Empty;
#endif
        }

        /// <summary>
        /// Verify the contract. Asserts bad-fixture conditions with names; returns a Proof
        /// populated for evidence writing.
        /// </summary>
        public Proof Verify(PolarityArenaSession session, AbsorptionFixtureContract contract,
            float apertureRadius, float surfaceY)
        {
            Assert.That(session, Is.Not.Null, $"{contract.ScenarioId}: no production session.");
            Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path,
                Is.EqualTo(contract.ScenePath),
                $"bad fixture {contract.ScenarioId}: active scene is not the contracted " +
                $"{contract.ScenePath}.");
            var body = FindBody(session, contract);
            Assert.That(body.gameObject.activeInHierarchy, Is.True,
                $"bad fixture {contract.ScenarioId}: {contract.StableId} is inactive.");
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded),
                $"bad fixture {contract.ScenarioId}: {contract.StableId} starts {body.State}, expected Grounded.");
            Assert.That(string.IsNullOrEmpty(body.StableInstanceId), Is.False,
                $"bad fixture {contract.ScenarioId}: missing stable id.");

            var points = AbsorptionGeometryOracle.VisiblePoints(body);
            Assert.That(points.Count, Is.GreaterThanOrEqualTo((int)contract.MinimumVisibleVertices),
                $"bad fixture {contract.ScenarioId}: {contract.StableId} has {points.Count} rendered vertices.");

            var bounds = AbsorptionGeometryOracle.VisibleBounds(body);
            Assert.That(Vector3.Distance(body.VisibleWorldBounds.size, bounds.size), Is.LessThan(0.005f),
                $"bad fixture {contract.ScenarioId}: production VisibleWorldBounds disagrees with the oracle.");

            var position = body.Body.position;
            var pivot = new Vector2(position.x, position.z);
            var proof = new Proof
            {
                Body = body,
                VisibleBounds = bounds,
                VisiblePoints = points,
                SolidRadius = AbsorptionGeometryOracle.SolidRadius(points, pivot),
                CentreOfMass = body.Body.worldCenterOfMass,
                Generation = body.Generation,
                RequiredCaptureDiameter = body.RequiredCaptureDiameter,
                BroadProxyDiameter = body.PlacementClearanceRadius * 2f,
                ApertureRadius = apertureRadius,
                SurfaceY = surfaceY,
                YawDegrees = contract.RequiredYawDegrees ?? 0f,
                OffsetXZ = contract.RequiredOffsetXZ ?? Vector2.zero,
                ScenePath = contract.ScenePath,
                SceneGuid = SceneGuidOf(contract.ScenePath)
            };
            proof.SurfaceSectionRadius =
                AbsorptionGeometryOracle.SurfaceSectionRadius(points, pivot, surfaceY);

            var supports = body.CaptureSurfaceSupportPoints(
                new Vector3(pivot.x, surfaceY, pivot.y), apertureRadius, surfaceY,
                out var centreSupported);
            proof.SupportPointCount = supports?.Length ?? 0;
            proof.CentreSupported = centreSupported;

            if (contract.RequireProxyNegativeControl)
                Assert.That(proof.BroadProxyDiameter, Is.GreaterThan(2f * proof.SolidRadius),
                    $"bad fixture {contract.ScenarioId}: {contract.StableId} proxy diameter " +
                    $"{proof.BroadProxyDiameter:R} must exceed the measured solid diameter " +
                    $"{2f * proof.SolidRadius:R} for the proxy-negative control.");

            if (contract.RequiredYawDegrees.HasValue)
            {
                var expected = Quaternion.Euler(0f, contract.RequiredYawDegrees.Value, 0f);
                Assert.That(Quaternion.Angle(body.Body.rotation, expected), Is.LessThan(0.5f),
                    $"bad fixture {contract.ScenarioId}: {contract.StableId} yaw is not " +
                    $"{contract.RequiredYawDegrees.Value}.");
            }

            return proof;
        }

        private static RuntimeCollectibleBody FindBody(PolarityArenaSession session,
            AbsorptionFixtureContract contract)
        {
            // "name:<substring>" selectors pick the first roster body whose
            // GameObject name contains the substring (used for authored families
            // that carry no single stable id, e.g. house/plane).
            if (contract.StableId != null && contract.StableId.StartsWith("name:"))
            {
                var needle = contract.StableId.Substring(5).ToLowerInvariant();
                foreach (var body in session.CollectibleBodies)
                    if (body.name.ToLowerInvariant().Contains(needle))
                        return body;
                Assert.Fail($"bad fixture {contract.ScenarioId}: no roster body name " +
                            $"contains '{needle}'.");
            }
            foreach (var body in session.CollectibleBodies)
                if (body.StableInstanceId == contract.StableId)
                    return body;
            Assert.Fail($"bad fixture {contract.ScenarioId}: {contract.StableId} is not in the " +
                        "production session roster.");
            return null;
        }
    }
}
