using TMPro;
using UnityEngine;
using PolarityBrawl.Runtime.GhostBattle;
namespace PolarityBrawl.Runtime
{
    public sealed class OpponentMarkerView:MonoBehaviour
    {
        public UnityEngine.UI.Image Plate,Avatar,Arrow;
        public TMP_Text Caption;
        private string lastName;
        private int lastSize=-1,lastCount=-1;
        private bool lastOffscreen;
        public string LifeId {get;private set;}
        public Rect Bounds {get;private set;}
        private static string ShortName(string value)
        {
            var name=MatchStandingRow.SingleLineName(value);
            var elements=System.Globalization.StringInfo.ParseCombiningCharacters(name);
            return elements.Length>10?name.Substring(0,elements[10])+"…":name;
        }
        public void Present(ArenaParticipantSnapshot p,ArenaRelationship relation,int others,bool offscreen,Vector2 position,Vector2 direction,bool ru,float width)
        {
            LifeId=p.LifeId;
            var arrowSize=width<130?14f:18f;
            var height=offscreen?arrowSize:30;
            var visibleWidth=offscreen?arrowSize:width;
            Bounds=new Rect(position.x-visibleWidth*.5f,position.y-height*.5f,visibleWidth,height);
            EntryScreenLayout.Place((RectTransform)transform,Bounds.x,Bounds.y,Bounds.width,Bounds.height);
            Plate.enabled=false;
            Avatar.gameObject.SetActive(false);
            Arrow.gameObject.SetActive(offscreen);
            Arrow.color=p.Color;
            var arrow=Arrow.rectTransform;
            arrow.anchorMin=arrow.anchorMax=arrow.pivot=new Vector2(.5f,.5f);
            arrow.anchoredPosition=Vector2.zero;arrow.sizeDelta=Vector2.one*arrowSize;
            arrow.localRotation=Quaternion.Euler(0,0,-Mathf.Atan2(direction.x,-direction.y)*Mathf.Rad2Deg);
            Caption.gameObject.SetActive(!offscreen||others>0);
            if(lastName!=p.Name||lastSize!=p.Size||lastCount!=others||lastOffscreen!=offscreen)
            {
                Caption.text=offscreen?(others>0?"+"+others:string.Empty):ShortName(p.Name)+" · "+p.Size;
                lastName=p.Name;lastSize=p.Size;lastCount=others;lastOffscreen=offscreen;
            }
            Caption.alignment=TextAlignmentOptions.Center;
            Caption.color=offscreen?new Color32(15,25,44,255):p.Color;
            Caption.fontSize=offscreen?9:width<130?12:14;
            if(offscreen)
            {
                // Group counts sit inward from the physical edge, never outside the viewport.
                var horizontal=Mathf.Abs(direction.x)>Mathf.Abs(direction.y);
                var x=horizontal?(direction.x>0?-25:arrowSize+2):arrowSize*.5f-12;
                var y=horizontal?arrowSize*.5f-7:(direction.y>0?-15:arrowSize+1);
                EntryScreenLayout.Place(Caption.rectTransform,x,y,24,14);
            }
            else EntryScreenLayout.Place(Caption.rectTransform,0,0,width,30);
        }
    }
}
