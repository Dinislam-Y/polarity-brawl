#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Integrate in Diagnostics (Assembly-CSharp), referring only to public Runtime probe.
    // All storage is allocated before measurement; CSV/export happens only after Stop.
    public sealed class MotionRepairCallbackCollector : IDisposable
    {
        private readonly MotionRepairCallbackProbe.Sample[] samples;
        private readonly string directory;
        private readonly int ownerThread;
        private readonly string[] selectedCases;
        private struct ContextRecord { public int Ordinal,ActorCount; public string Name; public float FixedTime,FixedDelta; }
        private readonly ContextRecord[] contexts=new ContextRecord[256];
        private int contextCount;
        private int count,dropped,foreignThreadSamples;
        private bool closed;
        private readonly long positiveAllocationBytes;
        private readonly int positiveAllocationEvents;
        private readonly byte[] positiveAllocationControl;
        public MotionRepairCallbackCollector(string directory,int capacity=250000)
        {
            if(MotionRepairCallbackProbe.Enabled || MotionRepairCallbackProbe.Sink!=null)
                throw new InvalidOperationException("Another callback profiler owns the Runtime probe.");
            if(capacity<1000)throw new ArgumentOutOfRangeException(nameof(capacity));
            this.directory=directory;Directory.CreateDirectory(directory);
            selectedCases=Environment.GetEnvironmentVariable("PB_MOTION_PROFILE_CASES")?.Split(',');
            samples=new MotionRepairCallbackProbe.Sample[capacity];
            ownerThread=System.Threading.Thread.CurrentThread.ManagedThreadId;
            MotionRepairCallbackProbe.InitializeAllocationRecorder();
            // Validate the Mono thread counter with a retained allocation outside
            // every production sample. Empty scopes alone cannot validate it.
            var beforeControl=GC.GetAllocatedBytesForCurrentThread();
            MotionRepairCallbackProbe.BeginAllocationSample();
            positiveAllocationControl=new byte[4096];
            positiveAllocationControl[0]=1;
            positiveAllocationBytes=GC.GetAllocatedBytesForCurrentThread()-beforeControl;
            positiveAllocationEvents=MotionRepairCallbackProbe.EndAllocationSample();
            GC.KeepAlive(positiveAllocationControl);
            MotionRepairCallbackProbe.Sink=Collect;
            MotionRepairCallbackProbe.Context=-1;
            MotionRepairCallbackProbe.Start();
            // Real empty-scope cost, retained as separate rows; never subtract/clamp it
            // to manufacture zero CPU or memory for a production sample.
            for(var i=0;i<256;i++)
                using(MotionRepairCallbackProbe.Measure(MotionRepairCallbackProbe.Portion.EmptyCalibration,-1)) { }
        }
        public void SetContext(int ordinal,string scenarioName,int actorCount)
        {
            if(contextCount==contexts.Length)throw new InvalidOperationException("Too many profiling contexts.");
            contexts[contextCount++]=new ContextRecord {Ordinal=ordinal,Name=scenarioName,ActorCount=actorCount,FixedTime=Time.fixedTime,FixedDelta=Time.fixedDeltaTime};
            MotionRepairCallbackProbe.Context=ordinal;
            if(selectedCases==null || selectedCases.Contains(scenarioName))MotionRepairCallbackProbe.Start();
            else MotionRepairCallbackProbe.Stop();
        }
        private void Collect(MotionRepairCallbackProbe.Sample sample)
        {
            // Unity MonoBehaviour collision/LateUpdate are expected on this thread.
            // Do not silently combine unsupported threads in an unsynchronised array.
            if(sample.Thread!=ownerThread){System.Threading.Interlocked.Increment(ref foreignThreadSamples);return;}
            if(count==samples.Length){dropped++;return;}
            samples[count++]=sample;
        }
        public void Dispose()
        {
            if(closed)return;closed=true;
            MotionRepairCallbackProbe.Stop();MotionRepairCallbackProbe.Sink=null;
            MotionRepairCallbackProbe.DisposeAllocationRecorder();
            using(var output=new StreamWriter(Path.Combine(directory,"runtime-callback-profile.csv")))
            {
                output.WriteLine("context,frame,fixedTime,portion,coordinatorOrder,thread,invocation,stopwatchTicks,elapsedMicroseconds,managedBytes,activeReactions,gcAllocEvents");
                for(var i=0;i<count;i++)
                {
                    var s=samples[i];
                    output.WriteLine(string.Join(",",new[]{s.Context.ToString(),s.Frame.ToString(),s.FixedTime.ToString("R",CultureInfo.InvariantCulture),
                        s.Kind.ToString(),s.Order.ToString(),s.Thread.ToString(),s.Invocation.ToString(),s.StopwatchTicks.ToString(),
                        (s.StopwatchTicks*1000000.0/MotionRepairCallbackProbe.StopwatchFrequency).ToString("R",CultureInfo.InvariantCulture),s.ManagedBytes.ToString(),s.ActiveReactions.ToString(),s.GcAllocEvents.ToString()}));
                }
            }
            using(var output=new StreamWriter(Path.Combine(directory,"runtime-callback-contexts.csv")))
            {
                output.WriteLine("context,scenario,startFixedTime,fixedDeltaTime,actorCount");
                for(var i=0;i<contextCount;i++)
                {
                    var c=contexts[i];
                    output.WriteLine(c.Ordinal+",\""+c.Name.Replace("\"","\"\"")+"\","+c.FixedTime.ToString("R",CultureInfo.InvariantCulture)+","+
                        c.FixedDelta.ToString("R",CultureInfo.InvariantCulture)+","+c.ActorCount);
                }
            }
            File.WriteAllText(Path.Combine(directory,"runtime-callback-profile-manifest.txt"),
                "scope=UNITY_EDITOR actual Runtime callbacks and central visual LateUpdate\n"+
                "stopwatch_frequency="+MotionRepairCallbackProbe.StopwatchFrequency+"\n"+
                "samples="+count+"\ncapacity="+samples.Length+"\ndropped="+dropped+"\nforeign_thread_samples="+foreignThreadSamples+"\n"+
                "selected_cases="+(selectedCases!=null?string.Join(",",selectedCases):"ALL")+"\n"+
                "positive_control_thread="+ownerThread+"\npositive_control_payload_bytes="+positiveAllocationControl.Length+"\n"+
                "positive_control_measured_bytes="+positiveAllocationBytes+"\npositive_control_valid="+(positiveAllocationBytes>=positiveAllocationControl.Length)+"\n"+
                "positive_control_gc_alloc_events="+positiveAllocationEvents+"\ngc_alloc_event_control_valid="+(positiveAllocationEvents>0)+"\n"+
                "gc_alloc_event_scope=GC.Alloc current-thread recorder reset/start/stop around method; 65536 event capacity per invocation; -1 invalid, capacity hit means truncated; zero events imply zero allocation only after positive control\n"+
                "measurement=thread managed-byte delta + elapsed stopwatch around actual method body; marker calls/sink/CSV excluded; elapsed may include OS preemption\n"+
                "cold_and_empty_calibration_samples_preserved=true\n"+
                "verdict=NONE; missing portions, lost samples or unexercised dense states must not be treated as zero cost\n");
        }
    }
}
#endif
