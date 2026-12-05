using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>Keep the hole readable through tall foreground geometry without altering physics.</summary>
    [DefaultExecutionOrder(1000), DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed class GrandDistrictsCameraOcclusion : MonoBehaviour
    {
        [SerializeField] private PolarityArenaSession session;
        [SerializeField, Range(.05f,.4f)] private float foregroundOpacity=.16f;
        private Camera view;
        private readonly Dictionary<RuntimeCollectibleBody, Collider[]> bodyColliders = new Dictionary<RuntimeCollectibleBody, Collider[]>();
        private readonly RaycastHit[] hits=new RaycastHit[128];
        private readonly Collider[] originOverlaps=new Collider[32];
        private readonly HashSet<RuntimeCollectibleBody> obstruction=new HashSet<RuntimeCollectibleBody>();
        private readonly Dictionary<RuntimeCollectibleBody,Renderer[]> renderers=new Dictionary<RuntimeCollectibleBody,Renderer[]>();
        private readonly Dictionary<Renderer,Material[]> originals=new Dictionary<Renderer,Material[]>();
        private readonly Dictionary<Material,Material> faded=new Dictionary<Material,Material>();
        private readonly HashSet<Renderer> active=new HashSet<Renderer>();
        private readonly HashSet<Renderer> desired=new HashSet<Renderer>();
        private readonly List<Renderer> release=new List<Renderer>();
        public int FadedRendererCount=>active.Count;

        public void Configure(PolarityArenaSession owner)
        {
            if(Application.isPlaying)throw new InvalidOperationException("Save camera occlusion before play.");
            if(owner==null || owner.gameObject.scene!=gameObject.scene || gameObject.scene.path!=CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Occlusion belongs to the fourth-map gameplay camera.");
            session=owner;
        }
        private void Awake()=>view=GetComponent<Camera>();
        private void LateUpdate()
        {
            if(session==null || view==null || !view.enabled || !session.GameplaySimulationActive)
            { RestoreAll();return; }
            var target=session.AperturePosition+Vector3.up*.15f;
            var screen=view.WorldToViewportPoint(target);
            if(screen.z<=view.nearClipPlane){RestoreAll();return;}
            var ray=view.ViewportPointToRay(screen);
            var distance=Vector3.Dot(target-ray.origin,ray.direction)-.15f;
            if(distance<=0){RestoreAll();return;}
            var radius=Mathf.Clamp(session.VisualDiameter*.55f,.65f,12f);
            obstruction.Clear();desired.Clear();
            var count=Physics.SphereCastNonAlloc(ray,radius,hits,distance,~0,QueryTriggerInteraction.Ignore);
            for(var i=0;i<count;i++)Add(hits[i].collider);
            count=Physics.OverlapSphereNonAlloc(ray.origin,radius,originOverlaps,~0,QueryTriggerInteraction.Ignore);
            for(var i=0;i<count;i++)Add(originOverlaps[i]);
            foreach(var body in obstruction)
            {
                if(!renderers.TryGetValue(body,out var items))
                {items=body.GetComponentsInChildren<Renderer>(true);renderers.Add(body,items);}
                foreach(var renderer in items)if(renderer!=null && !(renderer is ParticleSystemRenderer))desired.Add(renderer);
            }
            release.Clear();foreach(var renderer in active)if(!desired.Contains(renderer))release.Add(renderer);
            foreach(var renderer in release)Restore(renderer);
            foreach(var renderer in desired)
            {
                if(active.Contains(renderer))continue;
                if(!originals.TryGetValue(renderer,out var materials))
                {materials=renderer.sharedMaterials;originals.Add(renderer,materials);}
                var replacements=new Material[materials.Length];
                for(var i=0;i<materials.Length;i++)replacements[i]=Fade(materials[i]);
                renderer.sharedMaterials=replacements;active.Add(renderer);
            }
        }
        private void Add(Collider collider)
        {
            var body=collider!=null?collider.GetComponentInParent<RuntimeCollectibleBody>():null;
            if(body==null || body.gameObject.scene!=gameObject.scene || !UnderObjectOpacity.IsLargeOccluder(body)) return;
            if(!bodyColliders.TryGetValue(body, out var colliders))
            {
                colliders=body.GetComponentsInChildren<Collider>(true);
                bodyColliders.Add(body, colliders);
            }
            if(UnderObjectOpacity.CanFade(body, session.AperturePosition, session.VisibleOpeningDiameter, colliders))
                obstruction.Add(body);
        }
        private Material Fade(Material source)
        {
            if(source==null || !source.HasProperty("_Surface") || !source.HasProperty("_BaseColor"))return source;
            if(faded.TryGetValue(source,out var material))return material;
            material=new Material(source){name=source.name+" (camera foreground)",hideFlags=HideFlags.HideAndDontSave};
            material.SetFloat("_Surface",1);material.SetFloat("_Blend",0);material.SetFloat("_ZWrite",0);
            material.SetFloat("_SrcBlend",(float)BlendMode.SrcAlpha);material.SetFloat("_DstBlend",(float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha",(float)BlendMode.One);material.SetFloat("_DstBlendAlpha",(float)BlendMode.OneMinusSrcAlpha);
            if(material.HasProperty("_BlendModePreserveSpecular"))material.SetFloat("_BlendModePreserveSpecular",0);
            if(material.HasProperty("_AlphaClip"))material.SetFloat("_AlphaClip",0);
            if(material.HasProperty("_AlphaToMask"))material.SetFloat("_AlphaToMask",0);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.DisableKeyword("_ALPHAMODULATE_ON");material.DisableKeyword("_ALPHATEST_ON");
            material.SetOverrideTag("RenderType","Transparent");material.renderQueue=(int)RenderQueue.Transparent;
            material.SetShaderPassEnabled("DepthOnly",false);material.SetShaderPassEnabled("ShadowCaster",false);
            var color=source.GetColor("_BaseColor");color.a*=foregroundOpacity;material.SetColor("_BaseColor",color);
            faded.Add(source,material);return material;
        }
        private void Restore(Renderer renderer)
        {
            if(renderer!=null && originals.TryGetValue(renderer,out var materials))renderer.sharedMaterials=materials;
            active.Remove(renderer);
        }
        private void RestoreAll()
        {
            foreach(var renderer in active)if(renderer!=null && originals.TryGetValue(renderer,out var materials))renderer.sharedMaterials=materials;
            active.Clear();
        }
        private void OnDisable()=>RestoreAll();
        private void OnDestroy()
        {
            RestoreAll();foreach(var material in faded.Values)if(material!=null)Destroy(material);
            faded.Clear();originals.Clear();renderers.Clear();bodyColliders.Clear();
        }
    }
}
