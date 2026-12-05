#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.TestTools;
namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        private static string QaDir => Environment.GetEnvironmentVariable("PB_STADIUM_QA_DIR");
        private static readonly string QaPrefix = "gd-00b78b03851c-00-section-";
        private static string F(float x) => x.ToString("R", CultureInfo.InvariantCulture);
        private RuntimeCollectibleBody[] QaParts() => session.CollectibleBodies.Where(b => b.StableInstanceId.StartsWith(QaPrefix, StringComparison.Ordinal)).OrderBy(b => b.StableInstanceId).ToArray();
        private RuntimeCollectibleBody QaPart(int ordinal) => QaParts().Single(b => b.StableInstanceId == QaPrefix + (ordinal+1).ToString("00"));
        private void QaSize(int level)
        {
            for (int i=0; i<32 && session.DebugSizeLevel!=level; i++) session.AdjustDebugSize(Math.Sign(level-session.DebugSizeLevel));
            Assert.That(session.DebugSizeLevel, Is.EqualTo(level));
            session.SetApertureDiameterForValidation(GrowthCurve.DiameterForLevel(level, GrowthProfileId.GrandDistricts));
        }
        private void QaFrame(string name, Bounds bounds, bool overview=false)
        {
            if (string.IsNullOrEmpty(QaDir)) return;
            var camera=session.GameplayCamera; var position=camera.transform.position; var rotation=camera.transform.rotation; var size=camera.orthographicSize;
            try
            {
                if (overview) { camera.transform.position=bounds.center+new Vector3(-30,40,-32); camera.transform.LookAt(bounds.center); camera.orthographicSize=26; }
                var helper=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("PolarityBrawl.Editor.CityMaps.CityMapEvidenceCapture")).First(t=>t!=null);
                var flags=BindingFlags.Static|BindingFlags.NonPublic;
                helper.GetMethod("Warm",flags).Invoke(null,new object[]{camera});
                helper.GetMethod("Capture",flags).Invoke(null,new object[]{camera,1440,900,Path.Combine(QaDir,name+".png")});
            }
            finally { camera.transform.SetPositionAndRotation(position,rotation); camera.orthographicSize=size; }
        }
        [UnityTest, Timeout(900000)]
        public IEnumerator StadiumMotorApproachRegressionMatrix()
        {
            Directory.CreateDirectory(QaDir);
            var summary=new List<string>{"case,id,level,diameter,side,result,elapsed,initialEligible,finalEligible,distance,displacement,topY,rewards,earlyRewards,maxHoleStep,physicalOpening,directAt18"};
            var trace=new List<string>{"case,t,state,holeX,holeZ,bodyX,bodyY,bodyZ,topY,diameter,eligible,distance,rotationX,rotationZ,rewards"};
            var failed=0; var cases=0;
            var requested = Environment.GetEnvironmentVariable("PB_STADIUM_MOTOR_CASES");
            var selected = string.IsNullOrWhiteSpace(requested) ? null : new HashSet<string>(requested.Split(';'));
            try
            {
                foreach (var level in new[]{10})
                for (var ordinal=0; ordinal<16; ordinal++)
                for (var sideIndex=0; sideIndex<4; sideIndex++)
                {
                    if (ordinal == 6 || ordinal == 10) continue; // terrain-only cells
                    var caseId = $"L{level}-s{ordinal+1:00}-side{sideIndex}";
                    if (selected != null && !selected.Contains(caseId)) continue;
                    session.RestartSession(); session.SetMoveIntentOverride(Vector2.zero); QaSize(level);
                    var parts=QaParts(); var target=QaPart(ordinal); var original=target.SpawnPosition;
                    var side=new[]{Vector2.left,Vector2.right,Vector2.up,Vector2.down}[sideIndex];
                    var center=target.VisibleWorldBounds.center; var bounds=target.VisibleWorldBounds;
                    var distance=(side.x!=0?bounds.extents.x:bounds.extents.z)+session.VisualDiameter*.5f+3;
                    session.SetAperturePositionForValidation(new Vector2(center.x,center.z)+side*distance);
                    yield return Fixed;
                    var initialEligible=target.IsCaptureEligible(session.VisibleOpeningDiameter);
                    Assert.That(initialEligible, Is.True, target.StableInstanceId);
                    var name=$"L{level}-s{ordinal+1:00}-side{sideIndex}"; cases++;
                    var events=0; var early=0; float maxStep=0;
                    Action<RuntimeCollectibleBody,int> onScore=(body,value)=>{if(body==target){events++; if(body.VisibleWorldBounds.max.y>=.12f)early++;}};
                    session.ScoreCommitted+=onScore;
                    var start=Time.fixedTime; var nextSample=start; var previous=session.AperturePosition;
                    var contactProbe = target.gameObject.AddComponent<StadiumMotorContactProbe>();

                    try
                    {
                        while(target.State!=CaptureLifecycleState.Pooled && Time.fixedTime-start<12)
                        {
                            var live=target.VisibleWorldBounds.center;
                            var delta=new Vector2(live.x-session.AperturePosition.x,live.z-session.AperturePosition.z);
                            session.SetMoveIntentOverride(Vector2.ClampMagnitude(delta*.65f,1));
                            yield return Fixed;
                            maxStep=Mathf.Max(maxStep,Vector3.Distance(previous,session.AperturePosition)); previous=session.AperturePosition;
                            if(Time.fixedTime>=nextSample)
                            {
                                live=target.VisibleWorldBounds.center;
                                trace.Add($"{name},{F(Time.fixedTime-start)},{target.State},{F(previous.x)},{F(previous.z)},{F(target.transform.position.x)},{F(target.transform.position.y)},{F(target.transform.position.z)},{F(target.VisibleWorldBounds.max.y)},{F(session.VisualDiameter)},{target.IsCaptureEligible(session.VisibleOpeningDiameter)},{F(new Vector2(live.x-previous.x,live.z-previous.z).magnitude)},{F(target.transform.eulerAngles.x)},{F(target.transform.eulerAngles.z)},{events}");
                                nextSample=Time.fixedTime+.1f;
                            }
                        }
                        // Scoring is followed by a real descent into the bowl.
                        // A score at the end of the observation window is not a jam.
                        if (events > 0 && target.State != CaptureLifecycleState.Pooled)
                        {
                            session.SetMoveIntentOverride(Vector2.zero);
                            var finalDescentStart = Time.fixedTime;
                            while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime-finalDescentStart < 6) yield return Fixed;
                        }
                        var directlyCaptured = target.State == CaptureLifecycleState.Pooled;
                        if (!directlyCaptured && events == 0)
                        {
                            var resolution = new List<string> { "phase,id,time,opening,detail,state" };
                            var initialSpan = IndependentCenteredEnvelope(target);
                            var partners = contactProbe.CurrentPartners();
                            File.WriteAllLines(Path.Combine(QaDir,name+"-context-contacts.csv"),contactProbe.Raw);
                            File.WriteAllLines(Path.Combine(QaDir,"motor-trace.csv"),trace);
                            Debug.Log($"STADIUM_CONTEXT case={name} state={target.State} events={events} minY={F(target.VisibleWorldBounds.min.y)} v={target.Body.linearVelocity} envelope={F(initialSpan)} partners={partners.Length}");
                            Assert.That(initialSpan > session.VisibleOpeningDiameter || partners.Length > 0, Is.True,
                                name+": fitting unsupported target is stuck; size must not be increased for it.");
                            try
                            {
                                yield return ResolveVerifiedStadiumObstruction(target,contactProbe,new HashSet<RuntimeCollectibleBody>(),resolution,()=>events>0,Path.Combine(QaDir,name+"-resolution.csv"));
                                var poolStart = Time.fixedTime;
                                while (target.State != CaptureLifecycleState.Pooled && Time.fixedTime-poolStart < 6) yield return Fixed;
                            }
                            finally { File.WriteAllLines(Path.Combine(QaDir,name+"-resolution.csv"),resolution); }
                        }
                        session.SetMoveIntentOverride(Vector2.zero);
                        var finalCenter=target.VisibleWorldBounds.center;
                        var passed=target.State==CaptureLifecycleState.Pooled && events==1 && early==0;
                        if(!passed) failed++;
                        summary.Add($"{name},{target.StableInstanceId},{level},{F(session.VisualDiameter)},{sideIndex},{(passed?"PASS":"FAIL")},{F(Time.fixedTime-start)},{initialEligible},{target.IsCaptureEligible(session.VisibleOpeningDiameter)},{F(new Vector2(finalCenter.x-session.AperturePosition.x,finalCenter.z-session.AperturePosition.z).magnitude)},{F(Vector3.Distance(target.transform.position,original))},{F(target.VisibleWorldBounds.max.y)},{events},{early},{F(maxStep)},{F(session.VisibleOpeningDiameter)},{directlyCaptured}");
                        Debug.Log("QA_MOTOR_CASE "+summary[summary.Count-1]);
                        if(!passed || ordinal==0 && sideIndex==0)
                        {
                            if (!passed)
                            {
                                var mesh = target.GetComponent<MeshFilter>().sharedMesh;
                                var points = mesh.vertices.Select(v => target.transform.TransformPoint(v)).ToArray();
                                var unique = points.Select(v => new Vector2(v.x, v.z)).Distinct().ToArray();
                                var farthest = 0f;
                                for (var a = 0; a < unique.Length; a++)
                                    for (var b = a+1; b < unique.Length; b++)
                                        farthest = Mathf.Max(farthest, (unique[a]-unique[b]).sqrMagnitude);
                                File.WriteAllLines(Path.Combine(QaDir, name+"-world-vertices.csv"),
                                    new[] { "x,y,z" }.Concat(points.Select(v => $"{F(v.x)},{F(v.y)},{F(v.z)}")));
                                Debug.Log($"STADIUM_GEOMETRIC_LOWER_BOUND case={name} pairDiameter={F(Mathf.Sqrt(farthest))} opening={F(session.VisibleOpeningDiameter)}");
                            }
                            QaFrame(name+"-game-camera",bounds);
                            QaFrame(name+"-overview",bounds,true);
                        }
                    }
                    finally
                    {
                        UnityEngine.Object.Destroy(contactProbe);
                        session.ScoreCommitted-=onScore; session.SetMoveIntentOverride(Vector2.zero);
                    }
                    File.WriteAllLines(Path.Combine(QaDir,"motor-summary.csv"),summary);
                    File.WriteAllLines(Path.Combine(QaDir,"motor-trace.csv"),trace);
                }
            }
            finally
            {
                session.SetMoveIntentOverride(Vector2.zero);
                File.WriteAllLines(Path.Combine(QaDir,"motor-summary.csv"),summary);
                File.WriteAllLines(Path.Combine(QaDir,"motor-trace.csv"),trace);
            }
            Assert.That(cases, Is.EqualTo(selected == null ? 56 : selected.Count), "Missing requested motor cases.");
            Debug.Log($"QA_MOTOR_TOTAL cases={cases} failed={failed}");
            Assert.That(failed,Is.Zero,"Read motor-summary.csv: a fitting stadium section did not finish physical capture through motor approach.");
        }
    }
}
#endif
