using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Workshop.Editor
{
    public enum WorkshopTool {Select,Move,Rotate,Scale,Place,Road}
    public sealed partial class WorldWorkshopWindow:EditorWindow
    {
        [SerializeField] int tab;
        [SerializeField] bool advanced,grid=true,favourites,localAxes;
        [SerializeField] float gridSize=1,roadWidth=6;
        [SerializeField] bool twoWay=true,major;
        [SerializeField] string query="",category="",categoryName="";
        [SerializeField] GameObject selectedPrefab;
        [SerializeField] WorkshopTool tool;
        [SerializeField] Vector3 placementScale=Vector3.one;
        [SerializeField] float placementYaw;
        Vector2 scroll,catalogueScroll;
        int page;
        [NonSerialized] GUIStyle cardStyle;
        string message;
        readonly List<Vector3> roadPoints=new();
        GameObject target;
        Tool previousTool;
        Bounds? colliderProposal;
        PolarityArenaSession observedSession;
        PolarityArenaSession.WorkshopObservation? observation;
        bool visualLayer=true,colliderLayer=true,captureLayer=true,supportLayer=true,skeletonLayer;
        readonly List<Vector3> captureVertices=new();
        int dragGroup=-1;
        [MenuItem(WorkshopPaths.Menu)] public static void Open()
        {
            var window=GetWindow<WorldWorkshopWindow>();window.titleContent=new GUIContent("Мастерская мира");
            window.minSize=new Vector2(620,430);window.Show();
        }
        [Shortcut("Polarity Brawl/World Workshop",KeyCode.F10)] static void ShortcutOpen()=>Open();
        void OnEnable()
        {
            // Native GUIStyle state is not valid after an Editor domain reload.
            cardStyle=null;
            if(!Application.isBatchMode)previousTool=Tools.current;
            Selection.selectionChanged+=SelectionChanged;SceneView.duringSceneGui+=SceneGUI;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosing+=WorkspaceSceneClosing;
            EditorApplication.update+=RefreshObservation;WorkshopJournal.Changed+=Repaint;
            if(WorkshopCatalogue.instance.entries.Count==0)WorkshopCatalogue.instance.Rescan();
            SelectionChanged();
            // Batchmode verification has no native SceneView/Shortcut context. Keep the
            // serialized workshop tool, but do not ask Unity's ShortcutManager to switch Tools.
            if(!Application.isBatchMode)SetTool(tool);
            WorkshopDocument.Attach(SceneManager.GetActiveScene());
        }
        void OnDisable()
        {
            Selection.selectionChanged-=SelectionChanged;SceneView.duringSceneGui-=SceneGUI;
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosing-=WorkspaceSceneClosing;
            EditorApplication.update-=RefreshObservation;WorkshopJournal.Changed-=Repaint;
            if(!Application.isBatchMode)Tools.current=previousTool;
            if(observedSession!=null)observedSession.WorkshopObserved-=ReceiveObservation;
            WorkshopAnimation.StopPreview();
            if(contactProbe!=null)contactProbe.Dispose();
            ReleaseInput();RestoreWorkspaceVisibility();
        }
        void SelectionChanged()
        {
            target=WorkshopObjects.Root(Selection.activeGameObject);colliderProposal=null;editingCollider=null;observation=null;sectionSegments.Clear();nextSectionSample=0;
            if(target!=null && !EditorUtility.IsPersistent(target))WorkshopDocument.Attach(target.scene);
            if(target!=null)
            {
                var source=PrefabUtility.GetCorrespondingObjectFromSource(target);
                if(source!=null)WorkshopDocument.TrackSource(AssetDatabase.GetAssetPath(source));
                var author=target.GetComponent<CollectibleAuthoring>();
                if(author!=null&&author.definition!=null)WorkshopDocument.TrackSource(AssetDatabase.GetAssetPath(author.definition));
            }

            if(!Application.isBatchMode&&tool!=WorkshopTool.Select)Tools.current=Tool.None;
            Repaint();SceneView.RepaintAll();
        }
        void RefreshObservation()
        {
            // Domain reload restores Selection after OnEnable; do not keep the destroyed Play instance.
            if(target==null&&Selection.activeGameObject!=null)SelectionChanged();
            UpdateInputOwnership();RefreshWorkspaceVisibility();
            if(!EditorApplication.isPlaying){observation=null;return;}
            var session=WorkshopWorld.Session(SceneManager.GetActiveScene());
            if(session!=observedSession)
            {
                if(observedSession!=null)observedSession.WorkshopObserved-=ReceiveObservation;
                observedSession=session;if(session!=null)session.WorkshopObserved+=ReceiveObservation;
            }
            if(session!=null)session.WorkshopObservedBody=target!=null?target.GetComponent<RuntimeCollectibleBody>():null;
        }
        void ReceiveObservation(PolarityArenaSession.WorkshopObservation value){observation=value;Repaint();SceneView.RepaintAll();}
        void Execute(Action action)
        {
            try{action();message=null;}
            catch(Exception e){message=e.Message;Debug.LogWarning("Workshop: "+e.Message);}
            Repaint();SceneView.RepaintAll();
        }
        void OnGUI()
        {
            var scene=SceneManager.GetActiveScene();
            EditorGUIUtility.labelWidth=Mathf.Clamp(position.width*.4f,225,290);
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("WORLD WORKSHOP",EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();GUILayout.Label(EditorApplication.isPlaying?"ИСПЫТАНИЕ":"СТРОИТЕЛЬСТВО");
                if(WorkshopUIProbe.Button("?",EditorStyles.toolbarButton,GUILayout.Width(25)))WorkshopHelp.Open();
            }
            EditorGUILayout.LabelField("Карта",scene.name+(scene.isDirty?" • не сохранена":""));
            EditorGUILayout.LabelField("Цель записи",WorkshopSave.ScopeLabel);
            if(target!=null)EditorGUILayout.LabelField("Выбран",target.name+(EditorUtility.IsPersistent(target)?" · исходный prefab, только чтение":" · экземпляр"));
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button(EditorApplication.isPlaying?"■ Остановить":"▶ Играть",GUILayout.Height(29)))
                    Execute(()=>{if(EditorApplication.isPlaying)EditorApplication.ExitPlaymode();else WorkshopTrials.EnterManual();});
                using(new EditorGUI.DisabledScope(!EditorApplication.isPlaying))
                {
                    if(WorkshopUIProbe.Button(EditorApplication.isPaused?"▶ Продолжить":"Ⅱ Пауза",GUILayout.Height(29)))EditorApplication.isPaused=!EditorApplication.isPaused;
                    if(WorkshopUIProbe.Button("Шаг",GUILayout.Height(29)))Execute(WorkshopTrials.Step);
                }
                if(WorkshopUIProbe.Button("Сохранить карту",GUILayout.Height(29)))Execute(WorkshopDocument.SaveScene);
            }
            tab=GUILayout.Toolbar(tab,new[]{"Мир","Объект","Дороги","Анимация","Испытания","Изменения"},GUILayout.Height(30));
            WorkshopUIProbe.Mark("tabs",GUILayoutUtility.GetLastRect());
            if(!string.IsNullOrEmpty(message))EditorGUILayout.HelpBox(message,MessageType.Warning);
            if(!string.IsNullOrEmpty(WorkshopDocument.LastError))EditorGUILayout.HelpBox("Черновик: "+WorkshopDocument.LastError,MessageType.Warning);
            scroll.x=0;scroll=EditorGUILayout.BeginScrollView(scroll,false,false);
            EditorGUILayout.BeginVertical(GUILayout.Width(Mathf.Max(320,position.width-36)),GUILayout.MinWidth(0));
            advanced=EditorGUILayout.Foldout(advanced,"Дополнительно",true);WorkshopUIProbe.Mark("advanced",GUILayoutUtility.GetLastRect());
            if(advanced)localAxes=EditorGUILayout.Toggle("Локальные оси",localAxes);
            switch(tab)
            {
                case 0:DrawWorld();break;
                case 1:DrawObject();break;
                case 2:DrawRoads();break;
                case 3:WorkshopAnimation.Draw(target,Execute);break;
                case 4:WorkshopTrials.Draw(target,Execute);break;
                case 5:WorkshopSave.Draw(target,Execute);break;
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Изменений: "+WorkshopJournal.Changes.Count);
                GUILayout.FlexibleSpace();
                if(WorkshopUIProbe.Button("↶ Отменить",EditorStyles.toolbarButton))Undo.PerformUndo();
                if(WorkshopUIProbe.Button("↷ Повторить",EditorStyles.toolbarButton))Undo.PerformRedo();
            }
        }
        void SetTool(WorkshopTool value)
        {
            tool=value;
            if(!Application.isBatchMode)Tools.current=value==WorkshopTool.Select?Tool.View:Tool.None;
            SceneView.RepaintAll();
        }
        void DrawWorld()
        {
            EditorGUILayout.HelpBox("Выберите карточку → «Поставить» → щёлкните в Scene View. Esc отменяет размещение. Виды и камера не меняют игровую камеру.",MessageType.Info);
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button("Открыть карту"))Execute(()=>{
                    string path=EditorUtility.OpenFilePanel("Карта",Application.dataPath,"unity");
                    if(!string.IsNullOrEmpty(path)){if(!path.StartsWith(Application.dataPath+"/",StringComparison.Ordinal))throw new InvalidOperationException("Выберите сцену в этом проекте.");WorkshopWorld.Open("Assets"+path.Substring(Application.dataPath.Length));}
                });
                if(WorkshopUIProbe.Button("Новая на основе"))Execute(()=>CreateMap(true));
                if(WorkshopUIProbe.Button("Копия карты"))Execute(()=>CreateMap(false));
            }
            int selected=GUILayout.Toolbar((int)tool,new[]{"Выбрать","Двигать","Вращать","Размер","Поставить","Дорога"},GUILayout.Width(position.width-36),GUILayout.MinWidth(0));
            WorkshopUIProbe.Mark("world-tools",GUILayoutUtility.GetLastRect());
            if(selected!=(int)tool)SetTool((WorkshopTool)selected);
            using(new EditorGUILayout.HorizontalScope())
            {
                grid=EditorGUILayout.ToggleLeft("Сетка",grid,GUILayout.Width(65));WorkshopUIProbe.Mark("grid-enabled",GUILayoutUtility.GetLastRect());gridSize=EditorGUILayout.FloatField(gridSize,GUILayout.Width(60));
                if(WorkshopUIProbe.Button("Сверху"))View(Quaternion.Euler(90,0,0));
                if(WorkshopUIProbe.Button("Сбоку"))View(Quaternion.Euler(0,90,0));
                if(WorkshopUIProbe.Button("Фокус"))SceneView.lastActiveSceneView?.FrameSelected();
            }
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button("Копировать"))Execute(WorkshopWorld.Duplicate);
                if(WorkshopUIProbe.Button("Удалить"))Execute(WorkshopWorld.Delete);
            }
            if(WorkshopUIProbe.Button("Сохранить выделение как участок"))Execute(()=>{
                string path=EditorUtility.SaveFilePanelInProject("Участок","Новый участок","prefab","Выберите путь нового участка",WorkshopPaths.AssetRoot);
                if(!string.IsNullOrEmpty(path)){WorkshopPaths.EnsureFolder(Path.GetDirectoryName(path));WorkshopWorld.SaveBlock(WorkshopWorld.SelectedRoots(),path);WorkshopCatalogue.instance.Rescan();}
            });
            if(WorkshopUIProbe.Button("Добавить выбранный предмет в каталог"))Execute(WorkshopTemplate.SaveSelection);
            DrawMapSettings();
            DrawCatalogue();
        }
        void CreateMap(bool empty)
        {
            string path=EditorUtility.SaveFilePanelInProject(empty?"Новая карта":"Копия карты","Workshop Map","unity","Будет создана отдельная карта.","Assets");
            if(!string.IsNullOrEmpty(path))WorkshopWorld.CreateFromCurrent(path,empty);
        }
        void View(Quaternion rotation)
        {
            var view=SceneView.lastActiveSceneView;if(view==null)return;
            view.LookAt(target!=null?target.transform.position:view.pivot,rotation,Mathf.Max(8,view.size),true);view.Repaint();
        }
        void DrawCatalogue()
        {
            GUILayout.Space(8);EditorGUILayout.LabelField("КАТАЛОГ",EditorStyles.boldLabel);
            using(new EditorGUILayout.HorizontalScope())
            {
                query=EditorGUILayout.TextField(query,EditorStyles.toolbarSearchField,GUILayout.MinWidth(0),GUILayout.Width(position.width-158));WorkshopUIProbe.Mark("catalogue-search",GUILayoutUtility.GetLastRect());favourites=GUILayout.Toggle(favourites,"★",GUILayout.Width(28));
                if(WorkshopUIProbe.Button("Обновить",GUILayout.Width(78)))Execute(()=>WorkshopCatalogue.instance.Rescan(advanced));
            }
            var categories=new[]{"Все категории"}.Concat(WorkshopCatalogue.instance.categories).ToArray();
            int ci=Array.IndexOf(categories,category);if(ci<0)ci=0;
            ci=EditorGUILayout.Popup("Категория",ci,categories);WorkshopUIProbe.Mark("category",GUILayoutUtility.GetLastRect());category=ci==0?"":categories[ci];
            if(advanced)
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    categoryName=EditorGUILayout.TextField(categoryName,GUILayout.Width(Mathf.Max(140,position.width-330)),GUILayout.MinWidth(0));
                    if(WorkshopUIProbe.Button("Создать категорию"))Execute(()=>WorkshopCatalogue.instance.AddCategory(categoryName));
                    if(WorkshopUIProbe.Button("Переименовать"))Execute(()=>WorkshopCatalogue.instance.RenameCategory(category,categoryName));
                }
            }
            var entries=WorkshopCatalogue.instance.Search(query,category,favourites).Where(e=>advanced||e.prepared||!string.IsNullOrEmpty(e.issue)&&e.issue.StartsWith("MISSING:",StringComparison.Ordinal)).ToArray();
            int pages=Math.Max(1,(entries.Length+23)/24);page=Mathf.Clamp(page,0,pages-1);
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button("←",GUILayout.Width(35)))page=Math.Max(0,page-1);
                GUILayout.Label($"{entries.Length} объектов · страница {page+1}/{pages}",GUILayout.MinWidth(0));
                if(WorkshopUIProbe.Button("→",GUILayout.Width(35)))page=Math.Min(pages-1,page+1);
            }
            int columns=Mathf.Max(2,(int)((position.width-40)/205));float cellWidth=(position.width-44)/columns;
            cardStyle??=new GUIStyle(GUI.skin.button){imagePosition=ImagePosition.ImageAbove,wordWrap=true,fontSize=11,alignment=TextAnchor.MiddleCenter,clipping=TextClipping.Clip};
            var visible=entries.Skip(page*24).Take(24).ToArray();
            for(int i=0;i<visible.Length;i+=columns)
            using(new EditorGUILayout.HorizontalScope())
                for(int j=i;j<Math.Min(i+columns,visible.Length);j++)
                {
                    var entry=visible[j];string path=AssetDatabase.GUIDToAssetPath(entry.guid);var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox,GUILayout.Width(cellWidth-6)))
                    {
                        var image=prefab!=null?AssetPreview.GetAssetPreview(prefab)??AssetPreview.GetMiniThumbnail(prefab):null;
                        if(GUILayout.Button(new GUIContent(WorkshopCatalogue.DisplayName(entry.label),image,path),cardStyle,GUILayout.Width(cellWidth-14),GUILayout.Height(130)))
                        {selectedPrefab=prefab;placementScale=prefab!=null?prefab.transform.localScale:Vector3.one;placementYaw=0;SetTool(WorkshopTool.Place);}
                        WorkshopUIProbe.Mark("card:"+entry.guid,GUILayoutUtility.GetLastRect());
                        EditorGUILayout.LabelField(entry.kind??entry.category,EditorStyles.miniLabel,GUILayout.Width(cellWidth-14),GUILayout.MinWidth(0));
                        if(!string.IsNullOrEmpty(entry.issue))EditorGUILayout.LabelField(entry.issue,EditorStyles.wordWrappedMiniLabel,GUILayout.Width(cellWidth-14),GUILayout.MinWidth(0));
                        using(new EditorGUILayout.HorizontalScope())
                        {
                            if(GUILayout.Button(entry.favourite?"★":"☆",GUILayout.Width(28)))WorkshopCatalogue.instance.ToggleFavourite(entry);
                            if(WorkshopUIProbe.Button("Источник",GUILayout.MinWidth(0))){Selection.activeObject=prefab;EditorGUIUtility.PingObject(prefab);}
                        }
                        if(advanced)
                        {
                            int current=Math.Max(0,WorkshopCatalogue.instance.categories.IndexOf(entry.category));
                            int next=EditorGUILayout.Popup(current,WorkshopCatalogue.instance.categories.ToArray(),GUILayout.Width(cellWidth-14));
                            if(next!=current)WorkshopCatalogue.instance.SetCategory(entry.guid,WorkshopCatalogue.instance.categories[next]);
                        }
                    }
                }
            if(!advanced)EditorGUILayout.HelpBox("Показаны игровые шаблоны. Сырые исходные ассеты доступны в «Дополнительно» и могут требовать подготовки материалов и физики.",MessageType.None);
            if(selectedPrefab!=null)
            {
                EditorGUILayout.LabelField("Будет размещён",selectedPrefab.name);
                placementYaw=EditorGUILayout.FloatField("Поворот, °",placementYaw);WorkshopUIProbe.Mark("rotation",GUILayoutUtility.GetLastRect());
                if(advanced)placementScale=EditorGUILayout.Vector3Field("Размер X/Y/Z",placementScale);
            }
        }
    }
}
