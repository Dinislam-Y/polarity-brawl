#!/usr/bin/env python3
"""Audit the exact FREE/Standard donor archives used by the asset-first pilot."""

from __future__ import annotations

import hashlib
import json
import zipfile
from collections import Counter
from datetime import date
from pathlib import Path


PROJECT_ROOT = Path(__file__).resolve().parents[2]
SOURCE_ROOT = PROJECT_ROOT / ".codex-tmp" / "asset-first-sources"
ARCHIVE_ROOT = SOURCE_ROOT / "archives"
EXTRACT_ROOT = SOURCE_ROOT / "extracted"
OUTPUT_ROOT = (
    PROJECT_ROOT
    / "artifacts"
    / "polar_salvage_foundry"
    / "06_asset_first_pilot"
)


PACKS = [
    {
        "id": "KAYKIT_SPACE_BASE_BITS_FREE",
        "publisher": "Kay Lousberg",
        "tier": "FREE",
        "archive": "kaykit_space_base_bits_free.zip",
        "extracted": "space-base-bits",
        "assetUrl": "https://kaylousberg.itch.io/space-base-bits",
        "licenseGlob": "*/License.txt",
        "pageAdvertisedModels": "48+",
    },
    {
        "id": "KAYKIT_RESOURCE_BITS_FREE",
        "publisher": "Kay Lousberg",
        "tier": "FREE",
        "archive": "kaykit_resource_bits_free.zip",
        "extracted": "resource-bits",
        "assetUrl": "https://kaylousberg.itch.io/resource-bits",
        "licenseGlob": "*/License.txt",
        "pageAdvertisedModels": "75+",
    },
    {
        "id": "KAYKIT_PROTOTYPE_BITS_FREE",
        "publisher": "Kay Lousberg",
        "tier": "FREE",
        "archive": "kaykit_prototype_bits_free.zip",
        "extracted": "prototype-bits",
        "assetUrl": "https://kaylousberg.itch.io/prototype-bits",
        "licenseGlob": "*/License.txt",
        "pageAdvertisedModels": "64+",
    },
    {
        "id": "KAYKIT_RPG_TOOLS_BITS_FREE",
        "publisher": "Kay Lousberg",
        "tier": "FREE",
        "archive": "kaykit_rpg_tools_bits_free.zip",
        "extracted": "rpg-tools-bits",
        "assetUrl": "https://kaylousberg.itch.io/rpg-tools-bits",
        "licenseGlob": "*/License.txt",
        "pageAdvertisedModels": "45+",
    },
    {
        "id": "KAYKIT_BLOCK_BITS_FREE",
        "publisher": "Kay Lousberg",
        "tier": "FREE",
        "archive": "kaykit_block_bits_free.zip",
        "extracted": "block-bits",
        "assetUrl": "https://kaylousberg.itch.io/block-bits",
        "licenseGlob": "*/License.txt",
        "pageAdvertisedModels": "32+",
    },
    {
        "id": "QUATERNIUS_MODULAR_SCIFI_STANDARD",
        "publisher": "Quaternius",
        "tier": "Standard FREE",
        "archive": "quaternius_modular_scifi_megakit_standard.zip",
        "extracted": "quaternius-modular-scifi-standard",
        "assetUrl": "https://opengameart.org/content/modular-sci-fi-megakit",
        "creatorUrl": "https://quaternius.com/packs/modularscifimegakit.html",
        "licenseGlob": "*/License_Standard.txt",
        "pageAdvertisedModels": "190",
    },
]


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def extension_counts(names: list[str]) -> dict[str, int]:
    counts: Counter[str] = Counter()
    for name in names:
        suffix = Path(name).suffix.lower() or "[no_extension]"
        counts[suffix] += 1
    return dict(sorted(counts.items()))


def audit_pack(definition: dict[str, str]) -> dict[str, object]:
    archive_path = ARCHIVE_ROOT / definition["archive"]
    extracted_root = EXTRACT_ROOT / definition["extracted"]
    if not archive_path.is_file():
        raise FileNotFoundError(archive_path)
    if not extracted_root.is_dir():
        raise FileNotFoundError(extracted_root)

    with zipfile.ZipFile(archive_path) as archive:
        bad_member = archive.testzip()
        if bad_member is not None:
            raise RuntimeError(f"Corrupt ZIP member in {archive_path.name}: {bad_member}")
        names = sorted(member.filename for member in archive.infolist() if not member.is_dir())

    license_paths = sorted(extracted_root.glob(definition["licenseGlob"]))
    if len(license_paths) != 1:
        raise RuntimeError(
            f"Expected one license for {definition['id']}, found {len(license_paths)}"
        )
    license_text = license_paths[0].read_text(encoding="utf-8", errors="replace")
    lower_license = license_text.lower()
    license_pass = "cc0" in lower_license or "creative commons zero" in lower_license
    if definition["publisher"] == "Kay Lousberg":
        license_pass = license_pass and "commercial projects" in lower_license
    else:
        license_pass = license_pass and "standard free version" in lower_license

    lower_names = [name.lower() for name in names]
    tier_path_pass = not any(
        "/extra/" in name or "/source/" in name or "/pro/" in name
        for name in lower_names
    )
    blend_count = sum(name.endswith(".blend") for name in lower_names)
    exchange_counts = {
        extension: sum(name.endswith(extension) for name in lower_names)
        for extension in (".obj", ".fbx", ".gltf", ".glb")
    }
    content_pass = (
        exchange_counts[".obj"] > 0
        and exchange_counts[".fbx"] > 0
        and exchange_counts[".gltf"] > 0
    )
    paid_tier_exclusion_pass = tier_path_pass and blend_count == 0

    return {
        **definition,
        "archivePath": archive_path.relative_to(PROJECT_ROOT).as_posix(),
        "archiveBytes": archive_path.stat().st_size,
        "sha256": sha256(archive_path),
        "zipMemberCount": len(names),
        "extensionCounts": extension_counts(names),
        "exchangeMeshCounts": exchange_counts,
        "licensePath": license_paths[0].relative_to(PROJECT_ROOT).as_posix(),
        "license": "CC0 1.0 Universal",
        "commercialUse": True,
        "modification": True,
        "attributionRequired": False,
        "standaloneRawRedistributionPolicy": (
            "Legally permitted by CC0; excluded from the game/runtime and not delivered "
            "as a standalone resale."
        ),
        "checks": {
            "zipIntegrity": True,
            "licenseText": license_pass,
            "exchangeMeshesPresent": content_pass,
            "paidTierPathsExcluded": paid_tier_exclusion_pass,
            "blendSourceTierExcluded": blend_count == 0,
        },
        "status": (
            "PASS"
            if license_pass and content_pass and paid_tier_exclusion_pass
            else "FAIL"
        ),
    }


def markdown_report(result: dict[str, object]) -> str:
    lines = [
        "# POLARITY BRAWL — source archive and license audit",
        "",
        f"Evidence date: `{result['evidenceDate']}`  ",
        "Scope: exact KayKit `FREE` archives and Quaternius Modular Sci-Fi `Standard` only.",
        "",
        "## Decision",
        "",
        f"**{result['overallStatus']}** — all six downloaded archives pass ZIP integrity, "
        "contain editable exchange meshes, carry CC0 1.0 evidence, and contain no "
        "`.blend` Source-tier payload. Raw archives stay under `.codex-tmp` and are never "
        "bound into the game.",
        "",
        "| Pack | Exact tier | OBJ | FBX | glTF | SHA-256 | Result |",
        "|---|---|---:|---:|---:|---|---|",
    ]
    for pack in result["packs"]:
        counts = pack["exchangeMeshCounts"]
        lines.append(
            f"| {pack['id']} | {pack['tier']} | {counts['.obj']} | {counts['.fbx']} | "
            f"{counts['.gltf']} | `{pack['sha256']}` | **{pack['status']}** |"
        )
    lines.extend(
        [
            "",
            "## Binding rules",
            "",
            "- KayKit FREE is the primary donor ecosystem for neutral salvage geometry only.",
            "- Quaternius Standard is restricted to floor, boundary wall, and spawn pad.",
            "- Core, PULL/PUSH VFX, gear, hazards, and center reactor must be original meshes.",
            "- `Extra`, `Source`, `PRO`, store-gallery-only, logo/decal, alien, and cable-clutter "
            "content is rejected.",
            "- Donor source materials are discarded; geometry is rescaled, re-beveled, "
            "re-pivoted, and assigned only the POLAR SALVAGE material library.",
            "",
            "## License interpretation",
            "",
            "CC0 permits copying, modification, distribution, and commercial use without "
            "mandatory attribution. This is an operational asset audit, not legal advice. "
            "Attribution will still be retained in the source manifest as provenance.",
            "",
            "Official evidence:",
            "",
            "- KayKit asset pages are recorded per pack in the JSON report.",
            "- Quaternius Standard: https://opengameart.org/content/modular-sci-fi-megakit",
            "- Quaternius creator page: https://quaternius.com/packs/modularscifimegakit.html",
            "- CC0 1.0 deed: https://creativecommons.org/publicdomain/zero/1.0/",
            "",
        ]
    )
    return "\n".join(lines)


def main() -> None:
    packs = [audit_pack(pack) for pack in PACKS]
    overall_status = "PASS" if all(pack["status"] == "PASS" for pack in packs) else "FAIL"
    result = {
        "schemaVersion": 1,
        "projectId": "WEB-002",
        "themeId": "POLAR_SALVAGE_FOUNDRY",
        "pipelineId": "ASSET_FIRST_UNIFIED_STYLE_V2",
        "evidenceDate": date.today().isoformat(),
        "overallStatus": overall_status,
        "license": "CC0 1.0 Universal",
        "licenseUrl": "https://creativecommons.org/publicdomain/zero/1.0/",
        "runtimeBindingAllowed": False,
        "rawArchiveDeliveryAllowed": False,
        "packs": packs,
    }
    OUTPUT_ROOT.mkdir(parents=True, exist_ok=True)
    json_path = OUTPUT_ROOT / "SOURCE_AUDIT.json"
    md_path = OUTPUT_ROOT / "SOURCE_AUDIT.md"
    json_path.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    md_path.write_text(markdown_report(result), encoding="utf-8")
    print(f"SOURCE_AUDIT {overall_status}: {len(packs)} exact archives")
    print(json_path)
    print(md_path)
    if overall_status != "PASS":
        raise SystemExit(1)


if __name__ == "__main__":
    main()
