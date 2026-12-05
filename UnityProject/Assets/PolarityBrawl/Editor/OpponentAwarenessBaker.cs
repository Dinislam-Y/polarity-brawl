using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.GhostBattle;
using TMPro;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Editor
{
    public static class OpponentAwarenessBaker
    {
        const string HudPath="Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
        const string TuningPath="Assets/PolarityBrawl/Resources/ArenaBotTuning.asset";
        const string Art="Assets/PolarityBrawl/Resources/EntryUI/Art/";
        [MenuItem("Polarity Brawl/Bake Opponent Awareness")]
        public static void Bake()
        {
            var tuning=AssetDatabase.LoadAssetAtPath<ArenaBotTuning>(TuningPath);
            if(tuning==null){tuning=ScriptableObject.CreateInstance<ArenaBotTuning>();AssetDatabase.CreateAsset(tuning,TuningPath);}
            var prefab=PrefabUtility.LoadPrefabContents(HudPath);
            try { AddView(prefab.GetComponent<GameplayHudPresenter>());PrefabUtility.SaveAsPrefabAsset(prefab,HudPath); }
            finally{PrefabUtility.UnloadPrefabContents(prefab);}
            AssetDatabase.SaveAssets();
        }
        static RectTransform Node(string name,Transform parent)
        {var go=new GameObject(name,typeof(RectTransform));go.transform.SetParent(parent,false);return (RectTransform)go.transform;}
        static void Stretch(RectTransform r){r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;}
        static UnityEngine.UI.Image Image(string name,Transform parent,string sprite=null,bool raycast=false)
        {
            var rect=Node(name,parent);var image=rect.gameObject.AddComponent<UnityEngine.UI.Image>();
            image.raycastTarget=raycast;
            if(sprite!=null){image.sprite=AssetDatabase.LoadAssetAtPath<Sprite>(Art+sprite+".png");image.type=UnityEngine.UI.Image.Type.Sliced;image.pixelsPerUnitMultiplier=5;}
            return image;
        }
        static TMP_Text Text(string name,Transform parent)
        {
            var text=Node(name,parent).gameObject.AddComponent<TextMeshProUGUI>();text.font=Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            text.fontSize=14;text.color=Color.white;text.raycastTarget=false;text.richText=false;text.enableWordWrapping=false;
            text.overflowMode=TextOverflowModes.Ellipsis;text.alignment=TextAlignmentOptions.MidlineLeft;return text;
        }
        static UnityEngine.UI.Button Button(string name,Transform parent)
        {
            var image=Image(name,parent,"hud-mode",true);image.color=new Color32(30,51,70,250);
            var button=image.gameObject.AddComponent<UnityEngine.UI.Button>();button.targetGraphic=image;
            var navigation=button.navigation;navigation.mode=UnityEngine.UI.Navigation.Mode.None;button.navigation=navigation;return button;
        }
        static MatchStandingRow Row(string name,Transform parent,bool full)
        {
            var background=Image(name,parent,"hud-mode");var row=background.gameObject.AddComponent<MatchStandingRow>();row.Background=background;
            row.Rank=Text("Rank",row.transform);row.Name=Text("Name",row.transform);row.Score=Text("Score",row.transform);
            row.Kills=Text("Kills",row.transform);row.Source=Text("Source",row.transform);row.Source.color=new Color32(190,213,221,255);
            row.Score.alignment=row.Kills.alignment=TextAlignmentOptions.MidlineRight;
            if(full){var element=row.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();element.preferredHeight=48; element.minHeight=48;}
            return row;
        }
        static void AddView(GameplayHudPresenter hud)
        {
            if(hud.GetComponentInChildren<MatchAwarenessHud>(true)!=null)return;
            var root=Node("MatchAwareness",hud.transform);var ui=root.gameObject.AddComponent<MatchAwarenessHud>();
            ui.View=Node("View",root);Stretch(ui.View);
            var markerRoot=Node("OpponentMarkers",ui.View);Stretch(markerRoot);
            var markerCanvas=markerRoot.gameObject.AddComponent<Canvas>();
            markerCanvas.overrideSorting=true;markerCanvas.sortingLayerID=hud.Canvas.sortingLayerID;
            markerCanvas.sortingOrder=hud.Canvas.sortingOrder-1;
            ui.Markers=new OpponentMarkerView[29];
            for(var i=0;i<29;i++)
            {
                var plate=Image("Opponent"+(i+1),markerRoot,"hud-mode");var marker=plate.gameObject.AddComponent<OpponentMarkerView>();
                marker.Plate=plate;plate.enabled=false;marker.Avatar=Image("IdentityColor",plate.transform,"joystick-handle");
                marker.Avatar.type=UnityEngine.UI.Image.Type.Simple;marker.Avatar.preserveAspect=true;marker.Avatar.gameObject.SetActive(false);
                marker.Arrow=Image("Direction",plate.transform,"joystick-up");marker.Arrow.type=UnityEngine.UI.Image.Type.Simple;
                marker.Arrow.rectTransform.pivot=new Vector2(.5f,.5f);
                var outline=marker.Arrow.gameObject.AddComponent<UnityEngine.UI.Outline>();outline.effectColor=new Color(.04f,.06f,.1f,1);outline.effectDistance=new Vector2(.7f,-.7f);
                marker.Caption=Text("ParticipantLabel",plate.transform);marker.Caption.fontSize=12;
                marker.Caption.enableWordWrapping=false;ui.Markers[i]=marker;plate.gameObject.SetActive(false);
            }
            ui.Compact=Node("CompactStandings",ui.View);ui.OpenButton=Button("OpenAllParticipants",ui.Compact);ui.Header=Text("Columns",ui.OpenButton.transform);
            ui.CompactRows=new MatchStandingRow[5];for(var i=0;i<5;i++)ui.CompactRows[i]=Row("Rank"+i,ui.Compact,false);
            ui.Feed=Node("MatchFeed",ui.View);ui.FeedRows=new TMP_Text[3];
            for(var i=0;i<3;i++)
            {
                var text=Text("Event"+i,ui.Feed);text.enableWordWrapping=true;text.outlineWidth=.2f;text.outlineColor=Color.black;ui.FeedRows[i]=text;
            }
            var overlay=Image("FullStandings",ui.View,null,true);overlay.color=new Color(0,0,0,.72f);ui.Full=overlay.rectTransform;
            var panel=Image("Panel",ui.Full,null,true);panel.color=new Color32(17,29,46,255);ui.FullPanel=panel.rectTransform;
            ui.FullHeader=Text("Title",ui.FullPanel);ui.CloseButton=Button("Close",ui.FullPanel);
            var close=Text("Caption",ui.CloseButton.transform);close.text="×";close.fontSize=28;close.alignment=TextAlignmentOptions.Center;Stretch(close.rectTransform);
            var scrollRoot=Node("Scroll",ui.FullPanel);ui.Scroll=scrollRoot.gameObject.AddComponent<UnityEngine.UI.ScrollRect>();ui.Scroll.horizontal=false;
            var viewport=Image("Viewport",scrollRoot,null,true);Stretch(viewport.rectTransform);viewport.color=Color.white;
            viewport.gameObject.AddComponent<UnityEngine.UI.Mask>().showMaskGraphic=false;
            var content=Node("Content",viewport.transform);content.anchorMin=new Vector2(0,1);content.anchorMax=Vector2.one;content.pivot=new Vector2(.5f,1);content.sizeDelta=Vector2.zero;
            var layout=content.gameObject.AddComponent<UnityEngine.UI.VerticalLayoutGroup>();layout.spacing=3;layout.childControlWidth=true;layout.childControlHeight=true;layout.childForceExpandHeight=false;
            var fitter=content.gameObject.AddComponent<UnityEngine.UI.ContentSizeFitter>();fitter.verticalFit=UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
            ui.Scroll.viewport=viewport.rectTransform;ui.Scroll.content=content;ui.Scroll.movementType=UnityEngine.UI.ScrollRect.MovementType.Clamped;
            ui.FullRows=new MatchStandingRow[30];for(var i=0;i<30;i++)ui.FullRows[i]=Row("Slot"+i,content,true);
            ui.Full.gameObject.SetActive(false);ui.View.gameObject.SetActive(false);EditorUtility.SetDirty(hud);
        }
    }
}
