using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static partial class MapEditorAdminM4Controller
    {
        internal sealed class HistoryEntry
        {
            public string label;
            public string before;
            public string after;
        }

        internal static readonly List<HistoryEntry> History = new();
        static readonly Dictionary<string, LineRenderer> RoadLines = new(StringComparer.Ordinal);
        static readonly List<EventTrigger.Entry> TriggerEntries = new();

        internal static MapAdminM4Plan plan;
        static Camera mapCamera;
        static EventTrigger mapTrigger;
        static Material lineMaterial;
        static LineRenderer drawLine;
        internal static bool bound;
        static bool hoverValid;
        static Vector3 hoverPoint;
        internal static int historyCursor;
        internal static string historySourcePath;

        static TMP_FontAsset font;
        static GameObject roadControlsRoot, roadContextRoot;
        static Button modeButton, drawButton, finishButton, cancelButton, twoWayButton, majorButton,
            gridButton, deleteButton, undoButton, redoButton, saveButton, retryButton;
        static TMP_InputField widthInput;
        static TMP_Text statusText, selectedText, mapText;
        static Button topUndo, topRedo, topSave;

        public static bool Active => bound;
        public static bool ConsumesMapInput => bound && plan != null && plan.roadMode;
        public static bool Drawing => plan?.drawing ?? false;
        public static bool Dirty => plan?.dirty ?? false;
        public static string SelectedRoadToken => plan?.selectedRoadToken;

        public static void BuildUi(RectTransform canvasRoot, TMP_FontAsset approvedFont)
        {
            if (canvasRoot == null || approvedFont == null) return;
            font = approvedFont;
            if (FindOptional<RectTransform>("M4 Mode Strip") != null) return;

            var strip = Panel("M4 Mode Strip", canvasRoot, new Color(.025f, .032f, .046f, .95f),
                new Vector2(.015f, .745f), new Vector2(.665f, .825f));
            modeButton = Button(strip, "ДОРОГИ", new Vector2(.01f,.13f), new Vector2(.135f,.87f),
                new Color(.08f,.43f,.5f,1));
            modeButton.gameObject.name = "M4 Road Mode";

            var controls = Panel("M4 Road Controls", strip, new Color(0,0,0,0),
                new Vector2(.275f,0), Vector2.one);
            roadControlsRoot = controls.gameObject;
            string[] labels = { "РИСОВАТЬ", "ГОТОВО", "ОТМЕНА", "ДВУСТ.", "ГЛАВНАЯ", "СЕТКА", "УДАЛИТЬ" };
            string[] names = { "M4 Draw", "M4 Finish", "M4 Cancel", "M4 TwoWay", "M4 Major", "M4 Grid", "M4 Delete" };
            float gap=.006f, w=(1f-gap*(labels.Length+1))/labels.Length;
            for(int i=0;i<labels.Length;i++)
            {
                float x=gap+i*(w+gap);
                var b=Button(controls,labels[i],new Vector2(x,.13f),new Vector2(x+w,.87f),
                    new Color(.13f,.16f,.22f,1));
                b.gameObject.name=names[i];
            }

            var context = Panel("M4 Road Context", canvasRoot, new Color(.025f,.032f,.046f,.94f),
                new Vector2(.675f,.37f),new Vector2(.985f,.595f));
            roadContextRoot=context.gameObject;
            Text(context,"M4 · ДОРОГИ",12,FontStyles.Bold,TextAlignmentOptions.MidlineLeft,
                new Vector2(.05f,.84f),new Vector2(.95f,.98f),new Color(.18f,.92f,1));
            mapText=Text(context,"Карта",11,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.05f,.69f),new Vector2(.95f,.84f),new Color(.62f,.7f,.82f));
            mapText.gameObject.name="M4 Map Text";
            selectedText=Text(context,"Улица не выбрана",14,FontStyles.Bold,TextAlignmentOptions.TopLeft,
                new Vector2(.05f,.53f),new Vector2(.95f,.70f),Color.white);
            selectedText.gameObject.name="M4 Selected Road";

            Text(context,"ШИРИНА",9,FontStyles.Bold,TextAlignmentOptions.Center,
                new Vector2(.05f,.38f),new Vector2(.24f,.51f),Color.white);
            widthInput=Input(context,"M4 Width","6.0",
                new Vector2(.25f,.38f),new Vector2(.49f,.51f));
            retryButton=Button(context,"ОБНОВИТЬ SAVE",
                new Vector2(.52f,.38f),new Vector2(.95f,.51f),new Color(.58f,.31f,.08f,1));
            retryButton.gameObject.name="M4 Retry";

            statusText=Text(context,"Режим объектов",10,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.05f,.20f),new Vector2(.95f,.36f),new Color(.82f,.88f,.95f));
            statusText.gameObject.name="M4 Status";

            undoButton=Button(context,"ОТМЕНИТЬ",
                new Vector2(.05f,.04f),new Vector2(.27f,.17f),new Color(.13f,.16f,.22f,1));
            undoButton.gameObject.name="M4 Undo";
            redoButton=Button(context,"ПОВТОРИТЬ",
                new Vector2(.29f,.04f),new Vector2(.51f,.17f),new Color(.13f,.16f,.22f,1));
            redoButton.gameObject.name="M4 Redo";
            saveButton=Button(context,"СОХРАНИТЬ ДОРОГИ",
                new Vector2(.54f,.04f),new Vector2(.95f,.17f),new Color(.05f,.65f,.72f,1));
            saveButton.gameObject.name="M4 Save";

            roadControlsRoot.SetActive(false);
            roadContextRoot.SetActive(false);
            BuildTopologyUi(canvasRoot);
            BuildMapBlocksUi(canvasRoot);
        }

        public static void Bind(Camera camera)
        {
            if (!EditorApplication.isPlaying) return;
            mapCamera=camera ?? throw new InvalidOperationException("M4 camera is missing.");
            EnsureRuntimeUi();
            BindUi();
            EnsurePlan();
            BindMapInput();
            bound=true;
            RebuildRoadLines();
            RebuildTopologyArrows();
            ApplyRoadModeVisuals();
            ShowResult();
            RefreshUi();
        }

        public static void Unbind()
        {
            bound=false;
            hoverValid=false;
            DestroyLines();
            DestroyTransient(lineMaterial);
            lineMaterial=null;
            if(mapTrigger!=null && TriggerEntries.Count>0)
                foreach(var entry in TriggerEntries) mapTrigger.triggers.Remove(entry);
            TriggerEntries.Clear();
            UnbindTopology();
            UnbindMapBlocks();
            mapTrigger=null;
            mapCamera=null;
            ResetHistory();
            historySourcePath=null;
        }

        public static void Tick()
        {
            if(!bound || !EditorApplication.isPlaying || plan==null) return;
            if(plan.drawing)
            {
                if(UnityEngine.Input.GetKeyDown(KeyCode.Escape)) CancelDraw();
                else
                {
                    UpdateHover();
                    UpdateDrawLine();
                }
            }
            TickTopology();
            TickMapBlocks();
            if (!MapEditorAdminM5Controller.Active) NormalizeTopBarButtonLabels();
            RefreshUi();
        }

        static void EnsurePlan()
        {
            if(!MapEditorAdminM4Workspace.Active)
            {
                plan=new MapAdminM4Plan();
                MapEditorAdminM4State.SaveDraft(plan);
                SyncHistorySource(plan.sourceScenePath);
                return;
            }
            string source=MapEditorAdminM4Workspace.AuthoringSourceScenePath;
            string hash=MapEditorAdminM4Workspace.AuthoringSourceHash;
            plan=MapEditorAdminM4State.LoadDraft();
            if(plan==null || plan.sourceScenePath!=source)
            {
                plan=new MapAdminM4Plan
                {
                    sourceScenePath=source,
                    sourceHash=hash,
                    grid=true,
                    gridSize=1f
                };
                SaveDraft();
            }
            else if(!plan.dirty)
            {
                plan.sourceHash=hash;
                SaveDraft();
            }
            plan.roads??=new List<MapAdminM4RoadDraft>();
            plan.turns??=new List<MapAdminM4TurnDraft>();
            plan.routes??=new List<MapAdminM4RouteDraft>();
            plan.map??=new MapAdminM4MapDraft();
            plan.drawPoints??=new List<Vector3>();
            InitializeMapDraft();
            SaveDraft();
            SyncHistorySource(plan.sourceScenePath);
        }

        static void BindUi()
        {
            modeButton=Find<Button>("M4 Road Mode");
            roadControlsRoot=FindRect("M4 Road Controls").gameObject;
            roadContextRoot=FindRect("M4 Road Context").gameObject;
            drawButton=Find<Button>("M4 Draw");
            finishButton=Find<Button>("M4 Finish");
            cancelButton=Find<Button>("M4 Cancel");
            twoWayButton=Find<Button>("M4 TwoWay");
            majorButton=Find<Button>("M4 Major");
            gridButton=Find<Button>("M4 Grid");
            deleteButton=Find<Button>("M4 Delete");
            undoButton=Find<Button>("M4 Undo");
            redoButton=Find<Button>("M4 Redo");
            saveButton=Find<Button>("M4 Save");
            retryButton=Find<Button>("M4 Retry");
            widthInput=Find<TMP_InputField>("M4 Width");
            statusText=Find<TMP_Text>("M4 Status");
            selectedText=Find<TMP_Text>("M4 Selected Road");
            mapText=Find<TMP_Text>("M4 Map Text");
            topUndo=Find<Button>("M1 Undo");
            topRedo=Find<Button>("M1 Redo");
            topSave=Find<Button>("M1 Save");
            NormalizeTopBarButtonLabels();

            Hook(modeButton,ToggleRoadMode);
            Hook(drawButton,BeginDraw);
            Hook(finishButton,FinishDraw);
            Hook(cancelButton,CancelDraw);
            Hook(twoWayButton,ToggleTwoWay);
            Hook(majorButton,ToggleMajor);
            Hook(gridButton,ToggleGrid);
            Hook(deleteButton,DeleteSelected);
            Hook(undoButton,UndoRoad);
            Hook(redoButton,RedoRoad);
            Hook(saveButton,RequestSave);
            Hook(retryButton,RetryConflict);
            widthInput.onEndEdit.RemoveAllListeners();
            widthInput.onEndEdit.AddListener(SetWidth);
            BindTopologyUi();
            BindMapBlocksUi();
        }

        static readonly (string name,string full,string compact)[] TopBarLabels=
        {
            ("M1 Undo","ОТМЕНИТЬ","ОТМ."),
            ("M1 Redo","ПОВТОРИТЬ","ПОВТ."),
            ("M1 Legacy","ТЕХ. РЕЖИМ","ТЕХ."),
            ("M1 Save","СОХРАНИТЬ","СОХР.")
        };

        static void NormalizeTopBarButtonLabels()
        {
            if (MapEditorAdminM5Controller.Active) return;
            var canvas=FindOptional<RectTransform>("Visual Admin Canvas");
            float viewportWidth=canvas!=null?canvas.rect.width:Screen.width;
            bool narrow=viewportWidth<900;
            foreach(var item in TopBarLabels)
            {
                var button=FindOptional<Button>(item.name);
                var label=button?.GetComponentInChildren<TMP_Text>(true);
                if(label==null)continue;
                string expected=narrow?item.compact:item.full;
                if(label.text!=expected)label.text=expected;
                label.enableAutoSizing=true;
                label.fontSizeMin=6;
                label.fontSizeMax=14;
                label.textWrappingMode=TextWrappingModes.NoWrap;
                label.overflowMode=TextOverflowModes.Ellipsis;
            }
        }

        static void Hook(Button button, Action action)
        {
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(()=>action());
        }

        static void BindMapInput()
        {
            var surface=GameObject.Find("Map Input") ?? throw new InvalidOperationException("Map Input is missing.");
            mapTrigger=surface.GetComponent<EventTrigger>() ?? surface.AddComponent<EventTrigger>();
            AddTrigger(EventTriggerType.PointerDown,data=>RoadPointerDown((PointerEventData)data));
        }

        static void AddTrigger(EventTriggerType type, UnityEngine.Events.UnityAction<BaseEventData> action)
        {
            var entry=new EventTrigger.Entry { eventID=type, callback=new EventTrigger.TriggerEvent() };
            entry.callback.AddListener(action);
            mapTrigger.triggers.Add(entry);
            TriggerEntries.Add(entry);
        }

        static void ToggleRoadMode()
        {
            if(plan==null) return;
            if(!plan.roadMode)
            {
                if(!MapEditorAdminM4Workspace.Active)
                {
                    NotifyBlocked("Source-карта не выбрана. Откройте её через КАРТА, ДРУГАЯ >, ОТКРЫТЬ.");
                    return;
                }
                string m3Block=M3WorkBlockReason();
                if(m3Block!=null)
                {
                    NotifyBlocked(m3Block);
                    return;
                }
                plan.roadMode=true;
                plan.mapMode=false;
                SaveDraft();
                ApplyRoadModeVisuals();
                SetStatus("Режим дорог: рисуйте или выберите улицу.");
            }
            else
            {
                if(plan.drawing || plan.dirty)
                {
                    SetStatus("Сначала завершите/отмените рисование; дорожные изменения сохраните или откатите кнопкой ОТМЕНИТЬ.");
                    return;
                }
                plan.roadMode=false;
                SaveDraft();
                ApplyRoadModeVisuals();
                SetStatus("Режим объектов.");
            }
        }

        static void ApplyRoadModeVisuals()
        {
            bool roads=plan!=null && plan.roadMode;
            bool maps=plan!=null && plan.mapMode;
            bool m4=roads||maps;
            if(roadControlsRoot!=null) roadControlsRoot.SetActive(roads);
            if(roadContextRoot!=null) roadContextRoot.SetActive(roads);
            SetTopologyVisible(roads);
            SetMapBlocksVisible(maps);
            var m3Toolbar=GameObject.Find("M3 Toolbar");
            var m3Inspector=GameObject.Find("M3 Inspector");
            var oldStatus=GameObject.Find("Status Card");
            if(m3Toolbar!=null) m3Toolbar.SetActive(!m4);
            if(m3Inspector!=null) m3Inspector.SetActive(!m4);
            if(oldStatus!=null) oldStatus.SetActive(!m4);
            if(m4)
            {
                Hook(topUndo,UndoRoad);
                Hook(topRedo,RedoRoad);
                Hook(topSave,RequestSave);
            }
            else MapEditorAdminM3Controller.RestoreUiBindings();
        }

        internal static void BeginDraw()
        {
            if(!ConsumesMapInput) { ToggleRoadMode(); if(!ConsumesMapInput)return; }
            if(plan.dirty && !string.IsNullOrEmpty(plan.selectedRoadToken))
            {
                SetStatus("Сначала сохраните правку улицы (СОХРАНИТЬ ДОРОГИ) или откатите её кнопкой ОТМЕНИТЬ.");
                return;
            }
            plan.drawing=true;
            plan.drawPoints.Clear();
            plan.selectedRoadToken=null;
            hoverValid=false;
            DestroyDrawLine();
            SaveDraft();
            SetStatus("Рисование новой дороги: кликайте точки на карте. «ГОТОВО» — завершить, Esc — отмена.");
        }

        internal static void CancelDraw()
        {
            if(plan==null || !plan.drawing) return;
            plan.drawing=false;
            plan.drawPoints.Clear();
            hoverValid=false;
            DestroyDrawLine();
            SaveDraft();
            SetStatus("Рисование отменено — source-карта не изменена.");
        }

        internal static void FinishDraw()
        {
            if(plan==null || !plan.drawing) return;
            if(plan.drawPoints.Count<2)
            {
                SetStatus("Для дороги нужны минимум две точки.");
                return;
            }
            for(int i=1;i<plan.drawPoints.Count;i++)
                if(Vector3.Distance(plan.drawPoints[i-1],plan.drawPoints[i])<.05f)
                {
                    SetStatus("Слишком короткий участок дороги.");
                    return;
                }
            string before=Snapshot();
            var draft=new MapAdminM4RoadDraft
            {
                token="road-draft-"+Guid.NewGuid().ToString("N"),
                displayName="Новая улица",
                points=plan.drawPoints.ToArray(),
                width=plan.drawWidth,
                twoWay=plan.drawTwoWay,
                majorRoad=plan.drawMajor
            };
            plan.roads.Add(draft);
            plan.selectedRoadToken=draft.token;
            plan.drawing=false;
            plan.drawPoints.Clear();
            plan.dirty=true;
            hoverValid=false;
            DestroyDrawLine();
            PushHistory("Нарисовать дорогу",before);
            RebuildRoadLines();
            SetStatus("Дорожный draft создан. Source изменится только после Save.");
        }

        static void RoadPointerDown(PointerEventData data)
        {
            if(!ConsumesMapInput || data.button!=PointerEventData.InputButton.Left) return;
            if(!GroundPoint(data.position,out var point)) return;
            if(plan.grid) point=Snap(point);
            if(plan.drawing)
            {
                if(plan.drawPoints.Count>0 && Vector3.Distance(plan.drawPoints[^1],point)<.05f)
                {
                    SetStatus("Точка слишком близко к предыдущей.");
                    return;
                }
                plan.drawPoints.Add(point);
                SaveDraft();
                UpdateDrawLine();
                SetStatus("Точек дороги: "+plan.drawPoints.Count);
                return;
            }
            SelectNearestRoad(point);
        }

        static void SelectNearestRoad(Vector3 point)
        {
            MapAdminM4RoadDraft best=null;
            float bestDistance=float.PositiveInfinity;
            foreach(var draft in AllRoadDraftCandidates())
            {
                if(draft.deleted || draft.points==null || draft.points.Length<2) continue;
                float distance=PolylineDistanceXZ(point,draft.points);
                float threshold=Mathf.Max(1.25f,draft.width*.5f+1f);
                if(distance<=threshold && distance<bestDistance)
                {
                    best=draft;
                    bestDistance=distance;
                }
            }
            plan.selectedRoadToken=best?.token;
            SaveDraft();
            RebuildRoadLines();
            SetStatus(best==null ? "Улица не выбрана." : "Выбрано: "+best.displayName);
        }

        static IEnumerable<MapAdminM4RoadDraft> AllRoadDraftCandidates()
        {
            var yielded=new HashSet<string>(StringComparer.Ordinal);
            foreach(var draft in plan.roads)
            {
                yielded.Add(draft.sourceRoadId ?? draft.token);
                yield return draft;
            }
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            foreach(var road in WorkshopWorld.InScene<WorkshopRoadSegment>(scene))
            {
                if(yielded.Contains(road.roadId)) continue;
                yield return SnapshotRoad(road,false);
            }
        }

        static MapAdminM4RoadDraft SnapshotRoad(WorkshopRoadSegment road,bool add)
        {
            var old=plan.roads.FirstOrDefault(x=>x.sourceRoadId==road.roadId);
            if(old!=null) return old;
            var draft=new MapAdminM4RoadDraft
            {
                token="road-existing-"+road.roadId,
                sourceRoadId=road.roadId,
                displayName=string.IsNullOrWhiteSpace(road.displayName)?"Улица":road.displayName,
                points=road.points.Select(road.transform.TransformPoint).ToArray(),
                width=road.width,
                twoWay=road.twoWay,
                majorRoad=road.majorRoad
            };
            if(add) plan.roads.Add(draft);
            return draft;
        }

        static MapAdminM4RoadDraft SelectedDraft(bool materialize=true)
        {
            if(string.IsNullOrEmpty(plan.selectedRoadToken)) return null;
            var draft=plan.roads.FirstOrDefault(x=>x.token==plan.selectedRoadToken);
            if(draft!=null) return draft;
            if(plan.selectedRoadToken.StartsWith("road-existing-",StringComparison.Ordinal))
            {
                string id=plan.selectedRoadToken.Substring("road-existing-".Length);
                var road=WorkshopWorld.InScene<WorkshopRoadSegment>(UnityEngine.SceneManagement.SceneManager.GetActiveScene())
                    .FirstOrDefault(x=>x.roadId==id);
                if(road==null)return null;
                draft=SnapshotRoad(road,materialize);
                if(materialize) SaveDraft();
                return draft;
            }
            return null;
        }

        internal static void SetWidth(string raw)
        {
            if(!ConsumesMapInput) return;
            bool drawing=plan.drawing;
            var selected=drawing?null:SelectedDraft();
            if(!drawing && selected==null) { SetStatus("Сначала выберите улицу."); return; }
            if(!float.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out var width) &&
               !float.TryParse(raw,NumberStyles.Float,CultureInfo.CurrentCulture,out width) ||
               !float.IsFinite(width) || width<.25f)
            {
                SetStatus("Ширина дороги должна быть не меньше 0,25 м.");
                if(widthInput!=null)
                    widthInput.SetTextWithoutNotify((drawing?plan.drawWidth:selected.width).ToString("0.##",CultureInfo.InvariantCulture));
                return;
            }
            if(drawing)
            {
                plan.drawWidth=width;
                SaveDraft();
                UpdateDrawLine();
                SetStatus("Ширина новой дороги: "+width.ToString("0.##",CultureInfo.InvariantCulture)+" м.");
                return;
            }
            string before=Snapshot();
            selected.width=width;
            plan.dirty=true;
            PushHistory("Ширина дороги",before);
            RebuildRoadLines();
            SetStatus("Ширина улицы обновлена в draft: "+width.ToString("0.##",CultureInfo.InvariantCulture)+" м. Source изменится только после Save.");
        }

        internal static void ToggleTwoWay()
        {
            if(plan.drawing)
            {
                plan.drawTwoWay=!plan.drawTwoWay;
                SaveDraft();
                SetStatus(plan.drawTwoWay?"Новая дорога: двусторонняя.":"Новая дорога: односторонняя.");
                return;
            }
            var selected=SelectedDraft();
            if(selected==null){SetStatus("Сначала выберите улицу.");return;}
            string before=Snapshot();
            selected.twoWay=!selected.twoWay;
            plan.dirty=true;
            PushHistory("Направление дороги",before);
            RebuildRoadLines();
            SetStatus(selected.twoWay
                ?"Draft: улица двусторонняя. Source изменится только после Save."
                :"Draft: улица односторонняя. Source изменится только после Save.");
        }

        internal static void ToggleMajor()
        {
            if(plan.drawing)
            {
                plan.drawMajor=!plan.drawMajor;
                SaveDraft();
                SetStatus(plan.drawMajor?"Новая дорога: главная.":"Новая дорога: второстепенная.");
                return;
            }
            var selected=SelectedDraft();
            if(selected==null){SetStatus("Сначала выберите улицу.");return;}
            string before=Snapshot();
            selected.majorRoad=!selected.majorRoad;
            plan.dirty=true;
            PushHistory("Приоритет дороги",before);
            RebuildRoadLines();
            SetStatus(selected.majorRoad
                ?"Draft: улица главная. Source изменится только после Save."
                :"Draft: улица второстепенная. Source изменится только после Save.");
        }

        static void ToggleGrid()
        {
            plan.grid=!plan.grid;
            SaveDraft();
            SetStatus(plan.grid?"Сетка дорог включена.":"Свободное рисование дорог.");
        }

        internal static void DeleteSelected()
        {
            if(plan.drawing){SetStatus("Удалять можно выбранную улицу — завершите или отмените рисование.");return;}
            var selected=SelectedDraft();
            if(selected==null){SetStatus("Сначала выберите улицу.");return;}
            string before=Snapshot();
            selected.deleted=true;
            plan.dirty=true;
            PushHistory("Удалить дорогу",before);
            RebuildRoadLines();
            SetStatus("Удаление помечено в draft. Source изменится только после Save.");
        }

        internal static void UndoRoad()
        {
            if(historyCursor<=0)return;
            historyCursor--;
            plan=JsonUtility.FromJson<MapAdminM4Plan>(History[historyCursor].before);
            SaveDraft();
            RebuildRoadLines();
            SetStatus("Отменено: "+History[historyCursor].label);
        }

        internal static void RedoRoad()
        {
            if(historyCursor>=History.Count)return;
            var entry=History[historyCursor++];
            plan=JsonUtility.FromJson<MapAdminM4Plan>(entry.after);
            SaveDraft();
            RebuildRoadLines();
            SetStatus("Повторено: "+entry.label);
        }

        static void PushHistory(string label,string before)
        {
            string after=Snapshot();
            if(before==after)return;
            if(historyCursor<History.Count)History.RemoveRange(historyCursor,History.Count-historyCursor);
            History.Add(new HistoryEntry { label=label,before=before,after=after });
            historyCursor=History.Count;
            SaveDraft();
            RefreshUi();
        }

        static string Snapshot()=>JsonUtility.ToJson(plan);

        internal static void ResetHistory()
        {
            History.Clear();
            historyCursor=0;
        }

        internal static void SyncHistorySource(string sourceScenePath)
        {
            if(historySourcePath==sourceScenePath)return;
            ResetHistory();
            historySourcePath=sourceScenePath;
        }

        internal static bool ActionNeedsWorkspace(string action)=>action!="OPEN";

        internal static string M3WorkBlockReason()
        {
            if(MapEditorAdminM3State.LoadPending()!=null)
                return "M3 сохраняет предметные изменения — дождитесь результата.";
            if(MapEditorAdminM3Controller.HasPreview)
                return "Сначала завершите или отмените размещение предмета M3 (Esc).";
            var m3=MapEditorAdminM3State.LoadDraft();
            if(m3!=null&&m3.dirty)
                return "Сначала сохраните предметные изменения M3 или откатите их кнопкой ОТМЕНИТЬ.";
            return null;
        }

        static void NotifyBlocked(string reason)
        {
            SetMapAction(reason);
            MapEditorAdminM3Controller.SetStatus(reason);
        }

        static void RequestSave()
        {
            if(plan==null || (!plan.roadMode && !plan.mapMode))return;
            if(plan.drawing){SetMapAction("Сначала завершите или отмените рисование.");return;}
            MapEditorAdminM6BCoordinator.RequestSaveFromPlay("m4-topbar");
        }

        static void RetryConflict()
        {
            if(plan==null)return;
            plan.sourceHash=MapEditorAdminM4Workspace.AuthoringSourceHash;
            SaveDraft();
            RequestSave();
        }

        static void ShowResult()
        {
            var result=MapEditorAdminM4State.LoadResult();
            if(result==null || string.IsNullOrEmpty(result.status))return;
            if(result.status=="SAVED")SetStatus("Дороги сохранены и подтверждены повторным открытием.");
            else if(result.status=="CONFLICT")SetStatus("Source-карта изменилась. Road draft сохранён — обновите и повторите.");
            else SetStatus(result.message);
        }

        static void UpdateHover()
        {
            hoverValid=false;
            if(!PointerOverMap())return;
            if(!GroundPoint(UnityEngine.Input.mousePosition,out var point))return;
            hoverPoint=plan.grid?Snap(point):point;
            hoverValid=true;
        }

        static Vector3 Snap(Vector3 point)
        {
            float size=Mathf.Max(.05f,plan.gridSize);
            point.x=Mathf.Round(point.x/size)*size;
            point.z=Mathf.Round(point.z/size)*size;
            return point;
        }

        static bool GroundPoint(Vector2 screen,out Vector3 point)
        {
            var ray=mapCamera.ScreenPointToRay(screen);
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var bindings=WorkshopWorld.InScene<ArenaSceneBindings>(scene).FirstOrDefault();
            var support=bindings!=null?bindings.supportCollider:null;
            if(support!=null && support.enabled && support.Raycast(ray,out var hit,1000))
            {
                point=hit.point;
                return true;
            }
            float y=WorkshopWorld.Session(scene)?.WorkshopSupportY??0;
            var plane=new Plane(Vector3.up,new Vector3(0,y,0));
            if(plane.Raycast(ray,out var distance))
            {
                point=ray.GetPoint(distance);
                return true;
            }
            point=default;
            return false;
        }

        static bool PointerOverMap()
        {
            var es=EventSystem.current;
            if(es==null)return false;
            var data=new PointerEventData(es){position=UnityEngine.Input.mousePosition};
            var hits=new List<RaycastResult>();
            es.RaycastAll(data,hits);
            return hits.Count==0 || hits[0].gameObject.name=="Map Input";
        }

        static float PolylineDistanceXZ(Vector3 point,Vector3[] points)
        {
            float best=float.PositiveInfinity;
            var p=new Vector2(point.x,point.z);
            for(int i=0;i+1<points.Length;i++)
            {
                var a=new Vector2(points[i].x,points[i].z);
                var b=new Vector2(points[i+1].x,points[i+1].z);
                var d=b-a;
                float t=d.sqrMagnitude>.000001f?Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude):0;
                best=Mathf.Min(best,Vector2.Distance(p,a+d*t));
            }
            return best;
        }

        static void RebuildRoadLines()
        {
            foreach(var pair in RoadLines)
                if(pair.Value!=null)DestroyTransient(pair.Value.gameObject);
            RoadLines.Clear();
            EnsureLineMaterial();
            foreach(var draft in plan?.roads??Enumerable.Empty<MapAdminM4RoadDraft>())
            {
                if(draft.deleted || draft.points==null || draft.points.Length<2)continue;
                var go=new GameObject("M4 Road Draft "+draft.token);
                var line=go.AddComponent<LineRenderer>();
                line.useWorldSpace=true;
                line.positionCount=draft.points.Length;
                line.SetPositions(draft.points);
                line.widthMultiplier=Mathf.Max(.1f,draft.width);
                line.material=lineMaterial;
                bool selected=draft.token==plan.selectedRoadToken;
                Color color=selected?new Color(1f,.78f,.12f,.92f):
                    draft.majorRoad?new Color(.95f,.55f,.12f,.8f):new Color(.08f,.85f,.95f,.72f);
                line.startColor=line.endColor=color;
                RoadLines[draft.token]=line;
            }
            RefreshUi();
        }

        static void UpdateDrawLine()
        {
            EnsureLineMaterial();
            var points=plan.drawPoints.ToList();
            if(hoverValid && (points.Count==0 || Vector3.Distance(points[^1],hoverPoint)>=.05f))
                points.Add(hoverPoint);
            if(points.Count<2)
            {
                DestroyDrawLine();
                return;
            }
            if(drawLine==null)
            {
                var go=new GameObject("M4 Road Draw Preview");
                drawLine=go.AddComponent<LineRenderer>();
                drawLine.useWorldSpace=true;
                drawLine.material=lineMaterial;
                drawLine.startColor=drawLine.endColor=new Color(.15f,1f,.65f,.85f);
            }
            drawLine.widthMultiplier=Mathf.Max(.1f,plan.drawWidth);
            drawLine.positionCount=points.Count;
            drawLine.SetPositions(points.ToArray());
        }

        static void DestroyTransient(UnityEngine.Object target)
        {
            if(target==null)return;
            if(EditorApplication.isPlaying)UnityEngine.Object.Destroy(target);
            else UnityEngine.Object.DestroyImmediate(target);
        }

        static void DestroyDrawLine()
        {
            if(drawLine!=null)DestroyTransient(drawLine.gameObject);
            drawLine=null;
        }

        static void DestroyLines()
        {
            DestroyDrawLine();
            foreach(var pair in RoadLines)
                if(pair.Value!=null)DestroyTransient(pair.Value.gameObject);
            RoadLines.Clear();
        }

        static void EnsureLineMaterial()
        {
            if(lineMaterial!=null)return;
            var shader=Shader.Find("Sprites/Default") ?? throw new InvalidOperationException("Preview shader missing.");
            lineMaterial=new Material(shader){name="M4 Road Preview"};
        }

        static void SaveDraft()
        {
            plan.revision++;
            MapEditorAdminM4State.SaveDraft(plan);
        }

        static void RefreshUi()
        {
            if(plan==null || statusText==null)return;
            if(mapText!=null)
            {
                var ws=MapEditorAdminM4Workspace.Load();
                mapText.text=ws==null?"Карта не выбрана":"КАРТА · "+ws.displayName;
            }
            if(modeButton!=null)
            {
                var t=modeButton.GetComponentInChildren<TMP_Text>();
                if(t!=null)t.text=plan.roadMode?"ОБЪЕКТЫ":"ДОРОГИ";
            }
            RefreshMapBlocksUi();
            var selected=SelectedDraft(false);
            bool drawing=plan.drawing;
            if(selectedText!=null)selectedText.text=drawing
                ?(plan.drawMajor?"ГЛАВНАЯ · ":"")+"Новая улица"+(plan.drawTwoWay?" · 2 НАПР.":" · 1 НАПР.")
                :selected==null?"Улица не выбрана":
                    (selected.majorRoad?"ГЛАВНАЯ · ":"")+selected.displayName+(selected.twoWay?" · 2 НАПР.":" · 1 НАПР.");
            if(widthInput!=null && !widthInput.isFocused)
                widthInput.SetTextWithoutNotify((drawing?plan.drawWidth:selected?.width??plan.drawWidth).ToString("0.##",CultureInfo.InvariantCulture));
            SetButtonText(twoWayButton,(drawing?plan.drawTwoWay:selected?.twoWay==true)?"ДВУСТ. ВКЛ":"ДВУСТ.");
            SetButtonText(majorButton,(drawing?plan.drawMajor:selected?.majorRoad==true)?"ГЛАВНАЯ ВКЛ":"ГЛАВНАЯ");
            SetButtonText(gridButton,plan.grid?"СЕТКА ВКЛ":"СВОБ.");
            if(finishButton!=null)finishButton.interactable=drawing && plan.drawPoints.Count>=2;
            if(cancelButton!=null)cancelButton.interactable=drawing;
            if(deleteButton!=null)deleteButton.interactable=!drawing && selected!=null;
            if(undoButton!=null)undoButton.interactable=historyCursor>0;
            if(redoButton!=null)redoButton.interactable=historyCursor<History.Count;
            if(saveButton!=null)saveButton.interactable=plan.dirty && !plan.drawing;
            if(topUndo!=null && (plan.roadMode||plan.mapMode))topUndo.interactable=historyCursor>0;
            if(topRedo!=null && (plan.roadMode||plan.mapMode))topRedo.interactable=historyCursor<History.Count;
            if(topSave!=null && (plan.roadMode||plan.mapMode))topSave.interactable=plan.dirty && !plan.drawing;
            var result=MapEditorAdminM4State.LoadResult();
            if(retryButton!=null)retryButton.gameObject.SetActive(plan.roadMode && result!=null && result.status=="CONFLICT");
        }

        static void SetButtonText(Button button,string value)
        {
            if(button==null)return;
            var text=button.GetComponentInChildren<TMP_Text>();
            if(text!=null)text.text=value;
        }

        static void SetStatus(string value)
        {
            if(statusText!=null)statusText.text=value;
        }

        static void EnsureRuntimeUi()
        {
            var canvas=GameObject.Find("Visual Admin Canvas")?.GetComponent<Canvas>()
                ?? throw new InvalidOperationException("Visual Admin Canvas is missing.");
            var approved=Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable")
                ?? throw new InvalidOperationException("Approved UI font is missing.");
            font=approved;
            if(FindOptional<RectTransform>("M4 Mode Strip")==null)
                BuildUi((RectTransform)canvas.transform,approved);
            EnsureTopologyRuntimeUi((RectTransform)canvas.transform);
            if(FindOptional<RectTransform>("M4 Map Context")==null)
                BuildMapBlocksUi((RectTransform)canvas.transform);
        }

        static RectTransform Panel(string name,RectTransform parent,Color color,Vector2 min,Vector2 max)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Image));
            var r=(RectTransform)go.transform;
            r.SetParent(parent,false);r.anchorMin=min;r.anchorMax=max;r.offsetMin=r.offsetMax=Vector2.zero;
            var image=go.GetComponent<Image>();image.color=color;image.raycastTarget=true;
            return r;
        }

        static TextMeshProUGUI Text(RectTransform parent,string value,float size,FontStyles style,
            TextAlignmentOptions alignment,Vector2 min,Vector2 max,Color color)
        {
            var go=new GameObject("Text "+value,typeof(RectTransform),typeof(TextMeshProUGUI));
            var r=(RectTransform)go.transform;
            r.SetParent(parent,false);r.anchorMin=min;r.anchorMax=max;r.offsetMin=new Vector2(4,2);r.offsetMax=new Vector2(-4,-2);
            var t=go.GetComponent<TextMeshProUGUI>();
            t.font=font;t.text=value;t.fontSize=size;t.fontStyle=style;t.alignment=alignment;t.color=color;
            t.raycastTarget=false;t.textWrappingMode=TextWrappingModes.Normal;
            return t;
        }

        static Button Button(RectTransform parent,string label,Vector2 min,Vector2 max,Color color)
        {
            var go=new GameObject("Button "+label,typeof(RectTransform),typeof(Image),typeof(Button));
            var r=(RectTransform)go.transform;
            r.SetParent(parent,false);r.anchorMin=min;r.anchorMax=max;r.offsetMin=r.offsetMax=Vector2.zero;
            var image=go.GetComponent<Image>();image.color=color;
            var b=go.GetComponent<Button>();
            var colors=b.colors;colors.highlightedColor=Color.Lerp(color,Color.white,.14f);colors.pressedColor=Color.Lerp(color,Color.black,.18f);b.colors=colors;
            var text=Text(r,label,9,FontStyles.Bold,TextAlignmentOptions.Center,Vector2.zero,Vector2.one,Color.white);
            text.textWrappingMode=TextWrappingModes.NoWrap;text.enableAutoSizing=true;text.fontSizeMin=6;text.fontSizeMax=9;
            return b;
        }

        static TMP_InputField Input(RectTransform parent,string name,string placeholder,Vector2 min,Vector2 max)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Image),typeof(TMP_InputField));
            var r=(RectTransform)go.transform;
            r.SetParent(parent,false);r.anchorMin=min;r.anchorMax=max;r.offsetMin=r.offsetMax=Vector2.zero;
            go.GetComponent<Image>().color=new Color(.08f,.10f,.14f,1);
            var area=new GameObject("Text Area",typeof(RectTransform),typeof(RectMask2D));
            var ar=(RectTransform)area.transform;ar.SetParent(r,false);ar.anchorMin=Vector2.zero;ar.anchorMax=Vector2.one;
            ar.offsetMin=new Vector2(7,2);ar.offsetMax=new Vector2(-7,-2);
            var text=Text(ar,"",11,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,Vector2.zero,Vector2.one,Color.white);text.gameObject.name="Text";
            var ph=Text(ar,placeholder,10,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,Vector2.zero,Vector2.one,new Color(.5f,.58f,.68f));ph.gameObject.name="Placeholder";
            var input=go.GetComponent<TMP_InputField>();input.textViewport=ar;input.textComponent=text;input.placeholder=ph;input.lineType=TMP_InputField.LineType.SingleLine;
            return input;
        }

        static T Find<T>(string name) where T:Component =>
            Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(x=>x!=null &&
                x.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene() && x.name==name)
            ?? throw new InvalidOperationException(name+" is missing.");

        static T FindOptional<T>(string name) where T:Component =>
            Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(x=>x!=null &&
                x.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene() && x.name==name);

        static RectTransform FindRect(string name)=>Find<RectTransform>(name);
    }
}
