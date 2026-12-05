#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.TestTools;
namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest, Timeout(180000)]
        public IEnumerator StadiumOriginalStand14RetreatSequenceWithAndWithoutCentering()
        {
            var rows = new List<string> { "centerControl,phase,t,state,minY,constraints,rewards" };
            try
            {
                foreach (var centerControl in new[] { true, false })
                {
                    session.RestartSession(); session.SetMoveIntentOverride(Vector2.zero); QaSize(10);
                    var target = QaPart(13); var bounds = target.VisibleWorldBounds;
                    session.SetAperturePositionForValidation(new Vector2(bounds.center.x + bounds.extents.x + 12, bounds.center.z));
                    var rewards = 0; var released = false;
                    Action<RuntimeCollectibleBody,int> onScore = (b,v) => { if(b==target) rewards++; };
                    session.ScoreCommitted += onScore;
                    try
                    {
                        foreach(var phase in new[] { "approach", "hold", "retreat", "settle" })
                        {
                            if(phase=="hold" && centerControl && target.State!=CaptureLifecycleState.Pooled)
                            {
                                var c=target.VisibleWorldBounds.center;
                                session.SetAperturePositionForValidation(new Vector2(c.x,c.z));
                            }
                            var start=Time.fixedTime; var duration=phase=="approach"?12:phase=="retreat"?8:6;
                            while(Time.fixedTime-start<duration)
                            {
                                if(phase=="approach" && target.State!=CaptureLifecycleState.Pooled)
                                {
                                    var c=target.VisibleWorldBounds.center;
                                    session.SetMoveIntentOverride(Vector2.ClampMagnitude(new Vector2(c.x-session.AperturePosition.x,c.z-session.AperturePosition.z)*.65f,1));
                                }
                                else session.SetMoveIntentOverride(phase=="retreat"?Vector2.right:Vector2.zero);
                                yield return Fixed;
                                released |= target.State!=CaptureLifecycleState.Grounded;
                                rows.Add($"{centerControl},{phase},{F(Time.fixedTime-start)},{target.State},{F(target.VisibleWorldBounds.min.y)},{(int)target.Body.constraints},{rewards}");
                                if(!released || target.State==CaptureLifecycleState.Pooled) continue;
                                if(target.State==CaptureLifecycleState.Grounded)
                                    Assert.That(target.VisibleWorldBounds.min.y,Is.LessThan(.18f));
                                else Assert.That(target.Body.constraints & RigidbodyConstraints.FreezePosition,Is.EqualTo(RigidbodyConstraints.None));
                            }
                        }
                        Assert.That(released,Is.True,"The historical partial-capture path was not exercised.");
                        Assert.That(rewards,Is.LessThanOrEqualTo(1));
                        QaFrame("fixed-stand14-long-retreat-"+centerControl,bounds,true);
                    }
                    finally { session.ScoreCommitted-=onScore; session.SetMoveIntentOverride(Vector2.zero); }
                }
            }
            finally { WriteStadiumRows("stand14-original-retreat.csv",rows); }
        }
    }
}
#endif
