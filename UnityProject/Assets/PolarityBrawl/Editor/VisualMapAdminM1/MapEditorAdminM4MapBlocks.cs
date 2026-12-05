using System;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using PolarityBrawl.Runtime;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static partial class MapEditorAdminM4Controller
    {
        static GameObject mapContextRoot;
        static Button mapModeButton, applyMapButton, saveBlockButton, newCopyButton,
            newEmptyButton, mapNextButton, mapOpenButton, replenishmentPreviousButton,
            replenishmentNextButton, replenishmentToggleButton;
        static TMP_InputField spawnXInput, spawnZInput, cameraSizeInput, cameraPitchInput,
            cameraYawInput, cameraOffsetXInput, cameraOffsetYInput, cameraOffsetZInput,
            cameraDampingInput, blockNameInput;
        static TMP_Text sourceMapText, mapActionText, mapCandidateText, blockSelectionText,
            replenishmentText;
        static string[] mapCandidates = Array.Empty<string>();
        static int mapCandidateIndex, replenishmentIndex;

        static void BuildMapBlocksUi(RectTransform canvasRoot)
        {
            if (FindOptional<RectTransform>("M4 Map Context") != null) return;
            var strip = FindRect("M4 Mode Strip");
            mapModeButton = Button(strip, "КАРТА", new Vector2(.14f,.13f), new Vector2(.265f,.87f),
                new Color(.18f,.22f,.29f,1));
            mapModeButton.gameObject.name = "M4 Map Mode";

            var panel = Panel("M4 Map Context", canvasRoot, new Color(.025f,.032f,.046f,.95f),
                new Vector2(.675f,.37f), new Vector2(.985f,.91f));
            mapContextRoot = panel.gameObject;
            Text(panel,"M4 · КАРТА И УЧАСТКИ",12,FontStyles.Bold,TextAlignmentOptions.MidlineLeft,
                new Vector2(.04f,.92f),new Vector2(.96f,.99f),new Color(.18f,.92f,1));
            sourceMapText = Text(panel,"Карта",10,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.04f,.84f),new Vector2(.96f,.92f),new Color(.62f,.72f,.84f));
            sourceMapText.gameObject.name = "M4 Source Map";

            Text(panel,"СТАРТ X",8,FontStyles.Bold,TextAlignmentOptions.Center,
                new Vector2(.04f,.75f),new Vector2(.18f,.83f),Color.white);
            spawnXInput=Input(panel,"M4 Spawn X","0",new Vector2(.18f,.75f),new Vector2(.39f,.83f));
            Text(panel,"Z",8,FontStyles.Bold,TextAlignmentOptions.Center,
                new Vector2(.40f,.75f),new Vector2(.47f,.83f),Color.white);
            spawnZInput=Input(panel,"M4 Spawn Z","0",new Vector2(.47f,.75f),new Vector2(.68f,.83f));
            applyMapButton=Button(panel,"ПРИМЕНИТЬ",new Vector2(.70f,.75f),new Vector2(.96f,.83f),
                new Color(.08f,.43f,.5f,1));
            applyMapButton.gameObject.name="M4 Apply Map";

            Text(panel,"КАМЕРА",8,FontStyles.Bold,TextAlignmentOptions.Center,
                new Vector2(.04f,.66f),new Vector2(.18f,.74f),Color.white);
            cameraSizeInput=Input(panel,"M4 Camera Size","15",new Vector2(.18f,.66f),new Vector2(.36f,.74f));
            cameraPitchInput=Input(panel,"M4 Camera Pitch","40",new Vector2(.37f,.66f),new Vector2(.55f,.74f));
            cameraYawInput=Input(panel,"M4 Camera Yaw","60",new Vector2(.56f,.66f),new Vector2(.74f,.74f));
            cameraDampingInput=Input(panel,"M4 Camera Damping","0.2",new Vector2(.75f,.66f),new Vector2(.96f,.74f));

            Text(panel,"OFFSET",8,FontStyles.Bold,TextAlignmentOptions.Center,
                new Vector2(.04f,.57f),new Vector2(.18f,.65f),Color.white);
            cameraOffsetXInput=Input(panel,"M4 Camera Offset X","-30",new Vector2(.18f,.57f),new Vector2(.43f,.65f));
            cameraOffsetYInput=Input(panel,"M4 Camera Offset Y","29.862",new Vector2(.44f,.57f),new Vector2(.69f,.65f));
            cameraOffsetZInput=Input(panel,"M4 Camera Offset Z","-18",new Vector2(.70f,.57f),new Vector2(.96f,.65f));

            var divider=Panel("M4 Block Divider",panel,new Color(.12f,.15f,.2f,.9f),
                new Vector2(.04f,.54f),new Vector2(.96f,.545f));
            divider.GetComponent<Image>().raycastTarget=false;
            blockSelectionText=Text(panel,"Участок: выберите предметы M3 и сохранённую дорогу",9,
                FontStyles.Normal,TextAlignmentOptions.TopLeft,new Vector2(.04f,.45f),new Vector2(.96f,.54f),
                new Color(.78f,.84f,.92f));
            blockSelectionText.gameObject.name="M4 Block Selection";
            blockNameInput=Input(panel,"M4 Block Name","Название участка",
                new Vector2(.04f,.37f),new Vector2(.56f,.45f));
            saveBlockButton=Button(panel,"СОХРАНИТЬ УЧАСТОК",new Vector2(.58f,.37f),new Vector2(.96f,.45f),
                new Color(.18f,.42f,.24f,1));
            saveBlockButton.gameObject.name="M4 Save Block";

            newCopyButton=Button(panel,"НОВАЯ КОПИЯ",new Vector2(.04f,.27f),new Vector2(.34f,.35f),
                new Color(.14f,.18f,.25f,1));
            newCopyButton.gameObject.name="M4 New Copy";
            newEmptyButton=Button(panel,"ПУСТАЯ КАРТА",new Vector2(.35f,.27f),new Vector2(.65f,.35f),
                new Color(.14f,.18f,.25f,1));
            newEmptyButton.gameObject.name="M4 New Empty";
            mapNextButton=Button(panel,"ДРУГАЯ >",new Vector2(.66f,.27f),new Vector2(.96f,.35f),
                new Color(.14f,.18f,.25f,1));
            mapNextButton.gameObject.name="M4 Map Next";

            mapCandidateText=Text(panel,"Открыть: —",8,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.04f,.18f),new Vector2(.70f,.26f),new Color(.6f,.7f,.82f));
            mapCandidateText.gameObject.name="M4 Map Candidate";
            mapOpenButton=Button(panel,"ОТКРЫТЬ",new Vector2(.72f,.18f),new Vector2(.96f,.26f),
                new Color(.08f,.43f,.5f,1));
            mapOpenButton.gameObject.name="M4 Map Open";

            Text(panel,"ПОПОЛНЕНИЕ",8,FontStyles.Bold,TextAlignmentOptions.Center,
                new Vector2(.04f,.105f),new Vector2(.22f,.175f),Color.white);
            replenishmentPreviousButton=Button(panel,"<",new Vector2(.23f,.105f),new Vector2(.31f,.175f),
                new Color(.14f,.18f,.25f,1));
            replenishmentPreviousButton.gameObject.name="M4 Replenishment Previous";
            replenishmentText=Text(panel,"Нет доступных участков",8,FontStyles.Normal,TextAlignmentOptions.Center,
                new Vector2(.32f,.105f),new Vector2(.69f,.175f),new Color(.72f,.8f,.9f));
            replenishmentText.gameObject.name="M4 Replenishment Text";
            replenishmentNextButton=Button(panel,">",new Vector2(.70f,.105f),new Vector2(.78f,.175f),
                new Color(.14f,.18f,.25f,1));
            replenishmentNextButton.gameObject.name="M4 Replenishment Next";
            replenishmentToggleButton=Button(panel,"ВЫКЛ",new Vector2(.79f,.105f),new Vector2(.96f,.175f),
                new Color(.18f,.42f,.24f,1));
            replenishmentToggleButton.gameObject.name="M4 Replenishment Toggle";

            mapActionText=Text(panel,"",8,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.04f,.02f),new Vector2(.96f,.095f),new Color(.88f,.92f,.97f));
            mapActionText.gameObject.name="M4 Map Action";
            mapContextRoot.SetActive(false);
        }

        static void BindMapBlocksUi()
        {
            mapContextRoot=FindRect("M4 Map Context").gameObject;
            mapModeButton=Find<Button>("M4 Map Mode");
            applyMapButton=Find<Button>("M4 Apply Map");
            saveBlockButton=Find<Button>("M4 Save Block");
            newCopyButton=Find<Button>("M4 New Copy");
            newEmptyButton=Find<Button>("M4 New Empty");
            mapNextButton=Find<Button>("M4 Map Next");
            mapOpenButton=Find<Button>("M4 Map Open");
            replenishmentPreviousButton=Find<Button>("M4 Replenishment Previous");
            replenishmentNextButton=Find<Button>("M4 Replenishment Next");
            replenishmentToggleButton=Find<Button>("M4 Replenishment Toggle");
            spawnXInput=Find<TMP_InputField>("M4 Spawn X");
            spawnZInput=Find<TMP_InputField>("M4 Spawn Z");
            cameraSizeInput=Find<TMP_InputField>("M4 Camera Size");
            cameraPitchInput=Find<TMP_InputField>("M4 Camera Pitch");
            cameraYawInput=Find<TMP_InputField>("M4 Camera Yaw");
            cameraDampingInput=Find<TMP_InputField>("M4 Camera Damping");
            cameraOffsetXInput=Find<TMP_InputField>("M4 Camera Offset X");
            cameraOffsetYInput=Find<TMP_InputField>("M4 Camera Offset Y");
            cameraOffsetZInput=Find<TMP_InputField>("M4 Camera Offset Z");
            blockNameInput=Find<TMP_InputField>("M4 Block Name");
            sourceMapText=Find<TMP_Text>("M4 Source Map");
            mapActionText=Find<TMP_Text>("M4 Map Action");
            mapCandidateText=Find<TMP_Text>("M4 Map Candidate");
            blockSelectionText=Find<TMP_Text>("M4 Block Selection");
            replenishmentText=Find<TMP_Text>("M4 Replenishment Text");
            Hook(mapModeButton,ToggleMapMode);
            Hook(applyMapButton,ApplyMapDraft);
            Hook(saveBlockButton,RequestSaveBlock);
            Hook(newCopyButton,()=>RequestMapAction("NEW_COPY",null));
            Hook(newEmptyButton,()=>RequestMapAction("NEW_EMPTY",null));
            Hook(mapNextButton,CycleMapCandidate);
            Hook(mapOpenButton,OpenMapCandidate);
            Hook(replenishmentPreviousButton,()=>CycleReplenishment(-1));
            Hook(replenishmentNextButton,()=>CycleReplenishment(1));
            Hook(replenishmentToggleButton,ToggleReplenishment);
            RefreshMapCandidates();
        }

        static void UnbindMapBlocks()
        {
            mapContextRoot=null;
            mapCandidates=Array.Empty<string>();
            replenishmentIndex=0;
        }

        static void TickMapBlocks()
        {
            if(!bound||plan==null)return;
            var result=MapEditorAdminM4State.LoadActionResult();
            if(result!=null && mapActionText!=null)
                mapActionText.text=result.status+" · "+result.message;
        }

        static void SetMapBlocksVisible(bool visible)
        {
            if(mapContextRoot!=null)mapContextRoot.SetActive(visible);
        }

        static void InitializeMapDraft()
        {
            plan.map??=new MapAdminM4MapDraft();
            if(plan.map.changed)return;
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var session=WorkshopWorld.Session(scene);
            var camera=WorkshopWorld.InScene<ArenaFollowCamera>(scene).SingleOrDefault();
            if(session!=null)plan.map.spawn=session.SpawnXZ;
            if(camera!=null)
            {
                plan.map.cameraSize=camera.LandscapeOrthographicSize;
                plan.map.cameraAngles=camera.FixedEulerAngles;
                plan.map.cameraOffset=camera.LandscapeRelativeOffset;
                plan.map.cameraDamping=camera.DampingSeconds;
            }
            SyncReplenishmentDrafts(scene);
        }

        static void ToggleMapMode()
        {
            if(plan==null)return;
            if(plan.mapMode)
            {
                plan.mapMode=false;
                SaveDraft();
                ApplyRoadModeVisuals();
                SetStatus("Режим объектов.");
                return;
            }
            if(plan.drawing){NotifyBlocked("Сначала завершите или отмените дорогу.");return;}
            string m3Block=M3WorkBlockReason();
            if(m3Block!=null){NotifyBlocked(m3Block);return;}
            plan.mapMode=true;
            plan.roadMode=false;
            SaveDraft();
            ApplyRoadModeVisuals();
            SetMapAction(MapEditorAdminM4Workspace.Active
                ?"Карта: старт, игровая камера, участки и файлы."
                :"Source-карта не выбрана. ДРУГАЯ > — выбор карты, ОТКРЫТЬ — открыть её в Visual Admin.");
        }

        static void ApplyMapDraft()
        {
            if(plan==null||!plan.mapMode)return;
            if(!MapEditorAdminM4Workspace.Active)
            { SetMapAction("Сначала откройте source-карту: ДРУГАЯ > и ОТКРЫТЬ."); return; }
            if(!Number(spawnXInput,out var sx)||!Number(spawnZInput,out var sz)||
               !Number(cameraSizeInput,out var size)||!Number(cameraPitchInput,out var pitch)||
               !Number(cameraYawInput,out var yaw)||!Number(cameraDampingInput,out var damping)||
               !Number(cameraOffsetXInput,out var ox)||!Number(cameraOffsetYInput,out var oy)||
               !Number(cameraOffsetZInput,out var oz))
            { SetMapAction("Все параметры карты должны быть конечными числами."); return; }
            if(size<=0||pitch<5||pitch>85||damping<.01f||damping>2)
            { SetMapAction("Камера: размер > 0, наклон 5–85°, сглаживание 0,01–2 с."); return; }
            string before=Snapshot();
            plan.map.changed=true;
            plan.map.spawn=new Vector2(sx,sz);
            plan.map.customCamera=true;
            plan.map.cameraSize=size;
            plan.map.cameraAngles=new Vector3(pitch,yaw,0);
            plan.map.cameraOffset=new Vector3(ox,oy,oz);
            plan.map.cameraDamping=damping;
            plan.dirty=true;
            PushHistory("Параметры карты",before);
            SetMapAction("Параметры записаны в draft. Source изменится только после Save.");
        }

        static bool Number(TMP_InputField field,out float value)
        {
            value=0;
            if(field==null)return false;
            return (float.TryParse(field.text,NumberStyles.Float,CultureInfo.InvariantCulture,out value)||
                    float.TryParse(field.text,NumberStyles.Float,CultureInfo.CurrentCulture,out value))&&
                   float.IsFinite(value);
        }

        static void RequestSaveBlock()
        {
            if(plan==null||!plan.mapMode)return;
            string m3Block=M3WorkBlockReason();
            if(m3Block!=null){SetMapAction(m3Block);return;}
            if(!MapEditorAdminM4Workspace.Active)
            { SetMapAction("Сначала откройте source-карту: ДРУГАЯ > и ОТКРЫТЬ."); return; }
            if(plan.dirty){SetMapAction("Сначала сохраните текущие дорожные/картографические изменения.");return;}
            var ids=MapEditorAdminM3Controller.SelectedIds
                .Where(x=>!string.IsNullOrEmpty(x)&&!x.StartsWith("draft-",StringComparison.Ordinal)).Distinct().ToList();
            var road=SelectedDraft(false);
            string roadId=road?.sourceRoadId;
            if(ids.Count==0||string.IsNullOrEmpty(roadId))
            { SetMapAction("Для участка выберите минимум один предмет M3 и одну уже сохранённую дорогу.");return; }
            var request=new MapAdminM4ActionRequest
            {
                operationId=Guid.NewGuid().ToString("N"),action="SAVE_BLOCK",
                sourceScenePath=MapEditorAdminM4Workspace.AuthoringSourceScenePath,
                sourceHash=MapEditorAdminM4Workspace.AuthoringSourceHash,
                selectedIds=ids,roadId=roadId,targetPath=blockNameInput?.text?.Trim()
            };
            QueueAction(request,"Сохраняю связанный участок через WorkshopWorld.SaveBlock…");
        }

        static void RequestMapAction(string action,string targetPath)
        {
            if(plan==null||!plan.mapMode)return;
            string m3Block=M3WorkBlockReason();
            if(m3Block!=null){SetMapAction(m3Block);return;}
            if(ActionNeedsWorkspace(action)&&!MapEditorAdminM4Workspace.Active)
            { SetMapAction("Сначала откройте source-карту: ДРУГАЯ > и ОТКРЫТЬ."); return; }
            if(plan.dirty){SetMapAction("Сначала сохраните draft M4 или откатите его кнопкой ОТМЕНИТЬ.");return;}
            if(action=="OPEN"&&string.IsNullOrEmpty(targetPath))
            { SetMapAction("Выберите карту кнопкой ДРУГАЯ >."); return; }
            QueueAction(new MapAdminM4ActionRequest
            {
                operationId=Guid.NewGuid().ToString("N"),action=action,
                sourceScenePath=MapEditorAdminM4Workspace.Active?MapEditorAdminM4Workspace.AuthoringSourceScenePath:null,
                sourceHash=MapEditorAdminM4Workspace.Active?MapEditorAdminM4Workspace.AuthoringSourceHash:null,
                targetPath=targetPath
            },action=="OPEN"?"Открываю выбранную source-карту…":"Создаю новую source-карту…");
        }

        static void QueueAction(MapAdminM4ActionRequest request,string message)
        {
            MapEditorAdminM4State.ClearActionResult();
            MapEditorAdminM4State.SaveAction(request);
            MapEditorAdminM4ActionBridge.Arm();
            SetMapAction(message);
            MapEditorAdminM1SaveBridge.ExitForCommit();
        }

        static void RefreshMapCandidates()
        {
            mapCandidates=AssetDatabase.FindAssets("t:Scene",new[]{"Assets/PolarityBrawl/Scenes/CityMaps","Assets/PolarityBrawl/WorkshopContent"})
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(x=>!string.IsNullOrEmpty(x)&&x!=MapEditorAdminM4Workspace.WorkingScenePath)
                .OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            string current=MapEditorAdminM4Workspace.Active?MapEditorAdminM4Workspace.AuthoringSourceScenePath:null;
            int index=Array.IndexOf(mapCandidates,current);
            mapCandidateIndex=index>=0?index:0;
        }

        static void CycleMapCandidate()
        {
            if(mapCandidates.Length==0)RefreshMapCandidates();
            if(mapCandidates.Length==0){SetMapAction("Поддерживаемые сцены не найдены.");return;}
            mapCandidateIndex=(mapCandidateIndex+1)%mapCandidates.Length;
            RefreshMapBlocksUi();
        }

        static void OpenMapCandidate()
        {
            if(mapCandidates.Length==0)RefreshMapCandidates();
            if(mapCandidates.Length==0){SetMapAction("Поддерживаемые сцены не найдены.");return;}
            RequestMapAction("OPEN",mapCandidates[Mathf.Clamp(mapCandidateIndex,0,mapCandidates.Length-1)]);
        }

        static void RefreshMapBlocksUi()
        {
            if(plan==null||mapContextRoot==null)return;
            var workspace=MapEditorAdminM4Workspace.Load();
            bool hasWorkspace=workspace!=null;
            if(sourceMapText!=null)sourceMapText.text=workspace==null?"Карта не выбрана":
                "SOURCE · "+workspace.displayName+"\n"+workspace.sourceScenePath;
            if(mapModeButton!=null)SetButtonText(mapModeButton,plan.mapMode?"ОБЪЕКТЫ":"КАРТА");
            if(applyMapButton!=null)applyMapButton.interactable=hasWorkspace;
            if(saveBlockButton!=null)saveBlockButton.interactable=hasWorkspace;
            if(newCopyButton!=null)newCopyButton.interactable=hasWorkspace;
            if(newEmptyButton!=null)newEmptyButton.interactable=hasWorkspace;
            if(blockNameInput!=null)blockNameInput.interactable=hasWorkspace;
            foreach(var field in new[]{spawnXInput,spawnZInput,cameraSizeInput,cameraPitchInput,
                cameraYawInput,cameraDampingInput,cameraOffsetXInput,cameraOffsetYInput,cameraOffsetZInput})
                if(field!=null)field.interactable=hasWorkspace;
            if(plan.map!=null)
            {
                SetField(spawnXInput,plan.map.spawn.x);SetField(spawnZInput,plan.map.spawn.y);
                SetField(cameraSizeInput,plan.map.cameraSize);SetField(cameraPitchInput,plan.map.cameraAngles.x);
                SetField(cameraYawInput,plan.map.cameraAngles.y);SetField(cameraDampingInput,plan.map.cameraDamping);
                SetField(cameraOffsetXInput,plan.map.cameraOffset.x);SetField(cameraOffsetYInput,plan.map.cameraOffset.y);
                SetField(cameraOffsetZInput,plan.map.cameraOffset.z);
            }
            var selectedRoad=SelectedDraft(false);
            if(blockSelectionText!=null)blockSelectionText.text="УЧАСТОК · предметов "+MapEditorAdminM3Controller.SelectedIds.Length+
                " · дорога "+(selectedRoad?.displayName??"не выбрана");
            if(mapCandidateText!=null)mapCandidateText.text=mapCandidates.Length==0?"Открыть: —":
                "ОТКРЫТЬ · "+mapCandidates[Mathf.Clamp(mapCandidateIndex,0,mapCandidates.Length-1)];
            RefreshReplenishmentUi();
            var action=MapEditorAdminM4State.LoadActionResult();
            if(mapActionText!=null&&action!=null)mapActionText.text=action.status+" · "+action.message;
        }

        static ArenaMicroScene[] ReplenishmentSections(UnityEngine.SceneManagement.Scene scene)
        {
            return WorkshopWorld.InScene<ArenaMicroScene>(scene)
                .Where(section=>
                {
                    var so=new SerializedObject(section);
                    var independent=so.FindProperty("independentSlotReceipt");
                    return independent==null||!independent.boolValue;
                })
                .OrderBy(section=>section.ClusterId,StringComparer.Ordinal)
                .ToArray();
        }

        static void SyncReplenishmentDrafts(UnityEngine.SceneManagement.Scene scene)
        {
            plan.map.replenishments??=new System.Collections.Generic.List<MapAdminM4ReplenishmentDraft>();
            foreach(var section in ReplenishmentSections(scene))
            {
                if(plan.map.replenishments.Any(x=>x.clusterId==section.ClusterId))continue;
                plan.map.replenishments.Add(new MapAdminM4ReplenishmentDraft
                {
                    clusterId=section.ClusterId,
                    enabled=section.ReplenishmentEnabled
                });
            }
            var valid=ReplenishmentSections(scene).Select(x=>x.ClusterId).ToHashSet(StringComparer.Ordinal);
            plan.map.replenishments.RemoveAll(x=>string.IsNullOrEmpty(x.clusterId)||!valid.Contains(x.clusterId));
            replenishmentIndex=Mathf.Clamp(replenishmentIndex,0,Mathf.Max(0,plan.map.replenishments.Count-1));
        }

        static void CycleReplenishment(int delta)
        {
            if(plan?.map?.replenishments==null||plan.map.replenishments.Count==0)return;
            replenishmentIndex=(replenishmentIndex+delta)%plan.map.replenishments.Count;
            if(replenishmentIndex<0)replenishmentIndex+=plan.map.replenishments.Count;
            RefreshReplenishmentUi();
        }

        static void ToggleReplenishment()
        {
            if(plan==null||!plan.mapMode)return;
            if(!MapEditorAdminM4Workspace.Active)
            { SetMapAction("Сначала откройте source-карту: ДРУГАЯ > и ОТКРЫТЬ."); return; }
            SyncReplenishmentDrafts(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            if(plan.map.replenishments.Count==0)
            {
                SetMapAction("На карте нет участков, которым разрешено атомарное пополнение.");
                return;
            }
            string before=Snapshot();
            var item=plan.map.replenishments[replenishmentIndex];
            item.enabled=!item.enabled;
            plan.map.changed=true;
            plan.dirty=true;
            PushHistory("Пополнение участка",before);
            SetMapAction("Пополнение "+item.clusterId+": "+(item.enabled?"ВКЛ":"ВЫКЛ")+". Source изменится только после Save.");
            RefreshReplenishmentUi();
        }

        static void RefreshReplenishmentUi()
        {
            if(plan?.map==null||replenishmentText==null)return;
            if(!MapEditorAdminM4Workspace.Active)
            {
                replenishmentText.text="Сначала откройте source-карту";
                SetButtonText(replenishmentToggleButton,"ВЫКЛ");
                if(replenishmentPreviousButton!=null)replenishmentPreviousButton.interactable=false;
                if(replenishmentNextButton!=null)replenishmentNextButton.interactable=false;
                if(replenishmentToggleButton!=null)replenishmentToggleButton.interactable=false;
                return;
            }
            SyncReplenishmentDrafts(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            bool available=plan.map.replenishments.Count>0;
            if(replenishmentPreviousButton!=null)replenishmentPreviousButton.interactable=available&&plan.map.replenishments.Count>1;
            if(replenishmentNextButton!=null)replenishmentNextButton.interactable=available&&plan.map.replenishments.Count>1;
            if(replenishmentToggleButton!=null)replenishmentToggleButton.interactable=available;
            if(!available)
            {
                replenishmentText.text="Нет доступных участков";
                SetButtonText(replenishmentToggleButton,"ВЫКЛ");
                return;
            }
            replenishmentIndex=Mathf.Clamp(replenishmentIndex,0,plan.map.replenishments.Count-1);
            var draft=plan.map.replenishments[replenishmentIndex];
            var section=WorkshopWorld.InScene<ArenaMicroScene>(UnityEngine.SceneManagement.SceneManager.GetActiveScene())
                .FirstOrDefault(x=>x.ClusterId==draft.clusterId);
            string label=!string.IsNullOrWhiteSpace(section?.Story)?section.Story:draft.clusterId;
            if(label.Length>32)label=label.Substring(0,29)+"...";
            replenishmentText.text=(replenishmentIndex+1)+"/"+plan.map.replenishments.Count+" · "+label;
            SetButtonText(replenishmentToggleButton,draft.enabled?"ВКЛ":"ВЫКЛ");
        }

        static void SetField(TMP_InputField field,float value)
        {
            if(field!=null&&!field.isFocused)field.SetTextWithoutNotify(value.ToString("0.###",CultureInfo.InvariantCulture));
        }

        static void SetMapAction(string value)
        {
            MapEditorAdminM4State.ClearActionResult();
            if(mapActionText!=null)mapActionText.text=value;
            SetStatus(value);
        }
    }
}
