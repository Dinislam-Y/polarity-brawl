using UnityEngine;
using PolarityBrawl.Core.GhostBattle;
namespace PolarityBrawl.Runtime.GhostBattle
{
    public enum ArenaParticipantSource { Local, Bot, Recording }
    public enum ArenaRelationship { Equal, Threat, Prey, Protected }
    public readonly struct ArenaParticipantSnapshot
    {
        public readonly int Slot, ScoreHalfUnits, Kills, Size;
        public readonly string LifeId, Name;
        public readonly ArenaParticipantSource Source;
        public readonly Vector3 Position;
        public readonly Color Color;
        public readonly float Diameter, WaitingSeconds;
        public readonly bool Alive, Protected;
        public bool IsLocal => Source == ArenaParticipantSource.Local;
        public ArenaParticipantSnapshot(int slot, string id, string name, ArenaParticipantSource source,
            Vector3 position, Color color, float diameter, int size, int score, int kills, bool alive, bool protection, float waiting)
        { Slot=slot; LifeId=id; Name=name; Source=source; Position=position; Color=color; Diameter=diameter;
          Size=size; ScoreHalfUnits=score; Kills=kills; Alive=alive; Protected=protection; WaitingSeconds=waiting; }
        public ArenaRelationship RelationshipTo(ArenaParticipantSnapshot local, float advantage)
        {
            if (Protected || local.Protected) return ArenaRelationship.Protected;
            var contact=GhostBattleRules.ResolveContact(0, local.Diameter, Diameter, advantage);
            return contact==GhostContactOutcome.GhostDefeatsPlayer ? ArenaRelationship.Threat :
                contact==GhostContactOutcome.PlayerDefeatsGhost ? ArenaRelationship.Prey : ArenaRelationship.Equal;
        }
    }
    public readonly struct ArenaDefeatEvent
    {
        public readonly long EventId;
        public readonly string WinnerLifeId, LoserLifeId, WinnerName, LoserName;
        public readonly float Time;
        public readonly int RewardHalfUnits;
        public readonly bool InvolvesLocal;
        public ArenaDefeatEvent(long id, ArenaParticipantSnapshot winner, ArenaParticipantSnapshot loser, float time, int reward)
        { EventId=id; WinnerLifeId=winner.LifeId; LoserLifeId=loser.LifeId; WinnerName=winner.Name;
          LoserName=loser.Name; Time=time; RewardHalfUnits=reward; InvolvesLocal=winner.IsLocal||loser.IsLocal; }
    }
}
