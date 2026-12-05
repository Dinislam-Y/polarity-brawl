using Unity.Profiling;
using System.Collections;
using System.Collections.Generic;
using PolarityBrawl.Runtime.GhostBattle;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
namespace PolarityBrawl.Runtime
{
    [DefaultExecutionOrder(2250)]
    public sealed class MatchAwarenessHud:MonoBehaviour
    {
        public RectTransform View,Compact,Feed,Full,FullPanel;
        public UnityEngine.UI.Button OpenButton,CloseButton;
        public UnityEngine.UI.ScrollRect Scroll;
        public TMP_Text Header,FullHeader;
        public MatchStandingRow[] CompactRows,FullRows;
        public TMP_Text[] FeedRows;
        public OpponentMarkerView[] Markers;
        private GameplayHudPresenter hud; private FrontendFlowController frontend;
        private GhostBattleFlowController flow;private PolarityArenaSession session;
        private readonly List<ArenaParticipantSnapshot> participants=new List<ArenaParticipantSnapshot>(30);
        private readonly List<ArenaParticipantSnapshot> standings=new List<ArenaParticipantSnapshot>(30);
        private readonly Vector2[] positions=new Vector2[29],directions=new Vector2[29];
        private readonly bool[] offscreen=new bool[29],valid=new bool[29],shown=new bool[29];
        private readonly int[] representatives=new int[29],counts=new int[29];
        private readonly ArenaRelationship[] relationships=new ArenaRelationship[29];
        private readonly string[] markerLives=new string[29];
        private readonly long[] feedIds=new long[3];
        private float nextTable;private int generation=-1;private bool ru,oldRu,closing;
        private Vector2 oldSize;
        private Rect safe,tableBounds;private float markerWidth;
        public bool FullOpen {get;private set;}
        public void Bind(GameplayHudPresenter presenter,FrontendFlowController route,GhostBattleFlowController battle)
        {
            hud=presenter;frontend=route;flow=battle;session=hud.BoundSession;
            OpenButton.onClick.RemoveListener(OpenStandings);OpenButton.onClick.AddListener(OpenStandings);
            CloseButton.onClick.RemoveListener(CloseStandings);CloseButton.onClick.AddListener(CloseStandings);
            Full.gameObject.SetActive(false);View.gameObject.SetActive(false);
        }
        private static readonly ProfilerMarker PerformanceMarker = new("PB.HUD.Awareness");

        private void LateUpdate()
        {
            using var sample = PerformanceMarker.Auto();
            if(hud==null||flow==null)return;
            session=hud.BoundSession;
            var visible=session!=null&&flow.AsyncArenaActive&&flow.MatchRunning&&frontend.CurrentRunId>0&&
                (frontend.Route==FrontendRoute.Match||frontend.Route==FrontendRoute.PausedMatch);
            View.gameObject.SetActive(visible);
            if(!visible){FullOpen=false;Full.gameObject.SetActive(false);return;}
            if(generation!=flow.FlowGeneration){generation=flow.FlowGeneration;nextTable=0;System.Array.Clear(feedIds,0,feedIds.Length);}
            ru=hud.UiLocalization?.ActiveLocale=="ru";
            var size=EntryScreenLayout.Prepare(hud.Canvas,(RectTransform)transform);
            if(size!=oldSize||ru!=oldRu){Layout(size);oldSize=size;oldRu=ru;nextTable=0;System.Array.Clear(feedIds,0,feedIds.Length);}
            flow.CopyArenaParticipants(participants);
            if(Time.unscaledTime>=nextTable){nextTable=Time.unscaledTime+.15f;RefreshTable();RefreshFeed();}
            if(FullOpen)
            {
                if(session.PresentationState!=ArenaPresentationState.Paused){FullOpen=false;Full.gameObject.SetActive(false);}
                else hud.PausedPanel.SetActive(false);
            }
            var markerVisible=!FullOpen&&session.PresentationState==ArenaPresentationState.Playing;
            if(markerVisible)RefreshMarkers(size);
            else foreach(var marker in Markers)marker.gameObject.SetActive(false);
        }
        private void Layout(Vector2 size)
        {
            safe=EntryScreenLayout.SafeArea(size);
            var phone=safe.width<700;var desktop=safe.width>=1100&&safe.width>safe.height;
            var width=phone?186:280;var top=safe.y+(desktop?145:phone?150:190);
            var rowHeight=phone?25:30;var rowCount=phone?3:5;
            tableBounds=new Rect(safe.xMax-width-16,top,width,44+rowHeight*rowCount);
            EntryScreenLayout.Place(Compact,tableBounds.x,tableBounds.y,width,tableBounds.height);
            EntryScreenLayout.Place((RectTransform)OpenButton.transform,0,0,width,44);
            EntryScreenLayout.Place(Header.rectTransform,7,0,width-14,44);
            Header.text=ru?"МЕСТО · ИМЯ · ОЧКИ · K":"RANK · NAME · SCORE · K";
            Header.fontSize=phone?11:14;
            for(var i=0;i<CompactRows.Length;i++)
            {
                CompactRows[i].gameObject.SetActive(i<rowCount);
                EntryScreenLayout.Place((RectTransform)CompactRows[i].transform,0,44+i*rowHeight,width,rowHeight-2);
                CompactRows[i].Layout(width,rowHeight-2,false,phone);
            }
            EntryScreenLayout.Place(Feed,tableBounds.x,tableBounds.yMax+6,width,phone?54:84);
            for(var i=0;i<FeedRows.Length;i++)
            {EntryScreenLayout.Place(FeedRows[i].rectTransform,0,i*(phone?27:28),width,phone?27:28);FeedRows[i].fontSize=phone?11:14;}
            EntryScreenLayout.Place(Full,0,0,size.x,size.y);
            var fw=Mathf.Min(safe.width-24,650);var fh=Mathf.Min(safe.height-40,710);
            EntryScreenLayout.Place(FullPanel,safe.center.x-fw/2,safe.center.y-fh/2,fw,fh);
            EntryScreenLayout.Place(FullHeader.rectTransform,16,8,fw-84,52);
            FullHeader.text=ru?"УЧАСТНИКИ · ОЧКИ · ПОГЛОЩЕНИЯ":"PARTICIPANTS · SCORE · KILLS";
            FullHeader.fontSize=phone?13:18;
            EntryScreenLayout.Place((RectTransform)CloseButton.transform,fw-60,8,48,48);
            EntryScreenLayout.Place((RectTransform)Scroll.transform,12,68,fw-24,fh-80);
            foreach(var row in FullRows)row.Layout(fw-24,48,true,phone);
            markerWidth=phone?118:136;
        }
        private static int Compare(ArenaParticipantSnapshot a,ArenaParticipantSnapshot b)
        {var score=b.ScoreHalfUnits.CompareTo(a.ScoreHalfUnits);return score!=0?score:a.Slot.CompareTo(b.Slot);}
        private void RefreshTable()
        {
            standings.Clear();standings.AddRange(participants);standings.Sort(Compare);
            var local=standings.FindIndex(IsLocal);var count=safe.width<700?3:5;
            var start=Mathf.Clamp(local-count/2,0,Mathf.Max(0,standings.Count-count));
            for(var i=0;i<CompactRows.Length;i++)
            {
                var show=i<count&&start+i<standings.Count;CompactRows[i].gameObject.SetActive(show);
                if(show)CompactRows[i].Present(standings[start+i],start+i+1,ru,false);
            }
            for(var i=0;i<FullRows.Length;i++)
            {FullRows[i].gameObject.SetActive(i<standings.Count);if(i<standings.Count)FullRows[i].Present(standings[i],i+1,ru,true);}
        }
        private static bool IsLocal(ArenaParticipantSnapshot p)=>p.IsLocal;
        private void RefreshFeed()
        {
            var events=flow.ArenaDefeats;var limit=safe.width<700?2:3;var first=events.Count;
            while(first>0&&events.Count-first<limit&&flow.MatchElapsedSeconds-events[first-1].Time<5)first--;
            for(var i=0;i<FeedRows.Length;i++)
            {
                var show=i<limit&&first+i<events.Count;FeedRows[i].gameObject.SetActive(show);
                if(!show)continue;
                var e=events[first+i];
                if(feedIds[i]!=e.EventId||ru!=oldRu)
                { FeedRows[i].text=MatchStandingRow.SingleLineName(e.WinnerName)+(ru?" поглотил ":" absorbed ")+MatchStandingRow.SingleLineName(e.LoserName);feedIds[i]=e.EventId; }
                FeedRows[i].color=e.InvolvesLocal?new Color32(255,218,98,255):Color.white;
            }
        }
        public void OpenStandings()
        {
            if(FullOpen||session==null||session.PresentationState!=ArenaPresentationState.Playing||!flow.MatchRunning)return;
            session.Pause();FullOpen=true;closing=false;Full.gameObject.SetActive(true);Full.SetAsLastSibling();
            hud.PausedPanel.SetActive(false);RefreshTable();Scroll.verticalNormalizedPosition=1;
            EventSystem.current?.SetSelectedGameObject(CloseButton.gameObject);
        }
        public void CloseStandings(){if(FullOpen&&!closing)StartCoroutine(CloseAfterRelease());}
        private IEnumerator CloseAfterRelease()
        {
            closing=true;
            while(Input.GetMouseButton(0)||Input.touchCount>0||Input.GetKey(KeyCode.Return)||Input.GetKey(KeyCode.Space))yield return null;
            yield return null;
            FullOpen=false;Full.gameObject.SetActive(false);EventSystem.current?.SetSelectedGameObject(null);
            if(flow!=null&&flow.MatchRunning&&session.PresentationState==ArenaPresentationState.Paused)session.Resume();
            closing=false;
        }
        private void RefreshMarkers(Vector2 screen)
        {
            var camera=session.GameplayCamera;if(camera==null||participants.Count==0)return;
            var local=participants[0];var ratio=Mathf.Max(1,GameplayHudPresenter.BrowserDevicePixelRatio());
            var pixel=camera.pixelRect;
            var viewport=new Rect(pixel.x/ratio,screen.y-pixel.yMax/ratio,pixel.width/ratio,pixel.height/ratio);
            var arrowSize=safe.width<700?14f:18f;var half=arrowSize*.5f;
            var left=Mathf.Max(safe.x,viewport.x)+half+2;var right=Mathf.Min(safe.xMax,viewport.xMax)-half-2;
            var top=Mathf.Max(safe.y,viewport.y)+half+2;
            var bottom=Mathf.Min(safe.yMax,viewport.yMax)-half-2;
            if(right<=left||bottom<=top){foreach(var m in Markers)m.gameObject.SetActive(false);return;}
            var center=viewport.center;
            for(var i=0;i<Markers.Length;i++)
            {
                valid[i]=i+1<participants.Count&&participants[i+1].Alive;counts[i]=0;representatives[i]=i;
                shown[i]=false;if(!valid[i])continue;
                var p=participants[i+1];var point=camera.WorldToScreenPoint(p.Position+Vector3.up*.15f);
                var projected=new Vector2(point.x/ratio,screen.y-point.y/ratio);
                var direction=projected-center;if(point.z<0)direction=-direction;
                if(direction.sqrMagnitude<.001f)direction=Vector2.up;
                directions[i]=direction;
                if(markerLives[i]!=p.LifeId){offscreen[i]=true;markerLives[i]=p.LifeId;}
                var hysteresis=offscreen[i]?8:-8;
                var inner=Rect.MinMaxRect(viewport.xMin+hysteresis,viewport.yMin+hysteresis,viewport.xMax-hysteresis,viewport.yMax-hysteresis);
                offscreen[i]=point.z<=0||!inner.Contains(projected);
                relationships[i]=p.RelationshipTo(local,flow.ContactDiameterAdvantage);
                Vector2 pos;
                if(offscreen[i])
                {
                    var origin=new Vector2(Mathf.Clamp(center.x,left,right),Mathf.Clamp(center.y,top,bottom));
                    var t=Mathf.Min((direction.x>0?right-origin.x:origin.x-left)/Mathf.Max(.001f,Mathf.Abs(direction.x)),
                        (direction.y>0?bottom-origin.y:origin.y-top)/Mathf.Max(.001f,Mathf.Abs(direction.y)));
                    pos=origin+direction*t;
                }
                else pos=new Vector2(projected.x,projected.y-35);
                var labelHalf=offscreen[i]?half:markerWidth*.5f;
                pos.x=Mathf.Clamp(pos.x,left+labelHalf-half,right-labelHalf+half);pos.y=Mathf.Clamp(pos.y,top,bottom);
                positions[i]=pos;
            }
            // Connected overlapping groups. A stable priority selects one representative; all other living IDs count once.
            for(var i=0;i<Markers.Length;i++)if(valid[i]&&offscreen[i])
            for(var j=0;j<i;j++)if(valid[j]&&offscreen[j]&&Mathf.Abs(positions[i].x-positions[j].x)<arrowSize+4&&Mathf.Abs(positions[i].y-positions[j].y)<arrowSize+4)
            {var a=Root(i);var b=Root(j);if(a!=b)representatives[a]=b;}
            for(var i=0;i<Markers.Length;i++)if(valid[i])counts[Root(i)]++;
            for(var root=0;root<Markers.Length;root++)
            {
                if(counts[root]==0)continue;var chosen=root;
                for(var i=0;i<Markers.Length;i++)if(valid[i]&&Root(i)==root&&Better(i,chosen,local.Position))chosen=i;
                shown[chosen]=true;
                Markers[chosen].Present(participants[chosen+1],relationships[chosen],counts[root]-1,offscreen[chosen],positions[chosen],directions[chosen],ru,markerWidth);
            }
            for(var i=0;i<Markers.Length;i++)
                if(Markers[i].gameObject.activeSelf!=shown[i])Markers[i].gameObject.SetActive(shown[i]);
        }
        private int Root(int i){while(representatives[i]!=i)i=representatives[i];return i;}
        private bool Better(int a,int b,Vector3 local)
        {
            var pa=Priority(relationships[a]);var pb=Priority(relationships[b]);if(pa!=pb)return pa<pb;
            var da=(participants[a+1].Position-local).sqrMagnitude;var db=(participants[b+1].Position-local).sqrMagnitude;
            return da<db||Mathf.Approximately(da,db)&&a<b;
        }
        private static int Priority(ArenaRelationship r)=>r==ArenaRelationship.Threat?0:r==ArenaRelationship.Prey?1:2;
    }
}
