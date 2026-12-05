#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;
namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        private static float IndependentProjectedSpan(RuntimeCollectibleBody body)
        {
            var vertices = body.GetComponentsInChildren<MeshFilter>().Where(f => f.sharedMesh != null)
                .SelectMany(f => f.sharedMesh.vertices.Select(v => f.transform.TransformPoint(v)))
                .Select(v => new Vector2(v.x,v.z)).Distinct().ToArray();
            float farthest = 0;
            for (var a=0;a<vertices.Length;a++) for(var b=a+1;b<vertices.Length;b++)
                farthest=Mathf.Max(farthest,(vertices[a]-vertices[b]).sqrMagnitude);
            return Mathf.Sqrt(farthest);
        }
        private static float IndependentCenteredEnvelope(RuntimeCollectibleBody body)
        {
            var vertices=body.GetComponentsInChildren<MeshFilter>().Where(f=>f.sharedMesh!=null && f.gameObject.activeInHierarchy &&
                f.TryGetComponent<Renderer>(out var r) && r.enabled)
                .SelectMany(f=>f.sharedMesh.vertices.Select(v=>f.transform.TransformPoint(v))).ToArray();
            Assert.That(vertices.Length,Is.GreaterThan(0),"Missing geometry oracle.");
            var bounds=new Bounds(vertices[0],Vector3.zero);
            foreach(var v in vertices) bounds.Encapsulate(v);
            return 2f*Mathf.Sqrt(vertices.Max(v=>new Vector2(v.x-bounds.center.x,v.z-bounds.center.z).sqrMagnitude));
        }
        private IEnumerator ResolveVerifiedStadiumObstruction(RuntimeCollectibleBody target,
            StadiumMotorContactProbe probe, HashSet<RuntimeCollectibleBody> path,
            List<string> evidence, Func<bool> rootScored, string evidencePath, int depth = 0)
        {
            Assert.That(depth, Is.LessThan(6), "Cyclic/unresolved support chain.");
            Assert.That(path.Add(target), Is.True, "A real support cycle needs diagnosis, not collision suppression.");
            try
            {
                for (var attempt=0;attempt<6 && target.State!=CaptureLifecycleState.Pooled && !rootScored();attempt++)
                {
                    System.IO.File.WriteAllLines(evidencePath,evidence);
                    var opening=session.VisibleOpeningDiameter;
                    if (!target.IsCaptureEligible(opening))
                    {
                        var span=IndependentCenteredEnvelope(target);
                        Assert.That(span,Is.GreaterThan(opening), "Current centered geometric envelope fits; growth is not justified.");
                        evidence.Add($"size,{target.StableInstanceId},{F(Time.fixedTime)},{F(opening)},{F(span)},{target.State}");
                        do
                        {
                            Assert.That(session.DebugSizeLevel,Is.LessThan(14),"Unexpected required size.");
                            QaSize(session.DebugSizeLevel+1);
                        } while (!target.IsCaptureEligible(session.VisibleOpeningDiameter));
                    }
                    else
                    {
                        var partners=probe.CurrentPartners().Where(b=>!path.Contains(b)).ToArray();
                        if (partners.Length>0)
                        {
                            var blocker=partners[0];
                            evidence.Add($"contact,{target.StableInstanceId},{F(Time.fixedTime)},{F(opening)},{blocker.StableInstanceId},{target.State}");
                            var nested=blocker.gameObject.AddComponent<StadiumMotorContactProbe>();
                            try { yield return ResolveVerifiedStadiumObstruction(blocker,nested,path,evidence,rootScored,evidencePath,depth+1); }
                            finally { UnityEngine.Object.Destroy(nested); }
                        }
                    }
                    if (rootScored()) break;
                    var start=Time.fixedTime;
                    while (target.State!=CaptureLifecycleState.Pooled && !rootScored() && Time.fixedTime-start<16)
                    {
                        var center=target.VisibleWorldBounds.center;
                        session.SetMoveIntentOverride(Vector2.ClampMagnitude(new Vector2(center.x-session.AperturePosition.x,center.z-session.AperturePosition.z)*.65f,1));
                        yield return Fixed;
                        if (Mathf.RoundToInt(Time.fixedTime/Time.fixedDeltaTime)%6==0)
                            evidence.Add($"move,{target.StableInstanceId},{F(Time.fixedTime)},{F(session.VisibleOpeningDiameter)},{F(target.VisibleWorldBounds.max.y)},{target.State}");
                    }
                }
                System.IO.File.WriteAllLines(evidencePath,evidence);
                if (!rootScored()) Assert.That(target.State,Is.EqualTo(CaptureLifecycleState.Pooled),"Verified contact/size resolution did not finish: "+target.StableInstanceId);
            }
            finally { path.Remove(target); }
        }
    }
}
#endif
