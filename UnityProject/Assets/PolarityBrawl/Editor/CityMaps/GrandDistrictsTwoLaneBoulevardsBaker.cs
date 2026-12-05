using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.CityMaps
{
    public static class GrandDistrictsTwoLaneBoulevardsBaker
    {
        [Serializable] private class Route { public string id, role; public float beforeRadius, afterRadius, cornerRadius, deckHalfWidth, yaw; }
        [Serializable] private class Move { public string id, sourceGuid, section; public float[] before, after, dimensions; }
        [Serializable] private class Plan { public int roots, sourceFamilies; public Route[] routes; public Move[] moves; }
        public static object Bake(string path)
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene.isDirty || scene.path != CityMapSceneCatalog.GrandDistrictsScenePath)
                throw new InvalidOperationException("Saved fourth-map Edit Mode required.");
            var plan = JsonUtility.FromJson<Plan>(File.ReadAllText(path));
            if (plan.roots != 3385 || plan.sourceFamilies != 618 || plan.routes.Length != 50 || plan.moves.Length != 366 || plan.routes.Select(r=>r.id).Distinct().Count()!=50)
                throw new InvalidOperationException("Expected frozen SPEC33 boulevard plan.");
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            Canvas.ForceUpdateCanvases(); bindings.ValidateOrThrow();
            var bodies = bindings.collectibleBodies.ToDictionary(b=>b.StableInstanceId);
            var surfaces = scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).Single(t=>t.name=="PermanentSurfaces");
            var renderers = surfaces.GetComponentsInChildren<Renderer>();
            bool Near(float a,float b)=>Mathf.Abs(a-b)<.02f;
            float Width(Renderer r)=>Mathf.Min(r.bounds.size.x,r.bounds.size.z);
            float Length(Renderer r)=>Mathf.Max(r.bounds.size.x,r.bounds.size.z);
            var roads = renderers.Where(r=>r.name=="RoadSurface" && Length(r)>600 && Near(Width(r),18)).ToArray();
            var walks = renderers.Where(r=>r.name=="SidewalkAndBridgeSupport" && Length(r)>600 && Near(Width(r),24)).ToArray();
            var junctionRoads = renderers.Where(r=>r.name=="RoadSurface" && Near(r.bounds.size.x,25) && Near(r.bounds.size.z,25) && Near(Mathf.Abs(r.bounds.center.x),137.7f) && Near(Mathf.Abs(r.bounds.center.z),137.7f)).ToArray();
            var junctionWalks = renderers.Where(r=>r.name=="SidewalkAndBridgeSupport" && Near(r.bounds.size.x,27) && Near(r.bounds.size.z,27) && Near(Mathf.Abs(r.bounds.center.x),137.7f) && Near(Mathf.Abs(r.bounds.center.z),137.7f)).ToArray();
            var fillet = surfaces.Find("ArterialCornerFillets");
            if(roads.Length!=4 || walks.Length!=4 || junctionRoads.Length!=4 || junctionWalks.Length!=4 || fillet==null || fillet.GetComponent<Collider>()!=null)
                throw new InvalidOperationException("Unexpected saved arterial surfaces.");
            var mesh = fillet.GetComponent<MeshFilter>().sharedMesh;
            if(mesh==null || mesh.vertexCount!=264 || mesh.triangles.Length!=768 || !AssetDatabase.Contains(mesh))
                throw new InvalidOperationException("Expected four saved64-segment fillets.");
            var routes = new Dictionary<GrandDistrictsTrafficZone,Vector2[]>();
            foreach(var r in plan.routes)
            {
                if(!bodies.TryGetValue(r.id,out var body))throw new InvalidOperationException("Unknown actor "+r.id);
                var agent=body.GetComponent<LivingTrafficAgent>();var zone=body.GetComponent<GrandDistrictsTrafficZone>();
                if(agent==null || zone==null || agent.Role.ToString()!=r.role || !Near(body.Body.rotation.eulerAngles.y,r.yaw) || !Near(r.deckHalfWidth,4.3f))
                    throw new InvalidOperationException("Unexpected actor "+r.id);
                var so=new SerializedObject(zone);var property=so.FindProperty("pedestrianRoute");
                if(property.arraySize!=4 || !Near(so.FindProperty("vehicleDeckHalfWidth").floatValue,8.8f))throw new InvalidOperationException("Unexpected route baseline "+r.id);
                var points=Enumerable.Range(0,4).Select(i=>property.GetArrayElementAtIndex(i).vector2Value).ToArray();
                if(points.Any(p=>!Near(Mathf.Abs(p.x),r.beforeRadius)||!Near(Mathf.Abs(p.y),r.beforeRadius)))throw new InvalidOperationException("Stale route "+r.id);
                bool person=r.role=="Person";
                if(person ? !Near(r.afterRadius,145.2f)||!Near(r.cornerRadius,0) : !(Near(r.afterRadius,136.95f)||Near(r.afterRadius,141.45f))||!Near(r.cornerRadius,r.afterRadius-113.95f))
                    throw new InvalidOperationException("Unexpected two-lane target "+r.id);
                routes.Add(zone,points.Select(p=>p*(r.afterRadius/r.beforeRadius)).ToArray());
            }
            var future=bodies.ToDictionary(p=>p.Key,p=>GrandDistrictsAuthoringPrimitives.RenderedBounds(p.Value.gameObject));
            foreach(var m in plan.moves)
            {
                if(!future.ContainsKey(m.id)||m.before==null||m.after==null||m.dimensions==null||m.before.Length!=2||m.after.Length!=2||m.dimensions.Length!=3||m.before.Concat(m.after).Concat(m.dimensions).Any(v=>!float.IsFinite(v)))throw new InvalidOperationException("Malformed move");
                var b=future[m.id];b.center=new Vector3(m.after[0],b.center.y,m.after[1]);future[m.id]=b;
            }
            string Family(RuntimeCollectibleBody b)=>b.CargoCarrier!=null?b.CargoCarrier.Carrier.StableInstanceId:b.GetComponent<LivingTrafficAgent>()!=null?b.StableInstanceId:null;
            foreach(var m in plan.moves)foreach(var p in future)
            {
                if(m.id==p.Key)continue;var a=future[m.id];var b=p.Value;var fa=Family(bodies[m.id]);var fb=Family(bodies[p.Key]);
                if(fa!=null&&fa==fb)continue;
                float gap=fa!=null&&fb!=null?.15f:.99f;
                if(m.id.StartsWith("gd-bridge-",StringComparison.Ordinal)&&p.Key.StartsWith("gd-bridge-",StringComparison.Ordinal)&&m.id.Substring(0,m.id.LastIndexOf('-'))==p.Key.Substring(0,p.Key.LastIndexOf('-')))gap=.01f;
                if(Mathf.Abs(a.center.x-b.center.x)<a.extents.x+b.extents.x+gap&&Mathf.Abs(a.center.z-b.center.z)<a.extents.z+b.extents.z+gap)
                    throw new InvalidOperationException("Future body clearance "+m.id+" / "+p.Key);
            }
            // The body helper completes identity/source/pose preflight before its first translation.
            GrandDistrictsTwoLaneBodiesBaker.Bake(path,false);
            void Resize(Renderer r,float width){var s=r.transform.localScale;if(s.x<s.y)s.x=width;else s.y=width;r.transform.localScale=s;}
            foreach(var r in roads)Resize(r,9);foreach(var r in walks)Resize(r,15);
            foreach(var r in junctionRoads.Concat(junctionWalks))
            {
                var p=r.transform.position;r.transform.position=new Vector3(Mathf.Sign(p.x)*139.2f,p.y,Mathf.Sign(p.z)*139.2f);
                var s=r.transform.localScale;float width=r.name=="RoadSurface"?9:15;s.x=width;s.y=width;r.transform.localScale=s;
            }
            foreach(var r in plan.routes)
            {
                var zone=bodies[r.id].GetComponent<GrandDistrictsTrafficZone>();zone.ConfigureRoute(routes[zone],r.role=="Vehicle"?4.3f:1.45f,r.role=="Vehicle");
                var so=new SerializedObject(zone);so.FindProperty("vehicleDeckHalfWidth").floatValue=r.deckHalfWidth;so.FindProperty("vehicleCornerRadius").floatValue=r.cornerRadius;so.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(zone);
            }
            var vertices=new List<Vector3>();var triangles=new List<int>();float y=roads[0].bounds.center.y;
            for(int q=0;q<4;q++)
            {
                int sx=q%2==0?1:-1,sz=q<2?1:-1,start=vertices.Count;
                vertices.Add(new Vector3(sx*134.7f,y,sz*134.7f));
                for(int i=0;i<=64;i++){float t=i*Mathf.PI*.5f/64;vertices.Add(new Vector3(sx*(113.95f+20.75f*Mathf.Cos(t)),y,sz*(113.95f+20.75f*Mathf.Sin(t))));}
                for(int i=0;i<64;i++){int a=start+1+i,b=start+2+i;triangles.Add(start);if(Vector3.Cross(vertices[a]-vertices[start],vertices[b]-vertices[start]).y>=0){triangles.Add(a);triangles.Add(b);}else{triangles.Add(b);triangles.Add(a);}}
            }
            mesh.Clear();mesh.SetVertices(vertices.Select(v=>fillet.InverseTransformPoint(v)).ToList());mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
            Physics.SyncTransforms();GrandDistrictsRoadMarkingsBaker.Bake(false);
            Canvas.ForceUpdateCanvases();bindings.ValidateOrThrow();AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene))throw new InvalidOperationException("Scene save failed.");
            return new{roads=4,asphaltWidth=9,sidewalkSupportWidth=15,actors=50,moved=366,filletTriangles=256,roots=bodies.Count,parcelAccessRebuildRequired=true};
        }
    }
}
