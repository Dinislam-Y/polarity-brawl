"""Build the canonical POLAR SALVAGE FOUNDRY Blender master scene."""

from __future__ import annotations

import math
import sys
from pathlib import Path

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
    add_beveled_box,
    add_beveled_cylinder,
    add_ring_segment,
    build_material_library,
    clear_scene,
    configure_scene,
    get_or_create_collection,
    project_root_from_script,
    render_still,
    save_blend,
    setup_camera,
    setup_lighting,
    write_json,
)


def build() -> None:
    project_root = project_root_from_script(__file__)
    blend_root = project_root / "art" / "blender"
    preview_path = blend_root / "previews" / "POLAR_SALVAGE_MASTER_PREVIEW.png"
    blend_path = blend_root / "POLAR_SALVAGE_MASTER.blend"
    manifest_path = blend_root / "POLAR_SALVAGE_MASTER.manifest.json"

    clear_scene()
    configure_scene(render_size=768, transparent=False)
    materials = build_material_library()
    collection = get_or_create_collection("PB_MASTER_KIT_PREVIEW")

    add_beveled_box(
        "PB_MASTER_STAGE",
        (8.4, 5.8, 0.24),
        (0.0, 0.0, -0.17),
        materials["PB_MAT_STEEL_BLUE"],
        collection,
        bevel=0.14,
    )
    add_beveled_box(
        "PB_MASTER_STAGE_INSET",
        (7.65, 5.05, 0.10),
        (0.0, 0.0, -0.01),
        materials["PB_MAT_GRAPHITE"],
        collection,
        bevel=0.11,
    )

    swatches = [
        ("PB_MAT_ICE_WHITE", -2.7, 1.45),
        ("PB_MAT_STEEL_BLUE", -0.9, 1.45),
        ("PB_MAT_GRAPHITE", 0.9, 1.45),
        ("PB_MAT_FROST", 2.7, 1.45),
        ("PB_MAT_CYAN_EMISSIVE", -1.8, -1.15),
        ("PB_MAT_AMBER_EMISSIVE", 0.0, -1.15),
        ("PB_MAT_CORAL_EMISSIVE", 1.8, -1.15),
    ]
    for index, (material_name, x, y) in enumerate(swatches):
        add_beveled_cylinder(
            f"PB_SWATCH_{index + 1:02d}_{material_name}",
            radius=0.58,
            depth=0.34,
            location=(x, y, 0.25),
            material=materials[material_name],
            collection=collection,
            bevel=0.06,
            vertices=12,
        )

    add_ring_segment(
        "PB_SAMPLE_SPLIT_RING_LEFT",
        inner_radius=0.62,
        outer_radius=0.92,
        depth=0.26,
        start_degrees=34,
        end_degrees=146,
        location=(0.0, 0.0, 0.46),
        material=materials["PB_MAT_ICE_WHITE"],
        collection=collection,
        bevel=0.055,
        segments=16,
    )
    add_ring_segment(
        "PB_SAMPLE_SPLIT_RING_RIGHT",
        inner_radius=0.62,
        outer_radius=0.92,
        depth=0.26,
        start_degrees=214,
        end_degrees=326,
        location=(0.0, 0.0, 0.46),
        material=materials["PB_MAT_ICE_WHITE"],
        collection=collection,
        bevel=0.055,
        segments=16,
    )
    add_beveled_cylinder(
        "PB_SAMPLE_CORE",
        radius=0.54,
        depth=0.42,
        location=(0.0, 0.0, 0.37),
        material=materials["PB_MAT_STEEL_BLUE"],
        collection=collection,
        bevel=0.07,
        vertices=12,
    )
    add_beveled_cylinder(
        "PB_SAMPLE_CORE_LIGHT",
        radius=0.24,
        depth=0.08,
        location=(0.0, 0.0, 0.62),
        material=materials["PB_MAT_CYAN_EMISSIVE"],
        collection=collection,
        bevel=0.025,
        vertices=12,
    )

    setup_camera(target=(0.0, 0.0, 0.35), ortho_scale=9.5)
    setup_lighting(target=(0.0, 0.0, 0.25))
    render_still(preview_path, render_size=768)
    save_blend(blend_path)
    write_json(
        manifest_path,
        {
            "schemaVersion": 1,
            "projectId": "WEB-002",
            "themeId": "POLAR_SALVAGE_FOUNDRY",
            "kitVersion": KIT_VERSION,
            "styleAnchorSha256": STYLE_ANCHOR_SHA256,
            "blenderUnitsPerGameplayUnit": 1.0,
            "nominalPixelsPerUnit": NOMINAL_PIXELS_PER_UNIT,
            "camera": {
                "type": "ORTHOGRAPHIC",
                "yawDegrees": CAMERA_YAW_DEGREES,
                "elevationDegrees": CAMERA_ELEVATION_DEGREES,
            },
            "wideBevelRangeUnits": [0.035, 0.14],
            "materials": list(PALETTE.keys()),
            "outputs": {
                "blend": str(blend_path.relative_to(project_root)),
                "preview": str(preview_path.relative_to(project_root)),
            },
        },
    )


if __name__ == "__main__":
    build()

