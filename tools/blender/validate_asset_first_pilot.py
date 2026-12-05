#!/usr/bin/env python3
"""Validate the saved asset-first pilot, its provenance, and required QA outputs.

Run with Blender so the checks inspect the delivered .blend rather than a second
reconstruction of the scene:

    blender --background art/blender/asset_first_v2/POLAR_SALVAGE_ASSET_FIRST_PILOT.blend \
      --python-exit-code 1 --python tools/blender/validate_asset_first_pilot.py
"""

from __future__ import annotations

import hashlib
import json
import struct
from pathlib import Path
from typing import Any

import bpy
from bpy_extras.object_utils import world_to_camera_view
from mathutils import Vector


PROJECT_ROOT = Path(__file__).resolve().parents[2]
ARTIFACT_ROOT = (
    PROJECT_ROOT / "artifacts" / "polar_salvage_foundry" / "06_asset_first_pilot"
)
PIPELINE_ID = "ASSET_FIRST_UNIFIED_STYLE_V2"
STYLE_ANCHOR_SHA256 = (
    "c6a1cb48e847c5417b510f02efa0d50e300b49f15dd3bd535b39ee6b859ae205"
)
EXPECTED_PALETTE = {
    "PB2_ICE_WHITE",
    "PB2_STEEL_BLUE",
    "PB2_STEEL_MID",
    "PB2_GRAPHITE",
    "PB2_FROST",
    "PB2_CYAN",
    "PB2_AMBER",
    "PB2_CORAL",
    "PB2_FLOOR",
    "PB2_SNOW_SHADOW",
}
ROLE_COLLECTIONS = {
    "01_CORE_PULL_PUSH": "PB2_ROLE_01_CORE_PULL_PUSH",
    "02_GEAR": "PB2_ROLE_02_GEAR",
    "03_HAZARD": "PB2_ROLE_03_HAZARD_STORM_PYLON",
    "04_CENTER_REACTOR": "PB2_ROLE_04_CENTER_REACTOR",
    "05_KAYKIT_SALVAGE": "PB2_ROLE_05_KAYKIT_SALVAGE",
    "06_QUATERNIUS_STRUCTURE": "PB2_ROLE_06_QUATERNIUS_QA_SAMPLE",
}
GAMEPLAY_SAFE_COLLECTIONS = tuple(list(ROLE_COLLECTIONS.values())[:5])
HERO_SAFE_MARGIN = 0.03
ORIGINAL_COLLECTIONS = tuple(list(ROLE_COLLECTIONS.values())[:4])
STRUCTURE_COLLECTIONS = (
    "PB2_ROLE_06_QUATERNIUS_ARENA_INFRA",
    "PB2_ROLE_06_QUATERNIUS_QA_SAMPLE",
)
KAYKIT_FILES = {"Fuel_A_Barrel.obj", "Iron_Bar.obj", "cargo_A.obj"}
QUATERNIUS_FILES = {
    "Platform_CenterPlate.obj",
    "Platform_Round1.obj",
    "BottomMetal_Straight.obj",
    "ShortWall_DarkMetal2_Straight.obj",
    "TopSimple_Straight.obj",
}


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def png_dimensions(path: Path) -> tuple[int, int]:
    with path.open("rb") as handle:
        header = handle.read(24)
    if len(header) != 24 or header[:8] != b"\x89PNG\r\n\x1a\n" or header[12:16] != b"IHDR":
        raise ValueError("invalid PNG header")
    return struct.unpack(">II", header[16:24])


def collection_objects(name: str) -> list[bpy.types.Object]:
    target = bpy.data.collections.get(name)
    return list(target.all_objects) if target is not None else []


def camera_bounds(name: str) -> dict[str, float]:
    scene = bpy.context.scene
    camera = scene.camera
    coords = []
    for obj in collection_objects(name):
        if obj.type != "MESH":
            continue
        coords.extend(
            world_to_camera_view(scene, camera, obj.matrix_world @ Vector(corner))
            for corner in obj.bound_box
        )
    if not coords:
        return {"minX": 0.0, "maxX": 0.0, "minY": 0.0, "maxY": 0.0}
    return {
        "minX": min(coord.x for coord in coords),
        "maxX": max(coord.x for coord in coords),
        "minY": min(coord.y for coord in coords),
        "maxY": max(coord.y for coord in coords),
    }


def main() -> None:
    errors: list[str] = []
    checks: dict[str, Any] = {}

    def require(condition: bool, code: str) -> None:
        if not condition:
            errors.append(code)

    manifest_path = ARTIFACT_ROOT / "ASSET_FIRST_PILOT.manifest.json"
    source_audit_path = ARTIFACT_ROOT / "SOURCE_AUDIT.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    source_audit = json.loads(source_audit_path.read_text(encoding="utf-8"))
    scene = bpy.context.scene

    require(scene.get("pb_pipeline_id") == PIPELINE_ID, "blend:pipeline_id")
    require(scene.get("pb_rejected_blender_v1_used") is False, "blend:v1_marker")
    require(scene.get("pb_style_anchor_sha256") == STYLE_ANCHOR_SHA256, "blend:anchor")
    require(scene.unit_settings.system == "METRIC", "blend:unit_system")
    require(scene.camera is not None and scene.camera.data.type == "ORTHO", "blend:camera")
    require(scene.render.engine == "BLENDER_EEVEE", "blend:render_engine")
    require(manifest.get("roleCount") == 6, "manifest:role_count")
    require(manifest.get("rejectedBlenderV1Used") is False, "manifest:v1_marker")
    require(manifest.get("runtimeBindingCreated") is False, "manifest:runtime_binding")
    require(set(manifest.get("palette", [])) == EXPECTED_PALETTE, "manifest:palette")
    require(source_audit.get("overallStatus") == "PASS", "source_audit:overall")
    require(len(source_audit.get("packs", [])) == 6, "source_audit:pack_count")
    checks["sourceArchiveAudit"] = source_audit.get("overallStatus")

    role_ids = []
    for role_id, collection_name in ROLE_COLLECTIONS.items():
        target = bpy.data.collections.get(collection_name)
        require(target is not None, f"role:{role_id}:collection_missing")
        if target is None:
            continue
        role_ids.append(target.get("pb_role_id"))
        require(target.get("pb_role_id") == role_id, f"role:{role_id}:id")
        require(
            any(obj.type == "MESH" for obj in target.all_objects),
            f"role:{role_id}:mesh_missing",
        )
    require(role_ids == list(ROLE_COLLECTIONS), "role:order_or_identity")

    mesh_objects = [obj for obj in bpy.data.objects if obj.type == "MESH"]
    used_materials = set()
    for obj in mesh_objects:
        require(obj.get("pb_pipeline_id") == PIPELINE_ID, f"mesh:{obj.name}:pipeline")
        require(obj.get("pb_scale_applied") is True, f"mesh:{obj.name}:scale_tag")
        require(
            all(abs(value - 1.0) <= 1e-5 for value in obj.scale),
            f"mesh:{obj.name}:scale_not_applied",
        )
        require(len(obj.data.materials) == 1, f"mesh:{obj.name}:material_slots")
        require("pb_bevel_width_m" in obj, f"mesh:{obj.name}:bevel_contract")
        if obj.data.materials:
            material = obj.data.materials[0]
            used_materials.add(material.name)
            require(material.name in EXPECTED_PALETTE, f"mesh:{obj.name}:foreign_material")
    require(used_materials == EXPECTED_PALETTE, "blend:used_palette")
    require(
        all(material.name in EXPECTED_PALETTE for material in bpy.data.materials),
        "blend:orphan_or_donor_material",
    )
    checks["meshObjectCount"] = len(mesh_objects)
    checks["usedPalette"] = sorted(used_materials)

    for collection_name in ORIGINAL_COLLECTIONS:
        for obj in collection_objects(collection_name):
            require(
                obj.get("pb_original_geometry") is not False,
                f"source:{collection_name}:{obj.name}:donor_in_original_role",
            )

    kaykit_donors = [
        obj
        for obj in collection_objects(ROLE_COLLECTIONS["05_KAYKIT_SALVAGE"])
        if obj.get("pb_original_geometry") is False
    ]
    require({Path(obj.get("pb_donor_source_file")).name for obj in kaykit_donors} == KAYKIT_FILES,
            "source:kaykit:exact_files")
    for obj in kaykit_donors:
        source = obj.get("pb_donor_source_file", "")
        require(obj.get("pb_donor_ecosystem") == "KAYKIT_FREE", f"source:{obj.name}:ecosystem")
        require(obj.get("pb_donor_tier") == "FREE", f"source:{obj.name}:tier")
        require("_FREE/" in source and source.endswith(".obj"), f"source:{obj.name}:free_path")

    quaternius_donors = []
    for collection_name in STRUCTURE_COLLECTIONS:
        quaternius_donors.extend(
            obj
            for obj in collection_objects(collection_name)
            if obj.get("pb_original_geometry") is False
        )
    require(
        {Path(obj.get("pb_donor_source_file")).name for obj in quaternius_donors}
        == QUATERNIUS_FILES,
        "source:quaternius:exact_files",
    )
    for obj in quaternius_donors:
        source = obj.get("pb_donor_source_file", "")
        require(
            obj.get("pb_donor_ecosystem") == "QUATERNIUS_STANDARD",
            f"source:{obj.name}:ecosystem",
        )
        require(obj.get("pb_donor_tier") == "Standard FREE", f"source:{obj.name}:tier")
        require("MegaKit[Standard]/OBJ/" in source, f"source:{obj.name}:standard_path")
        require(
            "/Platforms/" in source or "/Walls/" in source,
            f"source:{obj.name}:structural_category",
        )
    all_donors = [obj for obj in mesh_objects if obj.get("pb_original_geometry") is False]
    require(
        len(all_donors) == len(kaykit_donors) + len(quaternius_donors),
        "source:unscoped_donor",
    )
    checks["donorObjectCounts"] = {
        "kaykitFree": len(kaykit_donors),
        "quaterniusStandardStructural": len(quaternius_donors),
    }

    qa_images = {
        "arenaMaster": (ARTIFACT_ROOT / "PB_ASSET_FIRST_ARENA_1080x1920.png", (1080, 1920)),
        "roleBoard": (ARTIFACT_ROOT / "PB_ASSET_FIRST_6_ROLE_BOARD.png", (1536, 1024)),
        "sheet96": (ARTIFACT_ROOT / "PB_QA_96_SIX_ROLE.png", (288, 192)),
        "sheet128": (ARTIFACT_ROOT / "PB_QA_128_SIX_ROLE.png", (384, 256)),
        "frame360x640": (ARTIFACT_ROOT / "PB_QA_360x640.png", (360, 640)),
    }
    for role_id in ROLE_COLLECTIONS:
        qa_images[f"{role_id}:master"] = (
            ARTIFACT_ROOT / "role_master_768" / f"{role_id}.png",
            (768, 768),
        )
        qa_images[f"{role_id}:96"] = (
            ARTIFACT_ROOT / "qa_96" / f"{role_id}.png",
            (96, 96),
        )
        qa_images[f"{role_id}:128"] = (
            ARTIFACT_ROOT / "qa_128" / f"{role_id}.png",
            (128, 128),
        )
    image_evidence = {}
    for image_id, (path, expected_dimensions) in qa_images.items():
        require(path.is_file(), f"image:{image_id}:missing")
        if not path.is_file():
            continue
        try:
            actual_dimensions = png_dimensions(path)
        except ValueError:
            errors.append(f"image:{image_id}:invalid_png")
            continue
        require(actual_dimensions == expected_dimensions, f"image:{image_id}:dimensions")
        image_evidence[image_id] = {
            "dimensions": list(actual_dimensions),
            "sha256": sha256(path),
        }
    checks["images"] = image_evidence

    frame_bounds = {
        name: {key: round(value, 6) for key, value in camera_bounds(name).items()}
        for name in GAMEPLAY_SAFE_COLLECTIONS
    }
    for name, bounds in frame_bounds.items():
        require(bounds["minX"] >= 0.0, f"frame:{name}:left_clip")
        require(bounds["maxX"] <= 1.0, f"frame:{name}:right_clip")
        require(bounds["minY"] >= 0.0, f"frame:{name}:bottom_clip")
        require(bounds["maxY"] <= 1.0, f"frame:{name}:top_clip")
    reactor_bounds = frame_bounds[ROLE_COLLECTIONS["04_CENTER_REACTOR"]]
    require(
        reactor_bounds["maxX"] <= 1.0 - HERO_SAFE_MARGIN,
        "frame:center_reactor:right_safe_margin",
    )
    checks["heroSafeMarginRequirement"] = HERO_SAFE_MARGIN
    checks["gameplayRoleCameraBounds360x640"] = frame_bounds

    runtime_descriptors = sorted(
        (PROJECT_ROOT / "assets" / "resources" / "polar-salvage-foundry" / "families")
        .glob("*/family.json")
    )
    runtime_states = []
    for path in runtime_descriptors:
        descriptor = json.loads(path.read_text(encoding="utf-8"))
        runtime = descriptor.get("runtime", {})
        source = descriptor.get("source", {})
        require(runtime.get("enabled") is False, f"runtime:{descriptor.get('familyId')}:enabled")
        require(source.get("selectedRuntimeImage") is None, f"runtime:{descriptor.get('familyId')}:image")
        runtime_states.append(
            {
                "familyId": descriptor.get("familyId"),
                "enabled": runtime.get("enabled"),
                "selectedRuntimeImage": source.get("selectedRuntimeImage"),
            }
        )
    require(len(runtime_descriptors) == 21, "runtime:descriptor_count")
    checks["runtimeDescriptors"] = runtime_states

    result = {
        "schemaVersion": 1,
        "pipelineId": PIPELINE_ID,
        "status": "PASS" if not errors else "FAIL",
        "technicalOnly": True,
        "independentVisualEvaluationRequired": True,
        "errors": errors,
        "checks": checks,
    }
    report_json = ARTIFACT_ROOT / "TECHNICAL_VALIDATION.json"
    report_md = ARTIFACT_ROOT / "TECHNICAL_VALIDATION.md"
    report_json.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    lines = [
        "# POLARITY BRAWL — asset-first technical validation",
        "",
        f"**{result['status']}** — saved `.blend`, provenance, runtime gates, and exact QA image sizes.",
        "",
        f"- Mesh objects: `{checks.get('meshObjectCount', 0)}`",
        f"- KayKit FREE donor objects: `{checks.get('donorObjectCounts', {}).get('kaykitFree', 0)}`",
        f"- Quaternius Standard structural donor objects: `{checks.get('donorObjectCounts', {}).get('quaterniusStandardStructural', 0)}`",
        f"- Errors: `{len(errors)}`",
        "- This report is technical evidence only; visual acceptance remains gated by the independent evaluator.",
        "",
    ]
    if errors:
        lines.extend(["## Errors", "", *[f"- `{error}`" for error in errors], ""])
    report_md.write_text("\n".join(lines), encoding="utf-8")
    print(f"ASSET_FIRST_TECHNICAL_VALIDATION {result['status']}: {len(errors)} error(s)")
    print(report_json)
    if errors:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
