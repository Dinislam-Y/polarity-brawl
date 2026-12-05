using System;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopRecoveryRequest
    {public int processId;public string scene,sourceHash,draftHash,bodyId,folder,priorDraft;public bool hadDraft;public double began;}
    [InitializeOnLoad] public static class WorkshopRecoveryAcceptance
    {
        static WorkshopRecoveryRequest request;
        static double start;
        static string Root=>Path.Combine(WorkshopPaths.EvidenceRoot,"acceptance/recovery");
        static string Ready=>Path.Combine(Root,"ready.json");
        static WorkshopRecoveryAcceptance(){EditorApplication.update+=WaitForAutosave;}
        public static void Prepare()
        {
            Directory.CreateDirectory(Root);if(File.Exists(Ready))File.Delete(Ready);
            string folder="Assets/PolarityBrawl/Editor/Workshop/RecoveryAcceptance_"+Guid.NewGuid().ToString("N");WorkshopPaths.EnsureFolder(folder);
            request=new WorkshopRecoveryRequest{processId=System.Diagnostics.Process.GetCurrentProcess().Id,folder=folder,
                scene=folder+"/Source.unity",priorDraft=Path.Combine(Root,"prior-draft.json"),hadDraft=File.Exists(WorkshopDocument.DraftPath)};
            if(request.hadDraft)File.Copy(WorkshopDocument.DraftPath,request.priorDraft,true);
            WorkshopAnimation.ClearDraft();WorkshopJournal.Clear();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);EditorSceneManager.SaveScene(scene,request.scene);
            var item=GameObject.CreatePrimitive(PrimitiveType.Cube);item.name="RecoverCube";var bone=new GameObject("Bone");bone.transform.SetParent(item.transform,false);
            var definition=ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();definition.name="RecoveryDefinition";definition.stableId="recovery-definition";definition.value=20;definition.mass=10;
            var author=item.AddComponent<CollectibleAuthoring>();author.definition=definition;var rb=item.AddComponent<Rigidbody>();rb.mass=10;
            var body=item.AddComponent<RuntimeCollectibleBody>();body.Configure("recovery-"+Guid.NewGuid().ToString("N"),CapturePolicy.PhysicalAperture,rb,author);request.bodyId=body.StableInstanceId;
            WorkshopObjects.Author(item);WorkshopGeometry.EnsureCaptureLibrary(new[]{body});EditorSceneManager.SaveScene(scene);WorkshopDocument.Attach(scene);WorkshopDocument.AcceptSavedSource(scene.path);
            request.sourceHash=WorkshopPaths.FileHash(scene.path);
            WorkshopObjects.SetScale(item,Vector3.one*2);
            WorkshopJournal.Edit("Unsaved position",item.transform,()=>item.transform.position=new Vector3(7,3,2));
            var clip=WorkshopAnimation.BeginEditing(item);bone.transform.localPosition=Vector3.zero;WorkshopAnimation.SetBoneKey(clip,item,bone.transform,0);
            bone.transform.localPosition=Vector3.up*2;WorkshopAnimation.SetBoneKey(clip,item,bone.transform,1);bone.transform.localPosition=Vector3.zero;
            WorkshopJournal.Note("Autosave acceptance: unsaved clip and scene values");
            start=EditorApplication.timeSinceStartup;request.began=start;
            Debug.Log("RECOVERY_ACCEPTANCE waiting for real automatic draft; no manual SaveDraft was called");
        }
        static void WaitForAutosave()
        {
            if(request==null||File.Exists(Ready))return;
            if(EditorApplication.timeSinceStartup-start>20)throw new TimeoutException("Automatic draft was not observed within 20 seconds.");
            if(EditorApplication.timeSinceStartup-start<3||!File.Exists(WorkshopDocument.DraftPath))return;
            var draft=WorkshopDocument.ReadDraft();if(draft.sourcePath!=request.scene||string.IsNullOrEmpty(draft.animationState))return;
            if(WorkshopPaths.FileHash(request.scene)!=request.sourceHash)throw new InvalidOperationException("Automatic draft changed source scene.");
            request.draftHash=WorkshopPaths.FileHash(WorkshopDocument.DraftPath);
            File.WriteAllText(WorkshopDocument.DraftPath+".interrupted.tmp","{partial interrupted writer");
            WorkshopPaths.AtomicText(Ready,JsonUtility.ToJson(request,true));
            Debug.Log("RECOVERY_ACCEPTANCE_READY pid="+request.processId+" autosaveDelay="+(EditorApplication.timeSinceStartup-start).ToString("F3"));
        }
        public static void Verify()
        {
            var report=new WorkshopRuntimeReport{unity=Application.unityVersion,utc=DateTime.UtcNow.ToString("O")};
            void Check(string name,bool pass,string detail){report.checks.Add(new WorkshopAcceptanceCheck{name=name,status=pass?"PASS":"FAIL",detail=detail});Debug.Log("WORKSHOP RECOVERY "+(pass?"PASS ":"FAIL ")+name+" · "+detail);}
            var prior=JsonUtility.FromJson<WorkshopRecoveryRequest>(File.ReadAllText(Ready));
            try
            {
                Check("Recovery runs in a different Unity process after forced test termination",System.Diagnostics.Process.GetCurrentProcess().Id!=prior.processId,
                    "previous="+prior.processId+",current="+System.Diagnostics.Process.GetCurrentProcess().Id);
                Check("Last complete autosave ignores the interrupted temporary writer",File.Exists(WorkshopDocument.DraftPath+".interrupted.tmp")&&WorkshopPaths.FileHash(WorkshopDocument.DraftPath)==prior.draftHash,"Verified complete draft SHA-256 before recovery");
                var draft=WorkshopDocument.ReadDraft();var scene=WorkshopDocument.RestoreDraft(draft,prior.folder+"/Recovered.unity");report.scene=scene.path;
                var body=WorkshopWorld.InScene<RuntimeCollectibleBody>(scene).Single(b=>b.StableInstanceId==prior.bodyId);
                Check("Native scene recovery retains unsaved scale, location and mass",Vector3.Distance(body.transform.position,new Vector3(7,3,2))<.001f&&Mathf.Abs(body.transform.localScale.x-2)<.001f&&Mathf.Abs(body.Body.mass-80)<.001f,
                    $"position={body.transform.position};scale={body.transform.localScale};mass={body.Body.mass}");
                typeof(WorkshopAnimation).GetMethod("Select",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{body.gameObject});
                var clip=WorkshopAnimation.WorkingClip;
                Check("Unsaved animation clip and keyframe data survive process restart",clip!=null&&Mathf.Abs(clip.length-1)<.001f&&AnimationUtility.GetCurveBindings(clip).Length==10,clip!=null?clip.name:"missing");
                if(clip!=null){clip.SampleAnimation(body.gameObject,.5f);var bone=body.transform.Find("Bone");Check("Recovered clip produces the saved intermediate bone pose",Mathf.Abs(bone.localPosition.y-1)<.001f,"boneY="+bone.localPosition.y);}
                Check("Journal and authoring metadata survive without claiming old Unity Undo",WorkshopJournal.Changes.Count>0&&WorkshopJournal.Operations.Any(s=>s.Contains("Autosave acceptance")),"changes="+WorkshopJournal.Changes.Count+" operations="+WorkshopJournal.Operations.Count);
                Check("Original production scene was never overwritten by crash recovery",WorkshopPaths.FileHash(prior.scene)==prior.sourceHash,"source SHA-256 unchanged");
                WorkshopObjects.SetScale(body.gameObject,Vector3.one*1.5f);Undo.FlushUndoRecordObjects();Undo.PerformUndo();
                Check("New edits after restart regain normal Undo",Mathf.Abs(body.transform.localScale.x-2)<.001f,"Recovered previous session values, new Undo operation executed");
            }
            catch(Exception e){Check("Recovery verification",false,e.ToString());}
            finally
            {
                WorkshopAnimation.StopPreview();WorkshopAnimation.ClearDraft();WorkshopJournal.Clear();
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);AssetDatabase.DeleteAsset(prior.folder);
                if(prior.hadDraft)WorkshopPaths.AtomicBytes(WorkshopDocument.DraftPath,File.ReadAllBytes(prior.priorDraft));else if(File.Exists(WorkshopDocument.DraftPath))File.Delete(WorkshopDocument.DraftPath);
                if(File.Exists(WorkshopDocument.DraftPath+".interrupted.tmp"))File.Delete(WorkshopDocument.DraftPath+".interrupted.tmp");
                WorkshopPaths.AtomicText(Path.Combine(Root,"checks.json"),JsonUtility.ToJson(report,true));
                int failures=report.checks.Count(c=>c.status!="PASS");Debug.Log($"WORKSHOP_RECOVERY_ACCEPTANCE total={report.checks.Count} failed={failures}");
                if(Application.isBatchMode)EditorApplication.Exit(failures==0?0:1);
            }
        }
    }
}
