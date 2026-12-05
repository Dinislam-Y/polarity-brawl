using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>
    /// Editor-PlayMode counters for the bounded stability route. Every metric is a
    /// delta/baseline measurement — none of these are Player or GPU numbers.
    /// All body accounting comes from the public session surface (HR-02: no
    /// private reflection); capture-cache materialization is bounded transitively
    /// by TransientMeshes/RuntimeMeshTotal.
    /// </summary>
    public sealed class AbsorptionMemoryStabilityProbe
    {
        public struct Snapshot
        {
            public float FixedTime;
            public long ManagedUsedBytes;
            public long MonoUsedBytes;
            public long MonoHeapBytes;
            public long TotalAllocatedBytes;
            public long TotalReservedBytes;
            public int GcGen0;
            public int GcGen1;
            public int GcGen2;
            public int SceneObjects;
            public int SceneComponents;
            public int GlobalAudioSources;
            public int GlobalAudioListeners;
            public int TransientMeshes;
            public int RuntimeMeshTotal;
            public int Rigidbodies;
            public int ActiveBodies;
            public int PooledBodies;
            public int GroundedBodies;
            public int RimBodies;
            public int FallingBodies;
            public int CommittedBodies;
            public int AwakeBodies;
            public int SleepingBodies;
            public int ScoreEvents;
            public int ScoreCommits;
            public int RetainedScoreIdentities;
            public int SnapshotSubscribers;
            public int ScoreSubscribers;
            public int ContactSubscriptions;
            public int HudBindOperations;
            public int HudListenerSlots;
        }

        // HR-02: public production facts only — capture-cache materialization is
        // bounded transitively by TransientMeshes/RuntimeMeshTotal, which count the
        // actual baked meshes the cache holds.

        public static Snapshot Capture(PolarityArenaSession session, Scene scene,
            ApertureContactModifier contactModifier, GameplayHudPresenter hud)
        {
            var s = new Snapshot { FixedTime = Time.fixedTime };
            s.ManagedUsedBytes = System.GC.GetTotalMemory(false);
            s.MonoUsedBytes = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            s.MonoHeapBytes = UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong();
            s.TotalAllocatedBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            s.TotalReservedBytes = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong();
            s.GcGen0 = System.GC.CollectionCount(0);
            s.GcGen1 = System.GC.CollectionCount(1);
            s.GcGen2 = System.GC.CollectionCount(2);

            var objects = 0;
            var components = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                objects += root.GetComponentsInChildren<Transform>(true).Length;
                components += root.GetComponentsInChildren<Component>(true).Length;
            }
            s.SceneObjects = objects;
            s.SceneComponents = components;

            s.GlobalAudioSources =
                Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            s.GlobalAudioListeners =
                Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            s.Rigidbodies =
                Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;

            var runtimeMeshes = 0;
            var transientMeshes = 0;
            foreach (var mesh in Resources.FindObjectsOfTypeAll<Mesh>())
            {
#if UNITY_EDITOR
                if (EditorUtility.IsPersistent(mesh)) continue;
#else
                if (mesh.hideFlags == HideFlags.None) continue;
#endif
                runtimeMeshes++;
                if (mesh.name == "Capture pose (transient)") transientMeshes++;
            }
            s.RuntimeMeshTotal = runtimeMeshes;
            s.TransientMeshes = transientMeshes;

            var active = 0; var pooled = 0; var grounded = 0; var rim = 0;
            var falling = 0; var committed = 0; var awake = 0; var sleeping = 0;
            foreach (var body in session.CollectibleBodies)
            {
                if (body == null) continue;
                if (body.gameObject.activeSelf) active++;
                switch (body.State)
                {
                    case CaptureLifecycleState.Grounded: grounded++; break;
                    case CaptureLifecycleState.RimContact: rim++; break;
                    case CaptureLifecycleState.Falling: falling++; break;
                    case CaptureLifecycleState.CaptureCommitted: committed++; break;
                    case CaptureLifecycleState.Pooled: pooled++; break;
                }
                if (body.Body != null)
                {
                    if (body.Body.IsSleeping()) sleeping++; else awake++;
                }
            }
            s.ActiveBodies = active;
            s.AwakeBodies = awake;
            s.SleepingBodies = sleeping;
            s.GroundedBodies = grounded;
            s.RimBodies = rim;
            s.FallingBodies = falling;
            s.CommittedBodies = committed;
            s.PooledBodies = pooled;

            s.ScoreEvents = session.ScoreEventCount;
            s.ScoreCommits = session.SuccessfulScoreCommitCount;
            s.RetainedScoreIdentities = session.RetainedScoreIdentityCount;
            s.SnapshotSubscribers = session.SnapshotSubscriberCount;
            s.ScoreSubscribers = session.ScoreSubscriberCount;
            s.ContactSubscriptions = contactModifier != null ? contactModifier.ActiveSubscriptionCount : -1;
            s.HudBindOperations = hud != null ? hud.BindOperationCount : -1;
            s.HudListenerSlots = hud != null ? hud.ListenerSlotCount : -1;
            return s;
        }

        public const string CsvHeader =
            "fixedTime,managedUsed,monoUsed,monoHeap,totalAllocated,totalReserved,gc0,gc1,gc2," +
            "sceneObjects,sceneComponents,audioSources,audioListeners,transientMeshes,runtimeMeshes," +
            "rigidbodies,activeBodies,pooledBodies,grounded,rim,falling,committed,awake,sleeping," +
            "scoreEvents,scoreCommits,retainedIds,snapshotSubs,scoreSubs," +
            "contactSubs,hudBinds,hudListeners";

        public static string ToCsvRow(in Snapshot s)
        {
            var c = CultureInfo.InvariantCulture;
            var b = new StringBuilder(400);
            void F(float v) { b.Append(v.ToString("R", c)); b.Append(','); }
            void L(long v) { b.Append(v.ToString(c)); b.Append(','); }
            void I(int v) { b.Append(v.ToString(c)); b.Append(','); }
            void L_(long v) { b.Append(v.ToString(c)); }
            F(s.FixedTime);
            L(s.ManagedUsedBytes); L(s.MonoUsedBytes); L(s.MonoHeapBytes);
            L(s.TotalAllocatedBytes); L(s.TotalReservedBytes);
            I(s.GcGen0); I(s.GcGen1); I(s.GcGen2);
            I(s.SceneObjects); I(s.SceneComponents); I(s.GlobalAudioSources);
            I(s.GlobalAudioListeners); I(s.TransientMeshes); I(s.RuntimeMeshTotal);
            I(s.Rigidbodies); I(s.ActiveBodies); I(s.PooledBodies);
            I(s.GroundedBodies); I(s.RimBodies); I(s.FallingBodies); I(s.CommittedBodies);
            I(s.AwakeBodies); I(s.SleepingBodies);
            I(s.ScoreEvents); I(s.ScoreCommits); I(s.RetainedScoreIdentities);
            I(s.SnapshotSubscribers); I(s.ScoreSubscribers); I(s.ContactSubscriptions);
            I(s.HudBindOperations); L_(s.HudListenerSlots);
            return b.ToString();
        }

        /// <summary>Field-by-field diff written into object-counts.csv.</summary>
        public static List<string> DiffLines(in Snapshot baseline, in Snapshot final)
        {
            var rows = new List<string> { "metric,baseline,final,delta" };
            void Row(string name, long a, long b) =>
                rows.Add($"{name},{a},{b},{b - a}");
            Row("managedUsed", baseline.ManagedUsedBytes, final.ManagedUsedBytes);
            Row("monoUsed", baseline.MonoUsedBytes, final.MonoUsedBytes);
            Row("monoHeap", baseline.MonoHeapBytes, final.MonoHeapBytes);
            Row("totalAllocated", baseline.TotalAllocatedBytes, final.TotalAllocatedBytes);
            Row("totalReserved", baseline.TotalReservedBytes, final.TotalReservedBytes);
            Row("gc0", baseline.GcGen0, final.GcGen0);
            Row("gc1", baseline.GcGen1, final.GcGen1);
            Row("gc2", baseline.GcGen2, final.GcGen2);
            Row("sceneObjects", baseline.SceneObjects, final.SceneObjects);
            Row("sceneComponents", baseline.SceneComponents, final.SceneComponents);
            Row("audioSources", baseline.GlobalAudioSources, final.GlobalAudioSources);
            Row("audioListeners", baseline.GlobalAudioListeners, final.GlobalAudioListeners);
            Row("transientMeshes", baseline.TransientMeshes, final.TransientMeshes);
            Row("runtimeMeshes", baseline.RuntimeMeshTotal, final.RuntimeMeshTotal);
            Row("rigidbodies", baseline.Rigidbodies, final.Rigidbodies);
            Row("activeBodies", baseline.ActiveBodies, final.ActiveBodies);
            Row("pooledBodies", baseline.PooledBodies, final.PooledBodies);
            Row("grounded", baseline.GroundedBodies, final.GroundedBodies);
            Row("rim", baseline.RimBodies, final.RimBodies);
            Row("falling", baseline.FallingBodies, final.FallingBodies);
            Row("committed", baseline.CommittedBodies, final.CommittedBodies);
            Row("awake", baseline.AwakeBodies, final.AwakeBodies);
            Row("sleeping", baseline.SleepingBodies, final.SleepingBodies);
            Row("scoreEvents", baseline.ScoreEvents, final.ScoreEvents);
            Row("scoreCommits", baseline.ScoreCommits, final.ScoreCommits);
            Row("retainedIds", baseline.RetainedScoreIdentities, final.RetainedScoreIdentities);
            Row("snapshotSubs", baseline.SnapshotSubscribers, final.SnapshotSubscribers);
            Row("scoreSubs", baseline.ScoreSubscribers, final.ScoreSubscribers);
            Row("contactSubs", baseline.ContactSubscriptions, final.ContactSubscriptions);
            Row("hudBinds", baseline.HudBindOperations, final.HudBindOperations);
            Row("hudListeners", baseline.HudListenerSlots, final.HudListenerSlots);
            return rows;
        }

        /// <summary>
        /// machine-readable baseline/final/delta JSON — the spec'd top-level
        /// memory-stability.json companion to object-counts.csv.
        /// </summary>
        public static string ToJson(in Snapshot baseline, in Snapshot final,
            string scenarioId, string verdict)
        {
            var c = CultureInfo.InvariantCulture;
            var b = new StringBuilder(2048);
            b.Append("{\"scenario\":\"").Append(scenarioId)
                .Append("\",\"verdict\":\"").Append(verdict)
                .Append("\",\"fixedTime\":{\"baseline\":").Append(baseline.FixedTime.ToString("R", c))
                .Append(",\"final\":").Append(final.FixedTime.ToString("R", c))
                .Append("},\"metrics\":{");
            void M(string name, long a, long f2)
            {
                b.Append("\"").Append(name).Append("\":{\"baseline\":").Append(a)
                    .Append(",\"final\":").Append(f2).Append(",\"delta\":").Append(f2 - a)
                    .Append("},");
            }
            M("managedUsed", baseline.ManagedUsedBytes, final.ManagedUsedBytes);
            M("monoUsed", baseline.MonoUsedBytes, final.MonoUsedBytes);
            M("monoHeap", baseline.MonoHeapBytes, final.MonoHeapBytes);
            M("totalAllocated", baseline.TotalAllocatedBytes, final.TotalAllocatedBytes);
            M("totalReserved", baseline.TotalReservedBytes, final.TotalReservedBytes);
            M("gc0", baseline.GcGen0, final.GcGen0);
            M("gc1", baseline.GcGen1, final.GcGen1);
            M("gc2", baseline.GcGen2, final.GcGen2);
            M("sceneObjects", baseline.SceneObjects, final.SceneObjects);
            M("sceneComponents", baseline.SceneComponents, final.SceneComponents);
            M("audioSources", baseline.GlobalAudioSources, final.GlobalAudioSources);
            M("audioListeners", baseline.GlobalAudioListeners, final.GlobalAudioListeners);
            M("transientMeshes", baseline.TransientMeshes, final.TransientMeshes);
            M("runtimeMeshes", baseline.RuntimeMeshTotal, final.RuntimeMeshTotal);
            M("rigidbodies", baseline.Rigidbodies, final.Rigidbodies);
            M("activeBodies", baseline.ActiveBodies, final.ActiveBodies);
            M("pooledBodies", baseline.PooledBodies, final.PooledBodies);
            M("grounded", baseline.GroundedBodies, final.GroundedBodies);
            M("rim", baseline.RimBodies, final.RimBodies);
            M("falling", baseline.FallingBodies, final.FallingBodies);
            M("committed", baseline.CommittedBodies, final.CommittedBodies);
            M("awake", baseline.AwakeBodies, final.AwakeBodies);
            M("sleeping", baseline.SleepingBodies, final.SleepingBodies);
            M("scoreEvents", baseline.ScoreEvents, final.ScoreEvents);
            M("scoreCommits", baseline.ScoreCommits, final.ScoreCommits);
            M("retainedIds", baseline.RetainedScoreIdentities, final.RetainedScoreIdentities);
            M("snapshotSubs", baseline.SnapshotSubscribers, final.SnapshotSubscribers);
            M("scoreSubs", baseline.ScoreSubscribers, final.ScoreSubscribers);
            M("contactSubs", baseline.ContactSubscriptions, final.ContactSubscriptions);
            M("hudBinds", baseline.HudBindOperations, final.HudBindOperations);
            b.Append("\"hudListeners\":{\"baseline\":").Append(baseline.HudListenerSlots)
                .Append(",\"final\":").Append(final.HudListenerSlots)
                .Append(",\"delta\":").Append(final.HudListenerSlots - baseline.HudListenerSlots)
                .Append("}}}");
            return b.ToString();
        }
    }
}
