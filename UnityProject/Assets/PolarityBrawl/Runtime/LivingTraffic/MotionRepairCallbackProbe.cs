#if UNITY_EDITOR
using System;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;

namespace PolarityBrawl.Runtime.LivingTraffic
{
    // Editor instrumentation only. Must live in Runtime's asmdef when integrated.
    // Runtime never references Diagnostics or calls a callback manually.
    public static class MotionRepairCallbackProbe
    {
        public enum Portion { AgentCollisionEnter, AgentCollisionStay, CentralReactionLateUpdate, EmptyCalibration, AgentCollisionExit }
        public struct Sample
        {
            public Portion Kind;
            public int Context, Frame, Order, Thread, Invocation, ActiveReactions;
            public float FixedTime;
            public long StopwatchTicks, ManagedBytes;
            public int GcAllocEvents;
        }
        public static bool Enabled { get; private set; }
        public static int Context { get; set; }
        public static Action<Sample> Sink;
        public static long StopwatchFrequency => Stopwatch.Frequency;
        private static readonly int[] InvocationCounts = new int[5];
        private static ProfilerRecorder allocationRecorder;
        private static bool allocationSampleActive;
        public static void InitializeAllocationRecorder()
        {
            allocationRecorder=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"GC.Alloc",65536,
                ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            allocationRecorder.Stop();
        }
        public static void DisposeAllocationRecorder()
        {
            if(allocationRecorder.Valid)allocationRecorder.Dispose();
            allocationSampleActive=false;
        }
        public static void BeginAllocationSample()
        {
            if(!allocationRecorder.Valid)return;
            if(allocationSampleActive)throw new InvalidOperationException("Nested allocation sample would invalidate profiling.");
            allocationRecorder.Reset();allocationRecorder.Start();allocationSampleActive=true;
        }
        public static int EndAllocationSample()
        {
            if(!allocationRecorder.Valid)return -1;
            allocationRecorder.Stop();allocationSampleActive=false;
            return allocationRecorder.Count;
        }
        // These are newly explicit names, not guessed automatic Unity marker names.
        private static readonly ProfilerMarker[] Markers = {
            new ProfilerMarker(ProfilerCategory.Scripts,"PB.QA.Runtime.AgentCollisionEnter"),
            new ProfilerMarker(ProfilerCategory.Scripts,"PB.QA.Runtime.AgentCollisionStay"),
            new ProfilerMarker(ProfilerCategory.Scripts,"PB.QA.Runtime.CentralReactionLateUpdate"),
            new ProfilerMarker(ProfilerCategory.Scripts,"PB.QA.Runtime.EmptyCalibration"),
            new ProfilerMarker(ProfilerCategory.Scripts,"PB.QA.Runtime.AgentCollisionExit")
        };
        public static void Start()
        {
            Array.Clear(InvocationCounts,0,InvocationCounts.Length);
            Enabled=true;
        }
        public static void Stop(){Enabled=false;}
        public static int CountActiveReactions(LivingTrafficAgent[] agents)
        {
            if(!Enabled || agents==null)return -1;
            var count=0;
            for(var i=0;i<agents.Length;i++)
                if(agents[i]!=null && agents[i].PersonReaction!=null && agents[i].PersonReaction.IsActive)count++;
            return count;
        }
        public static Scope Measure(Portion kind,int order,int activeReactions=-1)
        {
            if(!Enabled)return default;
            var sample=new Sample {Kind=kind,Order=order,Context=Context,Frame=Time.frameCount,ActiveReactions=activeReactions,
                FixedTime=Time.fixedTime,Thread=System.Threading.Thread.CurrentThread.ManagedThreadId,
                Invocation=++InvocationCounts[(int)kind]};
            Markers[(int)kind].Begin();
            BeginAllocationSample();
            var allocated=GC.GetAllocatedBytesForCurrentThread();
            var stamp=Stopwatch.GetTimestamp();
            return new Scope(sample,allocated,stamp);
        }
        public readonly struct Scope : IDisposable
        {
            private readonly Sample initial;
            private readonly long allocated,stamp;
            private readonly bool measured;
            internal Scope(Sample initial,long allocated,long stamp)
            {this.initial=initial;this.allocated=allocated;this.stamp=stamp;measured=true;}
            public void Dispose()
            {
                if(!measured)return;
                var end=Stopwatch.GetTimestamp();
                var bytes=GC.GetAllocatedBytesForCurrentThread();
                var allocations=EndAllocationSample();
                Markers[(int)initial.Kind].End();
                var result=initial;
                result.StopwatchTicks=end-stamp;result.ManagedBytes=bytes-allocated;
                result.GcAllocEvents=allocations;
                // Sink work is OUTSIDE both counters and the explicit marker.
                // The diagnostic sink must not throw or write files here.
                Sink?.Invoke(result);
            }
        }
    }
}
#endif
