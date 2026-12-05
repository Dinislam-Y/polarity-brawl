#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Developer input, not an acceptance result. Use the real saved roster,
    // existing collider/rig/motor and actual collision-triggered reaction.
    public sealed partial class MotionRepairIndependentScenarios
    {
        private LivingTrafficAgent roofCarrier;
        private StreamWriter roofContactTrace, roofSupportTrace;
        private bool roofInterventionSent, roofSupportLossRecorded, roofGenerationComplete;
        private float roofInterventionAt = -1f;
        private int roofInitialGeneration;
        private Vector3 roofMoveStartPosition;
        private bool roofMoveSpeedReached, roofMoveDepartureReached;
        private float roofMoveMaximumSpeed, roofMoveMaximumProgress;
        private float roofMoveSpeedReachedAt = -1f;
        private Vector3 roofSpawnPosition, roofOriginalBoxSize, roofOriginalBoxCenter, roofAuthoredScale;
        private Quaternion roofSpawnRotation;
        private readonly Collider[] roofRevealOverlaps = new Collider[32];
        private bool IsHumanRoofScenario => Scenario == "contact-human-roof" ||
            Scenario == "contact-human-roof-move" || Scenario == "contact-human-roof-capture" ||
            Scenario == "contact-human-roof-generation" || Scenario == "contact-human-roof-disable";

        private void PrepareHumanRoofFixture(LivingTrafficAgent person, LivingTrafficAgent[] cars)
        {
            roofCarrier = cars.OrderByDescending(a => LongHalf(a)).First();
            contactPrimaryCar = cars.Where(a => a != roofCarrier).OrderBy(a => LongHalf(a)).First();
            participants = new[] { person, roofCarrier, contactPrimaryCar };
            contactPerson = person;
            Place(roofCarrier, Vector3.zero, 0f);
            Physics.SyncTransforms();
            var roof = roofCarrier.GetComponent<BoxCollider>();
            var roofY = roof.bounds.max.y;
            roofInitialGeneration = roofCarrier.CollectibleBody.Generation;
            roofSpawnPosition = roofCarrier.Body.position; roofSpawnRotation = roofCarrier.Body.rotation;
            roofOriginalBoxSize = roof.size; roofOriginalBoxCenter = roof.center;
            roofAuthoredScale = roofCarrier.CollectibleBody.AuthoredLocalScale;
            var startZ = -Mathf.Min(.65f, LongHalf(roofCarrier) * .25f);
            // Place's normal +5mm support offset gives 30mm total clear air here.
            // A real side strike then topples the person onto the actual bus roof.
            Place(person, new Vector3(0f, roofY + .025f, startZ), 0f);
            var gap = LongHalf(contactPrimaryCar) + LongHalf(person) + .03f;
            Place(contactPrimaryCar, new Vector3(0f, roofY + .025f, startZ - gap), 0f);
            var humanBox = person.GetComponent<BoxCollider>();
            var desired = humanBox.transform.TransformPoint(humanBox.center) -
                Vector3.forward * (Support(person, Vector3.forward) + LongHalf(contactPrimaryCar) + .03f);
            CentreSpawnedCar(contactPrimaryCar, desired);
            contactPrimaryCar.Body.linearVelocity = Vector3.forward * 4f;
            Physics.SyncTransforms();
            // Existing common initial-overlap checks run immediately after this.
            var path = Path.Combine(Path.GetDirectoryName(((FileStream)trace.BaseStream).Name), "roof-contacts.csv");
            roofContactTrace = new StreamWriter(path) { AutoFlush = true };
            roofContactTrace.WriteLine("time,fixedTime,kind,personId,otherId,otherName,otherCollider,otherRigidbody,otherCaptureState,otherGeneration," +
                "pointX,pointY,pointZ,normalX,normalY,normalZ,separation,relativePointX,relativePointY,relativePointZ," +
                "otherTopY,otherSpeed,otherAngularSpeed,personTilt,personAngularSpeed,reactionState,hasGroundSupport,supportAge,supportY,contactCount,reason");
            roofSupportTrace = new StreamWriter(Path.Combine(Path.GetDirectoryName(path), "roof-support-state.csv")) { AutoFlush = true };
            roofSupportTrace.WriteLine("time,fixedTime,tick,sampleKind,scenario,inputSent,inputAt,carrierId,carrierGeneration,initialCarrierGeneration," +
                "carrierState,carrierReveal,carrierEligible,carrierActive,carrierColliderEnabled,carrierKinematic,carrierSpeed,carrierAngularSpeed," +
                "personId,personGeneration,personCaptureState,reactionState,reactionPhase,hasGroundSupport,hasVehicleSupport,supportCollider," +
                "supportAge,supportY,contactNormalY,contactSeparation,boxSizeX,boxSizeY,boxSizeZ,boxCenterX,boxCenterY,boxCenterZ," +
                "personX,personY,personZ,personVx,personVy,personVz,tilt,grewThisMotorTick,growthWithoutSupport");
            var observer = person.gameObject.AddComponent<MotionRepairHumanRoofContacts>();
            observer.Driver = this;
            Event("HUMAN_ROOF_INPUT carrier=" + roofCarrier.StableInstanceId + " roofY=" + F(roofY) +
                " personBottomY=" + F(humanBox.bounds.min.y) + " striker=" + contactPrimaryCar.StableInstanceId +
                " strikerBottomY=" + F(contactPrimaryCar.GetComponent<BoxCollider>().bounds.min.y) +
                " gap=0.03 initialStrikeSpeed=4; no post-setup pose/velocity assignment, no RequestImpact/state/support injection");
        }

        private void TickHumanRoofInputMotors()
        {
            TickHumanRoofNegativeInput();
            SampleHumanRoofSupport("BEFORE_MOTOR");
            var box = contactPerson.GetComponent<BoxCollider>();
            var beforeSize = box.size;
            // Commands only: no state, transform, velocity or constraint injection.
            // The carrier leaves through the same production acceleration/motor path.
            foreach (var actor in participants)
            {
                if (!actor.gameObject.activeInHierarchy) continue;
                Prepare.Invoke(actor, new object[] { Time.fixedTime });
                // Both real drivers accelerate after the witnessed get-up starts.
                // A stopped striker resting on the bus adds load and can apply its
                // production brake through contact; r1 did not produce departure.
                var speed = actor.Role == LivingTrafficRole.Vehicle && roofInterventionSent &&
                    Scenario.EndsWith("-move", StringComparison.Ordinal) ? actor.Profile.CruiseSpeed : 0f;
                Decision.Invoke(actor, new object[] { Vector3.forward, speed, Time.fixedDeltaTime });
                Motor.Invoke(actor, new object[] { Time.fixedDeltaTime, true });
            }
            var grew = box.size.x > beforeSize.x + .00001f || box.size.y > beforeSize.y + .00001f ||
                box.size.z > beforeSize.z + .00001f;
            SampleHumanRoofSupport("AFTER_MOTOR", grew);
            var reaction = contactPerson.PersonReaction;
            if (roofInterventionSent && !roofSupportLossRecorded && reaction != null && !reaction.HasVehicleSupport)
            {
                roofSupportLossRecorded = true;
                Event("ROOF_VEHICLE_SUPPORT_REVOKED delay=" + F(Elapsed - roofInterventionAt) +
                    " personState=" + reaction.State + " hasAnySupport=" + reaction.HasGroundSupport +
                    " carrierState=" + roofCarrier.CollectibleBody.State + " generation=" + roofCarrier.CollectibleBody.Generation);
            }
        }

        private void TickHumanRoofNegativeInput()
        {
            var reaction = contactPerson.PersonReaction;
            var body = roofCarrier.CollectibleBody;
            // Trigger only after the real collision, supported Down and actual start
            // of GettingUp; the identical positive fixture must first reach this state.
            if (!roofInterventionSent && Scenario != "contact-human-roof" && reaction != null &&
                reaction.State == LivingTrafficPersonReactionState.GettingUp && reaction.Phase >= .10f && reaction.HasVehicleSupport)
            {
                SampleShapeObservations("BEFORE_ROOF_INPUT"); SampleHumanRoofSupport("BEFORE_INPUT");
                roofInterventionSent = true; roofInterventionAt = Elapsed;
                roofMoveStartPosition = roofCarrier.Body.position;
                Event("ROOF_NEGATIVE_INPUT scenario=" + Scenario + " actualReaction=" + reaction.State +
                    " actualPhase=" + F(reaction.Phase) + " freshVehicleSupport=" + reaction.HasVehicleSupport);
                if (Scenario.EndsWith("-disable", StringComparison.Ordinal))
                {
                    roofCarrier.gameObject.SetActive(false);
                    SampleHumanRoofSupport("AFTER_CARRIER_GAMEOBJECT_DISABLE");
                    Event("ROOF_CARRIER_GAMEOBJECT_DISABLED; actual collider removed from physics; no person state assignment");
                }
                if (Scenario.EndsWith("-capture", StringComparison.Ordinal) || Scenario.EndsWith("-generation", StringComparison.Ordinal))
                {
                    // This is an explicitly scoped legal lifecycle input. It does not
                    // claim real aperture crossing, score or the production capture path.
                    body.TransitionTo(CaptureLifecycleState.RimContact, Time.fixedTime);
                    SampleHumanRoofSupport("AFTER_CARRIER_RIM");
                    body.TransitionTo(CaptureLifecycleState.Falling, Time.fixedTime);
                    SampleHumanRoofSupport("AFTER_CARRIER_FALLING");
                    Event("ROOF_LEGAL_CARRIER_LIFECYCLE_INPUT; coverage excludes physical aperture capture and score");
                    if (Scenario.EndsWith("-generation", StringComparison.Ordinal))
                    {
                        body.TransitionTo(CaptureLifecycleState.CaptureCommitted, Time.fixedTime);
                        body.Pool(Time.fixedTime); SampleHumanRoofSupport("AFTER_CARRIER_POOL");
                        body.BeginReveal(body.Generation + 1, Time.fixedTime, .5f);
                        SampleHumanRoofSupport("AFTER_CARRIER_BEGIN_REVEAL");
                    }
                }
                SampleHumanRoofSupport("AFTER_INPUT"); SampleShapeObservations("AFTER_ROOF_INPUT");
            }
            if (roofInterventionSent && Scenario.EndsWith("-generation", StringComparison.Ordinal) && !roofGenerationComplete)
            {
                body.UpdateRevealVisual(Time.fixedTime);
                // Completing reveal must not materialize the original bus through
                // the person or striker that may have fallen into its spawn volume.
                if (Elapsed >= roofInterventionAt + .65f && IsRoofRevealVolumeClear())
                {
                    SampleHumanRoofSupport("BEFORE_CARRIER_COMPLETE_REVEAL");
                    body.CompleteReveal(Time.fixedTime); roofGenerationComplete = true;
                    SampleHumanRoofSupport("AFTER_CARRIER_COMPLETE_REVEAL");
                    Event("ROOF_LEGAL_CARRIER_COMPLETE_REVEAL generation=" + body.Generation + "; full authored spawn volume clear");
                }
            }
        }

        private bool IsRoofRevealVolumeClear()
        {
            var half = Vector3.Scale(roofOriginalBoxSize, roofAuthoredScale) * .5f;
            half = new Vector3(Mathf.Abs(half.x), Mathf.Abs(half.y), Mathf.Abs(half.z));
            var center = roofSpawnPosition + roofSpawnRotation * Vector3.Scale(roofOriginalBoxCenter, roofAuthoredScale);
            var count = Physics.OverlapBoxNonAlloc(center, half + Vector3.one * .003f, roofRevealOverlaps,
                roofSpawnRotation, ~0, QueryTriggerInteraction.Ignore);
            if (count == roofRevealOverlaps.Length) return false;
            for (var i = 0; i < count; i++)
            {
                var hit = roofRevealOverlaps[i];
                if (hit == null || !hit.enabled || hit.attachedRigidbody == roofCarrier.Body) continue;
                // The authored bus rests on the existing fixture floor. Only a
                // surface entirely below the authored box bottom can be floor.
                if (hit.attachedRigidbody == null && hit.bounds.max.y <= center.y - half.y + .003f) continue;
                return false;
            }
            return true;
        }

        private void SampleHumanRoofSupport(string sampleKind, bool grew = false)
        {
            if (!IsHumanRoofScenario || Complete || roofSupportTrace == null || contactPerson == null) return;
            var reaction = contactPerson.PersonReaction;
            var carrier = roofCarrier.CollectibleBody; var carrierBox = roofCarrier.GetComponent<BoxCollider>();
            var personBox = contactPerson.GetComponent<BoxCollider>();
            var hasGround = reaction != null && reaction.HasGroundSupport;
            var currentSupport = reaction != null ? reaction.VehicleSupportCollider : null;
            var invalidGrowth = grew && reaction != null && reaction.IsActive && !hasGround;
            ObserveHumanRoofDeparture(sampleKind);
            roofSupportTrace.WriteLine(F(Elapsed) + "," + F(Time.fixedTime) + "," + tick + "," + sampleKind + "," + Scenario + "," +
                roofInterventionSent + "," + F(roofInterventionAt) + "," + roofCarrier.StableInstanceId + "," + carrier.Generation + "," + roofInitialGeneration + "," +
                carrier.State + "," + carrier.IsRevealInProgress + "," + roofCarrier.IsMotorEligible + "," + roofCarrier.gameObject.activeInHierarchy + "," +
                carrierBox.enabled + "," + roofCarrier.Body.isKinematic + "," + F(roofCarrier.Body.linearVelocity.magnitude) + "," + F(roofCarrier.Body.angularVelocity.magnitude) + "," +
                contactPerson.StableInstanceId + "," + contactPerson.CollectibleBody.Generation + "," + contactPerson.CollectibleBody.State + "," +
                (reaction != null ? reaction.State.ToString() : "MISSING") + "," + F(reaction != null ? reaction.Phase : 0f) + "," + hasGround + "," +
                (reaction != null && reaction.HasVehicleSupport) + "," + (currentSupport != null ? currentSupport.GetInstanceID().ToString() : "NONE") + "," +
                F(reaction != null ? reaction.GroundSupportAgeSeconds : float.PositiveInfinity) + "," + F(reaction != null ? reaction.SupportY : 0f) + "," +
                F(reaction != null ? reaction.GroundContactNormalY : 0f) + "," + F(reaction != null ? reaction.GroundContactSeparation : 0f) + "," +
                V(personBox.size) + "," + V(personBox.center) + "," + V(contactPerson.Body.position) + "," + V(contactPerson.Body.linearVelocity) + "," +
                F(reaction != null ? reaction.ActualTiltDegrees : 0f) + "," + grew + "," + invalidGrowth);
            if (invalidGrowth) Event("OBSERVED_ROOF_GROWTH_WITHOUT_SUPPORT sample=" + sampleKind + " state=" + reaction.State);
        }

        private void ObserveHumanRoofDeparture(string sampleKind)
        {
            if (Scenario != "contact-human-roof-move" || !roofInterventionSent) return;
            var velocity = roofCarrier.Body.linearVelocity;
            var speed = new Vector2(velocity.x, velocity.z).magnitude;
            var progress = Vector3.Dot(roofCarrier.Body.position - roofMoveStartPosition, Vector3.forward);
            roofMoveMaximumSpeed = Mathf.Max(roofMoveMaximumSpeed, speed);
            roofMoveMaximumProgress = Mathf.Max(roofMoveMaximumProgress, progress);
            if (!roofMoveSpeedReached && speed > .5f)
            {
                roofMoveSpeedReached = true; roofMoveSpeedReachedAt = Elapsed;
                Event("ROOF_ACTUAL_CARRIER_SPEED_EXCEEDED_SUPPORT_LIMIT sample=" + sampleKind +
                    " speed=" + F(speed) + " forwardProgress=" + F(progress) +
                    " personState=" + contactPerson.PersonReaction.State +
                    " hasVehicleSupport=" + contactPerson.PersonReaction.HasVehicleSupport);
            }
            if (!roofMoveDepartureReached && speed > .5f && progress >= .15f)
            {
                roofMoveDepartureReached = true;
                Event("ROOF_ACTUAL_CARRIER_DEPARTURE_REACHED sample=" + sampleKind + " speed=" + F(speed) +
                    " forwardProgress=" + F(progress) + " firstSpeedExceededAt=" + F(roofMoveSpeedReachedAt));
            }
        }

        internal void ObserveHumanRoofContact(Collision collision, string kind)
        {
            if (Complete || roofContactTrace == null || collision == null) return;
            if (collision.contactCount == 0)
            {
                WriteHumanRoofContact(collision, kind, "NA,NA,NA,NA,NA,NA,NA,NA,NA,NA", "NO_CONTACT_POINTS_" + kind);
                return;
            }
            for (var index = 0; index < collision.contactCount; index++)
            {
                var contact = collision.GetContact(index);
                var other = collision.rigidbody;
                var relative = contactPerson.Body.GetPointVelocity(contact.point) -
                    (other != null ? other.GetPointVelocity(contact.point) : Vector3.zero);
                WriteHumanRoofContact(collision, kind, V(contact.point) + "," + V(contact.normal) + "," +
                    F(contact.separation) + "," + V(relative), "ACTUAL_CONTACT_POINT");
            }
        }

        private void WriteHumanRoofContact(Collision collision, string kind, string pointColumns, string reason)
        {
            var other = collision.rigidbody;
            var otherActor = other != null ? other.GetComponent<LivingTrafficAgent>() : null;
            var collectible = otherActor != null ? otherActor.CollectibleBody : null;
            var reaction = contactPerson.PersonReaction;
            var collider = collision.collider;
            roofContactTrace.WriteLine(F(Elapsed) + "," + F(Time.fixedTime) + "," + kind + "," +
                contactPerson.StableInstanceId + "," + (otherActor != null ? otherActor.StableInstanceId : "") + "," +
                (collider != null ? collider.name.Replace(",", "_") : "NONE") + "," +
                (collider != null ? collider.GetInstanceID().ToString() : "NONE") + "," +
                (other != null ? other.GetInstanceID().ToString() : "STATIC") + "," +
                (collectible != null ? collectible.State.ToString() : "NA") + "," +
                (collectible != null ? collectible.Generation.ToString() : "NA") + "," + pointColumns + "," +
                (collider != null ? F(collider.bounds.max.y) : "NA") + "," +
                F(other != null ? other.linearVelocity.magnitude : 0f) + "," + F(other != null ? other.angularVelocity.magnitude : 0f) + "," +
                F(reaction != null ? reaction.ActualTiltDegrees : 0f) + "," + F(contactPerson.Body.angularVelocity.magnitude) + "," +
                (reaction != null ? reaction.State.ToString() : "MISSING") + "," +
                (reaction != null ? reaction.HasGroundSupport.ToString() : "MISSING") + "," +
                F(reaction != null ? reaction.GroundSupportAgeSeconds : float.PositiveInfinity) + "," +
                F(reaction != null ? reaction.SupportY : 0f) + "," + collision.contactCount + "," + reason);
        }

        private void CloseHumanRoofObservation()
        {
            if (roofSupportTrace == null && roofContactTrace == null) return;
            if (IsHumanRoofScenario && Scenario != "contact-human-roof" && !roofInterventionSent)
                Event("ROOF_INPUT_NOT_REACHED: real supported GettingUp phase>=0.10 never occurred; negative input coverage incomplete");
            if (Scenario == "contact-human-roof-move" && !roofMoveDepartureReached)
                Event("INPUT_NOT_REACHED: carrier did not physically depart at speed>0.5 and forwardProgress>=0.15; " +
                    "support loss alone is NOT move-input proof; maxSpeed=" + F(roofMoveMaximumSpeed) +
                    " maxForwardProgress=" + F(roofMoveMaximumProgress));
            if (roofInterventionSent && !roofSupportLossRecorded)
                Event("ROOF_SUPPORT_LOSS_NOT_OBSERVED: review raw evidence; negative input result is not confirmed");
            if (Scenario == "contact-human-roof-generation" && roofInterventionSent && !roofGenerationComplete)
                Event("ROOF_REVEAL_COMPLETION_WITHHELD: full authored bus spawn volume remained occupied; generation revocation input did execute");
            roofSupportTrace?.Dispose(); roofSupportTrace = null;
            roofContactTrace?.Dispose();
            roofContactTrace = null;
        }
    }

    public sealed class MotionRepairHumanRoofContacts : MonoBehaviour
    {
        public MotionRepairIndependentScenarios Driver;
        private void OnCollisionEnter(Collision collision) => Driver?.ObserveHumanRoofContact(collision, "ENTER");
        private void OnCollisionStay(Collision collision) => Driver?.ObserveHumanRoofContact(collision, "STAY");
        private void OnCollisionExit(Collision collision) => Driver?.ObserveHumanRoofContact(collision, "EXIT");
    }
}
#endif
