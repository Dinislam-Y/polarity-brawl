using System;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.VisualMapAdminM1.Editor;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class VisualAdminM5EditModeTests
    {
        string tempFolder;
        Scene scene;

        [SetUp]
        public void SetUp()
        {
            MapEditorAdminM5Controller.Unbind();
            MapEditorAdminM5State.ClearAll();
            MapEditorAdminM5Controller.History.Clear();
            MapEditorAdminM5Controller.historyCursor = 0;
            WorkshopJournal.Clear();
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            tempFolder = "Assets/PolarityBrawl/Tests/TempM5_" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(tempFolder);
            AssetDatabase.Refresh();
        }

        [TearDown]
        public void TearDown()
        {
            MapEditorAdminM5Controller.Unbind();
            MapEditorAdminM5Controller.plan = null;
            MapEditorAdminM5Controller.source = null;
            MapEditorAdminM5Controller.target = null;
            MapEditorAdminM5State.ClearAll();
            WorkshopJournal.Clear();
            if (!string.IsNullOrEmpty(tempFolder)) AssetDatabase.DeleteAsset(tempFolder);
            foreach (var root in scene.IsValid() ? scene.GetRootGameObjects() : Array.Empty<GameObject>())
                UnityEngine.Object.DestroyImmediate(root);
        }

        [Test]
        public void OpenM1CatalogueBootstrap_RecoversMissingSessionCatalogueFromLoadedScene()
        {
            MapEditorAdminM4Workspace.Clear();
            var root = NewBody("house-bootstrap", "m5-house-bootstrap");
            string scenePath = tempFolder + "/Bootstrap.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, scenePath));
            MapEditorAdminM5State.ClearCatalogue();

            var catalogue = MapEditorAdminM1Bootstrap.EnsureM5CatalogueForOpenScene();

            Assert.NotNull(catalogue);
            Assert.AreEqual(scenePath, catalogue.sourceScenePath);
            Assert.AreEqual(scenePath, catalogue.workingScenePath);
            Assert.AreEqual(WorkshopPaths.FileHash(scenePath), catalogue.sourceSceneHash);
            Assert.NotNull(catalogue.Find("m5-house-bootstrap"));
            Assert.NotNull(MapEditorAdminM5State.LoadCatalogue()?.Find("m5-house-bootstrap"));
            Assert.AreEqual(root.name, catalogue.Find("m5-house-bootstrap").displayName);
        }

        [Test]
        public void ReplaySceneGuard_ClassifiesOnlyDisposableVisualAdminScenes()
        {
            Assert.IsTrue(MapEditorAdminM5SaveBridge.IsDisposableReplayScenePath(
                "Assets/PolarityBrawl/Editor/VisualMapAdminM5/Working/MapEditorAdmin_M5_Working.unity"));
            Assert.IsTrue(MapEditorAdminM5SaveBridge.IsDisposableReplayScenePath(
                MapEditorAdminM4Workspace.WorkingScenePath));
            Assert.IsTrue(MapEditorAdminM5SaveBridge.IsDisposableReplayScenePath(
                "Assets/PolarityBrawl/Editor/Workshop/Replays/Trial_abc.unity"));
            Assert.IsFalse(MapEditorAdminM5SaveBridge.IsDisposableReplayScenePath(
                "Assets/PolarityBrawl/Maps/Downtown.unity"));
            Assert.IsFalse(MapEditorAdminM5SaveBridge.IsDisposableReplayScenePath(null));
        }

        [Test]
        public void CompletionParityCharacterPredicate_RequiresRealSkinBones()
        {
            var prop = new GameObject("Prop");
            var character = new GameObject("Character");
            var bone = new GameObject("Bone");
            var skinObject = new GameObject("Skin");
            SceneManager.MoveGameObjectToScene(prop, scene);
            SceneManager.MoveGameObjectToScene(character, scene);
            bone.transform.SetParent(character.transform, false);
            skinObject.transform.SetParent(character.transform, false);
            var skin = skinObject.AddComponent<SkinnedMeshRenderer>();
            skin.bones = new[] { bone.transform };

            Assert.IsFalse(MapEditorAdminM5CompletionRunner.IsSkeletalCharacter(null));
            Assert.IsFalse(MapEditorAdminM5CompletionRunner.IsSkeletalCharacter(prop));
            Assert.IsTrue(MapEditorAdminM5CompletionRunner.IsSkeletalCharacter(character));
        }

        [Test]
        public void ReplaySceneGuard_RejectsOrdinaryDirtySourceWithoutClearingIt()
        {
            NewBody("source-guard", "m5-source-guard");
            string sourcePath = tempFolder + "/Source.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, sourcePath));
            Assert.IsTrue(EditorSceneManager.MarkSceneDirty(scene));

            try
            {
                var error = Assert.Throws<InvalidOperationException>(
                    () => MapEditorAdminM5SaveBridge.PrepareDisposableScenesForReplay());
                StringAssert.Contains("source scene has unsaved changes", error.Message);
                Assert.IsTrue(scene.isDirty, "Guard must not clear a real source scene.");
            }
            finally
            {
                Assert.IsTrue(EditorSceneManager.SaveScene(scene),
                    "Test cleanup could not save the temporary source scene.");
            }
        }

        [Test]
        public void MissingCatalogue_IsAContainedM5UnavailableState_NotAnInitializationException()
        {
            MapEditorAdminM5State.ClearCatalogue();

            bool available = false;
            Assert.DoesNotThrow(() => available = MapEditorAdminM5Controller.EnsurePlanAndTarget());

            Assert.IsFalse(available);
            Assert.IsNull(MapEditorAdminM5Controller.plan);
            Assert.IsNull(MapEditorAdminM5Controller.source);
            Assert.IsNull(MapEditorAdminM5Controller.target);
        }

        [Test]
        public void ReadOnlyDiagnosticsAndSourceScan_DoNotMaterializeOrMutatePhysics()
        {
            var root = NewBody("house-readonly","m5-house-readonly");
            var rb = root.GetComponent<Rigidbody>();
            var collider = root.GetComponent<BoxCollider>();
            var body = root.GetComponent<RuntimeCollectibleBody>();
            rb.mass = 7.25f;
            rb.useGravity = false;
            rb.constraints = RigidbodyConstraints.FreezeRotationX;
            Vector3 colliderSize = collider.size;
            int cacheRevision = body.WorkshopCacheRevision;
            bool captureMaterialized = body.WorkshopCaptureCacheMaterialized;
            bool colliderCacheMaterialized = body.WorkshopColliderCacheMaterialized;

            var vertices = WorkshopGeometry.CaptureVerticesReadOnly(body);
            float diameter = WorkshopGeometry.ProjectedDiameterReadOnly(body);
            var section = new System.Collections.Generic.List<Vector3>();
            WorkshopGeometry.CopyCaptureSectionReadOnly(body,root.transform.position.y,section);
            var catalogue = MapEditorAdminM5SourceScanner.Capture(scene,"Assets/Test/M5.unity","source-hash");
            var snapshot = catalogue.Find("m5-house-readonly");

            Assert.That(vertices.Count,Is.GreaterThan(0));
            Assert.That(diameter,Is.GreaterThan(0));
            Assert.NotNull(snapshot);
            StringAssert.Contains("Rigidbody",snapshot.physicsOwner);
            StringAssert.Contains("RuntimeCollectibleBody",snapshot.cacheOwner);
            Assert.AreEqual(7.25f,rb.mass,.0001f);
            Assert.IsFalse(rb.useGravity);
            Assert.AreEqual(RigidbodyConstraints.FreezeRotationX,rb.constraints);
            Assert.AreEqual(colliderSize,collider.size);
            Assert.AreEqual(cacheRevision,body.WorkshopCacheRevision);
            Assert.AreEqual(captureMaterialized,body.WorkshopCaptureCacheMaterialized);
            Assert.AreEqual(colliderCacheMaterialized,body.WorkshopColliderCacheMaterialized);
        }

        [Test]
        public void AutofitPreview_Cancel_IsSourceProfileAndCacheNeutral()
        {
            var root = NewBody("house-preview","m5-house-preview");
            var collider = root.GetComponent<BoxCollider>();
            var author = root.GetComponent<WorkshopObjectAuthoring>();
            var body = root.GetComponent<RuntimeCollectibleBody>();
            author.manualColliders = true;
            author.revision = 14;
            collider.center = new Vector3(.1f,.2f,.3f);
            collider.size = new Vector3(1.25f,1.5f,1.75f);
            int profileRevision = author.revision;
            int cacheRevision = body.WorkshopCacheRevision;
            Vector3 centre = collider.center;
            Vector3 size = collider.size;

            var source = Snapshot(root);
            MapEditorAdminM5Controller.target = root;
            MapEditorAdminM5Controller.source = source;
            MapEditorAdminM5Controller.plan = Plan(source);

            MapEditorAdminM5Controller.StartAutofitPreview();
            Assert.IsTrue(MapEditorAdminM5Controller.plan.colliderPreview);
            MapEditorAdminM5Controller.SetColliderNumber("sx","3.75");
            MapEditorAdminM5Controller.CancelColliderPreview();

            Assert.IsFalse(MapEditorAdminM5Controller.plan.colliderPreview);
            Assert.IsFalse(MapEditorAdminM5Controller.plan.colliderDirty);
            Assert.IsFalse(MapEditorAdminM5Controller.plan.dirty);
            Assert.AreEqual(centre,collider.center);
            Assert.AreEqual(size,collider.size);
            Assert.IsTrue(author.manualColliders);
            Assert.AreEqual(profileRevision,author.revision);
            Assert.AreEqual(cacheRevision,body.WorkshopCacheRevision);
        }

        [Test]
        public void ManualColliderProtection_RejectsSilentReplace_ThenUpdatesAuthoritativeCache()
        {
            var root = NewBody("house-manual","m5-house-manual");
            var author = root.GetComponent<WorkshopObjectAuthoring>();
            var body = root.GetComponent<RuntimeCollectibleBody>();
            var original = root.GetComponent<BoxCollider>();
            author.manualColliders = true;
            author.revision = 9;
            original.center = new Vector3(.15f,.25f,.35f);
            original.size = new Vector3(1.1f,1.2f,1.3f);
            int profileRevision = author.revision;
            int cacheRevision = body.WorkshopCacheRevision;

            Assert.Throws<InvalidOperationException>(() =>
                WorkshopObjects.ApplyColliderProposalProtected(root,
                    new Bounds(new Vector3(.5f,.6f,.7f),new Vector3(2f,3f,4f)),false));
            Assert.AreSame(original,root.GetComponent<BoxCollider>());
            Assert.AreEqual(profileRevision,author.revision);
            Assert.AreEqual(cacheRevision,body.WorkshopCacheRevision);

            WorkshopObjects.ApplyColliderProposalProtected(root,
                new Bounds(new Vector3(.5f,.6f,.7f),new Vector3(2f,3f,4f)),true);
            var applied = root.GetComponent<BoxCollider>();
            Assert.NotNull(applied);
            Assert.AreEqual(new Vector3(.5f,.6f,.7f),applied.center);
            Assert.AreEqual(new Vector3(2f,3f,4f),applied.size);
            Assert.IsTrue(author.manualColliders);
            Assert.That(author.revision,Is.GreaterThan(profileRevision));
            Assert.That(body.WorkshopCacheRevision,Is.GreaterThan(cacheRevision));
        }

        [Test]
        public void PhysicsMutation_UpdatesSavedOwnerAndCacheWithoutSecondStore()
        {
            var root = NewBody("physics-owner","m5-physics-owner");
            var rb = root.GetComponent<Rigidbody>();
            var author = root.GetComponent<WorkshopObjectAuthoring>();
            int cacheRevision = root.GetComponent<RuntimeCollectibleBody>().WorkshopCacheRevision;
            var draft = WorkshopObjects.DescribePhysics(root);
            draft.mass = 12.5f;
            draft.linearDamping = .4f;
            draft.angularDamping = .7f;
            draft.useGravity = false;
            draft.isKinematic = true;
            draft.constraints = (int)RigidbodyConstraints.FreezeRotation;
            draft.collisionDetectionMode = (int)CollisionDetectionMode.ContinuousSpeculative;
            draft.interpolation = (int)RigidbodyInterpolation.Interpolate;
            draft.automaticCenterOfMass = false;
            draft.centerOfMass = new Vector3(.1f,.2f,.3f);

            WorkshopObjects.SetPhysics(root,draft);
            var actual = WorkshopObjects.DescribePhysics(root);

            Assert.AreEqual(12.5f,actual.mass,.0001f);
            Assert.AreEqual(.4f,actual.linearDamping,.0001f);
            Assert.AreEqual(.7f,actual.angularDamping,.0001f);
            Assert.IsFalse(actual.useGravity);
            Assert.IsTrue(actual.isKinematic);
            Assert.AreEqual(RigidbodyConstraints.FreezeRotation,(RigidbodyConstraints)actual.constraints);
            Assert.AreEqual(CollisionDetectionMode.ContinuousSpeculative,rb.collisionDetectionMode);
            Assert.AreEqual(RigidbodyInterpolation.Interpolate,rb.interpolation);
            Assert.IsFalse(actual.automaticCenterOfMass);
            Assert.AreEqual(new Vector3(.1f,.2f,.3f),actual.centerOfMass);
            var serialized = new SerializedObject(rb);
            serialized.Update();
            Assert.IsFalse(serialized.FindProperty("m_ImplicitCom").boolValue);
            Assert.AreEqual(new Vector3(.1f,.2f,.3f),serialized.FindProperty("m_CenterOfMass").vector3Value);
            Assert.IsTrue(author.hasBalanceOverride);
            Assert.AreEqual(12.5f,author.mass,.0001f);
            Assert.That(root.GetComponent<RuntimeCollectibleBody>().WorkshopCacheRevision,Is.GreaterThan(cacheRevision));
        }

        [Test]
        public void AnimationDraft_KeyPoseCopyMoveDelete_LeavesSourceAssetByteIdentical()
        {
            var root = new GameObject("character-root");
            var bone = new GameObject("Bone").transform;
            bone.SetParent(root.transform,false);
            bone.localPosition = new Vector3(.1f,.2f,.3f);
            var skin = root.AddComponent<SkinnedMeshRenderer>();
            skin.rootBone = bone;
            skin.bones = new[] { bone };
            string clipPath = tempFolder + "/Source.anim";
            var sourceClip = new AnimationClip { name = "Source", frameRate = 30f };
            AnimationUtility.SetEditorCurve(sourceClip,
                EditorCurveBinding.FloatCurve("Bone",typeof(Transform),"m_LocalPosition.x"),
                new AnimationCurve(new Keyframe(0,.1f),new Keyframe(1,.2f)));
            AssetDatabase.CreateAsset(sourceClip,clipPath);
            AssetDatabase.SaveAssets();
            string originalHash = WorkshopPaths.FileHash(clipPath);

            var draft = WorkshopAnimation.CreateVisualDraft(root,sourceClip);
            Assert.IsFalse(EditorUtility.IsPersistent(draft));
            bone.localPosition = new Vector3(.4f,.5f,.6f);
            WorkshopAnimation.SetBoneKey(draft,root,bone,.5f);
            WorkshopAnimation.TransferKeys(draft,.5f,.75f,false,false);
            WorkshopAnimation.TransferKeys(draft,.75f,.9f,true,false);
            var pose = WorkshopAnimation.CapturePose(root,new[]{bone},"Raised");
            bone.localPosition = Vector3.zero;
            WorkshopAnimation.ApplyPose(pose,root);
            WorkshopAnimation.DeleteKeysAt(draft,.9f);

            Assert.AreEqual(new Vector3(.4f,.5f,.6f),bone.localPosition);
            var keyTimes = WorkshopAnimation.KeyTimes(draft);
            Assert.IsTrue(keyTimes.Any(x => Mathf.Abs(x-.5f) < .0001f));
            Assert.IsFalse(keyTimes.Any(x => Mathf.Abs(x-.9f) < .0001f));
            Assert.AreEqual(originalHash,WorkshopPaths.FileHash(clipPath));
            Assert.AreEqual(2,AnimationUtility.GetEditorCurve(sourceClip,
                EditorCurveBinding.FloatCurve("Bone",typeof(Transform),"m_LocalPosition.x")).length);
            UnityEngine.Object.DestroyImmediate(draft);
            UnityEngine.Object.DestroyImmediate(root);
        }

        [Test]
        public void TrialResultTruth_CancelErrorAndNegativeCannotBecomePass()
        {
            var invalidPass = Result("PASS","CAPTURE_ONCE",0,20,1f,2f);
            var cancelled = Result("CANCELLED","CAPTURE_ONCE",1,20,1f,2f);
            var error = Result("ERROR","CAPTURE_ONCE",1,20,1f,2f);
            var negativeFail = Result("FAIL","NO_CAPTURE",1,600,8f,8f);
            var positiveCapture = Result("PASS","CAPTURE_ONCE",1,2,.1f,8f);
            var positiveNoCapture = Result("PASS","NO_CAPTURE",0,500,8f,8f);

            Assert.IsFalse(WorkshopTrials.IsTruthfulPass(invalidPass));
            Assert.AreEqual("INVALID_PASS",WorkshopTrials.EffectiveStatus(invalidPass));
            Assert.IsFalse(WorkshopTrials.IsTruthfulPass(cancelled));
            Assert.IsFalse(WorkshopTrials.IsTruthfulPass(error));
            Assert.IsFalse(WorkshopTrials.IsTruthfulPass(negativeFail));
            Assert.IsTrue(WorkshopTrials.IsTruthfulPass(positiveCapture));
            Assert.IsTrue(WorkshopTrials.IsTruthfulPass(positiveNoCapture));
            StringAssert.Contains("блокирует ложный PASS",WorkshopTrials.ProblemSummary(invalidPass));

            var equivalent = Result("PASS","CAPTURE_ONCE",1,3,.2f,8f);
            equivalent.bodyId = positiveCapture.bodyId;
            equivalent.scenario = positiveCapture.scenario;
            equivalent.seed = positiveCapture.seed;
            equivalent.isolated = positiveCapture.isolated;
            equivalent.openingDiameter = positiveCapture.openingDiameter;
            equivalent.fixedDeltaTime = positiveCapture.fixedDeltaTime;
            Assert.IsTrue(WorkshopTrials.SameNormalizedInput(positiveCapture,equivalent));
            Assert.IsTrue(WorkshopTrials.SameNormalizedOutcome(positiveCapture,equivalent));
            equivalent.seed++;
            Assert.IsFalse(WorkshopTrials.SameNormalizedInput(positiveCapture,equivalent));
        }

        [Test]
        public void TrialConfiguration_RejectsEmptyUnknownAndInvalidLimits()
        {
            Assert.Throws<InvalidOperationException>(() =>
                WorkshopTrials.ConfigureVisualAdmin(Array.Empty<string>(),1,8f));
            Assert.Throws<InvalidOperationException>(() =>
                WorkshopTrials.ConfigureVisualAdmin(new[]{"fabricated-scenario"},1,8f));
            Assert.Throws<ArgumentException>(() =>
                WorkshopTrials.ConfigureVisualAdmin(new[]{WorkshopTrials.ScenarioNames[0]},1,.1f));
            Assert.DoesNotThrow(() =>
                WorkshopTrials.ConfigureVisualAdmin(new[]{WorkshopTrials.ScenarioNames[0]},1729,8f));
        }

        [Test]
        public void ToggleLabels_AreAsciiAndExposeBothStates()
        {
            var method=typeof(MapEditorAdminM5Controller).GetMethod("ToggleLabel",
                BindingFlags.NonPublic|BindingFlags.Static);
            Assert.NotNull(method);
            var on=(string)method.Invoke(null,new object[]{true,"VISUAL"});
            var off=(string)method.Invoke(null,new object[]{false,"VISUAL"});
            Assert.AreEqual("[ON] VISUAL",on);
            Assert.AreEqual("[OFF] VISUAL",off);
            Assert.IsTrue(on.All(ch=>ch<=127));
            Assert.IsTrue(off.All(ch=>ch<=127));
        }

        [Test]
        public void M5TextFactory_UsesTruncate_WithoutUnsupportedEllipsisGlyph()
        {
            var font=Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            Assert.NotNull(font);
            var controller=typeof(MapEditorAdminM5Controller);
            var fontField=controller.GetField("font",BindingFlags.NonPublic|BindingFlags.Static);
            var textMethod=controller.GetMethod("Text",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.NotNull(fontField);
            Assert.NotNull(textMethod);
            fontField.SetValue(null,font);

            var root=new GameObject("M5 Test Canvas",typeof(RectTransform),typeof(Canvas));
            SceneManager.MoveGameObjectToScene(root,scene);
            var text=(TMP_Text)textMethod.Invoke(null,new object[]{
                (RectTransform)root.transform,"Long clipped diagnostics",10f,FontStyles.Normal,
                TextAlignmentOptions.TopLeft,Vector2.zero,Vector2.one,Color.white});

            Assert.AreEqual(TextOverflowModes.Truncate,text.overflowMode);
            Assert.AreNotEqual(TextOverflowModes.Ellipsis,text.overflowMode);
        }

        [Test]
        public void BonesPage_UsesFontSafePoseTransferLabel()
        {
            var font=Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            Assert.NotNull(font);
            var canvasObject=new GameObject("Visual Admin Canvas",typeof(RectTransform),typeof(Canvas));
            SceneManager.MoveGameObjectToScene(canvasObject,scene);
            var build=typeof(MapEditorAdminM5Controller).GetMethod("BuildM5Ui",
                BindingFlags.NonPublic|BindingFlags.Static);
            Assert.NotNull(build);

            build.Invoke(null,new object[]{(RectTransform)canvasObject.transform,font});

            var button=Resources.FindObjectsOfTypeAll<UnityEngine.UI.Button>()
                .Single(x=>x.gameObject.scene==scene&&x.name=="M5 Pose Apply");
            var label=button.GetComponentInChildren<TMP_Text>(true).text;
            Assert.AreEqual("POSE > KEYS",label);
            Assert.IsFalse(label.Contains("→"));
        }

        [Test]
        public void TrialPresentation_ExposesExactReturnToAuthoringAction()
        {
            var font=Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            Assert.NotNull(font);
            var canvasObject=new GameObject("Visual Admin Canvas",typeof(RectTransform),typeof(Canvas));
            SceneManager.MoveGameObjectToScene(canvasObject,scene);
            ((RectTransform)canvasObject.transform).sizeDelta=new Vector2(620f,900f);
            var build=typeof(MapEditorAdminM5Controller).GetMethod("BuildM5Ui",
                BindingFlags.NonPublic|BindingFlags.Static);
            Assert.NotNull(build);

            build.Invoke(null,new object[]{(RectTransform)canvasObject.transform,font});

            var rects=Resources.FindObjectsOfTypeAll<RectTransform>()
                .Where(x=>x.gameObject.scene==scene).ToArray();
            var modeStrip=rects.Single(x=>x.name=="M5 Mode Strip");
            var inspector=rects.Single(x=>x.name=="M5 Inspector");
            var diagnostics=rects.Single(x=>x.name=="M5 Diagnostics");
            MapEditorAdminM5Controller.ApplyResponsiveLayoutForViewport(620f);
            Assert.AreEqual(modeStrip.anchorMin.x,inspector.anchorMin.x,.0001f);
            Assert.AreEqual(modeStrip.anchorMax.x,inspector.anchorMax.x,.0001f);
            Assert.GreaterOrEqual(modeStrip.anchorMin.y,inspector.anchorMax.y,
                "620x900 must stack the tab strip above the inspector.");
            Assert.GreaterOrEqual(inspector.anchorMin.y,diagnostics.anchorMax.y,
                "620x900 must stack diagnostics below the inspector.");

            MapEditorAdminM5Controller.ApplyResponsiveLayoutForViewport(1440f);
            Assert.LessOrEqual(modeStrip.anchorMax.x,inspector.anchorMin.x,
                "1440x900 M5 tab strip must not render under the inspector.");
            Assert.LessOrEqual(diagnostics.anchorMax.x,inspector.anchorMin.x,
                "1440x900 diagnostics and inspector must retain a safe horizontal split.");

            var button=Resources.FindObjectsOfTypeAll<UnityEngine.UI.Button>()
                .Single(x=>x.gameObject.scene==scene&&x.name=="M5 Return To Authoring");
            Assert.AreEqual("ВЕРНУТЬСЯ К РЕДАКТИРОВАНИЮ",
                button.GetComponentInChildren<TMP_Text>(true).text);
            Assert.IsFalse(button.gameObject.activeSelf);

            MapEditorAdminM5State.TrialPresentation=true;
            MapEditorAdminM5Controller.RefreshReturnActionUi();
            Assert.IsTrue(button.gameObject.activeSelf);
            Assert.IsFalse(button.interactable,
                "EditMode must not pretend the PlayMode return route is clickable.");

            MapEditorAdminM5State.TrialPresentation=false;
            MapEditorAdminM5Controller.RefreshReturnActionUi();
            Assert.IsFalse(button.gameObject.activeSelf);
        }

        [Test]
        public void SelectedResultBecomesStale_WhenProfileAndCacheFingerprintDrift()
        {
            var root=NewBody("house-stale","m5-house-stale");
            string scenePath=tempFolder+"/Stale.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene,scenePath));
            string sceneHash=WorkshopPaths.FileHash(scenePath);
            var initial=MapEditorAdminM5SourceScanner.CaptureObject(root,scenePath,sceneHash);
            var resultsField=typeof(WorkshopTrials).GetField("results",
                BindingFlags.NonPublic|BindingFlags.Static);
            Assert.NotNull(resultsField);
            var results=(System.Collections.Generic.List<WorkshopTrialResult>)resultsField.GetValue(null);
            var backup=results.ToList();

            try
            {
                results.Clear();
                results.Add(new WorkshopTrialResult
                {
                    scenario=WorkshopTrials.ScenarioNames[0],
                    status="PASS",
                    expected="CAPTURE_ONCE",
                    scenePath=scenePath,
                    sceneHash=sceneHash,
                    bodyId=initial.id,
                    bodyHash=initial.objectFingerprint,
                    scoreEvents=1,
                    ticks=12,
                    elapsed=.5f,
                    timeLimit=2f
                });
                MapEditorAdminM5Controller.plan=Plan(initial);
                MapEditorAdminM5Controller.plan.sourceScenePath=scenePath;
                MapEditorAdminM5Controller.plan.sourceHash=sceneHash;
                MapEditorAdminM5Controller.catalogue=new MapAdminM5SourceCatalogue
                {
                    sourceScenePath=scenePath,
                    sourceSceneHash=sceneHash,
                    objects=new System.Collections.Generic.List<MapAdminM5SourceSnapshot>{initial}
                };

                Assert.IsFalse(MapEditorAdminM5Controller.SelectedResultStale());
                int initialProfile=initial.profileRevision;
                int initialCache=initial.cacheGeneration;
                string initialCacheRevision=initial.cacheRevision;
                var physics=WorkshopObjects.DescribePhysics(root);
                physics.mass+=1.25f;
                WorkshopObjects.SetPhysics(root,physics);
                var changed=MapEditorAdminM5SourceScanner.CaptureObject(root,scenePath,sceneHash);
                MapEditorAdminM5Controller.catalogue.objects[0]=changed;

                Assert.AreEqual(sceneHash,WorkshopPaths.FileHash(scenePath),
                    "The stale verdict in this check must come from profile/cache identity, not a file edit.");
                Assert.That(changed.profileRevision,Is.GreaterThan(initialProfile));
                Assert.That(changed.cacheGeneration,Is.GreaterThan(initialCache));
                Assert.AreNotEqual(initialCacheRevision,changed.cacheRevision);
                Assert.AreNotEqual(initial.objectFingerprint,changed.objectFingerprint);
                Assert.IsTrue(MapEditorAdminM5Controller.SelectedResultStale());
            }
            finally
            {
                results.Clear();
                results.AddRange(backup);
            }
        }

        [Test]
        public void VisualTrialIdentity_UsesAuthoritativeSourceInsteadOfDisposableWorkingCopy()
        {
            var root=NewBody("house-authoritative","m5-house-authoritative");
            string sourcePath=tempFolder+"/Authoritative.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene,sourcePath));
            string sourceHash=WorkshopPaths.FileHash(sourcePath);
            string sourceFingerprint=WorkshopFingerprint.ForObject(root);

            var changed=WorkshopObjects.DescribePhysics(root);
            changed.mass+=2f;
            WorkshopObjects.SetPhysics(root,changed);
            string workingFingerprint=WorkshopFingerprint.ForObject(root);
            Assert.AreNotEqual(sourceFingerprint,workingFingerprint,
                "The fixture must reproduce source/working-copy fingerprint drift.");

            var type=typeof(WorkshopTrials);
            var set=type.GetMethod("SetVisualAdminTrialIdentity",BindingFlags.NonPublic|BindingFlags.Static);
            var clear=type.GetMethod("ClearVisualAdminTrialIdentity",BindingFlags.NonPublic|BindingFlags.Static);
            var trialPath=type.GetMethod("TrialScenePath",BindingFlags.NonPublic|BindingFlags.Static);
            var trialHash=type.GetMethod("TrialSceneHash",BindingFlags.NonPublic|BindingFlags.Static);
            var trialBody=type.GetMethod("TrialBodyHash",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.NotNull(set);Assert.NotNull(clear);Assert.NotNull(trialPath);Assert.NotNull(trialHash);Assert.NotNull(trialBody);

            try
            {
                var fingerprints=new System.Collections.Generic.Dictionary<string,string>(StringComparer.Ordinal)
                {
                    [root.GetComponent<RuntimeCollectibleBody>().StableInstanceId]=sourceFingerprint
                };
                set.Invoke(null,new object[]{sourcePath,sourceHash,fingerprints});
                Assert.AreEqual(sourcePath,trialPath.Invoke(null,new object[]{"working.unity"}));
                Assert.AreEqual(sourceHash,trialHash.Invoke(null,new object[]{"working-hash"}));
                Assert.AreEqual(sourceFingerprint,trialBody.Invoke(null,new object[]{root}));
            }
            finally
            {
                clear.Invoke(null,null);
            }
        }

        [Test]
        public void ActiveM5_RetainsTopBarLabelsAndInteractivityAgainstOlderControllerRefresh()
        {
            var canvasObject=new GameObject("Visual Admin Canvas",typeof(RectTransform),typeof(Canvas));
            SceneManager.MoveGameObjectToScene(canvasObject,scene);
            ((RectTransform)canvasObject.transform).sizeDelta=new Vector2(1440f,900f);
            UnityEngine.UI.Button MakeButton(string name)
            {
                var go=new GameObject(name,typeof(RectTransform),typeof(UnityEngine.UI.Image),typeof(UnityEngine.UI.Button));
                SceneManager.MoveGameObjectToScene(go,scene);
                go.transform.SetParent(canvasObject.transform,false);
                var labelObject=new GameObject("Label",typeof(RectTransform),typeof(TextMeshProUGUI));
                SceneManager.MoveGameObjectToScene(labelObject,scene);
                labelObject.transform.SetParent(go.transform,false);
                labelObject.GetComponent<TextMeshProUGUI>().text="legacy";
                return go.GetComponent<UnityEngine.UI.Button>();
            }
            var undo=MakeButton("M1 Undo");
            var redo=MakeButton("M1 Redo");
            var save=MakeButton("M1 Save");
            var m5Type=typeof(MapEditorAdminM5Controller);
            void SetM5(string name,object value)=>m5Type.GetField(name,BindingFlags.NonPublic|BindingFlags.Static)?.SetValue(null,value);
            SetM5("topUndo",undo);SetM5("topRedo",redo);SetM5("topSave",save);
            MapEditorAdminM5Controller.bound=true;
            MapEditorAdminM5Controller.plan=new MapAdminM5Plan{active=true,dirty=true};
            MapEditorAdminM5Controller.History.Clear();
            MapEditorAdminM5Controller.History.Add(new MapEditorAdminM5Controller.HistoryEntry());
            MapEditorAdminM5Controller.historyCursor=1;

            MapEditorAdminM5Controller.ApplyTopBarOwnership();
            Assert.AreEqual("ОТМ. M5",undo.GetComponentInChildren<TMP_Text>().text);
            Assert.AreEqual("ПОВТ. M5",redo.GetComponentInChildren<TMP_Text>().text);
            Assert.AreEqual("SAVE M5",save.GetComponentInChildren<TMP_Text>().text);
            Assert.IsTrue(undo.interactable);
            Assert.IsFalse(redo.interactable);
            Assert.IsTrue(save.interactable);

            var m4Normalize=typeof(MapEditorAdminM4Controller).GetMethod("NormalizeTopBarButtonLabels",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.NotNull(m4Normalize);
            m4Normalize.Invoke(null,null);

            var m3Type=typeof(MapEditorAdminM3Controller);
            m3Type.GetField("bound",BindingFlags.NonPublic|BindingFlags.Static)?.SetValue(null,true);
            m3Type.GetField("plan",BindingFlags.NonPublic|BindingFlags.Static)?.SetValue(null,new MapAdminM3Plan{dirty=false});
            m3Type.GetField("topUndo",BindingFlags.NonPublic|BindingFlags.Static)?.SetValue(null,undo);
            m3Type.GetField("topRedo",BindingFlags.NonPublic|BindingFlags.Static)?.SetValue(null,redo);
            m3Type.GetField("topSave",BindingFlags.NonPublic|BindingFlags.Static)?.SetValue(null,save);
            var m3Refresh=m3Type.GetMethod("RefreshUiState",BindingFlags.NonPublic|BindingFlags.Static);
            Assert.NotNull(m3Refresh);
            m3Refresh.Invoke(null,null);

            Assert.AreEqual("ОТМ. M5",undo.GetComponentInChildren<TMP_Text>().text);
            Assert.AreEqual("ПОВТ. M5",redo.GetComponentInChildren<TMP_Text>().text);
            Assert.AreEqual("SAVE M5",save.GetComponentInChildren<TMP_Text>().text);
            Assert.IsTrue(undo.interactable);
            Assert.IsFalse(redo.interactable);
            Assert.IsTrue(save.interactable);

            m3Type.GetField("bound",BindingFlags.NonPublic|BindingFlags.Static)?.SetValue(null,false);
            MapEditorAdminM5Controller.bound=false;
        }

        [Test]
        public void ResponsiveLayout_UsesCanvasRect_WhenVisualAdminRootIsPlainTransform()
        {
            var visualRoot=new GameObject("[Visual Map Admin M1]");
            SceneManager.MoveGameObjectToScene(visualRoot,scene);
            var canvasObject=new GameObject("Visual Admin Canvas",typeof(RectTransform),typeof(Canvas));
            SceneManager.MoveGameObjectToScene(canvasObject,scene);
            canvasObject.transform.SetParent(visualRoot.transform,false);
            var canvasRect=(RectTransform)canvasObject.transform;
            canvasRect.sizeDelta=new Vector2(620f,900f);
            var panelObject=new GameObject("M5 Inspector",typeof(RectTransform));
            SceneManager.MoveGameObjectToScene(panelObject,scene);
            panelObject.transform.SetParent(canvasObject.transform,false);
            var panel=(RectTransform)panelObject.transform;

            var method=typeof(MapEditorAdminM5Controller).GetMethod("ResponsiveWidth",
                BindingFlags.NonPublic|BindingFlags.Static);
            Assert.NotNull(method);
            Assert.DoesNotThrow(()=>method.Invoke(null,new object[]{panel}));
            Assert.AreEqual(620f,(float)method.Invoke(null,new object[]{panel}),.01f);
        }

        GameObject NewBody(string name, string id)
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            root.name = name;
            SceneManager.MoveGameObjectToScene(root,scene);
            var rb = root.AddComponent<Rigidbody>();
            var body = root.AddComponent<RuntimeCollectibleBody>();
            var author = root.AddComponent<WorkshopObjectAuthoring>();
            author.authoringId = id + "-author";
            author.referenceWorldScale = Vector3.one;
            author.referenceDimensions = Vector3.one;
            author.referenceMass = 1f;
            author.mass = 1f;
            author.referenceValueHalfUnits = 1;
            author.valueHalfUnits = 1;
            author.dimensions = Vector3.one;
            var serialized = new SerializedObject(body);
            serialized.FindProperty("stableInstanceId").stringValue = id;
            serialized.FindProperty("body").objectReferenceValue = rb;
            serialized.FindProperty("collectible").objectReferenceValue = root.GetComponent<CollectibleAuthoring>();
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        static MapAdminM5SourceSnapshot Snapshot(GameObject root)
        {
            var body = root.GetComponent<RuntimeCollectibleBody>();
            var author = root.GetComponent<WorkshopObjectAuthoring>();
            return new MapAdminM5SourceSnapshot
            {
                id = body.StableInstanceId,
                displayName = root.name,
                physics = WorkshopObjects.DescribePhysics(root),
                physicsAvailable = true,
                colliders = WorkshopObjects.DescribeColliders(root),
                manualColliders = author.manualColliders,
                profileRevision = author.revision,
                objectFingerprint = WorkshopFingerprint.ForObject(root),
                cacheRevision = "profile:" + author.revision
            };
        }

        static MapAdminM5Plan Plan(MapAdminM5SourceSnapshot source)
        {
            return new MapAdminM5Plan
            {
                sourceScenePath = "Assets/Test/M5.unity",
                sourceHash = "source-hash",
                targetId = source.id,
                targetName = source.displayName,
                physicsDraft = JsonUtility.FromJson<WorkshopPhysicsDescriptor>(JsonUtility.ToJson(source.physics)),
                colliderDraft = source.colliders.First().Clone(),
                selectedScenarios = WorkshopTrials.ScenarioNames.ToList(),
                poses = new System.Collections.Generic.List<WorkshopSavedPose>()
            };
        }

        static WorkshopTrialResult Result(string status, string expected, int scoreEvents,
            int ticks, float elapsed, float limit)
        {
            return new WorkshopTrialResult
            {
                status = status,
                expected = expected,
                scenario = "fit",
                bodyId = "body",
                scoreEvents = scoreEvents,
                ticks = ticks,
                elapsed = elapsed,
                timeLimit = limit,
                seed = 1729,
                isolated = true,
                openingDiameter = 2f,
                fixedDeltaTime = .02f
            };
        }
    }
}
