using System;
using System.IO;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    public static partial class MotionRepairRuntimeChecks
    {
        private static Camera lateVehicleGalleryCamera;
        private static void CaptureLateVehicleGallery(float elapsed)
        {
            if (!CitySmoke || CityProgress || mode != "production" || elapsed < 140f || observationCamera == null ||
                lateVehicleGalleryCamera == observationCamera ||
                Environment.GetEnvironmentVariable("PB_MOTION_LATE_VEHICLE_GALLERY") != "1") return;
            lateVehicleGalleryCamera = observationCamera;
            var position = observationCamera.transform.position;
            var rotation = observationCamera.transform.rotation;
            var orthographic = observationCamera.orthographic;
            var size = observationCamera.orthographicSize;
            var count = 0;
            const string folder = "late-vehicle-gallery";
            Directory.CreateDirectory(Path.Combine(output, folder));
            try
            {
                foreach (var actor in actors)
                {
                    if (actor.Role != LivingTrafficRole.Vehicle) continue;
                    var box = actor.GetComponent<BoxCollider>();
                    var centre = box != null ? box.bounds.center : actor.Body.position;
                    var extent = box != null ? box.bounds.extents.magnitude : 2f;
                    observationCamera.orthographic = true;
                    observationCamera.orthographicSize = Mathf.Max(7f, extent * 3f);
                    observationCamera.transform.position = centre + new Vector3(6f, 20f, 6f);
                    observationCamera.transform.LookAt(centre);
                    var file = folder + "/" + actor.StableInstanceId + "-time-" + F(elapsed) + ".png";
                    Capture(file, observationCamera, 1440, 900);
                    count++;
                    events.WriteLine("LATE_VEHICLE_GALLERY time=" + F(elapsed) + " fixedTime=" + F(Time.fixedTime) +
                        " id=" + actor.StableInstanceId + " generation=" + actor.CollectibleBody.Generation +
                        " active=" + actor.gameObject.activeInHierarchy + " eligible=" + actor.IsMotorEligible +
                        " body=" + V(actor.Body.position) + " centre=" + V(centre) +
                        " camera=" + V(observationCamera.transform.position) + " orthoSize=" + F(observationCamera.orthographicSize) +
                        " file=" + file + " scope=actual-current-scene-EditorUpdate-context screenshotDoesNotProveDynamics=True");
                }
            }
            finally
            {
                observationCamera.transform.SetPositionAndRotation(position, rotation);
                observationCamera.orthographic = orthographic;
                observationCamera.orthographicSize = size;
            }
            events.WriteLine("LATE_VEHICLE_GALLERY_COMPLETE time=" + F(elapsed) + " vehicles=" + count +
                " cameraRestored=True actorStateWrites=False plannerQueries=False");
        }

        private static void CaptureGallery(float elapsed)
        {
            CaptureLateVehicleGallery(elapsed);
            if(mode!="motor" || Environment.GetEnvironmentVariable("PB_MOTION_GALLERY")!="1" ||
                !(elapsed<4f || elapsed>=30f && elapsed<34f))return;
            var cameraPosition=observationCamera.transform.position;
            var cameraRotation=observationCamera.transform.rotation;
            var wasOrthographic=observationCamera.orthographic;
            var previousSize=observationCamera.orthographicSize;
            foreach(var actor in actors)
            {
                var person=actor.Role==LivingTrafficRole.Person;
                if(!person && Environment.GetEnvironmentVariable("PB_MOTION_GALLERY_PEOPLE")=="1")continue;
                var front=actor.MotionRig.WorldPlanarForward(actor.Body.rotation);
                var right=Vector3.Cross(Vector3.up,front);
                var box=actor.GetComponent<BoxCollider>();
                var centre=box.bounds.center;
                var extent=box.bounds.extents.magnitude;
                foreach(var side in person?new[]{"side","front"}:new[]{"vehicle"})
                {
                    var folder="gallery/"+actor.StableInstanceId+"/"+side;
                    Directory.CreateDirectory(Path.Combine(output,folder));
                    observationCamera.orthographic=true;
                    observationCamera.orthographicSize=person?1.35f:Mathf.Max(1.4f,extent*1.2f);
                    var offset=person ? (side=="side"?right*5f:front*5f)+Vector3.up*.25f : right*5f+front*6f+Vector3.up*3f;
                    observationCamera.transform.position=centre+offset;
                    observationCamera.transform.LookAt(centre);
                    Capture(folder+"/frame-"+frame.ToString("D5")+".jpg",observationCamera,720,450);
                }
            }
            observationCamera.transform.SetPositionAndRotation(cameraPosition,cameraRotation);
            observationCamera.orthographic=wasOrthographic;
            observationCamera.orthographicSize=previousSize;
            events.WriteLine("GALLERY_FRAME frame="+frame+" time="+F(elapsed)+" sourceActorCount="+actors.Length+" peopleSideAndFront=true runtime_unmodified=true");
        }
    }
}
