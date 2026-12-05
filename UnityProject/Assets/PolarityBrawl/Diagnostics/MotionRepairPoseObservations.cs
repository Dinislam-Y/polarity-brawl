#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    public sealed partial class MotionRepairIndependentScenarios
    {
        private sealed class ObservedBone
        {
            public LivingTrafficAgent Actor;
            public string Name;
            public Transform Bone;
            public Vector3 BaselinePosition;
            public Quaternion BaselineRotation;
        }
        private readonly List<ObservedBone> observedBones=new List<ObservedBone>();
        private StreamWriter localPoseTrace;

        private void InitializeLocalPoseObservations(string directory)
        {
            foreach(var actor in participants.Where(a=>a.Role==LivingTrafficRole.Person))
            {
                var binding=Get(actor.MotionRig,"humanoidBinding");
                if(binding==null)throw new InvalidOperationException("Missing saved person binding for pose observation.");
                var bones=binding.GetType().GetFields(Fields).Where(f=>f.FieldType==typeof(Transform)).OrderBy(f=>f.Name);
                foreach(var field in bones)
                {
                    var bone=field.GetValue(binding) as Transform;
                    if(bone==null)throw new InvalidOperationException("Missing bound bone "+field.Name);
                    observedBones.Add(new ObservedBone {Actor=actor,Name=field.Name,Bone=bone,
                        BaselinePosition=bone.localPosition,BaselineRotation=bone.localRotation});
                }
                var root=actor.MotionRig.VisualsRoot;
                observedBones.Add(new ObservedBone {Actor=actor,Name="visualsRoot",Bone=root,
                    BaselinePosition=root.localPosition,BaselineRotation=root.localRotation});
                actor.CollectibleBody.LocomotionOwnershipRevoked+=ObserveLocalPoseOwnershipChange;
            }
            if(observedBones.Count==0)return;
            localPoseTrace=new StreamWriter(Path.Combine(directory,"local-bone-poses.csv"));
            localPoseTrace.WriteLine("time,tick,frame,sampleKind,id,generation,captureState,reactionState,active,bone,boneInstance,localX,localY,localZ,qx,qy,qz,qw,baselineX,baselineY,baselineZ,baselineQx,baselineQy,baselineQz,baselineQw,worldX,worldY,worldZ");
            SampleLocalPoses("BASELINE");
        }

        private void ObserveLocalPoseOwnershipChange(CaptureLifecycleState next)=>SampleLocalPoses("OWNERSHIP_"+next);

        private void SampleLocalPoses(string kind)
        {
            if(localPoseTrace==null)return;
            foreach(var sample in observedBones)
            {
                var actor=sample.Actor;var bone=sample.Bone;var q=bone.localRotation;var baseline=sample.BaselineRotation;
                localPoseTrace.WriteLine(string.Join(",",new[]{F(kind=="BASELINE"?0f:Elapsed),tick.ToString(),Time.frameCount.ToString(),kind,
                    actor.StableInstanceId,actor.CollectibleBody.Generation.ToString(),actor.CollectibleBody.State.ToString(),ReactionState(actor),
                    B(actor.gameObject.activeInHierarchy),sample.Name,bone.GetInstanceID().ToString(),V(bone.localPosition),
                    F(q.x),F(q.y),F(q.z),F(q.w),V(sample.BaselinePosition),F(baseline.x),F(baseline.y),F(baseline.z),F(baseline.w),V(bone.position)}));
            }
        }

        private void CloseLocalPoseObservations()
        {
            foreach(var actor in (participants??Array.Empty<LivingTrafficAgent>()).Where(a=>a!=null && a.Role==LivingTrafficRole.Person))
                if(actor!=null)actor.CollectibleBody.LocomotionOwnershipRevoked-=ObserveLocalPoseOwnershipChange;
            localPoseTrace?.Dispose();localPoseTrace=null;
        }
    }
}
#endif
