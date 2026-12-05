#if UNITY_EDITOR
using System;
using UnityEngine;
namespace PolarityBrawl.Runtime
{
    public sealed partial class PolarityArenaSession
    {
        public readonly struct WorkshopObservation
        {
            public readonly RuntimeCollectibleBody Body;
            public readonly float FixedTime, SurfaceY, Radius;
            public readonly Vector3 Centre;
            public readonly string Stage;
            public readonly bool Overlap, Eligible, FullyInside, SectionInside, CentreSupported;
            public readonly CaptureSurfaceContact[] Supports;
            public WorkshopObservation(RuntimeCollectibleBody body, string stage, Vector3 centre, float radius,
                float surface, bool overlap, bool eligible, bool full, bool section, bool supported, CaptureSurfaceContact[] supports)
            {
                Body=body; Stage=stage; Centre=centre; Radius=radius; SurfaceY=surface; FixedTime=Time.fixedTime;
                Overlap=overlap; Eligible=eligible; FullyInside=full; SectionInside=section; CentreSupported=supported;
                Supports=supports ?? Array.Empty<CaptureSurfaceContact>();
            }
        }
        public RuntimeCollectibleBody WorkshopObservedBody { get; set; }
        public event Action<WorkshopObservation> WorkshopObserved;
        private void ObserveWorkshop(RuntimeCollectibleBody body, string stage, Vector3 centre, float radius,
            bool overlap=false, bool eligible=false, bool full=false, bool section=false, bool supported=false,
            CaptureSurfaceContact[] supports=null)
        {
            if (WorkshopObservedBody != body || WorkshopObserved == null) return;
            WorkshopObserved(new WorkshopObservation(body,stage,centre,radius,supportTopY,overlap,eligible,full,section,supported,supports));
        }
        // Hot-path callers hold a value snapshot; materialize an array only when an
        // observation is actually subscribed for this body.
        private void ObserveWorkshop(RuntimeCollectibleBody body, string stage, Vector3 centre, float radius,
            bool overlap, bool eligible, bool full, bool section, bool supported,
            CaptureSurfaceContacts supports)
        {
            if (WorkshopObservedBody != body || WorkshopObserved == null) return;
            WorkshopObserved(new WorkshopObservation(body,stage,centre,radius,supportTopY,overlap,eligible,full,section,supported,supports.ToArray()));
        }
        float workshopHeldDiameter;
        public void WorkshopHoldTrialDiameter(float diameter){workshopHeldDiameter=diameter;SetApertureDiameterForValidation(diameter);}
        public void WorkshopClearTrialDiameter(){workshopHeldDiameter=0;}
        public int WorkshopFixedTickCount { get; private set; }
        public float WorkshopSupportY => Application.isPlaying?supportTopY:supportCollider!=null?supportCollider.bounds.max.y:0;
        public void WorkshopInvalidateSceneAuthoring()
        {
            if(Application.isPlaying)throw new InvalidOperationException("Scene registries change only before Play.");
            microScenes=null; livingTrafficCoordinator=null; ghostBattleFlow=null;
        }
        public void WorkshopRefreshAuthoring()
        {
            if (Application.isPlaying && !UnityEditor.EditorApplication.isPaused)
                throw new InvalidOperationException("Pause Unity before refreshing authoring caches.");
            apertureFitConfirmedBodies.Clear(); releasedCaptureBodies.Clear();
            minimumCaptureSupportScratch.Clear(); aperturePassageScratch.Clear(); surfaceSupportScratch.Clear();
            RebuildCollectibleSpatialIndex();
            contactModifier.SetPhysicalApertureBodies(collectibleBodies);
            RefreshLivingTrafficCaptureProtection();
            contactModifier.SetContactCircle(apertureBody.position,PhysicalApertureRadius);
            Physics.SyncTransforms();
        }
    }
}
#endif
