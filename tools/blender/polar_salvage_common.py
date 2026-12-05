"""Shared Blender production kit for POLARITY BRAWL / POLAR SALVAGE FOUNDRY.

The module deliberately uses only Blender's bundled Python API.  Every production
asset imports this file so camera, palette, bevels, naming and export rules stay
identical across agents and rebuilds.
"""

from __future__ import annotations

import json
import math
from pathlib import Path
from typing import Iterable, Sequence

import bpy
from mathutils import Vector


PROJECT_ID = "WEB-002"
THEME_ID = "POLAR_SALVAGE_FOUNDRY"
KIT_VERSION = "1.0.0"
STYLE_ANCHOR_SHA256 = "c6a1cb48e847c5417b510f02efa0d50e300b49f15dd3bd535b39ee6b859ae205"
BLENDER_UNITS_PER_GAMEPLAY_UNIT = 1.0
NOMINAL_PIXELS_PER_UNIT = 128
CAMERA_YAW_DEGREES = 45.0
CAMERA_ELEVATION_DEGREES = 35.0

PALETTE = {
    "PB_MAT_ICE_WHITE": {
        "base": (0.716, 0.799, 0.847, 1.0),
        "metallic": 0.28,
        "roughness": 0.72,
    },
    "PB_MAT_STEEL_BLUE": {
        "base": (0.156, 0.242, 0.310, 1.0),
        "metallic": 0.44,
        "roughness": 0.68,
    },
    "PB_MAT_GRAPHITE": {
        "base": (0.019, 0.032, 0.047, 1.0),
        "metallic": 0.18,
        "roughness": 0.82,
    },
    "PB_MAT_FROST": {
        "base": (0.823, 0.930, 0.956, 1.0),
        "metallic": 0.0,
        "roughness": 0.90,
    },
    "PB_MAT_CYAN_EMISSIVE": {
        "base": (0.578, 0.930, 1.0, 1.0),
        "metallic": 0.08,
        "roughness": 0.45,
        "emission": (0.162, 0.708, 0.847, 1.0),
        "emission_strength": 2.0,
    },
    "PB_MAT_AMBER_EMISSIVE": {
        "base": (1.0, 0.753, 0.356, 1.0),
        "metallic": 0.06,
        "roughness": 0.48,
        "emission": (0.888, 0.468, 0.100, 1.0),
        "emission_strength": 2.2,
    },
    "PB_MAT_CORAL_EMISSIVE": {
        "base": (1.0, 0.254, 0.168, 1.0),
        "metallic": 0.06,
        "roughness": 0.48,
        "emission": (1.0, 0.180, 0.090, 1.0),
        "emission_strength": 2.0,
    },
    "PB_MAT_SHADOW": {
        "base": (0.006, 0.012, 0.024, 0.20),
        "metallic": 0.0,
        "roughness": 1.0,
        "alpha": 0.20,
    },
}


def project_root_from_script(script_file: str) -> Path:
    """Resolve the workspace root from any script inside tools/blender."""
    return Path(script_file).resolve().parents[2]


def ensure_directory(path: Path) -> Path:
    path.mkdir(parents=True, exist_ok=True)
    return path


def clear_scene() -> None:
    if bpy.context.object is not None:
        bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.object.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for collection in list(bpy.data.collections):
        if collection.name != "Collection":
            bpy.data.collections.remove(collection)
    for datablocks in (bpy.data.meshes, bpy.data.curves, bpy.data.cameras, bpy.data.lights):
        for datablock in list(datablocks):
            if datablock.users == 0:
                datablocks.remove(datablock)


def configure_scene(render_size: int = 512, transparent: bool = True) -> bpy.types.Scene:
    scene = bpy.context.scene
    scene["pb_project_id"] = PROJECT_ID
    scene["pb_theme_id"] = THEME_ID
    scene["pb_kit_version"] = KIT_VERSION
    scene["pb_style_anchor_sha256"] = STYLE_ANCHOR_SHA256
    scene["pb_camera_yaw_degrees"] = CAMERA_YAW_DEGREES
    scene["pb_camera_elevation_degrees"] = CAMERA_ELEVATION_DEGREES
    scene["pb_nominal_pixels_per_unit"] = NOMINAL_PIXELS_PER_UNIT
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    # Blender 5.2 exposes the Eevee engine as BLENDER_EEVEE.  Older 4.x
    # installations used BLENDER_EEVEE_NEXT, so select from the live enum.
    engine_items = {
        item.identifier
        for item in scene.bl_rna.properties["render"].fixed_type.properties["engine"].enum_items
    }
    scene.render.engine = "BLENDER_EEVEE" if "BLENDER_EEVEE" in engine_items else "BLENDER_EEVEE_NEXT"
    if hasattr(scene, "eevee"):
        scene.eevee.taa_render_samples = 64
        scene.eevee.taa_samples = 64
        scene.eevee.use_shadows = True
        scene.eevee.shadow_ray_count = 3
        scene.eevee.shadow_step_count = 4
    scene.render.resolution_x = render_size
    scene.render.resolution_y = render_size
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.render.film_transparent = transparent
    scene.render.use_file_extension = True
    scene.render.image_settings.color_management = "FOLLOW_SCENE"
    try:
        scene.view_settings.look = "AgX - Medium High Contrast"
    except TypeError:
        scene.view_settings.look = "AgX - Medium High Contrast"
    scene.world.use_nodes = True
    background = scene.world.node_tree.nodes.get("Background")
    if background is not None:
        background.inputs["Color"].default_value = (0.386, 0.515, 0.630, 1.0)
        background.inputs["Strength"].default_value = 0.55
    configure_compositor_glow(enabled=not transparent)
    return scene


def configure_compositor_glow(enabled: bool) -> None:
    """Use restrained review-only bloom; runtime RGBA exports keep exact alpha."""
    scene = bpy.context.scene
    scene.use_nodes = enabled
    if not enabled:
        scene.compositing_node_group = None
        return
    tree = bpy.data.node_groups.get("PB_REVIEW_COMPOSITOR")
    if tree is not None:
        bpy.data.node_groups.remove(tree, do_unlink=True)
    tree = bpy.data.node_groups.new("PB_REVIEW_COMPOSITOR", "CompositorNodeTree")
    scene.compositing_node_group = tree
    tree.interface.new_socket(name="Image", in_out="OUTPUT", socket_type="NodeSocketColor")
    render_layers = tree.nodes.new("CompositorNodeRLayers")
    glare = tree.nodes.new("CompositorNodeGlare")
    # Blender 5.2 moved glare options from RNA properties to node sockets.
    glare.inputs["Type"].default_value = "Fog Glow"
    glare.inputs["Quality"].default_value = "High"
    glare.inputs["Threshold"].default_value = 0.65
    glare.inputs["Strength"].default_value = 0.24
    glare.inputs["Size"].default_value = 0.62
    composite = tree.nodes.new("NodeGroupOutput")
    tree.links.new(render_layers.outputs["Image"], glare.inputs["Image"])
    tree.links.new(glare.outputs["Image"], composite.inputs["Image"])


def get_or_create_collection(name: str, parent: bpy.types.Collection | None = None) -> bpy.types.Collection:
    collection = bpy.data.collections.get(name)
    if collection is None:
        collection = bpy.data.collections.new(name)
        (parent or bpy.context.scene.collection).children.link(collection)
    return collection


def move_to_collection(obj: bpy.types.Object, collection: bpy.types.Collection) -> bpy.types.Object:
    for current in list(obj.users_collection):
        current.objects.unlink(obj)
    collection.objects.link(obj)
    return obj


def build_material_library() -> dict[str, bpy.types.Material]:
    result: dict[str, bpy.types.Material] = {}
    for name, definition in PALETTE.items():
        material = bpy.data.materials.get(name) or bpy.data.materials.new(name=name)
        material.use_fake_user = True
        material.use_nodes = True
        material.diffuse_color = definition["base"]
        nodes = material.node_tree.nodes
        principled = nodes.get("Principled BSDF")
        if principled is None:
            principled = nodes.new("ShaderNodeBsdfPrincipled")
        principled.inputs["Base Color"].default_value = definition["base"]
        principled.inputs["Metallic"].default_value = definition["metallic"]
        principled.inputs["Roughness"].default_value = definition["roughness"]
        emission_input = principled.inputs.get("Emission Color") or principled.inputs.get("Emission")
        if emission_input is not None:
            emission_input.default_value = definition.get("emission", (0.0, 0.0, 0.0, 1.0))
        strength_input = principled.inputs.get("Emission Strength")
        if strength_input is not None:
            strength_input.default_value = definition.get("emission_strength", 0.0)
        alpha = definition.get("alpha", definition["base"][3])
        principled.inputs["Alpha"].default_value = alpha
        material.diffuse_color = (*definition["base"][:3], alpha)
        if alpha < 1.0 and hasattr(material, "surface_render_method"):
            material.surface_render_method = "DITHERED"
        material["pb_material_zone"] = name.removeprefix("PB_MAT_")
        result[name] = material
    return result


def assign_material(obj: bpy.types.Object, material: bpy.types.Material) -> bpy.types.Object:
    if obj.data is not None and hasattr(obj.data, "materials"):
        obj.data.materials.clear()
        obj.data.materials.append(material)
    return obj


def _apply_bevel(obj: bpy.types.Object, width: float, segments: int = 2) -> None:
    if width <= 0.0:
        return
    modifier = obj.modifiers.new(name="PB_WIDE_BEVEL", type="BEVEL")
    modifier.width = width
    modifier.segments = segments
    modifier.limit_method = "ANGLE"
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.modifier_apply(modifier=modifier.name)


def _finish_mesh_object(
    obj: bpy.types.Object,
    collection: bpy.types.Collection,
    material: bpy.types.Material,
    bevel: float,
    smooth: bool = False,
) -> bpy.types.Object:
    move_to_collection(obj, collection)
    assign_material(obj, material)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    _apply_bevel(obj, bevel)
    if smooth:
        for polygon in obj.data.polygons:
            polygon.use_smooth = True
    obj["pb_generated"] = True
    return obj


def add_beveled_box(
    name: str,
    dimensions: Sequence[float],
    location: Sequence[float],
    material: bpy.types.Material,
    collection: bpy.types.Collection,
    bevel: float = 0.06,
    rotation: Sequence[float] = (0.0, 0.0, 0.0),
) -> bpy.types.Object:
    bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = dimensions
    return _finish_mesh_object(obj, collection, material, bevel)


def add_beveled_cylinder(
    name: str,
    radius: float,
    depth: float,
    location: Sequence[float],
    material: bpy.types.Material,
    collection: bpy.types.Collection,
    bevel: float = 0.04,
    vertices: int = 16,
    rotation: Sequence[float] = (0.0, 0.0, 0.0),
    smooth: bool = True,
) -> bpy.types.Object:
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=vertices,
        radius=radius,
        depth=depth,
        location=location,
        rotation=rotation,
    )
    obj = bpy.context.object
    obj.name = name
    return _finish_mesh_object(obj, collection, material, bevel, smooth)


def add_torus(
    name: str,
    major_radius: float,
    minor_radius: float,
    location: Sequence[float],
    material: bpy.types.Material,
    collection: bpy.types.Collection,
    major_segments: int = 40,
    minor_segments: int = 8,
    rotation: Sequence[float] = (0.0, 0.0, 0.0),
) -> bpy.types.Object:
    bpy.ops.mesh.primitive_torus_add(
        align="WORLD",
        major_segments=major_segments,
        minor_segments=minor_segments,
        location=location,
        rotation=rotation,
        major_radius=major_radius,
        minor_radius=minor_radius,
    )
    obj = bpy.context.object
    obj.name = name
    return _finish_mesh_object(obj, collection, material, 0.0, True)


def add_ring_segment(
    name: str,
    inner_radius: float,
    outer_radius: float,
    depth: float,
    start_degrees: float,
    end_degrees: float,
    location: Sequence[float],
    material: bpy.types.Material,
    collection: bpy.types.Collection,
    bevel: float = 0.035,
    segments: int = 18,
    rotation_z_degrees: float = 0.0,
) -> bpy.types.Object:
    if end_degrees <= start_degrees:
        raise ValueError("Ring segment end angle must exceed start angle")
    half_depth = depth * 0.5
    vertices: list[tuple[float, float, float]] = []
    for z in (-half_depth, half_depth):
        for index in range(segments + 1):
            angle = math.radians(start_degrees + (end_degrees - start_degrees) * index / segments)
            vertices.append((outer_radius * math.cos(angle), outer_radius * math.sin(angle), z))
            vertices.append((inner_radius * math.cos(angle), inner_radius * math.sin(angle), z))
    stride = (segments + 1) * 2
    faces: list[tuple[int, ...]] = []
    for index in range(segments):
        lower = index * 2
        upper = stride + lower
        faces.extend(
            [
                (lower, lower + 2, lower + 3, lower + 1),
                (upper, upper + 1, upper + 3, upper + 2),
                (lower, upper, upper + 2, lower + 2),
                (lower + 1, lower + 3, upper + 3, upper + 1),
            ]
        )
    faces.append((0, 1, stride + 1, stride))
    last = segments * 2
    faces.append((last, stride + last, stride + last + 1, last + 1))
    mesh = bpy.data.meshes.new(f"{name}_MESH")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler.z = math.radians(rotation_z_degrees)
    return _finish_mesh_object(obj, collection, material, bevel, False)


def add_contact_shadow(
    name: str,
    radius_x: float,
    radius_y: float,
    location: Sequence[float],
    material: bpy.types.Material,
    collection: bpy.types.Collection,
) -> bpy.types.Object:
    bpy.ops.mesh.primitive_uv_sphere_add(segments=32, ring_count=8, location=location)
    obj = bpy.context.object
    obj.name = name
    obj.scale = (radius_x, radius_y, 0.012)
    return _finish_mesh_object(obj, collection, material, 0.0, True)


def look_at(obj: bpy.types.Object, target: Sequence[float]) -> None:
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def setup_camera(
    target: Sequence[float] = (0.0, 0.0, 0.35),
    ortho_scale: float = 4.0,
    name: str = "PB_CAMERA_ORTHO_35_45",
) -> bpy.types.Object:
    yaw = math.radians(CAMERA_YAW_DEGREES)
    elevation = math.radians(CAMERA_ELEVATION_DEGREES)
    horizontal_distance = 10.0
    location = (
        horizontal_distance * math.cos(yaw),
        -horizontal_distance * math.sin(yaw),
        horizontal_distance * math.tan(elevation) + target[2],
    )
    camera_data = bpy.data.cameras.new(name)
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = ortho_scale
    camera_data.lens = 50.0
    camera = bpy.data.objects.new(name, camera_data)
    bpy.context.scene.collection.objects.link(camera)
    camera.location = location
    look_at(camera, target)
    camera["pb_camera_yaw_degrees"] = CAMERA_YAW_DEGREES
    camera["pb_camera_elevation_degrees"] = CAMERA_ELEVATION_DEGREES
    bpy.context.scene.camera = camera
    return camera


def _add_area_light(
    name: str,
    location: Sequence[float],
    color: Sequence[float],
    energy: float,
    size: float,
    target: Sequence[float],
) -> bpy.types.Object:
    data = bpy.data.lights.new(name=name, type="AREA")
    data.color = color
    data.energy = energy
    data.shape = "DISK"
    data.size = size
    light = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(light)
    light.location = location
    look_at(light, target)
    return light


def setup_lighting(target: Sequence[float] = (0.0, 0.0, 0.3)) -> list[bpy.types.Object]:
    lights = [
        _add_area_light(
            "PB_KEY_COLD",
            (-6.0, -8.0, 10.0),
            (0.694, 0.880, 1.0),
            900.0,
            7.0,
            target,
        ),
        _add_area_light(
            "PB_FILL_COLD",
            (7.0, 2.0, 6.0),
            (0.347, 0.468, 0.591),
            350.0,
            6.0,
            target,
        ),
    ]
    return lights


def hide_all_asset_collections(except_collection: bpy.types.Collection | None = None) -> None:
    for collection in bpy.data.collections:
        if collection.name.startswith("PB_ASSET_"):
            visible = collection == except_collection
            collection.hide_render = not visible
            collection.hide_viewport = not visible


def render_still(output_path: Path, render_size: int | None = None) -> Path:
    ensure_directory(output_path.parent)
    scene = bpy.context.scene
    if render_size is not None:
        scene.render.resolution_x = render_size
        scene.render.resolution_y = render_size
    scene.render.filepath = str(output_path)
    bpy.ops.render.render(write_still=True)
    return output_path


def select_collection_objects(collection: bpy.types.Collection) -> None:
    bpy.ops.object.select_all(action="DESELECT")
    for obj in collection.all_objects:
        if obj.type in {"MESH", "CURVE", "EMPTY"}:
            obj.select_set(True)


def export_collection_glb(collection: bpy.types.Collection, output_path: Path) -> Path:
    ensure_directory(output_path.parent)
    select_collection_objects(collection)
    bpy.ops.export_scene.gltf(
        filepath=str(output_path),
        export_format="GLB",
        use_selection=True,
        export_apply=True,
        export_yup=True,
        export_materials="EXPORT",
        export_cameras=False,
        export_lights=False,
    )
    return output_path


def write_json(path: Path, payload: object) -> Path:
    ensure_directory(path.parent)
    path.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return path


def save_blend(path: Path) -> Path:
    ensure_directory(path.parent)
    bpy.ops.wm.save_as_mainfile(filepath=str(path), check_existing=False)
    return path


def object_bounds(objects: Iterable[bpy.types.Object]) -> dict[str, list[float]]:
    points: list[Vector] = []
    for obj in objects:
        if obj.type not in {"MESH", "CURVE"}:
            continue
        points.extend(obj.matrix_world @ Vector(corner) for corner in obj.bound_box)
    if not points:
        return {"min": [0.0, 0.0, 0.0], "max": [0.0, 0.0, 0.0]}
    mins = [min(point[index] for point in points) for index in range(3)]
    maxs = [max(point[index] for point in points) for index in range(3)]
    return {
        "min": [round(value, 5) for value in mins],
        "max": [round(value, 5) for value in maxs],
    }


def tag_asset_collection(
    collection: bpy.types.Collection,
    family_id: str,
    selected_variant: str,
    logical_footprint: str,
) -> None:
    collection["pb_family_id"] = family_id
    collection["pb_selected_variant"] = selected_variant
    collection["pb_style_anchor_sha256"] = STYLE_ANCHOR_SHA256
    collection["pb_logical_footprint"] = logical_footprint
    collection["pb_pipeline_status"] = "BLENDER_SOURCE_READY"
