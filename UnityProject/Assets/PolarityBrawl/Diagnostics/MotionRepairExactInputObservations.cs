#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    public sealed partial class MotionRepairIndependentScenarios
    {
        private struct ExactWheelBaseline
        {
            public Transform Pivot;
            public Quaternion Rotation;
            public Vector3 Axle,SteerAxis;
            public int Index;
        }
        private readonly List<ExactWheelBaseline> exactWheelBaselines=new List<ExactWheelBaseline>();
        private float exactLifecycleFallAt=-1f;
        private void PrepareExactLifecycleWheelBaseline()
        {
            if(FocusAgent.Role!=LivingTrafficRole.Vehicle)return;
            var bindings=Get(FocusAgent.MotionRig,"wheelBindings") as Array;
            if(bindings==null)throw new InvalidOperationException("No real wheel bindings for lifecycle input.");
            for(var i=0;i<bindings.Length;i++)
            {
                var binding=bindings.GetValue(i);
                if(!(bool)Get(binding,"steerable"))continue;
                var pivot=Get(binding,"steeringPivot") as Transform;
                if(pivot==null)throw new InvalidOperationException("Missing real steering pivot.");
                var steerAxis=((Vector3)Get(binding,"localSteeringAxis")).normalized;
                var axle=((Vector3)Get(binding,"localRollAxis")).normalized;
                // A separate steering wrapper never rolls; use a basis expressed
                // in THAT wrapper, not the child wheel's imported local axes.
                if(pivot!=(Get(binding,"wheelTransform") as Transform))
                    axle=Vector3.Cross(steerAxis,Mathf.Abs(Vector3.Dot(steerAxis,Vector3.up))<.9f?Vector3.up:Vector3.right).normalized;
                exactWheelBaselines.Add(new ExactWheelBaseline {Pivot=pivot,Rotation=pivot.localRotation,
                    Axle=axle,SteerAxis=steerAxis,Index=i});
            }
            if(exactWheelBaselines.Count==0)throw new InvalidOperationException("No steerable wheel to exercise capture hold.");
            ObserveExactLifecycleWheels("INITIAL_AUTHORED_BASELINE");
        }
        private bool ObserveExactLifecycleWheels(string label=null)
        {
            var allTurned=exactWheelBaselines.Count>0;
            foreach(var b in exactWheelBaselines)
            {
                var q=b.Pivot.localRotation;
                // A wheel spinning around its axle leaves that axle unchanged.
                // Compare actual axle headings, not the motor's reported steering value.
                var delta=Quaternion.Inverse(b.Rotation)*q;
                var before=Vector3.ProjectOnPlane(b.Axle,b.SteerAxis);
                var after=Vector3.ProjectOnPlane(delta*b.Axle,b.SteerAxis);
                var angle=Vector3.SignedAngle(before,after,b.SteerAxis);
                allTurned &= before.sqrMagnitude>.1f && after.sqrMagnitude>.1f && Mathf.Abs(angle)>=1f;
                if(label!=null)Event("EXACT_WHEEL "+label+" id="+FocusAgent.StableInstanceId+" wheel="+b.Index+
                    " actualSteer="+F(angle)+" localQ="+Q(q)+" baselineQ="+Q(b.Rotation));
            }
            return allTurned;
        }
        private static string Q(Quaternion q)=>F(q.x)+","+F(q.y)+","+F(q.z)+","+F(q.w);
    }
}
#endif
