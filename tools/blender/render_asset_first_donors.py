"""Render archive-derived donor contact candidates in the locked V2 style rig."""

from __future__ import annotations

import sys
from pathlib import Path

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

from asset_first_common import (  # noqa: E402
    PIPELINE_ID,
    STYLE_ANCHOR_SHA256,
    add_box,
    clear_scene,
    collection,
    configure_scene,
    create_materials,
    import_obj_normalized,
    object_bounds,
    project_root,
    render,
    set_collection_visible,
    setup_camera,
    setup_lighting,
    write_json,
)


KAYKIT = [
    ("KK_SPACE_CARGO_A", "space-base-bits/KayKit_Space_Base_Bits_1.0_FREE/Assets/obj/cargo_A.obj", (0.90, 0.90, 0.78)),
    ("KK_SPACE_CARGO_B", "space-base-bits/KayKit_Space_Base_Bits_1.0_FREE/Assets/obj/cargo_B.obj", (1.10, 0.75, 0.78)),
    ("KK_SPACE_CONTAINER_B", "space-base-bits/KayKit_Space_Base_Bits_1.0_FREE/Assets/obj/containers_B.obj", (1.25, 0.82, 0.76)),
    ("KK_SPACE_ROOF_CARGO", "space-base-bits/KayKit_Space_Base_Bits_1.0_FREE/Assets/obj/roofmodule_cargo_A.obj", (1.20, 0.95, 0.65)),
    ("KK_RESOURCE_FUEL_BARREL", "resource-bits/KayKit_ResourceBits_1.0_FREE/Assets/obj/Fuel_A_Barrel.obj", (0.76, 0.76, 1.02)),
    ("KK_RESOURCE_JERRYCAN", "resource-bits/KayKit_ResourceBits_1.0_FREE/Assets/obj/Fuel_A_Jerrycan.obj", (0.70, 0.48, 0.90)),
    ("KK_RESOURCE_IRON_BAR", "resource-bits/KayKit_ResourceBits_1.0_FREE/Assets/obj/Iron_Bar.obj", (0.48, 1.05, 0.34)),
    ("KK_RESOURCE_PARTS_PILE", "resource-bits/KayKit_ResourceBits_1.0_FREE/Assets/obj/Parts_Pile_Medium.obj", (1.20, 1.20, 0.55)),
    ("KK_PROTO_BEAM", "prototype-bits/KayKit_Prototype_Bits_1.1_FREE/Assets/obj/Primitive_Beam.obj", (1.55, 0.50, 0.50)),
    ("KK_PROTO_BOX_B", "prototype-bits/KayKit_Prototype_Bits_1.1_FREE/Assets/obj/Box_B.obj", (0.90, 0.90, 0.85)),
    ("KK_RPG_BUCKET", "rpg-tools-bits/KayKit_RPGToolsBits_1.0_FREE/Assets/obj/bucket_metal.obj", (0.82, 0.82, 0.80)),
    ("KK_BLOCK_METAL", "block-bits/KayKit_BlockBits_1.0_FREE/Assets/obj/metal.obj", (1.10, 1.10, 0.72)),
]


QUATERNIUS = [
    ("QT_FLOOR_SIMPLE", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Platforms/Platform_Simple.obj", (2.30, 2.30, 0.09)),
    ("QT_FLOOR_CENTER", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Platforms/Platform_CenterPlate.obj", (2.30, 2.30, 0.16)),
    ("QT_FLOOR_DARK", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Platforms/Platform_DarkPlates.obj", (2.30, 2.30, 0.18)),
    ("QT_FLOOR_METAL2", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Platforms/Platform_Metal2.obj", (2.30, 2.30, 0.18)),
    ("QT_SPAWN_ROUND", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Platforms/Platform_Round1.obj", (2.30, 2.30, 0.18)),
    ("QT_FLOOR_SQUARES", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Platforms/Platform_Squares.obj", (2.30, 2.30, 0.16)),
    ("QT_WALL_SIMPLE", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Walls/ShortWall_Simple1_Straight.obj", (2.50, 0.34, 0.78)),
    ("QT_WALL_DARK", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Walls/ShortWall_DarkMetal2_Straight.obj", (2.50, 0.34, 0.78)),
    ("QT_WALL_PLATES", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Walls/ShortWall_MetalPlates_Straight.obj", (2.50, 0.34, 0.78)),
    ("QT_WALL_WHITE", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Walls/ShortWall_WhitePlate2_Straight.obj", (2.50, 0.34, 0.78)),
    ("QT_WALL_ACCENT", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Walls/ShortWall_AccentStrip_Straight.obj", (2.50, 0.34, 0.78)),
    ("QT_WALL_BAND", "quaternius-modular-scifi-standard/Modular SciFi MegaKit[Standard]/OBJ/Walls/ShortWall_Band2_Straight.obj", (2.50, 0.34, 0.78)),
]


def build() -> None:
    root = project_root(__file__)
    extracted = root / ".codex-tmp" / "asset-first-sources" / "extracted"
    output = root / "artifacts" / "polar_salvage_foundry" / "06_asset_first_pilot"
    render_root = output / "donor_candidates"

    clear_scene()
    configure_scene(384, 384, transparent=False, glow=True, samples=48)
    materials = create_materials()
    stage = collection("PB2_DONOR_CONTACT_STAGE")
    add_box(
        "PB2_DONOR_CONTACT_PLINTH",
        (3.35, 3.35, 0.12),
        (0.0, 0.0, -0.07),
        materials["PB2_FLOOR"],
        stage,
        bevel=0.12,
    )
    add_box(
        "PB2_DONOR_CONTACT_INSET",
        (2.95, 2.95, 0.035),
        (0.0, 0.0, 0.005),
        materials["PB2_GRAPHITE"],
        stage,
        bevel=0.09,
    )
    setup_camera((0.0, 0.0, 0.46), 3.65)
    setup_lighting((0.0, 0.0, 0.35))

    candidate_collections = []
    manifest = []
    for ecosystem, candidates in (("KAYKIT_FREE", KAYKIT), ("QUATERNIUS_STANDARD", QUATERNIUS)):
        for candidate_id, relative, dimensions in candidates:
            target = collection(f"PB2_CANDIDATE_{candidate_id}")
            candidate_collections.append(target)
            source = extracted / relative
            obj = import_obj_normalized(
                source,
                candidate_id,
                dimensions,
                (0.0, 0.0, 0.04),
                materials["PB2_STEEL_MID"],
                target,
                ecosystem=ecosystem,
                tier="FREE" if ecosystem == "KAYKIT_FREE" else "Standard FREE",
                bevel=0.025 if ecosystem == "KAYKIT_FREE" else 0.018,
            )
            low, high = object_bounds([obj])
            manifest.append(
                {
                    "candidateId": candidate_id,
                    "ecosystem": ecosystem,
                    "sourceFile": source.relative_to(root).as_posix(),
                    "normalizedDimensionsM": [round(value, 4) for value in dimensions],
                    "boundsM": {
                        "min": [round(value, 4) for value in low],
                        "max": [round(value, 4) for value in high],
                    },
                    "verticesAfterBevel": len(obj.data.vertices),
                    "trianglesAfterBevel": sum(len(poly.vertices) - 2 for poly in obj.data.polygons),
                    "sourceMaterialsRetained": False,
                }
            )

    for target in candidate_collections:
        set_collection_visible(target, False)
    for target in candidate_collections:
        set_collection_visible(target, True)
        render(render_root / f"{target.name.removeprefix('PB2_CANDIDATE_')}.png", 384, 384)
        set_collection_visible(target, False)

    write_json(
        output / "DONOR_CANDIDATES.manifest.json",
        {
            "schemaVersion": 1,
            "projectId": "WEB-002",
            "pipelineId": PIPELINE_ID,
            "styleAnchorSha256": STYLE_ANCHOR_SHA256,
            "camera": {"projection": "ORTHOGRAPHIC", "elevationDegrees": 35, "azimuthDegrees": 45},
            "canonicalMaterialOnly": True,
            "candidates": manifest,
        },
    )
    print(f"DONOR_CONTACT_RENDER PASS: {len(manifest)} archive-derived candidates")


if __name__ == "__main__":
    build()
