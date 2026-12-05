using PolarityBrawl.Runtime.GhostBattle;
using TMPro;
using UnityEngine;
namespace PolarityBrawl.Runtime
{
    public sealed class MatchStandingRow:MonoBehaviour
    {
        public UnityEngine.UI.Image Background;
        public TMP_Text Rank,Name,Score,Kills,Source;
        private string lastId,lastName,lastSource; private int lastRank=-1,lastScore=-1,lastKills=-1;
        public void Present(ArenaParticipantSnapshot p,int rank,bool ru,bool full)
        {
            Background.color=p.IsLocal?new Color32(23,99,118,240):new Color32(16,25,40,210);
            if(rank!=lastRank){Rank.text=rank.ToString();lastRank=rank;}
            if(p.LifeId!=lastId||p.Name!=lastName){Name.text=SingleLineName(p.Name);lastId=p.LifeId;lastName=p.Name;}
            if(p.ScoreHalfUnits!=lastScore){Score.text=(p.ScoreHalfUnits / 2f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);lastScore=p.ScoreHalfUnits;}
            if(p.Kills!=lastKills){Kills.text=p.Kills.ToString();lastKills=p.Kills;}
            var source=!p.Alive?(ru?"Ожидание":"Waiting"):p.IsLocal?(ru?"Вы":"You"):
                p.Source==ArenaParticipantSource.Bot?(ru?"Бот":"Bot"):(ru?"Запись":"Recording");
            if(lastSource!=source){Source.text=source;lastSource=source;}
            Source.gameObject.SetActive(full);
        }
        internal static string SingleLineName(string value) => (value ?? string.Empty).Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
        public void Layout(float width,float height,bool full,bool phone)
        {
            var font=phone?12:15;
            EntryScreenLayout.Place(Rank.rectTransform,5,0,full?28:22,height);
            var scoreWidth=full?66:46;var killWidth=full?48:30;
            var right=width-scoreWidth-killWidth-8;
            EntryScreenLayout.Place(Name.rectTransform,full?36:27,0,right-(full?38:29),full?height*.56f:height);
            EntryScreenLayout.Place(Score.rectTransform,right,0,scoreWidth,height);
            EntryScreenLayout.Place(Kills.rectTransform,right+scoreWidth,0,killWidth,height);
            EntryScreenLayout.Place(Source.rectTransform,36,height*.5f,right-38,height*.44f);
            Rank.fontSize=Score.fontSize=Kills.fontSize=Name.fontSize=font;
            Source.fontSize=phone?11:12;
        }
    }
}
