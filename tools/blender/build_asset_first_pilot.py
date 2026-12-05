"""Build the six-role ASSET_FIRST_UNIFIED_STYLE_V2 Blender pilot.

Six review roles:
1. original core with original PULL/PUSH VFX;
2. original six-tooth gear;
3. original storm-pylon hazard;
4. original center reactor;
5. KayKit FREE neutral salvage donor cluster;
6. Quaternius Standard floor/wall/spawn structural kit.

Nothing is appended from the rejected Blender v1 branch.
"""

from __future__ import annotations

import math
import sys
from pathlib import Path
from typing import Iterable, Sequence

import bpy
from mathutils import Vector

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

from asset_first_common import (  # noqa: E402
    CAMERA_VECTOR,
    PIPELINE_ID,
    STYLE_ANCHOR_SHA256,
    add_box,
    add_cylinder,
    add_extruded_polygon,
    add_ring_segment,
    add_torus,
    assign_material,
    clear_scene,
    collection,
    configure_scene,
    create_materials,
    finish_mesh,
    import_obj_normalized,
    look_at,
    object_bounds,
    project_root,
    render,
    save_blend,
    set_collection_visible,
    setup_camera,
    setup_lighting,
    write_json,
)


ROLE_CORE = "01_CORE_PULL_PUSH"
ROLE_GEAR = "02_GEAR"
ROLE_HAZARD = "03_HAZARD"
ROLE_REACTOR = "04_CENTER_REACTOR"
ROLE_KAYKIT = "05_KAYKIT_SALVAGE"
ROLE_STRUCTURE = "06_QUATERNIUS_STRUCTURE"

CORE_AT = (-2.55, -0.75)
# Keep the smallest gameplay pickup inside the portrait safe area.  The earlier
# position was valid in the 1080 master but clipped its silhouette after the
# required 360x640 reduction.
GEAR_AT = (-1.90, -4.45)
HAZARD_AT = (2.85, 0.10)
# Independent mobile QA requires at least a 3% horizontal hero safe margin at
# 360x640.  This position targets roughly 3.7% without shrinking the landmark.
REACTOR_AT = (-1.05, 5.05)
KAYKIT_AT = (0.35, -5.20)
STRUCTURAL_QA_AT = (18.0, 0.0)


def tag_role(target: bpy.types.Collection, role_id: str, source_policy: str) -> None:
    target["pb_role_id"] = role_id
    target["pb_source_policy"] = source_policy
    target["pb_pipeline_id"] = PIPELINE_ID
    for obj in target.all_objects:
        obj["pb_role_id"] = role_id


def rounded_triangle_points(radius: float, samples: int = 48) -> list[tuple[float, float]]:
    points = []
    for index in range(samples):
        angle = math.tau * index / samples
        radial = radius * (1.0 + 0.105 * math.cos(3.0 * angle))
        points.append((radial * math.cos(angle), radial * math.sin(angle)))
    return points


def gear_points(root_radius: float, tip_radius: float, teeth: int = 6) -> list[tuple[float, float]]:
    points: list[tuple[float, float]] = []
    step = 360.0 / teeth
    for tooth in range(teeth):
        center = tooth * step
        for offset, radius in (
            (-step * 0.50, root_radius),
            (-step * 0.33, root_radius),
            (-step * 0.22, tip_radius),
            (step * 0.22, tip_radius),
            (step * 0.33, root_radius),
            (step * 0.50, root_radius),
        ):
            angle = math.radians(center + offset)
            points.append((radius * math.cos(angle), radius * math.sin(angle)))
    return points


def chevron_points(length: float, height: float, band: float) -> list[tuple[float, float]]:
    return [
        (-length * 0.50, -height * 0.50),
        (-length * 0.50 + band, -height * 0.50),
        (length * 0.50, 0.0),
        (-length * 0.50 + band, height * 0.50),
        (-length * 0.50, height * 0.50),
        (length * 0.50 - band * 1.25, 0.0),
    ]


def add_box_between(
    name: str,
    start: Sequence[float],
    end: Sequence[float],
    width: float,
    depth: float,
    material: bpy.types.Material,
    target: bpy.types.Collection,
    *,
    bevel: float,
) -> bpy.types.Object:
    start_v = Vector(start)
    end_v = Vector(end)
    direction = end_v - start_v
    midpoint = (start_v + end_v) * 0.5
    bpy.ops.mesh.primitive_cube_add(location=midpoint)
    obj = bpy.context.object
    obj.name = name
    obj.dimensions = (width, depth, direction.length)
    obj.rotation_euler = direction.to_track_quat("Z", "Y").to_euler()
    return finish_mesh(obj, target, material, bevel=bevel)


def add_ico(
    name: str,
    radius: float,
    location: Sequence[float],
    scale: Sequence[float],
    material: bpy.types.Material,
    target: bpy.types.Collection,
) -> bpy.types.Object:
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=radius, location=location)
    obj = bpy.context.object
    obj.name = name
    obj.scale = scale
    return finish_mesh(obj, target, material, bevel=0.015, smooth=True)


def build_core(materials: dict[str, bpy.types.Material]) -> bpy.types.Collection:
    target = collection("PB2_ROLE_01_CORE_PULL_PUSH")
    x, y = CORE_AT
    add_cylinder(
        "PB2_CORE__LOWER_HOUSING",
        0.67,
        0.22,
        (x, y, 0.18),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.055,
        vertices=18,
    )
    add_cylinder(
        "PB2_CORE__MID_COLLAR",
        0.57,
        0.20,
        (x, y, 0.34),
        materials["PB2_STEEL_BLUE"],
        target,
        bevel=0.045,
        vertices=18,
    )
    add_extruded_polygon(
        "PB2_CORE__ROUNDED_TRI_BODY",
        rounded_triangle_points(0.54),
        0.30,
        (x, y, 0.53),
        materials["PB2_ICE_WHITE"],
        target,
        bevel=0.045,
        rotation_z=math.radians(30),
    )
    add_extruded_polygon(
        "PB2_CORE__TOP_RECESSED_TRI",
        rounded_triangle_points(0.34),
        0.065,
        (x, y, 0.712),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.024,
        rotation_z=math.radians(30),
    )
    add_cylinder(
        "PB2_CORE__TOP_CYAN_LENS",
        0.135,
        0.075,
        (x, y, 0.756),
        materials["PB2_CYAN"],
        target,
        bevel=0.022,
        vertices=16,
    )

    for index, center_degrees in enumerate((30.0, 150.0, 270.0), start=1):
        start = center_degrees - 34.0
        end = center_degrees + 34.0
        add_ring_segment(
            f"PB2_CORE__MAG_ARC_{index:02d}",
            0.66,
            0.98,
            0.30,
            start,
            end,
            (x, y, 0.34),
            materials["PB2_ICE_WHITE"],
            target,
            bevel=0.048,
            segments=24,
        )
        add_ring_segment(
            f"PB2_CORE__ARC_CYAN_{index:02d}",
            0.714,
            0.856,
            0.055,
            center_degrees - 23.0,
            center_degrees + 23.0,
            (x, y, 0.505),
            materials["PB2_CYAN"],
            target,
            bevel=0.018,
            segments=18,
        )
        for cap_index, cap_angle in enumerate((start + 4.0, end - 4.0), start=1):
            angle = math.radians(cap_angle)
            cap_x = x + 0.82 * math.cos(angle)
            cap_y = y + 0.82 * math.sin(angle)
            add_cylinder(
                f"PB2_CORE__ARC_END_{index:02d}_{cap_index:02d}",
                0.105,
                0.325,
                (cap_x, cap_y, 0.34),
                materials["PB2_GRAPHITE"],
                target,
                bevel=0.025,
                vertices=12,
            )

    # Original PULL language: three solid inward chevrons to the left.
    for index, offset in enumerate((-2.28, -1.73, -1.22), start=1):
        add_extruded_polygon(
            f"PB2_VFX_PULL__CHEVRON_{index:02d}",
            chevron_points(0.66, 0.78, 0.20),
            0.055,
            (x + offset, y, 0.105),
            materials["PB2_CYAN"],
            target,
            bevel=0.022,
        )

    # Original PUSH language: three broad outward pressure bands to the right.
    for index, (inner, outer) in enumerate(((1.22, 1.43), (1.58, 1.80), (1.95, 2.18)), start=1):
        add_ring_segment(
            f"PB2_VFX_PUSH__BAND_{index:02d}",
            inner,
            outer,
            0.055,
            -27.0,
            27.0,
            (x, y, 0.105),
            materials["PB2_AMBER"],
            target,
            bevel=0.022,
            segments=18,
        )

    tag_role(target, ROLE_CORE, "ORIGINAL_CORE_AND_ORIGINAL_GEOMETRIC_VFX")
    return target


def build_gear(materials: dict[str, bpy.types.Material]) -> bpy.types.Collection:
    target = collection("PB2_ROLE_02_GEAR")
    x, y = GEAR_AT
    add_cylinder(
        "PB2_GEAR__SIX_TOOTH_BODY",
        0.49,
        0.24,
        (x, y, 0.22),
        materials["PB2_STEEL_MID"],
        target,
        bevel=0.048,
        vertices=18,
    )
    for tooth_index, angle_degrees in enumerate((30, 90, 150, 210, 270, 330), start=1):
        angle = math.radians(angle_degrees)
        add_box(
            f"PB2_GEAR__BROAD_TOOTH_{tooth_index:02d}",
            (0.40, 0.40, 0.24),
            (x + 0.52 * math.cos(angle), y + 0.52 * math.sin(angle), 0.22),
            materials["PB2_STEEL_MID"],
            target,
            bevel=0.065,
            rotation=(0.0, 0.0, angle),
        )
    add_cylinder(
        "PB2_GEAR__GRAPHITE_RECESS",
        0.39,
        0.075,
        (x, y, 0.385),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.028,
        vertices=18,
    )
    add_cylinder(
        "PB2_GEAR__CENTER_HUB",
        0.19,
        0.30,
        (x, y, 0.39),
        materials["PB2_ICE_WHITE"],
        target,
        bevel=0.042,
        vertices=16,
    )
    add_cylinder(
        "PB2_GEAR__CENTER_SOCKET",
        0.105,
        0.055,
        (x, y, 0.568),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.016,
        vertices=12,
    )
    for index, center_degrees in enumerate((30.0, 150.0, 270.0), start=1):
        add_ring_segment(
            f"PB2_GEAR__PROTECTIVE_ARC_{index:02d}",
            0.245,
            0.405,
            0.095,
            center_degrees - 34.0,
            center_degrees + 34.0,
            (x, y, 0.475),
            materials["PB2_STEEL_BLUE"],
            target,
            bevel=0.030,
            segments=18,
        )
    tag_role(target, ROLE_GEAR, "ORIGINAL_SIX_TOOTH_GAMEPLAY_MESH")
    return target


def build_hazard(materials: dict[str, bpy.types.Material]) -> bpy.types.Collection:
    target = collection("PB2_ROLE_03_HAZARD_STORM_PYLON")
    x, y = HAZARD_AT
    add_cylinder(
        "PB2_HAZARD__LOW_BASE",
        0.79,
        0.18,
        (x, y, 0.15),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.055,
        vertices=18,
    )
    add_cylinder(
        "PB2_HAZARD__UPPER_BASE",
        0.61,
        0.21,
        (x, y, 0.29),
        materials["PB2_STEEL_BLUE"],
        target,
        bevel=0.048,
        vertices=18,
    )
    for index, angle_degrees in enumerate((0.0, 120.0, 240.0), start=1):
        angle = math.radians(angle_degrees)
        px = x + 0.58 * math.cos(angle)
        py = y + 0.58 * math.sin(angle)
        add_box(
            f"PB2_HAZARD__BASE_CLAW_{index:02d}",
            (0.38, 0.55, 0.24),
            (px, py, 0.24),
            materials["PB2_ICE_WHITE"],
            target,
            bevel=0.055,
            rotation=(0.0, 0.0, angle),
        )
        add_ring_segment(
            f"PB2_HAZARD__CORAL_GROUND_TICK_{index:02d}",
            0.92,
            1.13,
            0.045,
            angle_degrees - 18.0,
            angle_degrees + 18.0,
            (x, y, 0.095),
            materials["PB2_CORAL"],
            target,
            bevel=0.018,
            segments=10,
        )
    add_cylinder(
        "PB2_HAZARD__COLUMN",
        0.30,
        0.92,
        (x, y, 0.78),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.045,
        vertices=16,
    )
    for index, angle_degrees in enumerate((30.0, 150.0, 270.0), start=1):
        angle = math.radians(angle_degrees)
        px = x + 0.37 * math.cos(angle)
        py = y + 0.37 * math.sin(angle)
        add_box(
            f"PB2_HAZARD__VERTICAL_FIN_{index:02d}",
            (0.20, 0.44, 0.68),
            (px, py, 0.79),
            materials["PB2_STEEL_MID"],
            target,
            bevel=0.040,
            rotation=(0.0, 0.0, angle),
        )
    add_cylinder(
        "PB2_HAZARD__TOP_COLLAR",
        0.48,
        0.18,
        (x, y, 1.23),
        materials["PB2_ICE_WHITE"],
        target,
        bevel=0.045,
        vertices=18,
    )
    add_cylinder(
        "PB2_HAZARD__CORAL_EMITTER",
        0.245,
        0.26,
        (x, y, 1.38),
        materials["PB2_CORAL"],
        target,
        bevel=0.042,
        vertices=16,
    )
    for index, center_degrees in enumerate((30.0, 150.0, 270.0), start=1):
        add_ring_segment(
            f"PB2_HAZARD__TOP_CLAMP_{index:02d}",
            0.32,
            0.54,
            0.19,
            center_degrees - 28.0,
            center_degrees + 28.0,
            (x, y, 1.41),
            materials["PB2_STEEL_BLUE"],
            target,
            bevel=0.036,
            segments=14,
        )
    tag_role(target, ROLE_HAZARD, "ORIGINAL_HAZARD_MESH_AND_DANGER_LANGUAGE")
    return target


def build_reactor(materials: dict[str, bpy.types.Material]) -> bpy.types.Collection:
    target = collection("PB2_ROLE_04_CENTER_REACTOR")
    x, y = REACTOR_AT
    add_cylinder(
        "PB2_REACTOR__LOW_GRAPHITE_BASE",
        2.00,
        0.24,
        (x, y, 0.16),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.075,
        vertices=32,
    )
    add_cylinder(
        "PB2_REACTOR__STEEL_TURNTABLE",
        1.66,
        0.24,
        (x, y, 0.32),
        materials["PB2_STEEL_BLUE"],
        target,
        bevel=0.065,
        vertices=32,
    )
    add_torus(
        "PB2_REACTOR__AMBER_BASE_CHANNEL",
        1.37,
        0.075,
        (x, y, 0.48),
        materials["PB2_AMBER"],
        target,
        major_segments=48,
        minor_segments=10,
    )
    for index, angle_degrees in enumerate((0.0, 90.0, 180.0, 270.0), start=1):
        angle = math.radians(angle_degrees)
        px = x + 1.48 * math.cos(angle)
        py = y + 1.48 * math.sin(angle)
        add_box(
            f"PB2_REACTOR__RADIAL_PLINTH_{index:02d}",
            (0.76, 1.02, 0.42),
            (px, py, 0.34),
            materials["PB2_STEEL_MID"],
            target,
            bevel=0.075,
            rotation=(0.0, 0.0, angle),
        )
        add_box(
            f"PB2_REACTOR__PLINTH_LIGHT_{index:02d}",
            (0.28, 0.10, 0.16),
            (x + 1.80 * math.cos(angle), y + 1.80 * math.sin(angle), 0.42),
            materials["PB2_AMBER"],
            target,
            bevel=0.025,
            rotation=(0.0, 0.0, angle),
        )
    add_cylinder(
        "PB2_REACTOR__CHAMBER_AMBER",
        0.76,
        1.12,
        (x, y, 1.08),
        materials["PB2_AMBER"],
        target,
        bevel=0.075,
        vertices=24,
    )
    add_cylinder(
        "PB2_REACTOR__CHAMBER_LOWER_GUARD",
        0.95,
        0.25,
        (x, y, 0.61),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.055,
        vertices=24,
    )
    add_cylinder(
        "PB2_REACTOR__CHAMBER_UPPER_GUARD",
        1.02,
        0.30,
        (x, y, 1.63),
        materials["PB2_ICE_WHITE"],
        target,
        bevel=0.070,
        vertices=24,
    )
    add_cylinder(
        "PB2_REACTOR__TOP_GRAPHITE_CAP",
        0.77,
        0.16,
        (x, y, 1.86),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.050,
        vertices=24,
    )
    add_cylinder(
        "PB2_REACTOR__TOP_AMBER_DISK",
        0.48,
        0.12,
        (x, y, 2.00),
        materials["PB2_AMBER"],
        target,
        bevel=0.045,
        vertices=20,
    )

    # Two original segmented rear magnetic arms.
    for side in (-1.0, 1.0):
        points = [
            (x + side * 2.12, y + 0.82, 0.48),
            (x + side * 2.02, y + 1.45, 0.88),
            (x + side * 1.68, y + 1.88, 1.37),
            (x + side * 1.13, y + 1.70, 1.70),
            (x + side * 0.91, y + 1.08, 1.62),
        ]
        for index in range(len(points) - 1):
            add_box_between(
                f"PB2_REACTOR__REAR_ARM_{'L' if side < 0 else 'R'}_{index + 1:02d}",
                points[index],
                points[index + 1],
                0.50,
                0.60,
                materials["PB2_ICE_WHITE"],
                target,
                bevel=0.080,
            )
            joint = points[index]
            add_cylinder(
                f"PB2_REACTOR__REAR_JOINT_{'L' if side < 0 else 'R'}_{index + 1:02d}",
                0.31,
                0.67,
                joint,
                materials["PB2_STEEL_BLUE"],
                target,
                bevel=0.055,
                vertices=16,
                rotation=(0.0, math.radians(90), 0.0),
            )
        lamp = points[2]
        add_cylinder(
            f"PB2_REACTOR__REAR_AMBER_JOINT_{'L' if side < 0 else 'R'}",
            0.16,
            0.70,
            lamp,
            materials["PB2_AMBER"],
            target,
            bevel=0.030,
            vertices=14,
            rotation=(0.0, math.radians(90), 0.0),
        )

    # Two long original front clamps.
    for side in (-1.0, 1.0):
        start = (x + side * 2.18, y - 0.88, 0.42)
        mid = (x + side * 1.28, y - 0.60, 0.70)
        end = (x + side * 0.78, y - 0.30, 0.83)
        add_box_between(
            f"PB2_REACTOR__FRONT_CLAMP_{'L' if side < 0 else 'R'}_A",
            start,
            mid,
            0.55,
            0.62,
            materials["PB2_STEEL_MID"],
            target,
            bevel=0.085,
        )
        add_box_between(
            f"PB2_REACTOR__FRONT_CLAMP_{'L' if side < 0 else 'R'}_B",
            mid,
            end,
            0.46,
            0.56,
            materials["PB2_ICE_WHITE"],
            target,
            bevel=0.075,
        )
        add_cylinder(
            f"PB2_REACTOR__FRONT_CLAMP_JOINT_{'L' if side < 0 else 'R'}",
            0.33,
            0.66,
            mid,
            materials["PB2_GRAPHITE"],
            target,
            bevel=0.055,
            vertices=16,
            rotation=(0.0, math.radians(90), 0.0),
        )
        add_box(
            f"PB2_REACTOR__FRONT_AMBER_CHANNEL_{'L' if side < 0 else 'R'}",
            (0.14, 0.58, 0.14),
            (x + side * 1.36, y - 0.63, 0.83),
            materials["PB2_AMBER"],
            target,
            bevel=0.025,
            rotation=(0.0, 0.0, math.radians(side * -18.0)),
        )

    tag_role(target, ROLE_REACTOR, "ORIGINAL_STYLE_ANCHOR_DERIVED_LANDMARK")
    return target


def build_kaykit_cluster(
    materials: dict[str, bpy.types.Material], extracted: Path
) -> bpy.types.Collection:
    target = collection("PB2_ROLE_05_KAYKIT_SALVAGE")
    x, y = KAYKIT_AT
    resource = extracted / "resource-bits" / "KayKit_ResourceBits_1.0_FREE" / "Assets" / "obj"
    space = extracted / "space-base-bits" / "KayKit_Space_Base_Bits_1.0_FREE" / "Assets" / "obj"

    barrel = import_obj_normalized(
        resource / "Fuel_A_Barrel.obj",
        "PB2_KAYKIT__CANISTER_DONOR",
        (0.76, 0.76, 1.02),
        (x - 0.82, y + 0.08, 0.08),
        materials["PB2_STEEL_MID"],
        target,
        ecosystem="KAYKIT_FREE",
        tier="FREE",
        bevel=0.028,
    )
    barrel.rotation_euler[2] = math.radians(-10)
    add_torus(
        "PB2_KAYKIT__CANISTER_TOP_GUARD",
        0.33,
        0.055,
        (x - 0.82, y + 0.08, 1.02),
        materials["PB2_ICE_WHITE"],
        target,
        major_segments=24,
        minor_segments=8,
    )
    add_box(
        "PB2_KAYKIT__CANISTER_CYAN_WINDOW",
        (0.30, 0.065, 0.38),
        (x - 0.82, y - 0.30, 0.57),
        materials["PB2_CYAN"],
        target,
        bevel=0.030,
    )

    beam = import_obj_normalized(
        resource / "Iron_Bar.obj",
        "PB2_KAYKIT__BEAM_DONOR",
        (0.48, 1.18, 0.34),
        (x + 0.42, y - 0.28, 0.10),
        materials["PB2_STEEL_BLUE"],
        target,
        ecosystem="KAYKIT_FREE",
        tier="FREE",
        bevel=0.035,
    )
    beam.rotation_euler[2] = math.radians(38)
    for index, offset in enumerate((-0.47, 0.47), start=1):
        add_box(
            f"PB2_KAYKIT__BEAM_END_CAP_{index:02d}",
            (0.56, 0.16, 0.40),
            (x + 0.42 - offset * math.sin(math.radians(38)), y - 0.28 + offset * math.cos(math.radians(38)), 0.29),
            materials["PB2_GRAPHITE"],
            target,
            bevel=0.035,
            rotation=(0.0, 0.0, math.radians(38)),
        )

    crate = import_obj_normalized(
        space / "cargo_A.obj",
        "PB2_KAYKIT__CARGO_DONOR",
        (0.88, 0.88, 0.76),
        (x + 0.82, y + 0.70, 0.08),
        materials["PB2_STEEL_MID"],
        target,
        ecosystem="KAYKIT_FREE",
        tier="FREE",
        bevel=0.035,
    )
    crate.rotation_euler[2] = math.radians(12)
    for index, (dx, dy) in enumerate(((-0.32, -0.32), (0.32, -0.32), (-0.32, 0.32), (0.32, 0.32)), start=1):
        add_box(
            f"PB2_KAYKIT__CARGO_LOCK_{index:02d}",
            (0.18, 0.18, 0.18),
            (x + 0.82 + dx, y + 0.70 + dy, 0.78),
            materials["PB2_ICE_WHITE"],
            target,
            bevel=0.035,
            rotation=(0.0, 0.0, math.radians(12)),
        )
    add_box(
        "PB2_KAYKIT__CARGO_AMBER_MARK",
        (0.34, 0.07, 0.14),
        (x + 0.82, y + 0.24, 0.48),
        materials["PB2_AMBER"],
        target,
        bevel=0.025,
    )
    tag_role(target, ROLE_KAYKIT, "KAYKIT_FREE_DONOR_GEOMETRY_PLUS_ORIGINAL_PSF_REFINERY")
    return target


def build_floor_tile(
    name: str,
    center: tuple[float, float],
    materials: dict[str, bpy.types.Material],
    source: Path,
    target: bpy.types.Collection,
    *,
    compact: bool = False,
) -> list[bpy.types.Object]:
    x, y = center
    size = 3.6 if compact else 4.0
    donor = import_obj_normalized(
        source,
        f"{name}__QUATERNIUS_PLATFORM_DONOR",
        (size, size, 0.12),
        (x, y, -0.09),
        materials["PB2_FLOOR"],
        target,
        ecosystem="QUATERNIUS_STANDARD",
        tier="Standard FREE",
        bevel=0.020,
    )
    objects = [donor]
    objects.append(
        add_box(
            f"{name}__QUIET_INSET",
            (size - 0.38, size - 0.38, 0.035),
            (x, y, 0.005),
            materials["PB2_STEEL_BLUE"],
            target,
            bevel=0.11,
        )
    )
    for index, (dx, dy) in enumerate(
        ((-1.0, -1.0), (1.0, -1.0), (-1.0, 1.0), (1.0, 1.0)), start=1
    ):
        offset = size * 0.43
        objects.append(
            add_box(
                f"{name}__CORNER_LOCK_{index:02d}",
                (0.36, 0.25, 0.075),
                (x + dx * offset, y + dy * offset, 0.045),
                materials["PB2_STEEL_MID"],
                target,
                bevel=0.040,
                rotation=(0.0, 0.0, math.radians(45 if dx == dy else -45)),
            )
        )
    return objects


def build_wall_segment(
    name: str,
    center: tuple[float, float],
    orientation_degrees: float,
    materials: dict[str, bpy.types.Material],
    wall_source_root: Path,
    target: bpy.types.Collection,
    *,
    length: float = 4.0,
) -> list[bpy.types.Object]:
    x, y = center
    rotation = math.radians(orientation_degrees)
    objects: list[bpy.types.Object] = []
    support_dimensions = (0.34, length, 0.86)
    support = add_box(
        f"{name}__GRAPHITE_SUPPORT",
        support_dimensions,
        (x, y, 0.38),
        materials["PB2_GRAPHITE"],
        target,
        bevel=0.065,
        rotation=(0.0, 0.0, rotation),
    )
    support["pb_original_geometry"] = True
    support["pb_structural_support_for"] = "QUATERNIUS_STANDARD_WALL_SKIN"
    objects.append(support)
    layers = [
        ("BottomMetal_Straight.obj", "BOTTOM_DONOR", 0.26, 0.06, "PB2_STEEL_BLUE"),
        ("ShortWall_DarkMetal2_Straight.obj", "FACE_DONOR", 0.56, 0.19, "PB2_STEEL_MID"),
        ("TopSimple_Straight.obj", "TOP_DONOR", 0.24, 0.69, "PB2_ICE_WHITE"),
    ]
    for file_name, suffix, height, ground_z, material_name in layers:
        obj = import_obj_normalized(
            wall_source_root / file_name,
            f"{name}__{suffix}",
            (0.01, length, height),
            (x, y, ground_z),
            materials[material_name],
            target,
            ecosystem="QUATERNIUS_STANDARD",
            tier="Standard FREE",
            bevel=0.018,
        )
        obj.rotation_euler[2] = rotation
        objects.append(obj)
    along = Vector((math.sin(rotation), math.cos(rotation), 0.0))
    for index, sign in enumerate((-1.0, 1.0), start=1):
        post_center = Vector((x, y, 0.48)) + along * (length * 0.49 * sign)
        objects.append(
            add_box(
                f"{name}__END_POST_{index:02d}",
                (0.48, 0.48, 1.05),
                post_center,
                materials["PB2_ICE_WHITE"],
                target,
                bevel=0.075,
                rotation=(0.0, 0.0, rotation),
            )
        )
        light_center = post_center + Vector((0.0, 0.0, -0.05))
        objects.append(
            add_box(
                f"{name}__END_LIGHT_{index:02d}",
                (0.12, 0.50, 0.16),
                light_center,
                materials["PB2_AMBER"],
                target,
                bevel=0.028,
                rotation=(0.0, 0.0, rotation),
            )
        )
    return objects


def build_spawn_pad(
    name: str,
    center: tuple[float, float],
    materials: dict[str, bpy.types.Material],
    source: Path,
    target: bpy.types.Collection,
    *,
    radius_scale: float = 1.0,
) -> list[bpy.types.Object]:
    x, y = center
    diameter = 3.25 * radius_scale
    donor = import_obj_normalized(
        source,
        f"{name}__QUATERNIUS_ROUND_DONOR",
        (diameter, diameter, 0.22),
        (x, y, -0.03),
        materials["PB2_STEEL_BLUE"],
        target,
        ecosystem="QUATERNIUS_STANDARD",
        tier="Standard FREE",
        bevel=0.024,
    )
    result = [donor]
    result.append(
        add_cylinder(
            f"{name}__GRAPHITE_CENTER",
            1.12 * radius_scale,
            0.095,
            (x, y, 0.14),
            materials["PB2_GRAPHITE"],
            target,
            bevel=0.050,
            vertices=28,
        )
    )
    result.append(
        add_torus(
            f"{name}__CYAN_CHANNEL",
            0.90 * radius_scale,
            0.065 * radius_scale,
            (x, y, 0.23),
            materials["PB2_CYAN"],
            target,
            major_segments=42,
            minor_segments=8,
        )
    )
    for index, center_degrees in enumerate((30.0, 150.0, 270.0), start=1):
        result.append(
            add_ring_segment(
                f"{name}__ICE_ARC_{index:02d}",
                1.13 * radius_scale,
                1.49 * radius_scale,
                0.24,
                center_degrees - 32.0,
                center_degrees + 32.0,
                (x, y, 0.24),
                materials["PB2_ICE_WHITE"],
                target,
                bevel=0.055,
                segments=18,
            )
        )
    return result


def build_structure(
    materials: dict[str, bpy.types.Material], extracted: Path
) -> tuple[bpy.types.Collection, bpy.types.Collection]:
    infra = collection("PB2_ROLE_06_QUATERNIUS_ARENA_INFRA")
    sample = collection("PB2_ROLE_06_QUATERNIUS_QA_SAMPLE")
    qt_root = extracted / "quaternius-modular-scifi-standard" / "Modular SciFi MegaKit[Standard]" / "OBJ"
    platform_source = qt_root / "Platforms" / "Platform_CenterPlate.obj"
    spawn_source = qt_root / "Platforms" / "Platform_Round1.obj"
    wall_root = qt_root / "Walls"

    for row, y in enumerate((-6.0, -2.0, 2.0, 6.0), start=1):
        for col, x in enumerate((-4.0, 0.0, 4.0), start=1):
            build_floor_tile(
                f"PB2_FLOOR_R{row}_C{col}",
                (x, y),
                materials,
                platform_source,
                infra,
            )

    for index, x in enumerate((-4.0, 0.0, 4.0), start=1):
        build_wall_segment(
            f"PB2_WALL_BACK_{index:02d}",
            (x, 8.02),
            90.0,
            materials,
            wall_root,
            infra,
        )
    for side_name, x in (("LEFT", -6.02), ("RIGHT", 6.02)):
        for index, y in enumerate((-6.0, -2.0, 2.0, 6.0), start=1):
            build_wall_segment(
                f"PB2_WALL_{side_name}_{index:02d}",
                (x, y),
                0.0,
                materials,
                wall_root,
                infra,
            )
    for index, x in enumerate((-4.0, 0.0, 4.0), start=1):
        build_wall_segment(
            f"PB2_WALL_FRONT_{index:02d}",
            (x, -8.02),
            90.0,
            materials,
            wall_root,
            infra,
        )
    build_spawn_pad(
        "PB2_SPAWN_PAD_MAIN",
        (3.30, -4.20),
        materials,
        spawn_source,
        infra,
        radius_scale=0.82,
    )

    sx, sy = STRUCTURAL_QA_AT
    build_floor_tile(
        "PB2_QA_FLOOR",
        (sx, sy),
        materials,
        platform_source,
        sample,
        compact=True,
    )
    build_wall_segment(
        "PB2_QA_WALL",
        (sx, sy + 1.65),
        90.0,
        materials,
        wall_root,
        sample,
        length=3.5,
    )
    build_spawn_pad(
        "PB2_QA_SPAWN_PAD",
        (sx, sy - 0.25),
        materials,
        spawn_source,
        sample,
        radius_scale=0.54,
    )
    tag_role(infra, ROLE_STRUCTURE, "QUATERNIUS_STANDARD_ONLY_FLOOR_WALL_SPAWN")
    tag_role(sample, ROLE_STRUCTURE, "QUATERNIUS_STANDARD_ONLY_FLOOR_WALL_SPAWN")
    return infra, sample


def build_scene_support(materials: dict[str, bpy.types.Material]) -> tuple[bpy.types.Collection, bpy.types.Collection]:
    support = collection("PB2_SCENE_SUPPORT_ORIGINAL")
    qa_stage = collection("PB2_QA_PRESENTATION_STAGE")
    add_box(
        "PB2_OUTER_SNOW_UNDERSHADOW",
        (16.2, 20.2, 0.12),
        (0.0, 0.0, -0.48),
        materials["PB2_SNOW_SHADOW"],
        support,
        bevel=0.37,
    )
    add_box(
        "PB2_OUTER_SNOW_FIELD",
        (16.0, 20.0, 0.26),
        (0.0, 0.0, -0.31),
        materials["PB2_FROST"],
        support,
        bevel=0.35,
    )
    snow_positions = [
        (-6.6, -7.2), (-6.8, -4.5), (-6.7, -1.5), (-6.8, 1.8), (-6.7, 4.8), (-6.4, 7.4),
        (6.5, -7.1), (6.7, -4.2), (6.8, -1.1), (6.7, 2.2), (6.6, 5.0), (6.3, 7.3),
        (-4.8, 8.6), (-2.2, 8.7), (2.0, 8.7), (4.8, 8.6),
        (-4.8, -8.6), (-2.0, -8.7), (2.1, -8.7), (4.7, -8.6),
    ]
    for index, (x, y) in enumerate(snow_positions, start=1):
        scale = (1.0 + (index % 3) * 0.14, 0.62 + (index % 2) * 0.12, 0.34)
        add_ico(
            f"PB2_SNOW_BANK_{index:02d}",
            0.72,
            (x, y, -0.05),
            scale,
            materials["PB2_FROST"],
            support,
        )
    stage = add_box(
        "PB2_QA_ONLY_PLINTH",
        (6.4, 6.4, 0.18),
        (0.0, 0.0, -0.13),
        materials["PB2_FLOOR"],
        qa_stage,
        bevel=0.18,
    )
    stage["pb_qa_only"] = True
    stage["pb_runtime_binding_allowed"] = False
    inset = add_box(
        "PB2_QA_ONLY_INSET",
        (5.85, 5.85, 0.055),
        (0.0, 0.0, 0.005),
        materials["PB2_GRAPHITE"],
        qa_stage,
        bevel=0.14,
    )
    inset["pb_qa_only"] = True
    inset["pb_runtime_binding_allowed"] = False
    return support, qa_stage


def retarget_camera(camera: bpy.types.Object, target: Sequence[float], ortho_scale: float) -> None:
    distance = 22.0
    camera.location = (
        target[0] + CAMERA_VECTOR[0] * distance,
        target[1] + CAMERA_VECTOR[1] * distance,
        target[2] + CAMERA_VECTOR[2] * distance,
    )
    camera.data.ortho_scale = ortho_scale
    look_at(camera, target)


def retarget_lights(lights: Iterable[bpy.types.Object], target: Sequence[float], large: bool = False) -> None:
    offsets = [(-7.0, -9.0, 12.0), (8.0, 3.0, 8.0), (-1.0, 8.0, 6.0)]
    for light, offset in zip(lights, offsets):
        multiplier = 1.25 if large else 1.0
        light.location = (
            target[0] + offset[0] * multiplier,
            target[1] + offset[1] * multiplier,
            target[2] + offset[2] * multiplier,
        )
        look_at(light, target)


def move_qa_stage(qa_stage: bpy.types.Collection, center: Sequence[float]) -> None:
    for obj in qa_stage.objects:
        obj.location.x = center[0]
        obj.location.y = center[1]


def triangle_count(target: bpy.types.Collection) -> int:
    return sum(
        sum(max(0, len(polygon.vertices) - 2) for polygon in obj.data.polygons)
        for obj in target.all_objects
        if obj.type == "MESH"
    )


def role_manifest(target: bpy.types.Collection, role_id: str) -> dict[str, object]:
    objects = [obj for obj in target.all_objects if obj.type == "MESH"]
    low, high = object_bounds(objects)
    donor_files = sorted(
        {
            obj.get("pb_donor_source_file")
            for obj in objects
            if obj.get("pb_donor_source_file")
        }
    )
    return {
        "roleId": role_id,
        "collection": target.name,
        "sourcePolicy": target.get("pb_source_policy"),
        "meshObjectCount": len(objects),
        "triangles": triangle_count(target),
        "boundsM": {
            "min": [round(value, 4) for value in low],
            "max": [round(value, 4) for value in high],
        },
        "donorFiles": donor_files,
    }


def validate_source_policy(
    original_roles: Sequence[bpy.types.Collection],
    kaykit: bpy.types.Collection,
    infra: bpy.types.Collection,
    structural_sample: bpy.types.Collection,
) -> None:
    for target in original_roles:
        donors = [obj.name for obj in target.all_objects if obj.get("pb_original_geometry") is False]
        if donors:
            raise AssertionError(f"Original role contains donor geometry: {target.name}: {donors}")
    for obj in kaykit.all_objects:
        if obj.get("pb_original_geometry") is False:
            if obj.get("pb_donor_ecosystem") != "KAYKIT_FREE":
                raise AssertionError(f"Non-KayKit donor in KayKit role: {obj.name}")
            if obj.get("pb_donor_tier") != "FREE":
                raise AssertionError(f"Paid KayKit tier entered pilot: {obj.name}")
    for target in (infra, structural_sample):
        for obj in target.all_objects:
            if obj.get("pb_original_geometry") is False:
                if obj.get("pb_donor_ecosystem") != "QUATERNIUS_STANDARD":
                    raise AssertionError(f"Non-Quaternius donor in structural role: {obj.name}")
                if obj.get("pb_donor_tier") != "Standard FREE":
                    raise AssertionError(f"Non-Standard Quaternius tier entered pilot: {obj.name}")
    if bpy.context.scene.get("pb_rejected_blender_v1_used") is not False:
        raise AssertionError("Rejected Blender v1 usage marker is not false")


def build() -> None:
    root = project_root(__file__)
    extracted = root / ".codex-tmp" / "asset-first-sources" / "extracted"
    output_root = root / "art" / "blender" / "asset_first_v2"
    artifact_root = root / "artifacts" / "polar_salvage_foundry" / "06_asset_first_pilot"
    role_render_root = artifact_root / "role_master_768"

    clear_scene()
    configure_scene(1080, 1920, transparent=False, glow=True, samples=64)
    materials = create_materials()
    core = build_core(materials)
    gear = build_gear(materials)
    hazard = build_hazard(materials)
    reactor = build_reactor(materials)
    kaykit = build_kaykit_cluster(materials, extracted)
    infra, structural_sample = build_structure(materials, extracted)
    support, qa_stage = build_scene_support(materials)

    camera = setup_camera((0.0, 0.0, 1.1), 22.6)
    lights = setup_lighting((0.0, 0.0, 1.1), large_scene=True)
    original_roles = (core, gear, hazard, reactor)
    validate_source_policy(original_roles, kaykit, infra, structural_sample)

    role_specs = [
        (ROLE_CORE, core, (*CORE_AT, 0.34), 5.35),
        (ROLE_GEAR, gear, (*GEAR_AT, 0.28), 2.10),
        (ROLE_HAZARD, hazard, (*HAZARD_AT, 0.64), 3.00),
        (ROLE_REACTOR, reactor, (*REACTOR_AT, 0.92), 6.35),
        (ROLE_KAYKIT, kaykit, (*KAYKIT_AT, 0.42), 3.45),
        (ROLE_STRUCTURE, structural_sample, (*STRUCTURAL_QA_AT, 0.35), 5.20),
    ]
    all_review = [core, gear, hazard, reactor, kaykit, infra, structural_sample, support]
    for target in all_review:
        set_collection_visible(target, False)
    set_collection_visible(qa_stage, True)
    for role_id, target, focus, scale in role_specs:
        set_collection_visible(target, True)
        move_qa_stage(qa_stage, focus)
        retarget_camera(camera, focus, scale)
        retarget_lights(lights, focus)
        render(role_render_root / f"{role_id}.png", 768, 768)
        set_collection_visible(target, False)

    set_collection_visible(qa_stage, False)
    set_collection_visible(structural_sample, False)
    for target in (core, gear, hazard, reactor, kaykit, infra, support):
        set_collection_visible(target, True)
    full_focus = (0.0, -0.10, 1.05)
    retarget_camera(camera, full_focus, 22.6)
    retarget_lights(lights, full_focus, large=True)
    render(artifact_root / "PB_ASSET_FIRST_ARENA_1080x1920.png", 1080, 1920)

    # Remove all unused source materials/images introduced by OBJ parsing.
    bpy.ops.outliner.orphans_purge(do_recursive=True)
    blend_path = output_root / "POLAR_SALVAGE_ASSET_FIRST_PILOT.blend"
    save_blend(blend_path)

    roles = [
        role_manifest(core, ROLE_CORE),
        role_manifest(gear, ROLE_GEAR),
        role_manifest(hazard, ROLE_HAZARD),
        role_manifest(reactor, ROLE_REACTOR),
        role_manifest(kaykit, ROLE_KAYKIT),
        {
            **role_manifest(structural_sample, ROLE_STRUCTURE),
            "arenaCollection": infra.name,
            "arenaTriangles": triangle_count(infra),
            "allowedFamilies": ["PB_ENV_FLOOR_TILE", "PB_ENV_BOUNDARY_WALL", "PB_ENV_SPAWN_PAD"],
        },
    ]
    write_json(
        artifact_root / "ASSET_FIRST_PILOT.manifest.json",
        {
            "schemaVersion": 1,
            "projectId": "WEB-002",
            "themeId": "POLAR_SALVAGE_FOUNDRY",
            "pipelineId": PIPELINE_ID,
            "styleAnchorSha256": STYLE_ANCHOR_SHA256,
            "rejectedBlenderV1Used": False,
            "runtimeBindingCreated": False,
            "roleCount": 6,
            "camera": {
                "projection": "ORTHOGRAPHIC",
                "elevationDegrees": 35.0,
                "azimuthDegrees": 45.0,
                "fullFrame": [360, 640],
            },
            "geometryUnification": {
                "unitSystem": "METRIC",
                "scaleApplied": True,
                "bevelAngleDegrees": 28.0,
                "bevelSegments": [2, 3],
                "materialSlotsPerMesh": 1,
                "donorMaterialsRetained": False,
            },
            "palette": list(materials.keys()),
            "roles": roles,
            "outputs": {
                "blend": blend_path.relative_to(root).as_posix(),
                "arenaMaster": "artifacts/polar_salvage_foundry/06_asset_first_pilot/PB_ASSET_FIRST_ARENA_1080x1920.png",
                "roleMasters": "artifacts/polar_salvage_foundry/06_asset_first_pilot/role_master_768",
            },
        },
    )
    print("ASSET_FIRST_PILOT BUILD PASS: 6 roles, Blender v1 usage = false")


if __name__ == "__main__":
    build()
