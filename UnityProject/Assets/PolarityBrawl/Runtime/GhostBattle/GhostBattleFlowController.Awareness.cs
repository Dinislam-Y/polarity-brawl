using System.Collections.Generic;
using PolarityBrawl.Core;
using PolarityBrawl.Core.Match;
using UnityEngine;
namespace PolarityBrawl.Runtime.GhostBattle
{
    public sealed partial class GhostBattleFlowController
    {
        [SerializeField] private ArenaBotTuning arenaBotTuning;
        private readonly List<ArenaParticipantSnapshot> botParticipants=new List<ArenaParticipantSnapshot>(30);
        private readonly List<ArenaDefeatEvent> arenaDefeats=new List<ArenaDefeatEvent>(128);
        private string localMatchName;
        public float ContactDiameterAdvantage => requiredDiameterAdvantage;
        public IReadOnlyList<ArenaDefeatEvent> ArenaDefeats => arenaDefeats;
        public ArenaBotTuning BotTuning => arenaBotTuning;
        private void ResetArenaAwareness()
        {
            arenaDefeats.Clear();
            var home=hud.GetComponentInChildren<HomeSurfaceView>(true);
            localMatchName=home!=null && !string.IsNullOrWhiteSpace(home.ConfirmedName) ? home.ConfirmedName : HudPlayerName(HudLocalPlayerId);
        }
        private ArenaParticipantSnapshot LocalSnapshot()
        {
            var run=matchRun;
            var lifePhase=run!=null?run.LocalLifePhase:LocalLifePhase.Alive;
            return new ArenaParticipantSnapshot(0,run!=null?run.LocalLifeId:string.Empty,localMatchName,
                ArenaParticipantSource.Local,session.AperturePosition,new Color32(83,206,225,255),session.VisualDiameter,
                GrowthCurve.LevelFor(session.ScoreHalfUnits,session.GrowthProfile),session.ScoreHalfUnits,LocalDefeatCount,
                lifePhase!=LocalLifePhase.DefeatedWaitingRespawn,lifePhase==LocalLifePhase.SpawnProtected,
                run!=null?run.RespawnRemainingSeconds:0f);
        }
        private ArenaParticipantSnapshot OpponentSnapshot(int index)
        {
            var item=arenaOpponents[index];
            return new ArenaParticipantSnapshot(index+1,item.Actor.Id,HudPlayerName(item.Actor.Id),
                item.Track==null?ArenaParticipantSource.Bot:ArenaParticipantSource.Recording,item.Position,GhostColor(index),
                item.Diameter,GrowthCurve.LevelFor(item.Score,session.GrowthProfile),item.Score,item.Kills,item.Alive,
                matchElapsedSeconds<item.BornAt+respawnProtectionSeconds,
                item.Alive?0:Mathf.Max(0,item.DeadAt+respawnDelaySeconds-matchElapsedSeconds));
        }
        public void CopyArenaParticipants(List<ArenaParticipantSnapshot> destination)
        {
            destination.Clear();
            if(!asyncArenaActive||session==null)return;
            destination.Add(LocalSnapshot());
            for(var i=0;i<arenaOpponents.Count;i++)destination.Add(OpponentSnapshot(i));
        }
        // Slot 0 is local. Transaction order: validate → fallible dedup → atomic domain commit →
        // synchronous bookkeeping. Presentation (SetArenaScore/feed/ledger) runs only inside the
        // idempotent event projector, so a throwing presentation call can never strand state.
        private bool CommitArenaDefeat(int winnerSlot,int loserSlot)
        {
            if(matchRun==null||matchRun.Phase!=MatchPhase.Running)return false;
            var reward=matchRun.Rules.KillRewardHalfUnits;
            if(loserSlot==0)
            {
                if(winnerSlot<1||winnerSlot>arenaOpponents.Count)return false;
                var killer=arenaOpponents[winnerSlot-1];
                var killerScore=checked(killer.Score+reward);
                if(!matchRun.TryCommitLocalDefeat(winnerSlot,killerScore))return false;
                killer.Score=killerScore;
                return true;
            }
            if(loserSlot<1||loserSlot>arenaOpponents.Count||winnerSlot<0||winnerSlot>arenaOpponents.Count)
                return false;
            if(!matchRun.CanCommitRivalDefeat(winnerSlot,loserSlot))return false;
            if(winnerSlot==0)
            {
                // Session ledger dedup is the fallible step; the domain commit runs only after it succeeds.
                if(!session.TryCommitGhostDefeat(arenaOpponents[loserSlot-1].Actor.Id,reward))return false;
                matchRun.CommitRivalDefeat(0,loserSlot,session.ScoreHalfUnits);
                return true;
            }
            var winnerItem=arenaOpponents[winnerSlot-1];
            var winnerScore=checked(winnerItem.Score+reward);
            matchRun.CommitRivalDefeat(winnerSlot,loserSlot,winnerScore);
            winnerItem.Score=winnerScore;
            return true;
        }
    }
}
