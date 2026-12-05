#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
namespace PolarityBrawl.Runtime
{
    public sealed partial class RuntimeCollectibleBody
    {
        private int workshopCacheRevision;
        public event Action<Collision> WorkshopCollisionObserved;
        private void OnCollisionEnter(Collision collision)=>WorkshopCollisionObserved?.Invoke(collision);
        private void OnCollisionStay(Collision collision)=>WorkshopCollisionObserved?.Invoke(collision);
        public void WorkshopInvalidateAuthoring(bool changedPhysics=false)
        {
            if (Application.isPlaying && (!UnityEditor.EditorApplication.isPaused ||
                State != PolarityBrawl.Core.CaptureLifecycleState.Grounded || revealInProgress || IsTransportCarried))
                throw new InvalidOperationException("Reset to Grounded and pause before structural editing.");
            captureGeometry?.Dispose(); captureGeometry=null; colliders=null; workshopCacheRevision++;
            if (Application.isPlaying)
            {
                if(!changedPhysics)
                {
                    body.constraints=authoredConstraints;body.collisionDetectionMode=authoredCollisionDetectionMode;
                    body.interpolation=authoredInterpolation;body.useGravity=authoredUseGravity;body.isKinematic=authoredIsKinematic;
                }
                initialized=false; authoredColliderEnabled=null; InitializeIfNeeded();
            }
        }
        public void WorkshopInvalidatePose()
        {
            captureGeometry?.InvalidateWorkshopPose();
            workshopCacheRevision++;
        }
        public RigidbodyConstraints WorkshopAuthoredConstraints=>initialized?authoredConstraints:(body!=null?body:GetComponent<Rigidbody>()).constraints;
        public bool WorkshopAuthoredGravity=>initialized?authoredUseGravity:(body!=null?body:GetComponent<Rigidbody>()).useGravity;
        public bool WorkshopAuthoredKinematic=>initialized?authoredIsKinematic:(body!=null?body:GetComponent<Rigidbody>()).isKinematic;
        public int WorkshopCacheRevision=>workshopCacheRevision;
        public bool WorkshopCaptureCacheMaterialized=>captureGeometry!=null;
        public bool WorkshopColliderCacheMaterialized=>colliders!=null;
        public bool WorkshopTryCopyCaptureVertices(List<Vector3> target)
        {
            if(target==null)throw new ArgumentNullException(nameof(target));
            target.Clear();if(captureGeometry==null)return false;captureGeometry.CopyWorkshopVertices(target);return true;
        }
        public bool WorkshopTryCopySection(float surfaceY,List<Vector3> target,out float plane)
        {
            if(target==null)throw new ArgumentNullException(nameof(target));
            target.Clear();plane=surfaceY;if(captureGeometry==null)return false;
            plane=captureGeometry.CopyWorkshopSection(surfaceY,target);return true;
        }
        public bool WorkshopTryProjectedDiameter(out float value)
        {
            value=float.NaN;if(captureGeometry==null)return false;value=captureGeometry.ProjectedDiameter;return true;
        }
        public float WorkshopCopySection(float surfaceY,List<Vector3> target)=>CaptureGeometry.CopyWorkshopSection(surfaceY,target);
        public float WorkshopProjectedDiameter => CaptureGeometry.ProjectedDiameter;
        public void WorkshopCopyCaptureVertices(List<Vector3> target) => CaptureGeometry.CopyWorkshopVertices(target);
    }
}
#endif
