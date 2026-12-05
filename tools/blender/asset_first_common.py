"""Independent V2 Blender kit for the asset-first POLAR SALVAGE pilot.

This module does not import or append anything from the rejected Blender v1 branch.
It owns a fresh scene, material, camera, donor-import, and geometry-normalization path.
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
PIPELINE_ID = "ASSET_FIRST_UNIFIED_STYLE_V2"
STYLE_ANCHOR_SHA256 = "c6a1cb48e847c5417b510f02efa0d50e300b49f15dd3bd535b39ee6b859ae205"
CAMERA_YAW_DEGREES = 45.0
CAMERA_ELEVATION_DEGREES = 35.0
CAMERA_VECTOR = (0.579228, -0.579228, 0.573576)


PALETTE = {
    "PB2_ICE_WHITE": {
        "base": (0.716, 0.799, 0.847, 1.0),
        "metallic": 0.28,
        "roughness": 0.64,
    },
    "PB2_STEEL_BLUE": {
        "base": (0.156, 0.242, 0.310, 1.0),
        "metallic": 0.44,
        "roughness": 0.58,
    },
    "PB2_STEEL_MID": {
        "base": (0.270, 0.375, 0.455, 1.0),
        "metallic": 0.38,
        "roughness": 0.61,
    },
    "PB2_GRAPHITE": {
        "base": (0.019, 0.032, 0.047, 1.0),
        "metallic": 0.20,
        "roughness": 0.78,
    },
    "PB2_FROST": {
        "base": (0.823, 0.930, 0.956, 1.0),
        "metallic": 0.0,
        "roughness": 0.88,
    },
    "PB2_CYAN": {
        "base": (0.080, 0.560, 0.880, 1.0),
        "metallic": 0.08,
        "roughness": 0.36,
        "emission": (0.035, 0.420, 0.780, 1.0),
        "emission_strength": 2.4,
    },
    "PB2_AMBER": {
        "base": (1.0, 0.430, 0.070, 1.0),
        "metallic": 0.06,
        "roughness": 0.39,
        "emission": (0.920, 0.260, 0.025, 1.0),
        "emission_strength": 2.5,
    },
    "PB2_CORAL": {
        "base": (1.0, 0.105, 0.035, 1.0),
        "metallic": 0.06,
        "roughness": 0.40,
        "emission": (1.0, 0.045, 0.010, 1.0),
        "emission_strength": 2.3,
    },
    "PB2_FLOOR": {
        "base": (0.105, 0.165, 0.225, 1.0),
        "metallic": 0.31,
        "roughness": 0.72,
    },
    "PB2_SNOW_SHADOW": {
        "base": (0.040, 0.073, 0.105, 1.0),
        "metallic": 0.0,
        "roughness": 1.0,
    },
}


def project_root(script_file: str) -> Path:
    return Path(script_file).resolve().parents[2]


def clear_scene() -> None:
    if bpy.context.object is not None and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for collection in list(bpy.data.collections):
        if collection.name != "Collection":
            bpy.data.collections.remove(collection)
    for datablocks in (
        bpy.data.meshes,
        bpy.data.curves,
        bpy.data.cameras,
        bpy.data.lights,
        bpy.data.materials,
    ):
        for datablock in list(datablocks):
            if datablock.users == 0:
                datablocks.remove(datablock)


def configure_scene(
    width: int,
    height: int,
    *,
    transparent: bool,
    glow: bool,
    samples: int = 64,
) -> bpy.types.Scene:
    scene = bpy.context.scene
    scene["pb_project_id"] = PROJECT_ID
    scene["pb_theme_id"] = THEME_ID
    scene["pb_pipeline_id"] = PIPELINE_ID
    scene["pb_style_anchor_sha256"] = STYLE_ANCHOR_SHA256
    scene["pb_rejected_blender_v1_used"] = False
    scene["pb_nominal_pixels_per_unit"] = 128
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.render.image_settings.color_management = "FOLLOW_SCENE"
    scene.render.film_transparent = transparent
    scene.render.use_file_extension = True
    scene.render.engine = "BLENDER_EEVEE"
    if hasattr(scene, "eevee"):
        scene.eevee.taa_render_samples = samples
        scene.eevee.taa_samples = samples
        scene.eevee.use_shadows = True
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.view_settings.exposure = 0.0
    scene.view_settings.gamma = 1.0
    scene.world.use_nodes = True
    background = scene.world.node_tree.nodes.get("Background")
    if background is not None:
        background.inputs["Color"].default_value = (0.120, 0.210, 0.300, 1.0)
        background.inputs["Strength"].default_value = 0.46
    configure_glow(glow and not transparent)
    return scene


def configure_glow(enabled: bool) -> None:
    scene = bpy.context.scene
    scene.use_nodes = enabled
    if not enabled:
        scene.compositing_node_group = None
        return
    previous = bpy.data.node_groups.get("PB2_REVIEW_COMPOSITOR")
    if previous is not None:
        bpy.data.node_groups.remove(previous, do_unlink=True)
    tree = bpy.data.node_groups.new("PB2_REVIEW_COMPOSITOR", "CompositorNodeTree")
    scene.compositing_node_group = tree
    tree.interface.new_socket(name="Image", in_out="OUTPUT", socket_type="NodeSocketColor")
    render_layers = tree.nodes.new("CompositorNodeRLayers")
    glare = tree.nodes.new("CompositorNodeGlare")
    glare.inputs["Type"].default_value = "Fog Glow"
    glare.inputs["Quality"].default_value = "High"
    glare.inputs["Threshold"].default_value = 0.85
    glare.inputs["Strength"].default_value = 0.18
    glare.inputs["Size"].default_value = 0.55
    composite = tree.nodes.new("NodeGroupOutput")
    tree.links.new(render_layers.outputs["Image"], glare.inputs["Image"])
    tree.links.new(glare.outputs["Image"], composite.inputs["Image"])


def create_materials() -> dict[str, bpy.types.Material]:
    materials: dict[str, bpy.types.Material] = {}
    for name, definition in PALETTE.items():
        material = bpy.data.materials.new(name=name)
        material.use_nodes = True
        material.diffuse_color = definition["base"]
        material["pb_pipeline_id"] = PIPELINE_ID
        nodes = material.node_tree.nodes
        principled = nodes.get("Principled BSDF")
        principled.inputs["Base Color"].default_value = definition["base"]
        principled.inputs["Metallic"].default_value = definition["metallic"]
        principled.inputs["Roughness"].default_value = definition["roughness"]
        emission = principled.inputs.get("Emission Color") or principled.inputs.get("Emission")
        if emission is not None:
            emission.default_value = definition.get("emission", (0.0, 0.0, 0.0, 1.0))
        strength = principled.inputs.get("Emission Strength")
        if strength is not None:
            strength.default_value = definition.get("emission_strength", 0.0)
        materials[name] = material
    return materials


def collection(name: str, parent: bpy.types.Collection | None = None) -> bpy.types.Collection:
    result = bpy.data.collections.get(name)
    if result is None:
        result = bpy.data.collections.new(name)
        (parent or bpy.context.scene.collection).children.link(result)
    return result


def move_to_collection(obj: bpy.types.Object, target: bpy.types.Collection) -> bpy.types.Object:
    for owner in list(obj.users_collection):
        owner.objects.unlink(obj)
    target.objects.link(obj)
    return obj


def assign_material(obj: bpy.types.Object, material: bpy.types.Material) -> None:
    if obj.data is None or not hasattr(obj.data, "materials"):
        return
    obj.data.materials.clear()
    obj.data.materials.append(material)
    for polygon in obj.data.polygons:
        polygon.material_index = 0


def apply_bevel(obj: bpy.types.Object, width: float, segments: int = 3) -> None:
    if obj.type != "MESH":
        return
    # Persist the unification contract after the modifier is applied.  The
    # resulting mesh no longer exposes modifier settings, so these properties
    # let the final .blend be audited instead of trusting the build script.
    obj["pb_bevel_width_m"] = float(width)
    obj["pb_bevel_segments"] = int(segments if width > 0.0 else 0)
    obj["pb_bevel_angle_degrees"] = 28.0 if width > 0.0 else 0.0
    if width <= 0.0:
        return
    modifier = obj.modifiers.new("PB2_UNIFY_BEVEL", "BEVEL")
    modifier.width = width
    modifier.segments = segments
    modifier.limit_method = "ANGLE"
    modifier.angle_limit = math.radians(28.0)
    modifier.affect = "EDGES"
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.modifier_apply(modifier=modifier.name)


def finish_mesh(
    obj: bpy.types.Object,
    target: bpy.types.Collection,
    material: bpy.types.Material,
    *,
    bevel: float = 0.0,
    smooth: bool = False,
) -> bpy.types.Object:
    move_to_collection(obj, target)
    assign_material(obj, material)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    apply_bevel(obj, bevel)
    if smooth:
        for polygon in obj.data.polygons:
            polygon.use_smooth = True
    obj["pb_pipeline_id"] = PIPELINE_ID
    obj["pb_original_geometry"] = True
    obj["pb_scale_applied"] = True
    return obj


def add_box(
    name: str,
    dimensions: Sequence[float],
    location: Sequence[float],
    material: bpy.types.Material,
    target: bpy.types.Collection,
    *,
    bevel: float = 0.05,
    rotation: Sequence[float] = (0.0, 0.0, 0.0),
) -> bpy.types.Object:
    bpy.ops.mesh.primitive_cube_add(location=location, rotation=rotation)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = dimensions
    return finish_mesh(obj, target, material, bevel=bevel)


def add_cylinder(
    name: str,
    radius: float,
    depth: float,
    location: Sequence[float],
    material: bpy.types.Material,
    target: bpy.types.Collection,
    *,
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
    return finish_mesh(obj, target, material, bevel=bevel, smooth=smooth)


def add_torus(
    name: str,
    major_radius: float,
    minor_radius: float,
    location: Sequence[float],
    material: bpy.types.Material,
    target: bpy.types.Collection,
    *,
    major_segments: int = 48,
    minor_segments: int = 10,
    rotation: Sequence[float] = (0.0, 0.0, 0.0),
) -> bpy.types.Object:
    bpy.ops.mesh.primitive_torus_add(
        major_radius=major_radius,
        minor_radius=minor_radius,
        major_segments=major_segments,
        minor_segments=minor_segments,
        location=location,
        rotation=rotation,
    )
    obj = bpy.context.object
    obj.name = name
    return finish_mesh(obj, target, material, smooth=True)


def add_extruded_polygon(
    name: str,
    points: Sequence[tuple[float, float]],
    depth: float,
    location: Sequence[float],
    material: bpy.types.Material,
    target: bpy.types.Collection,
    *,
    bevel: float = 0.03,
    rotation_z: float = 0.0,
) -> bpy.types.Object:
    count = len(points)
    lower = [(x, y, -depth * 0.5) for x, y in points]
    upper = [(x, y, depth * 0.5) for x, y in points]
    vertices = lower + upper
    faces: list[tuple[int, ...]] = []
    faces.append(tuple(range(count - 1, -1, -1)))
    faces.append(tuple(range(count, count * 2)))
    for index in range(count):
        nxt = (index + 1) % count
        faces.append((index, nxt, count + nxt, count + index))
    mesh = bpy.data.meshes.new(f"{name}_MESH")
    mesh.from_pydata(vertices, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    obj.location = location
    obj.rotation_euler[2] = rotation_z
    target.objects.link(obj)
    return finish_mesh(obj, target, material, bevel=bevel)


def add_ring_segment(
    name: str,
    inner_radius: float,
    outer_radius: float,
    depth: float,
    start_degrees: float,
    end_degrees: float,
    location: Sequence[float],
    material: bpy.types.Material,
    target: bpy.types.Collection,
    *,
    bevel: float = 0.035,
    segments: int = 28,
    rotation_z_degrees: float = 0.0,
) -> bpy.types.Object:
    half = depth * 0.5
    angles = [
        math.radians(start_degrees + (end_degrees - start_degrees) * i / segments)
        for i in range(segments + 1)
    ]
    points = []
    for z in (-half, half):
        for angle in angles:
            points.append((outer_radius * math.cos(angle), outer_radius * math.sin(angle), z))
            points.append((inner_radius * math.cos(angle), inner_radius * math.sin(angle), z))
    stride = (segments + 1) * 2
    faces: list[tuple[int, ...]] = []
    for index in range(segments):
        lo = index * 2
        hi = stride + lo
        faces.extend(
            [
                (lo, lo + 2, lo + 3, lo + 1),
                (hi, hi + 1, hi + 3, hi + 2),
                (lo, hi, hi + 2, lo + 2),
                (lo + 1, lo + 3, hi + 3, hi + 1),
            ]
        )
    faces.append((0, 1, stride + 1, stride))
    end = segments * 2
    faces.append((end, stride + end, stride + end + 1, end + 1))
    mesh = bpy.data.meshes.new(f"{name}_MESH")
    mesh.from_pydata(points, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    obj.location = location
    obj.rotation_euler[2] = math.radians(rotation_z_degrees)
    target.objects.link(obj)
    return finish_mesh(obj, target, material, bevel=bevel)


def object_bounds(objects: Iterable[bpy.types.Object]) -> tuple[Vector, Vector]:
    points: list[Vector] = []
    for obj in objects:
        if obj.type not in {"MESH", "CURVE"}:
            continue
        points.extend(obj.matrix_world @ Vector(corner) for corner in obj.bound_box)
    if not points:
        return Vector((0.0, 0.0, 0.0)), Vector((0.0, 0.0, 0.0))
    low = Vector(tuple(min(point[i] for point in points) for i in range(3)))
    high = Vector(tuple(max(point[i] for point in points) for i in range(3)))
    return low, high


def import_obj_normalized(
    path: Path,
    name: str,
    dimensions: Sequence[float],
    location: Sequence[float],
    material: bpy.types.Material,
    target: bpy.types.Collection,
    *,
    ecosystem: str,
    tier: str,
    bevel: float,
) -> bpy.types.Object:
    before = set(bpy.data.objects)
    bpy.ops.wm.obj_import(
        filepath=str(path),
        forward_axis="NEGATIVE_Z",
        up_axis="Y",
    )
    imported = [obj for obj in bpy.data.objects if obj not in before and obj.type == "MESH"]
    if not imported:
        raise RuntimeError(f"OBJ import created no mesh: {path}")
    bpy.ops.object.select_all(action="DESELECT")
    for obj in imported:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = imported[0]
    if len(imported) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = name
    # OBJ imports carry a +90-degree axis-conversion rotation. Bake it before
    # scaling from world-space bounds, otherwise local scale axes can magnify a
    # near-zero plane dimension by several orders of magnitude.
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    low, high = object_bounds([obj])
    current = high - low
    zero_threshold = max(current) * 1e-4
    scale = [
        dimensions[i] / current[i] if current[i] > zero_threshold else 1.0
        for i in range(3)
    ]
    obj.scale = scale
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    low, high = object_bounds([obj])
    center = (low + high) * 0.5
    obj.location += Vector(
        (
            location[0] - center.x,
            location[1] - center.y,
            location[2] - low.z,
        )
    )
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.origin_set(type="ORIGIN_GEOMETRY", center="BOUNDS")
    move_to_collection(obj, target)
    assign_material(obj, material)
    apply_bevel(obj, bevel, segments=2)
    obj["pb_pipeline_id"] = PIPELINE_ID
    obj["pb_original_geometry"] = False
    obj["pb_scale_applied"] = True
    obj["pb_donor_ecosystem"] = ecosystem
    obj["pb_donor_tier"] = tier
    obj["pb_donor_source_file"] = path.as_posix()
    return obj


def look_at(obj: bpy.types.Object, target: Sequence[float]) -> None:
    direction = Vector(target) - obj.location
    obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def setup_camera(
    target: Sequence[float],
    ortho_scale: float,
    *,
    name: str = "PB2_CAMERA_ORTHO_35_45",
) -> bpy.types.Object:
    distance = 22.0
    camera_data = bpy.data.cameras.new(name)
    camera_data.type = "ORTHO"
    camera_data.ortho_scale = ortho_scale
    camera_data.clip_start = 0.01
    camera_data.clip_end = 100.0
    camera = bpy.data.objects.new(name, camera_data)
    bpy.context.scene.collection.objects.link(camera)
    camera.location = (
        target[0] + CAMERA_VECTOR[0] * distance,
        target[1] + CAMERA_VECTOR[1] * distance,
        target[2] + CAMERA_VECTOR[2] * distance,
    )
    look_at(camera, target)
    camera["pb_camera_yaw_degrees"] = CAMERA_YAW_DEGREES
    camera["pb_camera_elevation_degrees"] = CAMERA_ELEVATION_DEGREES
    bpy.context.scene.camera = camera
    return camera


def _area_light(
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


def setup_lighting(target: Sequence[float], *, large_scene: bool = False) -> list[bpy.types.Object]:
    multiplier = 1.7 if large_scene else 1.0
    return [
        _area_light(
            "PB2_KEY_COLD",
            (-7.0, -9.0, 12.0),
            (0.694, 0.880, 1.0),
            1100.0 * multiplier,
            8.0 if large_scene else 6.0,
            target,
        ),
        _area_light(
            "PB2_FILL_COLD",
            (8.0, 3.0, 8.0),
            (0.347, 0.468, 0.591),
            480.0 * multiplier,
            7.0 if large_scene else 5.0,
            target,
        ),
        _area_light(
            "PB2_RIM_ICE",
            (-1.0, 8.0, 6.0),
            (0.245, 0.675, 0.920),
            260.0 * multiplier,
            5.0,
            target,
        ),
    ]


def set_collection_visible(target: bpy.types.Collection, visible: bool) -> None:
    target.hide_render = not visible
    target.hide_viewport = not visible


def render(path: Path, width: int, height: int) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    scene = bpy.context.scene
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.filepath = str(path)
    bpy.ops.render.render(write_still=True)
    return path


def save_blend(path: Path) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=str(path), check_existing=False)
    return path


def write_json(path: Path, payload: object) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return path
