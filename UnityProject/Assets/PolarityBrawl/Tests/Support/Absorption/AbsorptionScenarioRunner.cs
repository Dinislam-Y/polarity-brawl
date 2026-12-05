using System.Collections;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>
    /// Bounded, condition-based drivers and waits shared by every absorption
    /// scenario. Everything here uses the public production input seam
    /// (move-intent override) or the editor validation seams used purely for
    /// fixture arrangement.
    /// </summary>
    public static class AbsorptionScenarioRunner
    {
        private static readonly WaitForFixedUpdate Fixed = new WaitForFixedUpdate();

        /// <summary>Yield <paramref name="steps"/> fixed steps, polling the observer each step.</summary>
        public static IEnumerator SettleFixed(int steps, AbsorptionLifecycleObserver observer = null)
        {
            for (var i = 0; i < steps; i++)
            {
                yield return Fixed;
                observer?.Poll();
            }
        }

        /// <summary>Bounded wait until <paramref name="condition"/> or the fixed-time deadline.</summary>
        public static IEnumerator WaitUntil(System.Func<bool> condition, float timeoutSeconds,
            string failureReason, AbsorptionLifecycleObserver observer = null,
            AbsorptionTrajectoryRecorder recorder = null, RuntimeCollectibleBody observed = null,
            PolarityArenaSession session = null, float solidRadius = 0f, string supportState = null)
        {
            var deadline = Time.fixedTime + timeoutSeconds;
            while (Time.fixedTime < deadline)
            {
                yield return Fixed;
                observer?.Poll();
                if (recorder != null && observed != null && session != null)
                    recorder.Observe(observed, session,
                        observed.gameObject.activeInHierarchy
                            ? AbsorptionGeometryOracle.VisibleBounds(observed)
                            : new Bounds(observed.Body.position, Vector3.zero),
                        solidRadius, supportState);
                if (condition()) yield break;
            }
            Assert.Fail($"bounded wait expired after {timeoutSeconds:F1}s: {failureReason}");
        }

        /// <summary>Bounded fixed-step window that must NOT satisfy <paramref name="forbidden"/>.</summary>
        public static IEnumerator AssertWindow(System.Func<string> forbidden, int fixedSteps,
            AbsorptionLifecycleObserver observer = null,
            AbsorptionTrajectoryRecorder recorder = null, RuntimeCollectibleBody observed = null,
            PolarityArenaSession session = null, float solidRadius = 0f, string supportState = null)
        {
            for (var i = 0; i < fixedSteps; i++)
            {
                yield return Fixed;
                observer?.Poll();
                if (recorder != null && observed != null && session != null)
                    recorder.Observe(observed, session,
                        observed.gameObject.activeInHierarchy
                            ? AbsorptionGeometryOracle.VisibleBounds(observed)
                            : new Bounds(observed.Body.position, Vector3.zero),
                        solidRadius, supportState);
                var violation = forbidden();
                if (violation != null)
                    Assert.Fail($"forbidden condition at fixed step {i}: {violation}");
            }
        }

        /// <summary>Fixture authority: settle the target alone on the support surface.</summary>
        public static void PlaceOnFloor(RuntimeCollectibleBody target, Vector3 position)
        {
            target.Body.position = target.transform.position = position;
            Physics.SyncTransforms();
            target.Body.position += Vector3.up * (.12f - target.WorldBounds.min.y);
            target.transform.position = target.Body.position;
            target.Body.linearVelocity = target.Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
        }

        /// <summary>Fixture authority: disable every collectible except the target.</summary>
        public static void IsolateTarget(PolarityArenaSession session, RuntimeCollectibleBody target)
        {
            foreach (var body in session.CollectibleBodies)
                if (body != target) body.gameObject.SetActive(false);
        }

        /// <summary>
        /// Fixture authority: set the visible opening to an exact diameter, compensating
        /// for the validation seam's saved-diameter parameter (same convention as the
        /// existing absorption tests).
        /// </summary>
        public static void SetOpeningDiameter(PolarityArenaSession session, float openingMetres)
        {
            session.SetApertureDiameterForValidation(
                openingMetres * session.SavedVisualDiameterForValidation / session.VisibleOpeningDiameter);
            Assert.That(session.VisibleOpeningDiameter, Is.EqualTo(openingMetres).Within(0.001f),
                $"fixture opening request {openingMetres:R} produced {session.VisibleOpeningDiameter:R}.");
        }

        /// <summary>Fixture authority: park the aperture at an exact position.</summary>
        public static void ParkAperture(PolarityArenaSession session, Vector2 xz)
        {
            session.SetAperturePositionForValidation(xz);
        }

        /// <summary>
        /// Ordinary movement seam: issue a move intent toward the body's visible
        /// centre — the same input a player produces, so observable-phase aperture
        /// motion goes through the production motor, not the teleport seam.
        /// </summary>
        public static void TrackBodyWithIntent(PolarityArenaSession session,
            RuntimeCollectibleBody body)
        {
            var centre = AbsorptionGeometryOracle.VisibleBounds(body).center;
            var delta = new Vector2(centre.x - session.AperturePosition.x,
                centre.z - session.AperturePosition.z);
            session.SetMoveIntentOverride(delta.magnitude > .04f
                ? delta.normalized : Vector2.zero);
        }

        /// <summary>
        /// Ordinary movement seam: drive the aperture to a destination with bounded
        /// move-intent steps. Used for the observable-phase departures the spec
        /// requires to travel the same path as gameplay input.
        /// </summary>
        public static IEnumerator DriveApertureTo(PolarityArenaSession session,
            Vector2 destinationXZ, float timeoutSeconds,
            AbsorptionLifecycleObserver observer = null,
            AbsorptionTrajectoryRecorder recorder = null,
            RuntimeCollectibleBody observed = null,
            float solidRadius = 0f, string supportState = null)
        {
            var deadline = Time.fixedTime + timeoutSeconds;
            while (Time.fixedTime < deadline)
            {
                var current = new Vector2(session.AperturePosition.x,
                    session.AperturePosition.z);
                var delta = destinationXZ - current;
                if (delta.magnitude <= .15f) break;
                session.SetMoveIntentOverride(delta.normalized);
                yield return Fixed;
                observer?.Poll();
                if (recorder != null && observed != null)
                    recorder.Observe(observed, session,
                        observed.gameObject.activeInHierarchy
                            ? AbsorptionGeometryOracle.VisibleBounds(observed)
                            : new Bounds(observed.Body.position, Vector3.zero),
                        solidRadius, supportState);
            }
            session.SetMoveIntentOverride(Vector2.zero);
            var final = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
            Assert.That(Vector2.Distance(final, destinationXZ), Is.LessThanOrEqualTo(.5f),
                $"aperture never reached {destinationXZ}; stopped at {final}.");
        }

        /// <summary>Fixture authority: rotate the target to an exact yaw.</summary>
        public static void SetYaw(RuntimeCollectibleBody body, float yawDegrees)
        {
            var rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            body.Body.rotation = rotation;
            body.transform.rotation = rotation;
            body.Body.linearVelocity = body.Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
        }
    }
}
