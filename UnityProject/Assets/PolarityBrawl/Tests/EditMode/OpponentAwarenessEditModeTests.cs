using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using PolarityBrawl.Runtime.GhostBattle;
namespace PolarityBrawl.Tests.EditMode
{
    public sealed class OpponentAwarenessEditModeTests
    {
        ArenaBotTuning tuning;
        [SetUp] public void Setup(){tuning=ScriptableObject.CreateInstance<ArenaBotTuning>();}
        [TearDown] public void Cleanup(){Object.DestroyImmediate(tuning);}
        static ArenaParticipantSnapshot P(int slot,float diameter,float x,bool protection=false,bool alive=true,ArenaParticipantSource source=ArenaParticipantSource.Bot)
            =>new ArenaParticipantSnapshot(slot,"life"+slot,"Name"+slot,source,new Vector3(x,0,0),Color.white,diameter,1,0,0,alive,protection,0);
        [TestCase(1.05f,ArenaRelationship.Equal)]
        [TestCase(1.051f,ArenaRelationship.Threat)]
        [TestCase(.949f,ArenaRelationship.Prey)]
        [TestCase(1f,ArenaRelationship.Equal)]
        public void RelationshipUsesAbsoluteDiameter(float diameter,ArenaRelationship expected)
            =>Assert.That(P(1,diameter,0).RelationshipTo(P(0,1,0),.05f),Is.EqualTo(expected));
        [Test] public void ProtectionOverridesSize()=>Assert.That(P(1,4,0,true).RelationshipTo(P(0,1,0),.05f),Is.EqualTo(ArenaRelationship.Protected));
        [Test] public void ThreatWinsOverFoodAndPrey()
        {
            var brain=new ArenaBotBrain();var self=P(1,2,0);var list=new[]{P(0,1,1),self,P(2,3,3)};
            var target=brain.Tick(4,.1f,self,list,tuning,.05f,Vector3.right,true,false);
            Assert.That(brain.State,Is.EqualTo(ArenaBotState.Evade));Assert.That(target.x,Is.LessThan(0));
        }
        [Test] public void ChaseExpiresAndHasCooldown()
        {
            var brain=new ArenaBotBrain();var self=P(1,2,0);var list=new[]{P(0,1,2),self};
            brain.Tick(4,.1f,self,list,tuning,.05f,Vector3.zero,false,false);
            Assert.That(brain.State,Is.EqualTo(ArenaBotState.Chase));
            brain.Tick(6.3f,.1f,self,list,tuning,.05f,Vector3.zero,false,true);
            Assert.That(brain.State,Is.EqualTo(ArenaBotState.Collect));
            brain.Tick(7,.1f,self,list,tuning,.05f,Vector3.zero,false,true);
            Assert.That(brain.State,Is.EqualTo(ArenaBotState.Collect));
        }
        [Test] public void ChangedDiameterStopsHuntImmediately()
        {
            var brain=new ArenaBotBrain();var self=P(1,2,0);var list=new List<ArenaParticipantSnapshot>{P(0,1,2),self};
            brain.Tick(4,.1f,self,list,tuning,.05f,Vector3.zero,false,false);
            list[0]=P(0,3,2);brain.Tick(4.01f,.01f,self,list,tuning,.05f,Vector3.zero,false,false);
            Assert.That(brain.State,Is.Not.EqualTo(ArenaBotState.Chase));
        }
        [Test] public void DeadTargetCannotBePursued()
        {
            var brain=new ArenaBotBrain();var self=P(1,2,0);var list=new[]{P(0,1,2,false,false),self};
            brain.Tick(4,.1f,self,list,tuning,.05f,Vector3.zero,false,false);
            Assert.That(brain.State,Is.EqualTo(ArenaBotState.Collect));
        }
        [Test] public void DistantPreyDoesNotGrantOmniscience()
        {
            var brain=new ArenaBotBrain();var self=P(1,2,0);var list=new[]{P(0,1,40),self};
            brain.Tick(4,.1f,self,list,tuning,.05f,Vector3.zero,false,false);
            Assert.That(brain.State,Is.EqualTo(ArenaBotState.Collect));
        }
        [Test] public void RecordedAndLocalTargetsUseSameThreatRule()
        {
            foreach(var source in new[]{ArenaParticipantSource.Local,ArenaParticipantSource.Recording,ArenaParticipantSource.Bot})
            {
                var brain=new ArenaBotBrain();var self=P(1,2,0);
                brain.Tick(4,.1f,self,new[]{P(0,3,2,false,true,source),self},tuning,.05f,Vector3.zero,false,false);
                Assert.That(brain.State,Is.EqualTo(ArenaBotState.Evade));
            }
        }
        [Test] public void StuckCollectChangesIntentWithoutTeleport()
        {
            var brain=new ArenaBotBrain();var self=P(1,2,0);var list=new[]{self};
            brain.Tick(0,.1f,self,list,tuning,.05f,Vector3.right*20,true,false);
            var intent=brain.Tick(2.1f,.1f,self,list,tuning,.05f,Vector3.right*20,true,false);
            Assert.That(brain.ResetFoodTarget,Is.True);Assert.That(brain.State,Is.EqualTo(ArenaBotState.Recover));
            Assert.That(self.Position,Is.EqualTo(Vector3.zero));Assert.That(intent.magnitude,Is.EqualTo(3).Within(.01));
        }
        [TestCase("harbor",4)]
        [TestCase("gardens",5)]
        public void EveryCatalogMapHasIsolatedReplayKey(string id,int expected)
        {
            var path=PolarityBrawl.Runtime.CityMaps.CityMapSceneCatalog.FindById(id).ScenePath;
            var key=ArenaReplayPayload.MapKey(path);Assert.That(key,Is.EqualTo(expected));
            var recording=new PolarityBrawl.Core.GhostBattle.GhostRecording(new[]{
                new PolarityBrawl.Core.GhostBattle.GhostSample(0,0,0,1,0,false),
                new PolarityBrawl.Core.GhostBattle.GhostSample(1,0,0,1,0,false)});
            var json=ArenaReplayPayload.Encode(key,recording);
            Assert.That(ArenaReplayPayload.TryDecode(json,key,90,out _),Is.True);
            Assert.That(ArenaReplayPayload.TryDecode(json,3,90,out _),Is.False);
        }
        [Test] public void EventKeepsLifeNamesAndHalfUnitReward()
        {
            var e=new ArenaDefeatEvent(9,P(1,2,0),P(2,1,0),4,10);
            Assert.That(e.WinnerName,Is.EqualTo("Name1"));Assert.That(e.LoserLifeId,Is.EqualTo("life2"));Assert.That(e.RewardHalfUnits,Is.EqualTo(10));
        }
    }
}
