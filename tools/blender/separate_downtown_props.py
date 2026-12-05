"""Extract owner-requested independent stalls from unchanged licensed source geometry.
Run with Blender --background --python tools/blender/separate_downtown_props.py.
No geometry is invented: only selected connected islands are retained/recentered.
Loose surrounding crates are omitted; the city places independent crate prefabs.
"""
import bpy, hashlib, json
from pathlib import Path
from mathutils import Vector
ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "UnityProject/Assets/PolarityBrawl/Art/ThirdParty/QuaterniusFantasyRTS/Original/Models"
OUTPUT = ROOT / "UnityProject/Assets/PolarityBrawl/Art/Project/DowntownExpansion/Models"
OUTPUT.mkdir(parents=True, exist_ok=True)
RECIPES = {
 "Market_FirstAge_Level1": [("Market_Canopy_Green", list(range(10))), ("Market_Canopy_Red", list(range(210,220)))],
 "Market_SecondAge_Level1": [("Market_Tile_Green", list(range(210,240))+list(range(325,330))), ("Market_Tile_Gold", list(range(290,325)))],
 "Props_Coffee shop chair": [("Cafe_Chair", list(range(6))), ("Cafe_Umbrella", [12,13])],
}
receipts=[]
for source, recipes in RECIPES.items():
 source_file = (ROOT / "UnityProject/Assets/SimplePoly City - Low Poly Assets/Models" / (source+".fbx")) if source == "Props_Coffee shop chair" else SOURCE/(source+".fbx")
 bpy.ops.object.select_all(action="SELECT"); bpy.ops.object.delete(use_global=False)
 bpy.ops.import_scene.fbx(filepath=str(source_file))
 obj=next(o for o in bpy.context.scene.objects if o.type=="MESH")
 bpy.context.view_layer.objects.active=obj
 bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
 bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="SELECT")
 bpy.ops.mesh.remove_doubles(threshold=.00001); bpy.ops.mesh.separate(type="LOOSE"); bpy.ops.object.mode_set(mode="OBJECT")
 pieces={int(o.name.rsplit(".",1)[1]) if "." in o.name else 0:o for o in bpy.context.scene.objects}
 for name,indices in recipes:
  bpy.ops.object.select_all(action="DESELECT")
  copies=[]
  for index in indices:
   original=pieces[index]; copy=original.copy(); copy.data=original.data.copy(); bpy.context.collection.objects.link(copy); copies.append(copy); copy.select_set(True)
  bpy.context.view_layer.objects.active=copies[0]; bpy.ops.object.join(); result=copies[0]; result.name=name
  vertices=[result.matrix_world@v.co for v in result.data.vertices]
  lo=Vector(tuple(min(v[i] for v in vertices) for i in range(3))); hi=Vector(tuple(max(v[i] for v in vertices) for i in range(3)))
  # Uniform normalization to 2.3m height is explicit semantic stall scale.
  target_height = 1.0 if name == "Cafe_Chair" else 2.5 if name == "Cafe_Umbrella" else 2.3
  center=Vector(((lo.x+hi.x)*.5,(lo.y+hi.y)*.5,lo.z)); factor=target_height/(hi.z-lo.z)
  world=result.matrix_world.copy();result.matrix_world.identity()
  for vertex in result.data.vertices: vertex.co=(world@vertex.co-center)*factor
  result.data.update()
  colors=[]
  for mat in result.data.materials: colors.append({"name":mat.name, "rgba":list(mat.diffuse_color)})
  output=OUTPUT/(name+".fbx")
  bpy.ops.export_scene.fbx(filepath=str(output),use_selection=True,object_types={"MESH"},add_leaf_bones=False,bake_anim=False,axis_forward="-Z",axis_up="Y",use_mesh_modifiers=False)
  receipts.append({"name":name,"source":str(source_file.relative_to(ROOT)),"sourceSha256":hashlib.sha256(source_file.read_bytes()).hexdigest(),"connectedIslandIndices":indices,"uniformScale":factor,"output":str(output.relative_to(ROOT)),"materials":colors})
  bpy.data.objects.remove(result,do_unlink=True)
(OUTPUT.parent/"SeparatedSources.json").write_text(json.dumps({"license":"Markets: CC0 Quaternius Fantasy RTS; cafe: existing project SimplePoly City licensed source","method":"Connected island extraction; structural stall and fixed tabletop contents only; surrounding loose crates omitted for separate body placement","assets":receipts},indent=2)+"\n")
print("DOWNTOWN SEPARATED",len(receipts),"independent stall meshes")
