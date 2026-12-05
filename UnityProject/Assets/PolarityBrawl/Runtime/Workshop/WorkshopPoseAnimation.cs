using System;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
namespace PolarityBrawl.Runtime.Workshop
{
    [DefaultExecutionOrder(10000),DisallowMultipleComponent]
    public sealed class WorkshopPoseAnimation:MonoBehaviour
    {
        public GameObject animationRoot;
        public AnimationClip clip;
        public bool overrideEnabled=true,loop=true,fixedPose;
        public float speed=1,fixedTime;
        public bool syncToMovement;
        float lastClock;
        float elapsed;
        RuntimeCollectibleBody body;
        LivingTrafficMotionRig humanRig;
        PolarityArenaSession session;
        Transform[] nodes=Array.Empty<Transform>();
        Vector3[] positions,scales;Quaternion[] rotations;
        bool applied;
        void Awake()
        {
            body=GetComponent<RuntimeCollectibleBody>();humanRig=GetComponent<LivingTrafficMotionRig>();
            session=gameObject.scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<PolarityArenaSession>(true)).FirstOrDefault();
            CaptureBaseline();
        }
        void CaptureBaseline()
        {
            if(animationRoot==null)return;
            nodes=animationRoot.GetComponentsInChildren<Transform>(true).Where(n=>n!=animationRoot.transform).ToArray();
            positions=nodes.Select(n=>n.localPosition).ToArray();rotations=nodes.Select(n=>n.localRotation).ToArray();scales=nodes.Select(n=>n.localScale).ToArray();
        }
        void OnEnable(){elapsed=0;lastClock=Time.time;}
        void OnDisable()=>RestoreBaseline();
        public void RestoreBaseline()
        {
            if(!applied)return;
            for(int i=0;i<nodes.Length;i++)if(nodes[i]!=null){nodes[i].SetLocalPositionAndRotation(positions[i],rotations[i]);nodes[i].localScale=scales[i];}
            applied=false;
        }
        public void ResetPlayback(){RestoreBaseline();elapsed=0;lastClock=Time.time;}
        public void SampleOwned(double phase)
        {
            if(Application.isPlaying&&!syncToMovement)
            {float now=Time.time;if(session==null||session.GameplaySimulationActive)elapsed+=Mathf.Max(0,now-lastClock);lastClock=now;phase=clip!=null&&clip.length>0?elapsed/clip.length:0;}
            if(!overrideEnabled){RestoreBaseline();return;}
            if(clip==null||animationRoot==null||clip.length<=0)return;
            if(body!=null&&(body.State!=CaptureLifecycleState.Grounded||body.IsRevealInProgress))return;
            if(!float.IsFinite(speed)||speed<0||!float.IsFinite(fixedTime))return;
            if(nodes.Length==0)CaptureBaseline();
            float at=fixedPose?Mathf.Clamp(fixedTime,0,clip.length):loop?
                Mathf.Repeat((float)phase*clip.length*speed,clip.length):Mathf.Clamp((float)phase*clip.length*speed,0,clip.length);
            if(fixedPose)
                for(int i=0;i<nodes.Length;i++)if(nodes[i]!=null){nodes[i].SetLocalPositionAndRotation(positions[i],rotations[i]);nodes[i].localScale=scales[i];}
            clip.SampleAnimation(animationRoot,at);applied=true;
        }
        void LateUpdate()
        {
            if(!overrideEnabled){RestoreBaseline();return;}
            if(humanRig!=null&&humanRig.Kind==LivingTrafficMotionRigKind.PersonHumanoid)return;
            if(Time.deltaTime<=0||session!=null&&!session.GameplaySimulationActive)return;
            if(syncToMovement)elapsed+=Time.deltaTime;SampleOwned(clip!=null&&clip.length>0?elapsed/clip.length:0);
        }
    }
}
