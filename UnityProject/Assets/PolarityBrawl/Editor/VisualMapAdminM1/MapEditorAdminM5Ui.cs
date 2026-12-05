using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PolarityBrawl.Workshop.Editor;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static partial class MapEditorAdminM5Controller
    {
        static TMP_FontAsset font;
        static RectTransform modeStrip, inspector, diagnostics;
        static readonly Dictionary<MapAdminM5Tab, GameObject> Pages = new();
        static readonly Dictionary<string, TMP_InputField> Inputs = new(StringComparer.Ordinal);
        static readonly Dictionary<string, Button> Buttons = new(StringComparer.Ordinal);
        static Button modeButton, topUndo, topRedo, topSave, returnToAuthoringButton;
        static TMP_Text targetText, sourceText, stateText, colliderText, boneText, trialText, resultText, statusText;

        static void BuildM5Ui(RectTransform canvasRoot, TMP_FontAsset approvedFont)
        {
            if (canvasRoot == null || approvedFont == null || FindOptional<RectTransform>("M5 Mode Strip") != null) return;
            font = approvedFont;

            modeStrip = Panel("M5 Mode Strip", canvasRoot, new Color(.025f,.032f,.046f,.96f),
                new Vector2(.015f,.655f),new Vector2(.49f,.735f));
            modeButton = Button(modeStrip,"M5 ФИЗИКА",new Vector2(.01f,.12f),new Vector2(.155f,.88f),new Color(.34f,.18f,.55f,1));
            modeButton.gameObject.name="M5 Mode";
            string[] tabs={"ФИЗИКА","COLLIDER","КОСТИ","TRIALS","RESULTS"};
            string[] names={"M5 Tab Physics","M5 Tab Collider","M5 Tab Bones","M5 Tab Trials","M5 Tab Results"};
            float start=.165f,gap=.006f,w=(.99f-start-gap*(tabs.Length-1))/tabs.Length;
            for(int i=0;i<tabs.Length;i++)
            {
                float x=start+i*(w+gap);
                var b=Button(modeStrip,tabs[i],new Vector2(x,.12f),new Vector2(x+w,.88f),new Color(.13f,.16f,.22f,1));
                b.gameObject.name=names[i];
            }

            inspector=Panel("M5 Inspector",canvasRoot,new Color(.025f,.032f,.046f,.97f),
                new Vector2(.51f,.315f),new Vector2(.985f,.91f));
            Text(inspector,"M5 · PHYSICS / COLLIDER / ANIMATION / TRIALS",11,FontStyles.Bold,TextAlignmentOptions.MidlineLeft,
                new Vector2(.03f,.955f),new Vector2(.97f,.995f),new Color(.18f,.92f,1));
            targetText=Text(inspector,"TARGET",18,FontStyles.Bold,TextAlignmentOptions.MidlineLeft,
                new Vector2(.03f,.90f),new Vector2(.73f,.955f),Color.white);targetText.gameObject.name="M5 Target";
            var prevTarget=Button(inspector,"<",new Vector2(.75f,.905f),new Vector2(.82f,.95f),new Color(.13f,.16f,.22f,1));prevTarget.gameObject.name="M5 Target Prev";
            var nextTarget=Button(inspector,">",new Vector2(.83f,.905f),new Vector2(.90f,.95f),new Color(.13f,.16f,.22f,1));nextTarget.gameObject.name="M5 Target Next";
            var reset=Button(inspector,"СБРОС",new Vector2(.91f,.905f),new Vector2(.98f,.95f),new Color(.55f,.24f,.12f,1));reset.gameObject.name="M5 Reset Draft";
            sourceText=Text(inspector,"SOURCE",10,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.03f,.855f),new Vector2(.97f,.90f),new Color(.58f,.68f,.8f));sourceText.gameObject.name="M5 Source";

            BuildPhysicsPage();
            BuildColliderPage();
            BuildBonesPage();
            BuildTrialsPage();
            BuildResultsPage();

            statusText=Text(inspector,"M5 ready",10,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.03f,.015f),new Vector2(.49f,.075f),new Color(.84f,.9f,.97f));statusText.gameObject.name="M5 Status";
            returnToAuthoringButton=Button(inspector,"ВЕРНУТЬСЯ К РЕДАКТИРОВАНИЮ",new Vector2(.51f,.015f),new Vector2(.98f,.075f),new Color(.08f,.42f,.48f,1));
            returnToAuthoringButton.gameObject.name="M5 Return To Authoring";
            returnToAuthoringButton.gameObject.SetActive(false);
            var retry=Button(inspector,"RETRY SAVE",new Vector2(.75f,.02f),new Vector2(.98f,.07f),new Color(.58f,.31f,.08f,1));retry.gameObject.name="M5 Retry";

            diagnostics=Panel("M5 Diagnostics",canvasRoot,new Color(.025f,.032f,.046f,.94f),
                new Vector2(.015f,.38f),new Vector2(.49f,.645f));
            Text(diagnostics,"ДИАГНОСТИКА · ТОЛЬКО ЧТЕНИЕ",12,FontStyles.Bold,TextAlignmentOptions.MidlineLeft,
                new Vector2(.03f,.82f),new Vector2(.97f,.97f),new Color(.18f,.92f,1));
            string[] overlayLabels={"VISUAL","COLLIDER","CAPTURE","SUPPORT / CONTACT","CENTER OF MASS","SECTION / HOLE"};
            string[] overlayNames={"M5 Overlay Visual","M5 Overlay Collider","M5 Overlay Capture","M5 Overlay Support","M5 Overlay COM","M5 Overlay Section"};
            for(int i=0;i<overlayLabels.Length;i++)
            {
                int row=i/2,col=i%2;
                float x0=.03f+col*.485f;
                float y1=.78f-row*.20f;
                var b=Button(diagnostics,overlayLabels[i],new Vector2(x0,y1-.15f),new Vector2(x0+.455f,y1),new Color(.13f,.16f,.22f,1));
                b.gameObject.name=overlayNames[i];
            }
            var overlayInfo=Text(diagnostics,"Overlay objects не имеют Collider/Rigidbody и не попадают в save/registry/score.",10,
                FontStyles.Normal,TextAlignmentOptions.TopLeft,new Vector2(.03f,.02f),new Vector2(.97f,.17f),new Color(.66f,.74f,.84f));
            overlayInfo.gameObject.name="M5 Overlay Info";

            inspector.gameObject.SetActive(false);
            diagnostics.gameObject.SetActive(false);
        }

        static void BuildPhysicsPage()
        {
            var page=Page("M5 Physics Page");Pages[MapAdminM5Tab.Physics]=page.gameObject;
            stateText=Text(page,"SAVED / TEMPORARY / EFFECTIVE",10,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.02f,.62f),new Vector2(.98f,.99f),new Color(.82f,.88f,.95f));stateText.gameObject.name="M5 Physics State";
            LabeledInput(page,"MASS","M5 Physics Mass",.02f,.50f,.24f,.60f);
            LabeledInput(page,"LINEAR DAMP","M5 Physics Linear",.26f,.50f,.49f,.60f);
            LabeledInput(page,"ANGULAR DAMP","M5 Physics Angular",.51f,.50f,.74f,.60f);
            var gravity=Button(page,"GRAVITY",new Vector2(.76f,.50f),new Vector2(.98f,.60f),new Color(.13f,.16f,.22f,1));gravity.gameObject.name="M5 Physics Gravity";
            LabeledInput(page,"COM X","M5 Physics COM X",.02f,.36f,.24f,.46f);
            LabeledInput(page,"COM Y","M5 Physics COM Y",.26f,.36f,.49f,.46f);
            LabeledInput(page,"COM Z","M5 Physics COM Z",.51f,.36f,.74f,.46f);
            var autoCom=Button(page,"AUTO COM",new Vector2(.76f,.36f),new Vector2(.98f,.46f),new Color(.13f,.16f,.22f,1));autoCom.gameObject.name="M5 Physics Auto COM";
            var kinematic=Button(page,"KINEMATIC",new Vector2(.02f,.20f),new Vector2(.24f,.31f),new Color(.13f,.16f,.22f,1));kinematic.gameObject.name="M5 Physics Kinematic";
            var freeze=Button(page,"CONSTRAINTS",new Vector2(.26f,.20f),new Vector2(.49f,.31f),new Color(.13f,.16f,.22f,1));freeze.gameObject.name="M5 Physics Freeze";
            var collision=Button(page,"COLLISION MODE",new Vector2(.51f,.20f),new Vector2(.74f,.31f),new Color(.13f,.16f,.22f,1));collision.gameObject.name="M5 Physics Collision";
            var interpolation=Button(page,"INTERPOLATION",new Vector2(.76f,.20f),new Vector2(.98f,.31f),new Color(.13f,.16f,.22f,1));interpolation.gameObject.name="M5 Physics Interpolation";
            Text(page,"Поля выше — Temporary draft. Effective показывает реальный Rigidbody и временного owner отдельно.",10,
                FontStyles.Normal,TextAlignmentOptions.TopLeft,new Vector2(.02f,.06f),new Vector2(.98f,.17f),new Color(.65f,.74f,.84f));
        }

        static void BuildColliderPage()
        {
            var page=Page("M5 Collider Page");Pages[MapAdminM5Tab.Collider]=page.gameObject;
            colliderText=Text(page,"COLLIDER",10,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.02f,.82f),new Vector2(.74f,.99f),new Color(.82f,.88f,.95f));colliderText.gameObject.name="M5 Collider State";
            var prev=Button(page,"<",new Vector2(.76f,.87f),new Vector2(.86f,.98f),new Color(.13f,.16f,.22f,1));prev.gameObject.name="M5 Collider Prev";
            var next=Button(page,">",new Vector2(.88f,.87f),new Vector2(.98f,.98f),new Color(.13f,.16f,.22f,1));next.gameObject.name="M5 Collider Next";
            LabeledInput(page,"CENTER X","M5 Collider CX",.02f,.67f,.24f,.78f);
            LabeledInput(page,"CENTER Y","M5 Collider CY",.26f,.67f,.49f,.78f);
            LabeledInput(page,"CENTER Z","M5 Collider CZ",.51f,.67f,.74f,.78f);
            var trigger=Button(page,"TRIGGER",new Vector2(.76f,.67f),new Vector2(.98f,.78f),new Color(.13f,.16f,.22f,1));trigger.gameObject.name="M5 Collider Trigger";
            LabeledInput(page,"SIZE X","M5 Collider SX",.02f,.52f,.24f,.63f);
            LabeledInput(page,"SIZE Y","M5 Collider SY",.26f,.52f,.49f,.63f);
            LabeledInput(page,"SIZE Z","M5 Collider SZ",.51f,.52f,.74f,.63f);
            var mouse=Button(page,"MOUSE: MOVE",new Vector2(.76f,.52f),new Vector2(.98f,.63f),new Color(.13f,.16f,.22f,1));mouse.gameObject.name="M5 Collider Mouse";
            LabeledInput(page,"RADIUS","M5 Collider Radius",.02f,.37f,.24f,.48f);
            LabeledInput(page,"HEIGHT","M5 Collider Height",.26f,.37f,.49f,.48f);
            var axis=Button(page,"AXIS",new Vector2(.51f,.37f),new Vector2(.74f,.48f),new Color(.13f,.16f,.22f,1));axis.gameObject.name="M5 Collider Axis";
            var manual=Button(page,"ПРИНЯТЬ MANUAL",new Vector2(.76f,.37f),new Vector2(.98f,.48f),new Color(.08f,.42f,.48f,1));manual.gameObject.name="M5 Collider Manual Apply";
            var autofit=Button(page,"AUTOFIT PREVIEW",new Vector2(.02f,.20f),new Vector2(.32f,.32f),new Color(.34f,.18f,.55f,1));autofit.gameObject.name="M5 Collider Autofit";
            var apply=Button(page,"APPLY PREVIEW",new Vector2(.34f,.20f),new Vector2(.58f,.32f),new Color(.05f,.65f,.72f,1));apply.gameObject.name="M5 Collider Apply Preview";
            var cancel=Button(page,"CANCEL",new Vector2(.60f,.20f),new Vector2(.76f,.32f),new Color(.40f,.18f,.12f,1));cancel.gameObject.name="M5 Collider Cancel";
            var confirm=Button(page,"MANUAL REPLACE",new Vector2(.78f,.20f),new Vector2(.98f,.32f),new Color(.58f,.31f,.08f,1));confirm.gameObject.name="M5 Collider Confirm";
            Text(page,"Preview — жёлтый render-only draft. Apply/Cancel не меняют collider/cache до общего Save M5.",10,
                FontStyles.Normal,TextAlignmentOptions.TopLeft,new Vector2(.02f,.05f),new Vector2(.98f,.16f),new Color(.65f,.74f,.84f));
        }

        static void BuildBonesPage()
        {
            var page=Page("M5 Bones Page");Pages[MapAdminM5Tab.Bones]=page.gameObject;
            boneText=Text(page,"BONE",10,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.02f,.86f),new Vector2(.74f,.99f),new Color(.82f,.88f,.95f));boneText.gameObject.name="M5 Bone State";
            var prev=Button(page,"<",new Vector2(.76f,.88f),new Vector2(.86f,.98f),new Color(.13f,.16f,.22f,1));prev.gameObject.name="M5 Bone Prev";
            var next=Button(page,">",new Vector2(.88f,.88f),new Vector2(.98f,.98f),new Color(.13f,.16f,.22f,1));next.gameObject.name="M5 Bone Next";
            LabeledInput(page,"POS X","M5 Bone PX",.02f,.72f,.24f,.82f);
            LabeledInput(page,"POS Y","M5 Bone PY",.26f,.72f,.49f,.82f);
            LabeledInput(page,"POS Z","M5 Bone PZ",.51f,.72f,.74f,.82f);
            var mouseMove=Button(page,"MOUSE MOVE",new Vector2(.76f,.72f),new Vector2(.98f,.82f),new Color(.13f,.16f,.22f,1));mouseMove.gameObject.name="M5 Bone Mouse Move";
            LabeledInput(page,"ROT X","M5 Bone RX",.02f,.58f,.24f,.68f);
            LabeledInput(page,"ROT Y","M5 Bone RY",.26f,.58f,.49f,.68f);
            LabeledInput(page,"ROT Z","M5 Bone RZ",.51f,.58f,.74f,.68f);
            var mouseRotate=Button(page,"MOUSE ROTATE",new Vector2(.76f,.58f),new Vector2(.98f,.68f),new Color(.13f,.16f,.22f,1));mouseRotate.gameObject.name="M5 Bone Mouse Rotate";
            LabeledInput(page,"TIME","M5 Timeline Time",.02f,.44f,.24f,.54f);
            LabeledInput(page,"DURATION","M5 Timeline Duration",.26f,.44f,.49f,.54f);
            var key=Button(page,"KEY BONE",new Vector2(.51f,.44f),new Vector2(.73f,.54f),new Color(.08f,.42f,.48f,1));key.gameObject.name="M5 Key Bone";
            var poseKey=Button(page,"KEY POSE",new Vector2(.75f,.44f),new Vector2(.98f,.54f),new Color(.08f,.42f,.48f,1));poseKey.gameObject.name="M5 Key Pose";
            var copy=Button(page,"COPY KEYS",new Vector2(.02f,.30f),new Vector2(.24f,.40f),new Color(.13f,.16f,.22f,1));copy.gameObject.name="M5 Key Copy";
            var move=Button(page,"MOVE KEYS",new Vector2(.26f,.30f),new Vector2(.49f,.40f),new Color(.13f,.16f,.22f,1));move.gameObject.name="M5 Key Move";
            var del=Button(page,"DELETE KEYS",new Vector2(.51f,.30f),new Vector2(.74f,.40f),new Color(.40f,.18f,.12f,1));del.gameObject.name="M5 Key Delete";
            var capturePose=Button(page,"CAPTURE POSE",new Vector2(.76f,.30f),new Vector2(.98f,.40f),new Color(.34f,.18f,.55f,1));capturePose.gameObject.name="M5 Pose Capture";
            var prevPose=Button(page,"POSE <",new Vector2(.02f,.16f),new Vector2(.18f,.26f),new Color(.13f,.16f,.22f,1));prevPose.gameObject.name="M5 Pose Prev";
            var nextPose=Button(page,"POSE >",new Vector2(.20f,.16f),new Vector2(.36f,.26f),new Color(.13f,.16f,.22f,1));nextPose.gameObject.name="M5 Pose Next";
            var applyPose=Button(page,"POSE > KEYS",new Vector2(.38f,.16f),new Vector2(.60f,.26f),new Color(.08f,.42f,.48f,1));applyPose.gameObject.name="M5 Pose Apply";
            var fixedPose=Button(page,"FIXED / MOVING",new Vector2(.62f,.16f),new Vector2(.80f,.26f),new Color(.13f,.16f,.22f,1));fixedPose.gameObject.name="M5 Fixed Pose";
            LabeledInput(page,"FIXED T","M5 Fixed Time",.82f,.16f,.98f,.26f);
            Text(page,"Original/vendor clip не меняется: M5 хранит отдельную editable copy и создаёт новый .anim при Save.",9,
                FontStyles.Normal,TextAlignmentOptions.TopLeft,new Vector2(.02f,.02f),new Vector2(.98f,.12f),new Color(.65f,.74f,.84f));
        }

        static void BuildTrialsPage()
        {
            var page=Page("M5 Trials Page");Pages[MapAdminM5Tab.Trials]=page.gameObject;
            trialText=Text(page,"TRIALS",10,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.02f,.84f),new Vector2(.98f,.99f),new Color(.82f,.88f,.95f));trialText.gameObject.name="M5 Trial State";
            var scenarios=WorkshopTrials.ScenarioNames;
            for(int i=0;i<scenarios.Count;i++)
            {
                int col=i%2,row=i/2;
                float x=.02f+col*.49f,y=.80f-row*.105f;
                var b=Button(page,scenarios[i],new Vector2(x,y-.09f),new Vector2(x+.47f,y),new Color(.13f,.16f,.22f,1));
                b.gameObject.name="M5 Scenario "+i;
            }
            LabeledInput(page,"SEED","M5 Trial Seed",.02f,.43f,.24f,.54f);
            LabeledInput(page,"LIMIT","M5 Trial Limit",.26f,.43f,.49f,.54f);
            LabeledInput(page,"OPENING 0=AUTO","M5 Trial Opening",.51f,.43f,.74f,.54f);
            var isolate=Button(page,"ISOLATED",new Vector2(.76f,.43f),new Vector2(.98f,.54f),new Color(.13f,.16f,.22f,1));isolate.gameObject.name="M5 Trial Isolated";
            var manual=Button(page,"MANUAL",new Vector2(.02f,.28f),new Vector2(.20f,.39f),new Color(.34f,.18f,.55f,1));manual.gameObject.name="M5 Trial Manual";
            var run=Button(page,"RUN SCENARIOS",new Vector2(.22f,.28f),new Vector2(.48f,.39f),new Color(.05f,.65f,.72f,1));run.gameObject.name="M5 Trial Run";
            var batch=Button(page,"BATCH SELECTED",new Vector2(.50f,.28f),new Vector2(.74f,.39f),new Color(.05f,.65f,.72f,1));batch.gameObject.name="M5 Trial Batch";
            var fixedPose=Button(page,"FIXED / MOVING",new Vector2(.76f,.28f),new Vector2(.98f,.39f),new Color(.13f,.16f,.22f,1));fixedPose.gameObject.name="M5 Trial Fixed";
            var pause=Button(page,"PAUSE / RESUME",new Vector2(.02f,.13f),new Vector2(.24f,.24f),new Color(.13f,.16f,.22f,1));pause.gameObject.name="M5 Trial Pause";
            var step=Button(page,"STEP",new Vector2(.26f,.13f),new Vector2(.42f,.24f),new Color(.13f,.16f,.22f,1));step.gameObject.name="M5 Trial Step";
            var reset=Button(page,"RESET",new Vector2(.44f,.13f),new Vector2(.60f,.24f),new Color(.13f,.16f,.22f,1));reset.gameObject.name="M5 Trial Reset";
            var cancel=Button(page,"CANCEL",new Vector2(.62f,.13f),new Vector2(.80f,.24f),new Color(.40f,.18f,.12f,1));cancel.gameObject.name="M5 Trial Cancel";
            var results=Button(page,"RESULTS",new Vector2(.82f,.13f),new Vector2(.98f,.24f),new Color(.34f,.18f,.55f,1));results.gameObject.name="M5 Trial Results";
            Text(page,"Cancel/ERROR/timeout/negative predicate никогда не преобразуются в PASS. UI остаётся на editor update при pause.",9,
                FontStyles.Normal,TextAlignmentOptions.TopLeft,new Vector2(.02f,.015f),new Vector2(.98f,.10f),new Color(.65f,.74f,.84f));
        }

        static void BuildResultsPage()
        {
            var page=Page("M5 Results Page");Pages[MapAdminM5Tab.Results]=page.gameObject;
            resultText=Text(page,"WAITING",10,FontStyles.Normal,TextAlignmentOptions.TopLeft,
                new Vector2(.02f,.25f),new Vector2(.98f,.99f),new Color(.82f,.88f,.95f));resultText.gameObject.name="M5 Result Text";
            var prev=Button(page,"< RESULT",new Vector2(.02f,.10f),new Vector2(.20f,.21f),new Color(.13f,.16f,.22f,1));prev.gameObject.name="M5 Result Prev";
            var next=Button(page,"RESULT >",new Vector2(.22f,.10f),new Vector2(.40f,.21f),new Color(.13f,.16f,.22f,1));next.gameObject.name="M5 Result Next";
            var replay=Button(page,"REPLAY CONDITIONS",new Vector2(.42f,.10f),new Vector2(.70f,.21f),new Color(.05f,.65f,.72f,1));replay.gameObject.name="M5 Result Replay";
            var compare=Button(page,"COMPARE DATA",new Vector2(.72f,.10f),new Vector2(.98f,.21f),new Color(.34f,.18f,.55f,1));compare.gameObject.name="M5 Result Compare";
            Text(page,"Comparison uses normalized inputs/outcomes, not names of windows or buttons.",9,FontStyles.Normal,
                TextAlignmentOptions.TopLeft,new Vector2(.02f,.01f),new Vector2(.98f,.08f),new Color(.65f,.74f,.84f));
        }

        static RectTransform Page(string name)
        {
            var page=Panel(name,inspector,new Color(0,0,0,0),new Vector2(.03f,.08f),new Vector2(.97f,.85f));
            page.gameObject.SetActive(false);
            return page;
        }

        static void BindM5Ui()
        {
            modeStrip=Find<RectTransform>("M5 Mode Strip");
            inspector=Find<RectTransform>("M5 Inspector");
            diagnostics=Find<RectTransform>("M5 Diagnostics");
            modeButton=Find<Button>("M5 Mode");
            targetText=Find<TMP_Text>("M5 Target");sourceText=Find<TMP_Text>("M5 Source");statusText=Find<TMP_Text>("M5 Status");
            stateText=Find<TMP_Text>("M5 Physics State");colliderText=Find<TMP_Text>("M5 Collider State");
            boneText=Find<TMP_Text>("M5 Bone State");trialText=Find<TMP_Text>("M5 Trial State");resultText=Find<TMP_Text>("M5 Result Text");
            topUndo=Find<Button>("M1 Undo");topRedo=Find<Button>("M1 Redo");topSave=Find<Button>("M1 Save");
            returnToAuthoringButton=Find<Button>("M5 Return To Authoring");
            Pages.Clear();
            Pages[MapAdminM5Tab.Physics]=FindRect("M5 Physics Page").gameObject;
            Pages[MapAdminM5Tab.Collider]=FindRect("M5 Collider Page").gameObject;
            Pages[MapAdminM5Tab.Bones]=FindRect("M5 Bones Page").gameObject;
            Pages[MapAdminM5Tab.Trials]=FindRect("M5 Trials Page").gameObject;
            Pages[MapAdminM5Tab.Results]=FindRect("M5 Results Page").gameObject;
            Inputs.Clear();Buttons.Clear();
            foreach(var input in Resources.FindObjectsOfTypeAll<TMP_InputField>().Where(x=>x!=null&&x.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()&&x.name.StartsWith("M5 ",StringComparison.Ordinal)))
                Inputs[input.name]=input;
            foreach(var button in Resources.FindObjectsOfTypeAll<Button>().Where(x=>x!=null&&x.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()&&x.name.StartsWith("M5 ",StringComparison.Ordinal)))
                Buttons[button.name]=button;

            Hook("M5 Mode",ToggleActive);
            Hook("M5 Tab Physics",()=>SetTab(MapAdminM5Tab.Physics));
            Hook("M5 Tab Collider",()=>SetTab(MapAdminM5Tab.Collider));
            Hook("M5 Tab Bones",()=>SetTab(MapAdminM5Tab.Bones));
            Hook("M5 Tab Trials",()=>SetTab(MapAdminM5Tab.Trials));
            Hook("M5 Tab Results",()=>SetTab(MapAdminM5Tab.Results));
            Hook("M5 Target Prev",()=>SelectAdjacentTarget(-1));Hook("M5 Target Next",()=>SelectAdjacentTarget(1));
            Hook("M5 Reset Draft",ResetDraft);Hook("M5 Retry",RetryConflict);
            Hook("M5 Return To Authoring",ReturnToAuthoring);

            BindInput("M5 Physics Mass",x=>SetPhysicsNumber("mass",x));BindInput("M5 Physics Linear",x=>SetPhysicsNumber("linear",x));
            BindInput("M5 Physics Angular",x=>SetPhysicsNumber("angular",x));BindInput("M5 Physics COM X",x=>SetPhysicsNumber("comX",x));
            BindInput("M5 Physics COM Y",x=>SetPhysicsNumber("comY",x));BindInput("M5 Physics COM Z",x=>SetPhysicsNumber("comZ",x));
            Hook("M5 Physics Gravity",()=>TogglePhysicsFlag("gravity"));Hook("M5 Physics Kinematic",()=>TogglePhysicsFlag("kinematic"));
            Hook("M5 Physics Freeze",()=>TogglePhysicsFlag("freeze"));Hook("M5 Physics Auto COM",()=>TogglePhysicsFlag("autoCom"));
            Hook("M5 Physics Collision",()=>TogglePhysicsFlag("collision"));Hook("M5 Physics Interpolation",()=>TogglePhysicsFlag("interpolation"));

            Hook("M5 Collider Prev",()=>SelectCollider(-1));Hook("M5 Collider Next",()=>SelectCollider(1));
            BindInput("M5 Collider CX",x=>SetColliderNumber("cx",x));BindInput("M5 Collider CY",x=>SetColliderNumber("cy",x));BindInput("M5 Collider CZ",x=>SetColliderNumber("cz",x));
            BindInput("M5 Collider SX",x=>SetColliderNumber("sx",x));BindInput("M5 Collider SY",x=>SetColliderNumber("sy",x));BindInput("M5 Collider SZ",x=>SetColliderNumber("sz",x));
            BindInput("M5 Collider Radius",x=>SetColliderNumber("radius",x));BindInput("M5 Collider Height",x=>SetColliderNumber("height",x));
            Hook("M5 Collider Trigger",()=>ToggleColliderOption("trigger"));Hook("M5 Collider Axis",()=>ToggleColliderOption("axis"));
            Hook("M5 Collider Mouse",()=>ToggleColliderOption("mouse"));Hook("M5 Collider Confirm",()=>ToggleColliderOption("confirm"));
            Hook("M5 Collider Manual Apply",AcceptManualColliderDraft);Hook("M5 Collider Autofit",StartAutofitPreview);
            Hook("M5 Collider Apply Preview",ApplyColliderPreview);Hook("M5 Collider Cancel",CancelColliderPreview);

            Hook("M5 Bone Prev",()=>SelectBone(-1));Hook("M5 Bone Next",()=>SelectBone(1));
            BindInput("M5 Bone PX",x=>SetBoneNumber("px",x));BindInput("M5 Bone PY",x=>SetBoneNumber("py",x));BindInput("M5 Bone PZ",x=>SetBoneNumber("pz",x));
            BindInput("M5 Bone RX",x=>SetBoneNumber("rx",x));BindInput("M5 Bone RY",x=>SetBoneNumber("ry",x));BindInput("M5 Bone RZ",x=>SetBoneNumber("rz",x));
            BindInput("M5 Timeline Time",SetTimeline);BindInput("M5 Timeline Duration",SetTimelineDuration);BindInput("M5 Fixed Time",SetFixedTime);
            Hook("M5 Bone Mouse Move",()=>ToggleBoneMouse("move"));Hook("M5 Bone Mouse Rotate",()=>ToggleBoneMouse("rotate"));
            Hook("M5 Key Bone",RecordSelectedBone);Hook("M5 Key Pose",RecordFullPose);Hook("M5 Key Delete",DeleteTimelineKeys);
            Hook("M5 Key Copy",()=>CopyTimelineKeys(false));Hook("M5 Key Move",()=>CopyTimelineKeys(true));
            Hook("M5 Pose Capture",CapturePose);Hook("M5 Pose Prev",()=>SelectPose(-1));Hook("M5 Pose Next",()=>SelectPose(1));Hook("M5 Pose Apply",ApplyPose);
            Hook("M5 Fixed Pose",TogglePoseMode);

            for(int i=0;i<WorkshopTrials.ScenarioNames.Count;i++){int index=i;Hook("M5 Scenario "+i,()=>ToggleScenario(index));}
            BindInput("M5 Trial Seed",x=>SetTrialNumber("seed",x));BindInput("M5 Trial Limit",x=>SetTrialNumber("limit",x));BindInput("M5 Trial Opening",x=>SetTrialNumber("opening",x));
            Hook("M5 Trial Isolated",()=>{plan.trialIsolated=!plan.trialIsolated;SavePlan();});
            Hook("M5 Trial Manual",()=>RequestTrial(false,true));Hook("M5 Trial Run",()=>RequestTrial(false,false));Hook("M5 Trial Batch",()=>RequestTrial(true,false));
            Hook("M5 Trial Fixed",TogglePoseMode);Hook("M5 Trial Pause",PauseResumeTrial);Hook("M5 Trial Step",StepTrial);Hook("M5 Trial Reset",ResetTrial);Hook("M5 Trial Cancel",CancelTrial);
            Hook("M5 Trial Results",()=>SetTab(MapAdminM5Tab.Results));
            Hook("M5 Result Prev",()=>SelectResult(-1));Hook("M5 Result Next",()=>SelectResult(1));Hook("M5 Result Replay",RequestReplay);Hook("M5 Result Compare",CompareSelectedResult);

            Hook("M5 Overlay Visual",()=>ToggleOverlay("visual"));Hook("M5 Overlay Collider",()=>ToggleOverlay("collider"));Hook("M5 Overlay Capture",()=>ToggleOverlay("capture"));
            Hook("M5 Overlay Support",()=>ToggleOverlay("support"));Hook("M5 Overlay COM",()=>ToggleOverlay("com"));Hook("M5 Overlay Section",()=>ToggleOverlay("section"));
        }

        static void CompareSelectedResult()
        {
            var current=SelectedResult;
            if(current==null){SetStatus("Нет результата для сравнения.");return;}
            var previous=WorkshopTrials.Results.Take(plan.resultIndex).LastOrDefault(x=>x.bodyId==current.bodyId&&x.scenario==current.scenario);
            bool input,outcome;
            if(previous!=null)
            {
                input=WorkshopTrials.SameNormalizedInput(previous,current);
                outcome=WorkshopTrials.SameNormalizedOutcome(previous,current);
            }
            else if(!WorkshopTrials.TryComparePrevious(current,out previous,out input,out outcome))
            {
                SetStatus("Предыдущего результата с тем же body/scenario нет.");return;
            }
            SetStatus($"COMPARE DATA: {previous.status} → {current.status} · input={(input?"MATCH":"DIFF")} · outcome={(outcome?"MATCH":"DIFF")}. Названия UI не учитывались.");
        }

        static void ToggleOverlay(string kind)
        {
            switch(kind)
            {
                case "visual":plan.overlayVisual=!plan.overlayVisual;break;
                case "collider":plan.overlayCollider=!plan.overlayCollider;break;
                case "capture":plan.overlayCapture=!plan.overlayCapture;break;
                case "support":plan.overlaySupport=!plan.overlaySupport;break;
                case "com":plan.overlayCenterOfMass=!plan.overlayCenterOfMass;break;
                case "section":plan.overlaySection=!plan.overlaySection;break;
            }
            SavePlan();UpdateOverlays(true);
        }

        static void ApplyUnavailableVisuals()
        {
            if (modeButton != null)
            {
                modeButton.interactable = false;
                SetButtonText(modeButton, "M5 НЕДОСТУПЕН");
            }
            if (inspector != null) inspector.gameObject.SetActive(false);
            if (diagnostics != null) diagnostics.gameObject.SetActive(false);
            foreach (var page in Pages.Values)
                if (page != null) page.SetActive(false);
        }

        static void ApplyModeVisuals()
        {
            if(plan==null||inspector==null)return;
            bool active=plan.active;
            inspector.gameObject.SetActive(active);diagnostics.gameObject.SetActive(active);
            foreach(var pair in Pages)pair.Value.SetActive(active&&pair.Key==plan.tab);
            string[] hide={"M2 Catalogue Dock","M2 Source Context","M2 Map Selection","M3 Toolbar","M3 Inspector","M3 Placement Panel","M4 Mode Strip","M4 Road Context","M4 Topology Context","M4 Map Context","Selected Card","Status Card","Hint"};
            foreach(string name in hide){var go=GameObject.Find(name);if(go!=null)go.SetActive(!active);}
            if(active)
            {
                HookButton(topUndo,UndoM5);HookButton(topRedo,RedoM5);HookButton(topSave,RequestSave);
                ApplyTopBarOwnership();
            }
            else MapEditorAdminM3Controller.RestoreUiBindings();
            SetButtonText(modeButton,active?"ЗАКРЫТЬ M5":"M5 ФИЗИКА");
            ApplyResponsiveLayout();
        }

        internal static void ApplyTopBarOwnership()
        {
            if (!Active) return;
            SetButtonText(topUndo,"ОТМ. M5");
            SetButtonText(topRedo,"ПОВТ. M5");
            SetButtonText(topSave,"SAVE M5");
            if(topUndo!=null)topUndo.interactable=historyCursor>0;
            if(topRedo!=null)topRedo.interactable=historyCursor<History.Count;
            if(topSave!=null)topSave.interactable=plan.dirty&&!plan.colliderPreview&&!MapEditorAdminM5State.TrialPresentation;
        }

        static void ApplyResponsiveLayout()
        {
            if(inspector==null||diagnostics==null||modeStrip==null)return;
            ApplyResponsiveLayoutForViewport(ResponsiveWidth(inspector));
        }

        internal static void ApplyResponsiveLayoutForViewport(float width)
        {
            if(inspector==null||diagnostics==null||modeStrip==null)return;
            bool narrow=width<900;
            if(narrow)
            {
                modeStrip.anchorMin=new Vector2(.03f,.74f);modeStrip.anchorMax=new Vector2(.97f,.82f);
                inspector.anchorMin=new Vector2(.03f,.31f);inspector.anchorMax=new Vector2(.97f,.73f);
                diagnostics.anchorMin=new Vector2(.03f,.08f);diagnostics.anchorMax=new Vector2(.97f,.29f);
            }
            else
            {
                modeStrip.anchorMin=new Vector2(.015f,.655f);modeStrip.anchorMax=new Vector2(.49f,.735f);
                inspector.anchorMin=new Vector2(.51f,.315f);inspector.anchorMax=new Vector2(.985f,.91f);
                diagnostics.anchorMin=new Vector2(.015f,.38f);diagnostics.anchorMax=new Vector2(.49f,.645f);
            }
            modeStrip.offsetMin=modeStrip.offsetMax=Vector2.zero;inspector.offsetMin=inspector.offsetMax=Vector2.zero;diagnostics.offsetMin=diagnostics.offsetMax=Vector2.zero;
        }

        internal static void RestoreResponsiveLayout() => ApplyResponsiveLayout();

        static float ResponsiveWidth(RectTransform panel)
        {
            // The visual-admin root is a regular Transform. Resolve width from the
            // enclosing Canvas rather than assuming every ancestor is a RectTransform.
            var canvasRect=panel!=null
                ? panel.GetComponentInParent<Canvas>(true)?.transform as RectTransform
                : null;
            return canvasRect!=null&&canvasRect.rect.width>0f
                ? canvasRect.rect.width
                : Mathf.Max(1f,Screen.width);
        }

        static void RefreshUi()
        {
            if(plan==null||modeButton==null)return;
            ApplyResponsiveLayout();
            if(targetText!=null)targetText.text=(plan.targetName??"TARGET")+"  ·  "+Short(plan.targetId);
            if(sourceText!=null)sourceText.text="SOURCE "+Short(plan.sourceHash)+" · owner "+(source?.physicsOwner??"unavailable")+" · cache "+(source?.cacheRevision??"unavailable");
            if(statusText!=null)statusText.text=string.IsNullOrEmpty(statusMessage)?"M5 ready":statusMessage;
            foreach(var pair in Pages)pair.Value.SetActive(plan.active&&pair.Key==plan.tab);
            if(!plan.active)return;

            RefreshPhysicsUi();RefreshColliderUi();RefreshBoneUi();RefreshTrialUi();RefreshResultUi();RefreshOverlayUi();
            ApplyTopBarOwnership();
            RefreshReturnActionUi();
            var retry=ButtonOf("M5 Retry");var saveResult=MapEditorAdminM5State.LoadResult();if(retry!=null)retry.gameObject.SetActive(saveResult?.status=="CONFLICT"&&!MapEditorAdminM5State.TrialPresentation);
        }

        internal static void RefreshReturnActionUi()
        {
            var button=returnToAuthoringButton??ButtonOf("M5 Return To Authoring");
            if(button==null)return;
            bool visible=MapEditorAdminM5State.TrialPresentation;
            button.gameObject.SetActive(visible);
            button.interactable=visible&&EditorApplication.isPlaying;
        }

        static void RefreshPhysicsUi()
        {
            var saved=source?.physics;var temp=plan.physicsDraft;var effective=EffectivePhysics();
            stateText.text=saved==null?"SAVED: UNAVAILABLE · "+(source?.physicsOwner??"unknown"):
                "SAVED   "+PhysicsLine(saved)+"\nTEMP    "+PhysicsLine(temp)+" · owner M5 disposable draft"+
                "\nEFFECT  "+PhysicsLine(effective)+" · owner "+TemporaryPhysicsOwner();
            SetInput("M5 Physics Mass",temp?.mass);SetInput("M5 Physics Linear",temp?.linearDamping);SetInput("M5 Physics Angular",temp?.angularDamping);
            SetInput("M5 Physics COM X",temp?.centerOfMass.x);SetInput("M5 Physics COM Y",temp?.centerOfMass.y);SetInput("M5 Physics COM Z",temp?.centerOfMass.z);
            if(temp!=null)
            {
                SetButtonText(ButtonOf("M5 Physics Gravity"),temp.useGravity?"GRAVITY ON":"GRAVITY OFF");
                SetButtonText(ButtonOf("M5 Physics Kinematic"),temp.isKinematic?"KINEMATIC ON":"KINEMATIC OFF");
                SetButtonText(ButtonOf("M5 Physics Freeze"),((RigidbodyConstraints)temp.constraints)==RigidbodyConstraints.FreezeAll?"FREEZE ALL":"CONSTRAINTS "+((RigidbodyConstraints)temp.constraints));
                SetButtonText(ButtonOf("M5 Physics Auto COM"),temp.automaticCenterOfMass?"AUTO COM":"MANUAL COM");
                SetButtonText(ButtonOf("M5 Physics Collision"),((CollisionDetectionMode)temp.collisionDetectionMode).ToString().ToUpperInvariant());
                SetButtonText(ButtonOf("M5 Physics Interpolation"),((RigidbodyInterpolation)temp.interpolation).ToString().ToUpperInvariant());
            }
        }

        static void RefreshColliderUi()
        {
            var d=plan.colliderDraft;int total=source?.colliders?.Count??0;
            colliderText.text=d==null?"COLLIDER: UNAVAILABLE":
                $"{(plan.colliderPreview?"PREVIEW":"DRAFT")} · {d.kind} · {(plan.colliderIndex+1)}/{Mathf.Max(1,total)} · owner {(source.manualColliders?"Manual protected":"authored/runtime")}"+
                $"\ncache {source.cacheRevision} · dirty={plan.colliderDirty} · autofit={plan.colliderAutofit}";
            SetInput("M5 Collider CX",d?.center.x);SetInput("M5 Collider CY",d?.center.y);SetInput("M5 Collider CZ",d?.center.z);
            SetInput("M5 Collider SX",d?.size.x);SetInput("M5 Collider SY",d?.size.y);SetInput("M5 Collider SZ",d?.size.z);
            SetInput("M5 Collider Radius",d?.radius);SetInput("M5 Collider Height",d?.height);
            SetButtonText(ButtonOf("M5 Collider Trigger"),d?.trigger==true?"TRIGGER ON":"TRIGGER OFF");
            SetButtonText(ButtonOf("M5 Collider Axis"),"AXIS "+(d?.direction==0?"X":d?.direction==1?"Y":"Z"));
            SetButtonText(ButtonOf("M5 Collider Mouse"),plan.colliderMouseResize?"MOUSE: RESIZE":"MOUSE: MOVE");
            SetButtonText(ButtonOf("M5 Collider Confirm"),plan.confirmManualReplacement?"REPLACE CONFIRMED":"MANUAL REPLACE");
            var apply=ButtonOf("M5 Collider Apply Preview");if(apply!=null)apply.interactable=plan.colliderPreview;
            var cancel=ButtonOf("M5 Collider Cancel");if(cancel!=null)cancel.interactable=plan.colliderPreview;
        }

        static void RefreshBoneUi()
        {
            var bone=SelectedBone;
            boneText.text=bone==null?"BONES: объект не имеет реальных editable bones/children":
                $"BONE {Array.IndexOf(bones,bone)+1}/{bones.Length} · {plan.selectedBonePath}\nsource clip {source?.sourceClipName??"none"} · hash {Short(plan.sourceClipHash)} · keys {string.Join(" · ",WorkshopAnimation.KeyTimes(workingClip).Take(12).Select(x=>x.ToString("0.###",CultureInfo.InvariantCulture)))}";
            if(bone!=null)
            {
                var p=bone.localPosition;var r=bone.localEulerAngles;
                SetInput("M5 Bone PX",p.x);SetInput("M5 Bone PY",p.y);SetInput("M5 Bone PZ",p.z);
                SetInput("M5 Bone RX",r.x);SetInput("M5 Bone RY",r.y);SetInput("M5 Bone RZ",r.z);
            }
            SetInput("M5 Timeline Time",plan.timelineTime);SetInput("M5 Timeline Duration",plan.timelineDuration);SetInput("M5 Fixed Time",plan.fixedTime);
            SetButtonText(ButtonOf("M5 Bone Mouse Move"),plan.boneMouseMove?"MOUSE MOVE ON":"MOUSE MOVE");
            SetButtonText(ButtonOf("M5 Bone Mouse Rotate"),plan.boneMouseRotate?"MOUSE ROTATE ON":"MOUSE ROTATE");
            SetButtonText(ButtonOf("M5 Fixed Pose"),plan.fixedPose?"FIXED POSE":"MOVING POSE");
            SetButtonText(ButtonOf("M5 Pose Prev"),plan.poses?.Count>0?"< "+plan.poses[Mathf.Clamp(plan.poseIndex,0,plan.poses.Count-1)].name:"POSE <");
        }

        static void RefreshTrialUi()
        {
            trialText.text=$"backend WorkshopTrials · running={WorkshopTrials.Running} · paused={EditorApplication.isPaused} · stepPending={WorkshopTrials.StepPending}\n{WorkshopTrials.StatusMessage}";
            for(int i=0;i<WorkshopTrials.ScenarioNames.Count;i++)
            {
                string label=WorkshopTrials.ScenarioNames[i];bool selected=plan.selectedScenarios?.Contains(label)==true;
                SetButtonText(ButtonOf("M5 Scenario "+i),ToggleLabel(selected,label));
            }
            SetInput("M5 Trial Seed",plan.trialSeed);SetInput("M5 Trial Limit",plan.trialLimit);SetInput("M5 Trial Opening",plan.trialOpeningOverride);
            SetButtonText(ButtonOf("M5 Trial Isolated"),plan.trialIsolated?"ISOLATED ON":"ISOLATED OFF");
            SetButtonText(ButtonOf("M5 Trial Fixed"),plan.fixedPose?"FIXED POSE":"MOVING POSE");
        }

        static void RefreshResultUi()
        {
            var result=SelectedResult;
            resultText.text=result==null?"WAITING · выполните manual/scenario/batch trial.":ResultSummary(result);
            var replay=ButtonOf("M5 Result Replay");if(replay!=null)replay.interactable=result!=null;
        }

        static void RefreshOverlayUi()
        {
            SetButtonText(ButtonOf("M5 Overlay Visual"),ToggleLabel(plan.overlayVisual,"VISUAL"));
            SetButtonText(ButtonOf("M5 Overlay Collider"),ToggleLabel(plan.overlayCollider,"COLLIDER"));
            SetButtonText(ButtonOf("M5 Overlay Capture"),ToggleLabel(plan.overlayCapture,"CAPTURE"));
            SetButtonText(ButtonOf("M5 Overlay Support"),ToggleLabel(plan.overlaySupport,"SUPPORT / CONTACT"));
            SetButtonText(ButtonOf("M5 Overlay COM"),ToggleLabel(plan.overlayCenterOfMass,"CENTER OF MASS"));
            SetButtonText(ButtonOf("M5 Overlay Section"),ToggleLabel(plan.overlaySection,"SECTION / HOLE"));
        }

        static string PhysicsLine(WorkshopPhysicsDescriptor p)=>p==null?"UNAVAILABLE":
            $"m={p.mass:0.###} · damp={p.linearDamping:0.###}/{p.angularDamping:0.###} · gravity={p.useGravity} · kinematic={p.isKinematic} · constraints={(RigidbodyConstraints)p.constraints} · COM={p.centerOfMass}";

        internal static void SetStatus(string value){statusMessage=value;if(statusText!=null)statusText.text=value;}

        static void EnsureRuntimeUi()
        {
            var canvas=GameObject.Find("Visual Admin Canvas")?.GetComponent<Canvas>()??throw new InvalidOperationException("Visual Admin Canvas missing.");
            font=Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable")??throw new InvalidOperationException("Approved UI font missing.");
            if(FindOptional<RectTransform>("M5 Mode Strip")==null)BuildM5Ui((RectTransform)canvas.transform,font);
        }

        static void Hook(string name,Action action){var b=ButtonOf(name);if(b==null)return;HookButton(b,action);}
        static void HookButton(Button button,Action action){button.onClick.RemoveAllListeners();button.onClick.AddListener(()=>{try{action();}catch(Exception e){SetStatus(e.Message);}});}
        static void BindInput(string name,Action<string> action){if(!Inputs.TryGetValue(name,out var input))return;input.onEndEdit.RemoveAllListeners();input.onEndEdit.AddListener(value=>{try{action(value);}catch(Exception e){SetStatus(e.Message);}});}
        static Button ButtonOf(string name)=>Buttons.TryGetValue(name,out var b)?b:FindOptional<Button>(name);
        static string ToggleLabel(bool enabled,string label)=>(enabled?"[ON] ":"[OFF] ")+(label??string.Empty);
        static void SetButtonText(Button button,string value){var t=button?.GetComponentInChildren<TMP_Text>(true);if(t!=null)t.text=value;}
        static void SetInput(string name,float? value){if(value==null||!Inputs.TryGetValue(name,out var input)||input.isFocused)return;input.SetTextWithoutNotify(value.Value.ToString("0.###",CultureInfo.InvariantCulture));}
        static void SetInput(string name,int value){if(!Inputs.TryGetValue(name,out var input)||input.isFocused)return;input.SetTextWithoutNotify(value.ToString(CultureInfo.InvariantCulture));}
        static string Short(string value)=>string.IsNullOrEmpty(value)?"—":value.Substring(0,Math.Min(12,value.Length));

        static void LabeledInput(RectTransform parent,string label,string name,float x0,float y0,float x1,float y1)
        {
            Text(parent,label,8,FontStyles.Bold,TextAlignmentOptions.MidlineLeft,new Vector2(x0,y1),new Vector2(x1,Mathf.Min(.99f,y1+.035f)),new Color(.64f,.72f,.82f));
            var input=Input(parent,name,label,new Vector2(x0,y0),new Vector2(x1,y1));Inputs[name]=input;
        }

        static RectTransform Panel(string name,RectTransform parent,Color color,Vector2 min,Vector2 max)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Image));var r=(RectTransform)go.transform;r.SetParent(parent,false);r.anchorMin=min;r.anchorMax=max;r.offsetMin=r.offsetMax=Vector2.zero;
            var image=go.GetComponent<Image>();image.color=color;image.raycastTarget=true;return r;
        }
        static TextMeshProUGUI Text(RectTransform parent,string value,float size,FontStyles style,TextAlignmentOptions alignment,Vector2 min,Vector2 max,Color color)
        {
            var go=new GameObject("Text "+value,typeof(RectTransform),typeof(TextMeshProUGUI));var r=(RectTransform)go.transform;r.SetParent(parent,false);r.anchorMin=min;r.anchorMax=max;r.offsetMin=new Vector2(3,1);r.offsetMax=new Vector2(-3,-1);
            var t=go.GetComponent<TextMeshProUGUI>();t.font=font;t.text=value;t.fontSize=size;t.fontStyle=style;t.alignment=alignment;t.color=color;t.raycastTarget=false;t.textWrappingMode=TextWrappingModes.Normal;t.overflowMode=TextOverflowModes.Truncate;return t;
        }
        static Button Button(RectTransform parent,string label,Vector2 min,Vector2 max,Color color)
        {
            var go=new GameObject("Button "+label,typeof(RectTransform),typeof(Image),typeof(Button));var r=(RectTransform)go.transform;r.SetParent(parent,false);r.anchorMin=min;r.anchorMax=max;r.offsetMin=r.offsetMax=Vector2.zero;go.GetComponent<Image>().color=color;
            var b=go.GetComponent<Button>();var cs=b.colors;cs.highlightedColor=Color.Lerp(color,Color.white,.14f);cs.pressedColor=Color.Lerp(color,Color.black,.18f);b.colors=cs;
            var text=Text(r,label,9,FontStyles.Bold,TextAlignmentOptions.Center,Vector2.zero,Vector2.one,Color.white);text.textWrappingMode=TextWrappingModes.NoWrap;text.enableAutoSizing=true;text.fontSizeMin=5;text.fontSizeMax=9;Buttons[go.name]=b;return b;
        }
        static TMP_InputField Input(RectTransform parent,string name,string placeholder,Vector2 min,Vector2 max)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Image),typeof(TMP_InputField));var r=(RectTransform)go.transform;r.SetParent(parent,false);r.anchorMin=min;r.anchorMax=max;r.offsetMin=r.offsetMax=Vector2.zero;go.GetComponent<Image>().color=new Color(.08f,.10f,.14f,1);
            var area=new GameObject("Text Area",typeof(RectTransform),typeof(RectMask2D));var ar=(RectTransform)area.transform;ar.SetParent(r,false);ar.anchorMin=Vector2.zero;ar.anchorMax=Vector2.one;ar.offsetMin=new Vector2(6,2);ar.offsetMax=new Vector2(-6,-2);
            var text=Text(ar,"",10,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,Vector2.zero,Vector2.one,Color.white);text.gameObject.name="Text";
            var ph=Text(ar,placeholder,9,FontStyles.Normal,TextAlignmentOptions.MidlineLeft,Vector2.zero,Vector2.one,new Color(.5f,.58f,.68f));ph.gameObject.name="Placeholder";
            var input=go.GetComponent<TMP_InputField>();input.textViewport=ar;input.textComponent=text;input.placeholder=ph;input.lineType=TMP_InputField.LineType.SingleLine;return input;
        }
        static T Find<T>(string name)where T:Component=>Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(x=>x!=null&&x.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()&&x.name==name)??throw new InvalidOperationException(name+" missing.");
        static T FindOptional<T>(string name)where T:Component=>Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(x=>x!=null&&x.gameObject.scene==UnityEngine.SceneManagement.SceneManager.GetActiveScene()&&x.name==name);
        static RectTransform FindRect(string name)=>Find<RectTransform>(name);
    }
}
