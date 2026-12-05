using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    [InitializeOnLoad]
    public static partial class WorkshopAnimation
    {
        sealed class Pose
        {public Transform bone;public Vector3 position,scale;public Quaternion rotation;}
        static readonly List<Pose> originals=new();
        static GameObject selected,animationRoot;
        static Transform[] bones=Array.Empty<Transform>();
        static int boneIndex;
        static AnimationClip source,working,saved;
        static float time,duration=1;
        static bool playing,preview;
        static double lastTick;
        static string error;
        static WorkshopAnimation()
        {
            InitializePersistence();
            EditorApplication.update+=Tick;
            EditorApplication.playModeStateChanged+=s=>{if(s==PlayModeStateChange.ExitingEditMode)StopPreview();};
            AssemblyReloadEvents.beforeAssemblyReload+=StopPreview;
            EditorApplication.quitting+=StopPreview;
        }
        public static GameObject AnimationRoot=>animationRoot;
        public static Transform SelectedBone=>bones.Length>0&&boneIndex<bones.Length?bones[boneIndex]:null;
        static void Select(GameObject root)
        {
            if(root==selected)return;CacheWorking();StopPreview();
            if(working!=null&&!EditorUtility.IsPersistent(working))UnityEngine.Object.DestroyImmediate(working);
            selected=root;boneIndex=0;
            var animator=root!=null?root.GetComponentInChildren<Animator>(true):null;
            animationRoot=animator!=null?animator.gameObject:root;
            bones=root==null?Array.Empty<Transform>():root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .SelectMany(s=>s.bones).Where(b=>b!=null&&b!=animationRoot?.transform&&b.IsChildOf(animationRoot.transform)).Distinct().ToArray();
            if(bones.Length==0&&root!=null)bones=animationRoot.GetComponentsInChildren<Transform>(true).Where(b=>b!=animationRoot.transform).ToArray();
            working=null;saved=null;source=null;RestoreWorking();
        }
        static void CaptureOriginals()
        {
            if(preview)return;
            if(animationRoot==null)throw new InvalidOperationException("Нет анимационного корня.");
            originals.Clear();foreach(var t in animationRoot.GetComponentsInChildren<Transform>(true).Where(t=>t!=animationRoot.transform))
                originals.Add(new Pose {bone=t,position=t.localPosition,rotation=t.localRotation,scale=t.localScale});
            AcquirePreviewOwnership();preview=true;
        }
        public static void StopPreview()
        {
            playing=false;
            foreach(var p in originals)if(p.bone!=null){p.bone.localPosition=p.position;p.bone.localRotation=p.rotation;p.bone.localScale=p.scale;}
            originals.Clear();preview=false;ReleasePreviewOwnership();InvalidatePoseGeometry();SceneView.RepaintAll();
        }
        static void RequireWorking()
        {
            WorkshopWorld.RequireEdit();
            if(selected==null||EditorUtility.IsPersistent(selected))throw new InvalidOperationException("Выберите рабочий экземпляр.");
            WorkshopObjects.Author(selected);
            if(working==null){working=new AnimationClip {name=selected.name+"_Pose",frameRate=30};duration=1;time=0;}
        }
        public static void SetBoneKey(AnimationClip clip,GameObject root,Transform bone,float at)
        {
            if(clip==null||root==null||bone==null||bone==root.transform||!bone.IsChildOf(root.transform)||at<0||!float.IsFinite(at))
                throw new ArgumentException("Ключ должен относиться к существующей дочерней кости и конечному времени.");
            string path=AnimationUtility.CalculateTransformPath(bone,root.transform);
            var p=bone.localPosition;var q=bone.localRotation;var s=bone.localScale;
            Set("m_LocalPosition.x",p.x);Set("m_LocalPosition.y",p.y);Set("m_LocalPosition.z",p.z);
            Set("m_LocalRotation.x",q.x);Set("m_LocalRotation.y",q.y);Set("m_LocalRotation.z",q.z);Set("m_LocalRotation.w",q.w);
            Set("m_LocalScale.x",s.x);Set("m_LocalScale.y",s.y);Set("m_LocalScale.z",s.z);
            clip.EnsureQuaternionContinuity();
            void Set(string property,float value)
            {
                var binding=EditorCurveBinding.FloatCurve(path,typeof(Transform),property);
                var curve=AnimationUtility.GetEditorCurve(clip,binding)??new AnimationCurve();
                int index=Array.FindIndex(curve.keys,k=>Mathf.Abs(k.time-at)<.00001f);
                if(index>=0)curve.MoveKey(index,new Keyframe(at,value));else curve.AddKey(at,value);
                for(int i=0;i<curve.length;i++)
                {AnimationUtility.SetKeyLeftTangentMode(curve,i,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(curve,i,AnimationUtility.TangentMode.Linear);}
                AnimationUtility.SetEditorCurve(clip,binding,curve);
            }
        }
        public static void ValidateClip(AnimationClip clip,GameObject root)
        {
            if(clip==null||root==null||clip.length<=0)throw new InvalidOperationException("Клип пуст: нужны ключи в разные моменты времени.");
            foreach(var binding in AnimationUtility.GetCurveBindings(clip))
            {
                if(binding.type!=typeof(Transform)||string.IsNullOrEmpty(binding.path)||root.transform.Find(binding.path)==null)
                    throw new InvalidOperationException("Клип должен содержать только доступные дочерние кости, без движения корня и Humanoid muscle-кривых. Используйте позы выбранного скелета.");
                var curve=AnimationUtility.GetEditorCurve(clip,binding);
                if(curve.keys.Any(k=>!float.IsFinite(k.time)||!float.IsFinite(k.value)))throw new InvalidOperationException("Клип содержит нечисловой ключ.");
            }
        }
        public static void Draw(GameObject root,Action<Action> execute)
        {
            Select(root);
            EditorGUILayout.LabelField("КОСТИ И КЛЮЧЕВЫЕ ПОЗЫ",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Редактируется рабочий клип, а не импортированный FBX. Выберите кость, момент времени, измените позу и добавьте ключ. Изменение структуры скелета и весов модели не выполняется.",MessageType.Info);
            if(root==null||EditorUtility.IsPersistent(root)){EditorGUILayout.LabelField("Выберите экземпляр в сцене.");return;}
            source=(AnimationClip)EditorGUILayout.ObjectField("Исходный клип",source,typeof(AnimationClip),false);
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button("Новый клип поз"))execute(()=>BeginEditing(root));
                if(WorkshopUIProbe.Button("Копировать исходный"))execute(()=>{
                    if(source==null)throw new InvalidOperationException("Выберите клип.");
                    BeginEditing(root,source);
                });
            }
            if(bones.Length==0){EditorGUILayout.HelpBox("Нет доступных дочерних костей/узлов.",MessageType.Warning);return;}
            boneIndex=EditorGUILayout.Popup("Кость",Mathf.Clamp(boneIndex,0,bones.Length-1),bones.Select(b=>AnimationUtility.CalculateTransformPath(b,animationRoot.transform)).ToArray());WorkshopUIProbe.Mark("bone-selector",GUILayoutUtility.GetLastRect());
            duration=Mathf.Max(.1f,EditorGUILayout.FloatField("Длительность, с",duration));WorkshopUIProbe.Mark("clip-duration",GUILayoutUtility.GetLastRect());
            if(!float.IsFinite(duration))duration=1;
            EditorGUI.BeginChangeCheck();var exactTime=EditorGUILayout.FloatField("Точный момент, с",time);WorkshopUIProbe.Mark("bone-time",GUILayoutUtility.GetLastRect());
            if(EditorGUI.EndChangeCheck())execute(()=>{if(!float.IsFinite(exactTime)||exactTime<0)throw new ArgumentException("Невалидное время");time=exactTime;duration=Mathf.Max(duration,time);Sample();});
            EditorGUI.BeginChangeCheck();time=EditorGUILayout.Slider("Время, с",time,0,duration);
            if(EditorGUI.EndChangeCheck())execute(Sample);
            var rect=GUILayoutUtility.GetRect(100,32,GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(rect,new Color(.12f,.15f,.2f));
            if(working!=null)
            {
                var keyTimes=AnimationUtility.GetCurveBindings(working).SelectMany(b=>AnimationUtility.GetEditorCurve(working,b).keys.Select(k=>k.time)).Distinct();
                foreach(float key in keyTimes){float x=rect.x+rect.width*key/duration;EditorGUI.DrawRect(new Rect(x-2,rect.y+8,4,16),Color.cyan);}
            }
            EditorGUI.DrawRect(new Rect(rect.x+rect.width*time/duration,rect.y,2,rect.height),Color.yellow);
            if(Event.current.type==EventType.MouseDown&&rect.Contains(Event.current.mousePosition))
            {time=Mathf.Clamp01((Event.current.mousePosition.x-rect.x)/rect.width)*duration;execute(Sample);Event.current.Use();}
            var bone=SelectedBone;WorkshopUIProbe.Mark("bone-time-slider",GUILayoutUtility.GetLastRect());EditorGUI.BeginChangeCheck();var pos=EditorGUILayout.Vector3Field("Положение кости",bone.localPosition);WorkshopUIProbe.Mark("bone-position",GUILayoutUtility.GetLastRect());
            var rot=EditorGUILayout.Vector3Field("Поворот кости",bone.localEulerAngles);WorkshopUIProbe.Mark("bone-rotation",GUILayoutUtility.GetLastRect());
            if(EditorGUI.EndChangeCheck())execute(()=>{
                RequireWorking();WorkshopCommand.RequireFinite(pos,"bone position");WorkshopCommand.RequireFinite(rot,"bone rotation");CaptureOriginals();Undo.RecordObject(bone,"Предпросмотр позы");bone.SetLocalPositionAndRotation(pos,Quaternion.Euler(rot));SceneView.RepaintAll();
            });
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button("◆ Записать ключ кости"))execute(()=>{RequireWorking();Undo.RecordObject(working,"Ключ позы");SetBoneKey(working,animationRoot,bone,time);WorkshopJournal.Note("Ключ кости "+bone.name+" @ "+time.ToString("F3"));});
                if(WorkshopUIProbe.Button("Записать всю позу"))execute(()=>{RequireWorking();Undo.RecordObject(working,"Полная поза");foreach(var b in bones)SetBoneKey(working,animationRoot,b,time);WorkshopJournal.Note("Записана ключевая поза");});
                if(WorkshopUIProbe.Button("Удалить ключи в моменте"))execute(()=>{
                    RequireWorking();Undo.RecordObject(working,"Удалить ключи");
                    foreach(var b in AnimationUtility.GetCurveBindings(working))
                    {var c=AnimationUtility.GetEditorCurve(working,b);for(int i=c.length-1;i>=0;i--)if(Mathf.Abs(c[i].time-time)<.0001f)c.RemoveKey(i);AnimationUtility.SetEditorCurve(working,b,c);}
                    WorkshopJournal.Note("Удалены ключи @ "+time.ToString("F3"));
                });
            }
            using(new EditorGUILayout.HorizontalScope())
            {
                if(GUILayout.Button(playing?"Ⅱ Пауза позы":"▶ Смотреть"))execute(()=>{RequireWorking();CaptureOriginals();playing=!playing;lastTick=EditorApplication.timeSinceStartup;});
                if(WorkshopUIProbe.Button("Вернуть исходную позу"))StopPreview();
                if(WorkshopUIProbe.Button("Сохранить клип .anim"))execute(()=>{
                    RequireWorking();ValidateClip(working,animationRoot);
                    string path=EditorUtility.SaveFilePanelInProject("Сохранить клип",working.name,"anim","Исходный клип не перезаписывается.","Assets");
                    if(string.IsNullOrEmpty(path))return;if(System.IO.File.Exists(path))throw new InvalidOperationException("Выберите новое имя клипа.");
                    saved=UnityEngine.Object.Instantiate(working);saved.name=System.IO.Path.GetFileNameWithoutExtension(path);
                    AssetDatabase.CreateAsset(saved,path);AssetDatabase.SaveAssetIfDirty(saved);WorkshopDocument.TrackSource(path);WorkshopJournal.Note("Сохранён клип: "+path);
                });
            }
            if(saved!=null&&WorkshopUIProbe.Button("Применить сохранённый клип к этому персонажу"))execute(()=>{
                WorkshopWorld.RequireEdit();ValidateClip(saved,animationRoot);StopPreview();
                var component=WorkshopObjects.Component<WorkshopPoseAnimation>(root);
                Undo.RecordObject(component,"Применить анимацию");component.animationRoot=animationRoot;component.clip=saved;component.overrideEnabled=true;
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);WorkshopJournal.Note("Применён клип к игровому актёру: "+root.name);
            });
            DrawRuntimeSettings(root,execute);
            DrawKeyTools(execute);
            DrawPoseLibrary(execute);
            if(!string.IsNullOrEmpty(error))EditorGUILayout.HelpBox(error,MessageType.Warning);
        }
        static void Sample()
        {
            RequireWorking();CaptureOriginals();working.SampleAnimation(animationRoot,time);InvalidatePoseGeometry();SceneView.RepaintAll();
        }
        static void Tick()
        {
            if(WorkshopWriteGuard.IsHandoffActive)return;
            if(!playing||EditorApplication.isPlaying||working==null)return;
            double now=EditorApplication.timeSinceStartup;time=Mathf.Repeat(time+(float)(now-lastTick),duration);lastTick=now;
            try{Sample();error=null;}catch(Exception e){error=e.Message;StopPreview();}
            foreach(var window in Resources.FindObjectsOfTypeAll<WorldWorkshopWindow>())window.Repaint();
        }
        public static void SceneHandles(GameObject root)
        {
            if(EditorApplication.isPlaying||root!=selected||SelectedBone==null)return;
            var bone=SelectedBone;WorkshopUIProbe.Mark("bone-x-handle",new Rect(HandleUtility.WorldToGUIPoint(bone.position+bone.right*HandleUtility.GetHandleSize(bone.position)*.7f)-Vector2.one*3,Vector2.one*6));EditorGUI.BeginChangeCheck();var p=Handles.PositionHandle(bone.position,bone.rotation);
            var q=Handles.RotationHandle(bone.rotation,bone.position);
            if(EditorGUI.EndChangeCheck())
            {
                RequireWorking();WorkshopCommand.RequireFinite(p,"bone position");
                WorkshopCommand.RequireFinite(q.eulerAngles,"bone rotation");CaptureOriginals();
                Undo.RecordObject(bone,"Предпросмотр позы");
                bone.SetPositionAndRotation(p,q);InvalidatePoseGeometry();
                foreach(var window in Resources.FindObjectsOfTypeAll<WorldWorkshopWindow>())window.Repaint();
                SceneView.RepaintAll();
            }
        }
    }
}
