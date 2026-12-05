#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Independent v5 geometry observations. No collider mutation, collision suppression,
    // production cache reads for the baseline, hidden comparison collider, or automatic PASS.
    public sealed partial class MotionRepairIndependentScenarios
    {
        private sealed class OriginalShapeSample
        {
            public BoxCollider Box;
            public int ColliderId, BodyId, OwnedColliderCount, RigidbodyCount;
            public Vector3 Size, Center;
            public float Mass, RequiredCaptureDiameter;
            public string AuthoredConstraints;
            public readonly Vector3[] LocalCorners = new Vector3[8];
        }
        private readonly Dictionary<string,OriginalShapeSample> originalShapes = new Dictionary<string,OriginalShapeSample>();
        private readonly Vector3[] observedOriginalWorldCorners = new Vector3[8];
        private static readonly float[] ShapeProbeRadii = {.25f,.5f,.75f,1f,1.25f,1.5f,2f,3f};
        private StreamWriter shapeTrace, shapeFitTrace;

        private void InitializeShapeObservations()
        {
            if(!IsContactScenario)return;
            if(shapeTrace!=null)throw new InvalidOperationException("Do not recapture a shape baseline after contact.");
            var directory=Path.GetDirectoryName(((FileStream)trace.BaseStream).Name);
            shapeTrace=new StreamWriter(Path.Combine(directory,"independent-"+Scenario+"-shape.csv"));
            shapeFitTrace=new StreamWriter(Path.Combine(directory,"independent-"+Scenario+"-shape-fit.csv"));
            var header="time,tick,sampleKind,id,generation,captureState,reactionState,active,temporaryShape,colliderId,originalColliderId,bodyId,originalBodyId,ownedColliderCount,enabledOwnedColliderCount,rigidbodyCount,originalOwnedColliderCount,originalRigidbodyCount,colliderEnabled,kinematic,constraints,authoredConstraints,originalAuthoredConstraints,mass,originalMass,requiredCaptureDiameter,originalRequiredCaptureDiameter,boxSizeX,boxSizeY,boxSizeZ,boxCenterX,boxCenterY,boxCenterZ,originalSizeX,originalSizeY,originalSizeZ,originalCenterX,originalCenterY,originalCenterZ,bodyX,bodyY,bodyZ,qx,qy,qz,qw,physicalMinX,physicalMinY,physicalMinZ,physicalMaxX,physicalMaxY,physicalMaxZ,captureMinX,captureMinY,captureMinZ,captureMaxX,captureMaxY,captureMaxZ,originalWorldMinX,originalWorldMinY,originalWorldMinZ,originalWorldMaxX,originalWorldMaxY,originalWorldMaxZ,boundsComparisonApplicable,transformX,transformY,transformZ,transformQx,transformQy,transformQz,transformQw,bodyPoseOriginalMinX,bodyPoseOriginalMinY,bodyPoseOriginalMinZ,bodyPoseOriginalMaxX,bodyPoseOriginalMaxY,bodyPoseOriginalMaxZ";
            for(var i=0;i<8;i++)header+=",originalCorner"+i+"X,originalCorner"+i+"Y,originalCorner"+i+"Z";
            shapeTrace.WriteLine(header);
            shapeFitTrace.WriteLine("time,tick,sampleKind,id,generation,captureState,reactionState,temporaryShape,centreCase,centreX,centreY,centreZ,radius,originalRequiredRadius,actualIsFullyInsideAperture,independentOriginalBoxFits,comparisonApplicable,distanceMinusRadius");
            foreach(var a in participants)
            {
                var box=a.GetComponent<BoxCollider>();
                if(box==null)throw new InvalidOperationException("Shape observation requires the saved actor BoxCollider.");
                if(a.CollectibleBody.HasTemporaryLocomotionShape)
                    throw new InvalidOperationException("Original QA geometry must be captured BEFORE temporary adaptation: "+a.StableInstanceId);
                var sample=new OriginalShapeSample {
                    Box=box,ColliderId=box.GetInstanceID(),BodyId=a.Body.GetInstanceID(),Size=box.size,Center=box.center,
                    Mass=a.Body.mass,RequiredCaptureDiameter=a.CollectibleBody.RequiredCaptureDiameter,
                    AuthoredConstraints=ObservedAuthoredConstraints(a),
                    OwnedColliderCount=a.GetComponentsInChildren<Collider>(true).Count(c=>c.attachedRigidbody==a.Body),
                    RigidbodyCount=a.GetComponentsInChildren<Rigidbody>(true).Length
                };
                // These vertices come from the untouched physical component at fixture preparation,
                // never from locomotionOriginalSize/Center or the implementation's capture helper.
                for(var i=0;i<8;i++)sample.LocalCorners[i]=sample.Center+Vector3.Scale(sample.Size*.5f,
                    new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                originalShapes.Add(a.StableInstanceId,sample);
                Event("QA_ORIGINAL_GEOMETRY id="+a.StableInstanceId+" collider="+sample.ColliderId+" body="+sample.BodyId+
                    " size="+V(sample.Size)+" center="+V(sample.Center)+" authoredConstraints="+sample.AuthoredConstraints+
                    " ownedColliderCount="+sample.OwnedColliderCount+" rigidbodyCount="+sample.RigidbodyCount);
            }
            SampleShapeObservations("BASELINE");
        }

        private void SampleShapeObservations(string sampleKind="TICK")
        {
            if(sampleKind!="TICK" && sampleKind!="LATE_UPDATE_INTERPOLATED")SampleLocalPoses(sampleKind);
            if(shapeTrace==null)return;
            var observedAt=sampleKind=="BASELINE"?0f:Elapsed;
            foreach(var a in participants)
            {
                if(!originalShapes.TryGetValue(a.StableInstanceId,out var original))
                    throw new InvalidOperationException("Missing pre-contact geometry for "+a.StableInstanceId);
                var box=a.GetComponent<BoxCollider>();var body=a.Body;var capture=a.CollectibleBody;
                var owned=a.GetComponentsInChildren<Collider>(true).Where(c=>c.attachedRigidbody==body).ToArray();
                var enabled=owned.Count(c=>c.enabled&&c.gameObject.activeInHierarchy);
                var rigidbodyCount=a.GetComponentsInChildren<Rigidbody>(true).Length;
                var originalBounds=new Bounds();
                var matrix=original.Box.transform.localToWorldMatrix;
                for(var i=0;i<8;i++)
                {
                    observedOriginalWorldCorners[i]=matrix.MultiplyPoint3x4(original.LocalCorners[i]);
                    if(i==0)originalBounds=new Bounds(observedOriginalWorldCorners[i],Vector3.zero);
                    else originalBounds.Encapsulate(observedOriginalWorldCorners[i]);
                }
                var physical=box.bounds;var broadPhase=capture.WorldBounds;var q=body.rotation;
                // Keep both observations: interpolated Transform may lag Rigidbody
                // after an immediate ownership or upright transition. Never label an
                // inactive Rigidbody's reported zero position as a product teleport.
                var tq=box.transform.rotation;
                var bodyMatrix=Matrix4x4.TRS(body.position,body.rotation,box.transform.lossyScale);
                var bodyOriginalBounds=new Bounds(bodyMatrix.MultiplyPoint3x4(original.LocalCorners[0]),Vector3.zero);
                for(var cornerIndex=1;cornerIndex<8;cornerIndex++)bodyOriginalBounds.Encapsulate(bodyMatrix.MultiplyPoint3x4(original.LocalCorners[cornerIndex]));
                // Multiple authored colliders are reported, not silently approximated as one box.
                var applicable=original.OwnedColliderCount==1&&owned.Length==1&&enabled==1&&
                    original.ColliderId==box.GetInstanceID()&&original.BodyId==body.GetInstanceID();
                var row=new List<string> {F(observedAt),tick.ToString(),sampleKind,a.StableInstanceId,capture.Generation.ToString(),
                    capture.State.ToString(),ReactionState(a),B(a.gameObject.activeInHierarchy),B(capture.HasTemporaryLocomotionShape),
                    box.GetInstanceID().ToString(),original.ColliderId.ToString(),body.GetInstanceID().ToString(),original.BodyId.ToString(),
                    owned.Length.ToString(),enabled.ToString(),rigidbodyCount.ToString(),original.OwnedColliderCount.ToString(),original.RigidbodyCount.ToString(),
                    B(box.enabled),B(body.isKinematic),((int)body.constraints).ToString(),ObservedAuthoredConstraints(a),original.AuthoredConstraints,
                    F(body.mass),F(original.Mass),F(capture.RequiredCaptureDiameter),F(original.RequiredCaptureDiameter),
                    V(box.size),V(box.center),V(original.Size),V(original.Center),V(body.position),F(q.x),F(q.y),F(q.z),F(q.w),
                    V(physical.min),V(physical.max),V(broadPhase.min),V(broadPhase.max),V(originalBounds.min),V(originalBounds.max),B(applicable),V(box.transform.position),F(tq.x),F(tq.y),F(tq.z),F(tq.w),V(bodyOriginalBounds.min),V(bodyOriginalBounds.max)};
                for(var i=0;i<8;i++)row.Add(V(observedOriginalWorldCorners[i]));
                shapeTrace.WriteLine(string.Join(",",row));
                for(var centreCase=0;centreCase<2;centreCase++)
                {
                    var centre=originalBounds.center+(centreCase==0?Vector3.zero:new Vector3(.35f,0,.25f));
                    var originalRequiredRadius=0f;
                    for(var i=0;i<8;i++)
                    {
                        var corner=observedOriginalWorldCorners[i];
                        originalRequiredRadius=Mathf.Max(originalRequiredRadius,new Vector2(corner.x-centre.x,corner.z-centre.z).magnitude);
                    }
                    // Fixed radii plus two probes around the independent original boundary avoid
                    // accepting only one generously large aperture that both shapes happen to fit.
                    for(var probe=0;probe<ShapeProbeRadii.Length+2;probe++)
                    {
                        var radius=probe<ShapeProbeRadii.Length?ShapeProbeRadii[probe]:originalRequiredRadius*(probe==ShapeProbeRadii.Length?.95f:1.05f);
                        var actual=capture.IsFullyInsideAperture(centre,radius);
                        var expected=applicable?B(originalRequiredRadius<=radius):"MISSING";
                        shapeFitTrace.WriteLine(string.Join(",",new[]{F(observedAt),tick.ToString(),sampleKind,a.StableInstanceId,
                            capture.Generation.ToString(),capture.State.ToString(),ReactionState(a),B(capture.HasTemporaryLocomotionShape),
                            centreCase.ToString(),V(centre),F(radius),F(originalRequiredRadius),B(actual),expected,B(applicable),F(originalRequiredRadius-radius)}));
                    }
                }
            }
        }

        private static string ObservedAuthoredConstraints(LivingTrafficAgent a)
        {
            // Current API keeps authored constraints private. Do not replace a missing field with
            // None or infer authored constraints from the currently composed Rigidbody flags.
            var raw=Get(a.CollectibleBody,"authoredConstraints");
            return raw==null?"MISSING":Convert.ToInt32(raw).ToString(Inv);
        }
        private void CloseShapeObservations()
        {
            shapeTrace?.Flush();shapeTrace?.Dispose();shapeTrace=null;
            shapeFitTrace?.Flush();shapeFitTrace?.Dispose();shapeFitTrace=null;
        }
    }
}
#endif
