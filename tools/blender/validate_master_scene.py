"""Fail-fast structural validation for POLAR_SALVAGE_MASTER.blend."""

from __future__ import annotations

import json
import sys
from pathlib import Path

import bpy

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

from polar_salvage_common import (  # noqa: E402
    CAMERA_ELEVATION_DEGREES,
    CAMERA_YAW_DEGREES,
    KIT_VERSION,
    NOMINAL_PIXELS_PER_UNIT,
    PALETTE,
    STYLE_ANCHOR_SHA256,
    project_root_from_script,
)


def require(condition: bool, message: str) -> None:
    if not condition:
        raise AssertionError(message)


def validate() -> None:
    root = project_root_from_script(__file__)
    scene = bpy.context.scene
    require(scene.get("pb_project_id") == "WEB-002", "project ID is missing")
    require(scene.get("pb_theme_id") == "POLAR_SALVAGE_FOUNDRY", "theme ID is missing")
    require(scene.get("pb_kit_version") == KIT_VERSION, "kit version mismatch")
    require(scene.get("pb_style_anchor_sha256") == STYLE_ANCHOR_SHA256, "Style Anchor hash mismatch")
    require(scene.get("pb_nominal_pixels_per_unit") == NOMINAL_PIXELS_PER_UNIT, "PPU mismatch")
    require(scene.unit_settings.system == "METRIC", "scene must use metric units")
    require(abs(scene.unit_settings.scale_length - 1.0) < 1e-6, "1 BU must equal 1 gameplay unit")
    require(scene.render.engine in {"BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"}, "Eevee is required")

    camera = scene.camera
    require(camera is not None, "orthographic camera is missing")
    require(camera.type == "CAMERA" and camera.data.type == "ORTHO", "camera must be orthographic")
    require(camera.get("pb_camera_yaw_degrees") == CAMERA_YAW_DEGREES, "camera yaw mismatch")
    require(
        camera.get("pb_camera_elevation_degrees") == CAMERA_ELEVATION_DEGREES,
        "camera elevation mismatch",
    )

    missing_materials = sorted(set(PALETTE) - set(bpy.data.materials.keys()))
    require(not missing_materials, f"missing canonical materials: {missing_materials}")
    expected_lights = {"PB_KEY_COLD", "PB_FILL_COLD"}
    require(expected_lights <= set(bpy.data.objects.keys()), "canonical two-light rig is incomplete")
    require("PB_MASTER_KIT_PREVIEW" in bpy.data.collections, "master preview collection is missing")

    preview_path = root / "art" / "blender" / "previews" / "POLAR_SALVAGE_MASTER_PREVIEW.png"
    manifest_path = root / "art" / "blender" / "POLAR_SALVAGE_MASTER.manifest.json"
    require(preview_path.is_file() and preview_path.stat().st_size > 8_000, "master preview is missing/empty")
    require(manifest_path.is_file(), "master manifest is missing")
    preview = bpy.data.images.load(str(preview_path), check_existing=False)
    require(tuple(preview.size) == (768, 768), f"unexpected preview size: {tuple(preview.size)}")

    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    require(manifest.get("schemaVersion") == 1, "manifest schema mismatch")
    require(manifest.get("kitVersion") == KIT_VERSION, "manifest kit version mismatch")
    require(manifest.get("styleAnchorSha256") == STYLE_ANCHOR_SHA256, "manifest anchor mismatch")
    require(len(manifest.get("materials", [])) == len(PALETTE), "manifest material count mismatch")
    print("MASTER_KIT_VALIDATION PASS: camera 2/2, lights 2/2, materials 8/8, outputs 3/3")


if __name__ == "__main__":
    validate()
