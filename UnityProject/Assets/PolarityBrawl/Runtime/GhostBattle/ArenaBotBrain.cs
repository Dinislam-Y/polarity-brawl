using System.Collections.Generic;
using UnityEngine;
namespace PolarityBrawl.Runtime.GhostBattle
{
    public enum ArenaBotState { Collect, Chase, Evade, Recover }
    // Intent only: scoring and physical movement remain owned by the arena flow.
    public sealed class ArenaBotBrain
    {
        public ArenaBotState State { get; private set; }
        public string TargetLifeId { get; private set; }
        public bool ResetFoodTarget { get; private set; }
        public float TurboCharge => reserve.Normalized;
        public bool Boosting => reserve.IsActive;
        private readonly TurboReserve reserve=new TurboReserve();
        private float nextDecision, chaseUntil, nextChase, lastProgressAt, recoverUntil;
        private Vector3 lastProgressPosition, recoveryDirection;
        private bool initialized;
        public Vector3 Tick(float now, float dt, ArenaParticipantSnapshot self,
            IReadOnlyList<ArenaParticipantSnapshot> participants, ArenaBotTuning tuning,
            float advantage, Vector3 food, bool hasFood, bool capturing)
        {
            ResetFoodTarget=false;
            if(!initialized){initialized=true;lastProgressAt=now;lastProgressPosition=self.Position;}
            if(now>=nextDecision)
            {
                nextDecision=now+tuning.ReactionSeconds;
                ArenaParticipantSnapshot? threat=null, prey=null, current=null;
                var threatDistance=float.MaxValue; var preyDistance=float.MaxValue;
                for(var index=0;index<participants.Count;index++)
                {
                    var candidate=participants[index];
                    if(!candidate.Alive||candidate.Slot==self.Slot) continue;
                    var gap=Vector3.Distance(self.Position,candidate.Position)-(self.Diameter+candidate.Diameter)*.5f;
                    var relation=candidate.RelationshipTo(self,advantage);
                    if(candidate.LifeId==TargetLifeId && relation==ArenaRelationship.Prey && gap<=tuning.LoseEdgeDistance) current=candidate;
                    if(gap>tuning.PerceptionEdgeDistance)continue;
                    if(relation==ArenaRelationship.Threat && gap<threatDistance) { threat=candidate;threatDistance=gap; }
                    if(relation==ArenaRelationship.Prey && gap<preyDistance) { prey=candidate;preyDistance=gap; }
                }
                if(threat.HasValue)
                {
                    if(State==ArenaBotState.Chase)nextChase=now+tuning.ChaseCooldownSeconds;
                    State=ArenaBotState.Evade; TargetLifeId=threat.Value.LifeId;
                }
                else if(State==ArenaBotState.Chase && now<chaseUntil && current.HasValue) { }
                else
                {
                    if(State==ArenaBotState.Chase)nextChase=now+tuning.ChaseCooldownSeconds;
                    TargetLifeId=null;
                    if(now<recoverUntil) State=ArenaBotState.Recover;
                    else if(prey.HasValue && now>=nextChase)
                    { State=ArenaBotState.Chase;TargetLifeId=prey.Value.LifeId;chaseUntil=now+tuning.ChaseSeconds; }
                    else State=ArenaBotState.Collect;
                }
            }
            var destination=self.Position;
            if(State==ArenaBotState.Chase || State==ArenaBotState.Evade)
            {
                var found=false;
                for(var index=0;index<participants.Count;index++)
                {
                    var target=participants[index];
                    if(target.LifeId!=TargetLifeId||!target.Alive)continue;
                    var relation=target.RelationshipTo(self,advantage);
                    if(State==ArenaBotState.Chase && relation!=ArenaRelationship.Prey)break;
                    found=true;
                    if(State==ArenaBotState.Evade)
                    {
                        var away=self.Position-target.Position; away.y=0;
                        if(away.sqrMagnitude<.001f)away=Vector3.right;
                        destination=self.Position+away.normalized*6;
                    }
                    else destination=target.Position;
                    break;
                }
                if(!found){ State=ArenaBotState.Collect;TargetLifeId=null;nextDecision=0;nextChase=now+tuning.ChaseCooldownSeconds; }
            }
            if(State==ArenaBotState.Collect && hasFood)destination=food;
            if(State==ArenaBotState.Recover)destination=self.Position+recoveryDirection*3;
            var moving=(destination-self.Position).sqrMagnitude>.04f;
            if(!moving||capturing||(self.Position-lastProgressPosition).sqrMagnitude>.09f)
            {lastProgressPosition=self.Position;lastProgressAt=now;}
            else if(now-lastProgressAt>=tuning.StuckSeconds)
            {
                ResetFoodTarget=true; State=ArenaBotState.Recover;TargetLifeId=null;
                var angle=(self.Slot*137.5f+now*67)*Mathf.Deg2Rad;
                recoveryDirection=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                recoverUntil=now+.8f;lastProgressAt=now;nextChase=now+tuning.ChaseCooldownSeconds;
                destination=self.Position+recoveryDirection*3;
            }
            var boost=(State==ArenaBotState.Evade||State==ArenaBotState.Chase)&&!reserve.RequiresReleaseToRearm;
            reserve.Tick(dt,boost,moving,true);
            return destination;
        }
    }
}
