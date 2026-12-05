#!/usr/bin/env python3
"""Generate and validate the deterministic Warm Paper Unity UI handoff assets."""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import random
import shutil
import struct
from pathlib import Path

try:
    from PIL import Image, ImageDraw, ImageFont
except ModuleNotFoundError:  # Validation intentionally works without Pillow.
    Image = None
    ImageDraw = None
    ImageFont = None


ROOT = Path(__file__).resolve().parents[1]
UNITY_ROOT = ROOT / "UnityProject/Assets/PolarityBrawl/Art/Project/UI/WarmPaper"
COMPONENT_ROOT = UNITY_ROOT / "Components"
ICON_ROOT = UNITY_ROOT / "Icons"
HANDOFF_ROOT = ROOT / "docs/ui/warm-paper-handoff"
REFERENCE_ROOT = HANDOFF_ROOT / "references"
BREE_PARENT = ROOT / "UnityProject/Assets/PolarityBrawl/Art/ThirdParty/GoogleFonts"
BREE_ROOT = BREE_PARENT / "BreeSerif"
BREE_FONT = BREE_ROOT / "BreeSerif-Regular.ttf"
SUPERSAMPLE = 4
WHITE = (255, 255, 255, 255)
TRANSPARENT = (0, 0, 0, 0)


COMPONENTS = {
    "PB_UI_WarmRounded64.png": {"size": (64, 64), "border": (18, 18, 18, 18)},
    "PB_UI_WarmOutline64.png": {"size": (64, 64), "border": (18, 18, 18, 18)},
    "PB_UI_WarmHighlight64.png": {"size": (64, 64), "border": (18, 18, 18, 18)},
    "PB_UI_WarmFocus64.png": {"size": (64, 64), "border": (18, 18, 18, 18)},
    "PB_UI_WarmCircle64.png": {"size": (64, 64), "border": (0, 0, 0, 0)},
    "PB_UI_WarmCircleOutline64.png": {"size": (64, 64), "border": (0, 0, 0, 0)},
    "PB_UI_WarmTrack64x16.png": {"size": (64, 16), "border": (8, 7, 8, 7)},
    "PB_UI_WarmPaperNoise128.png": {"size": (128, 128), "border": None},
}

ICONS = (
    "PB_UI_IconBack64.png",
    "PB_UI_IconBolt64.png",
    "PB_UI_IconClock64.png",
    "PB_UI_IconExit64.png",
    "PB_UI_IconGhost64.png",
    "PB_UI_IconPause64.png",
    "PB_UI_IconPlay64.png",
    "PB_UI_IconPlayer64.png",
    "PB_UI_IconRestart64.png",
    "PB_UI_IconScore64.png",
    "PB_UI_IconSettings64.png",
    "PB_UI_IconSound64.png",
)

APPROVED_REFERENCE_SHA256 = {
    "PB_UI_Reference_HUD_TopAppBar_Approved.png": "efa84dd683b3a11eb8e4678169fa9c1edf80dfa0e07ac65fb636c4e7ef6b0d74",
    "PB_UI_Reference_Pause_Approved.png": "425575ee5b052f5580553b205d0e904e37d517035a49f205045a287fdec31dec",
    "PB_UI_Reference_Settings_Approved.png": "f1d825c877dbddc2a9dc8a9ef457fbf67ac90253db4fa5dbaf18a1313f8f8282",
}

REQUIRED_EXCLUSIONS = {
    "quality-performance-setting",
    "hud-network-or-disconnected-wifi-indicator",
    "mobile-default-hover-demo-buttons",
}


def stable_guid(path: Path) -> str:
    relative = path.relative_to(ROOT).as_posix()
    return hashlib.md5(f"polarity-brawl-warm-paper-v1:{relative}".encode()).hexdigest()


def require_pillow() -> None:
    if Image is None:
        raise SystemExit(
            "Generation requires Pillow. Validation does not: run with --validate-only, "
            "or use the Codex bundled workspace Python runtime for generation."
        )


def png_info(path: Path) -> tuple[tuple[int, int], str]:
    header = path.read_bytes()[:26]
    if len(header) < 26 or header[:8] != b"\x89PNG\r\n\x1a\n" or header[12:16] != b"IHDR":
        raise ValueError("not a valid PNG header")
    width, height, bit_depth, color_type = struct.unpack(">IIBB", header[16:26])
    modes = {0: "L", 2: "RGB", 3: "P", 4: "LA", 6: "RGBA"}
    mode = modes.get(color_type, f"color-type-{color_type}")
    if bit_depth != 8:
        mode = f"{mode}/{bit_depth}-bit"
    return (width, height), mode


def new_canvas(width: int = 64, height: int = 64) -> Image.Image:
    return Image.new("RGBA", (width * SUPERSAMPLE, height * SUPERSAMPLE), TRANSPARENT)


def s(value: float) -> int:
    return round(value * SUPERSAMPLE)


def box(left: float, top: float, right: float, bottom: float) -> tuple[int, int, int, int]:
    return s(left), s(top), s(right), s(bottom)


def points(values: list[tuple[float, float]]) -> list[tuple[int, int]]:
    return [(s(x), s(y)) for x, y in values]


def save_downsampled(image: Image.Image, path: Path, size: tuple[int, int]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    image.resize(size, Image.Resampling.LANCZOS).save(path, optimize=True)


def generate_components() -> None:
    rounded = new_canvas()
    ImageDraw.Draw(rounded).rounded_rectangle(box(1, 1, 63, 63), radius=s(17), fill=WHITE)
    save_downsampled(rounded, COMPONENT_ROOT / "PB_UI_WarmRounded64.png", (64, 64))

    outline = new_canvas()
    ImageDraw.Draw(outline).rounded_rectangle(
        box(2, 2, 62, 62), radius=s(16), outline=WHITE, width=s(2)
    )
    save_downsampled(outline, COMPONENT_ROOT / "PB_UI_WarmOutline64.png", (64, 64))

    focus = new_canvas()
    ImageDraw.Draw(focus).rounded_rectangle(
        box(2, 2, 62, 62), radius=s(16), outline=WHITE, width=s(4)
    )
    save_downsampled(focus, COMPONENT_ROOT / "PB_UI_WarmFocus64.png", (64, 64))

    highlight = new_canvas()
    mask = Image.new("L", highlight.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle(box(1, 1, 63, 63), radius=s(17), fill=255)
    alpha = Image.new("L", highlight.size, 0)
    alpha_pixels = alpha.load()
    for y in range(s(34)):
        logical_y = y / SUPERSAMPLE
        value = round(max(0, 48 * (1 - logical_y / 34)))
        for x in range(highlight.width):
            alpha_pixels[x, y] = value
    alpha = Image.composite(alpha, Image.new("L", alpha.size, 0), mask)
    highlight.putalpha(alpha)
    highlight.paste((255, 255, 255, 0), (0, 0, highlight.width, highlight.height))
    highlight.putalpha(alpha)
    save_downsampled(highlight, COMPONENT_ROOT / "PB_UI_WarmHighlight64.png", (64, 64))

    circle = new_canvas()
    ImageDraw.Draw(circle).ellipse(box(2, 2, 62, 62), fill=WHITE)
    save_downsampled(circle, COMPONENT_ROOT / "PB_UI_WarmCircle64.png", (64, 64))

    circle_outline = new_canvas()
    ImageDraw.Draw(circle_outline).ellipse(box(3, 3, 61, 61), outline=WHITE, width=s(2))
    save_downsampled(circle_outline, COMPONENT_ROOT / "PB_UI_WarmCircleOutline64.png", (64, 64))

    track = new_canvas(64, 16)
    ImageDraw.Draw(track).rounded_rectangle(box(0.5, 0.5, 63.5, 15.5), radius=s(7.5), fill=WHITE)
    save_downsampled(track, COMPONENT_ROOT / "PB_UI_WarmTrack64x16.png", (64, 16))

    rng = random.Random(19790518)
    noise = Image.new("RGBA", (128, 128), TRANSPARENT)
    pixels = noise.load()
    for y in range(128):
        for x in range(128):
            shade = rng.choice((86, 112, 146, 186, 224))
            alpha_value = rng.randrange(0, 10)
            pixels[x, y] = (shade, shade, shade, alpha_value)
    noise.save(COMPONENT_ROOT / "PB_UI_WarmPaperNoise128.png", optimize=True)


def icon_canvas() -> tuple[Image.Image, ImageDraw.ImageDraw]:
    image = new_canvas()
    return image, ImageDraw.Draw(image)


def draw_icons() -> None:
    image, draw = icon_canvas()
    draw.line(points([(46, 14), (22, 32), (46, 50)]), fill=WHITE, width=s(6), joint="curve")
    draw.line(points([(24, 32), (54, 32)]), fill=WHITE, width=s(6))
    save_downsampled(image, ICON_ROOT / "PB_UI_IconBack64.png", (64, 64))

    image, draw = icon_canvas()
    draw.polygon(points([(37, 5), (16, 35), (29, 35), (25, 59), (49, 27), (35, 27)]), fill=WHITE)
    save_downsampled(image, ICON_ROOT / "PB_UI_IconBolt64.png", (64, 64))

    image, draw = icon_canvas()
    draw.ellipse(box(8, 8, 56, 56), outline=WHITE, width=s(5))
    draw.line(points([(32, 18), (32, 34), (43, 41)]), fill=WHITE, width=s(5), joint="curve")
    save_downsampled(image, ICON_ROOT / "PB_UI_IconClock64.png", (64, 64))

    image, draw = icon_canvas()
    draw.rounded_rectangle(box(12, 9, 39, 55), radius=s(3), outline=WHITE, width=s(5))
    draw.line(points([(27, 32), (55, 32)]), fill=WHITE, width=s(5))
    draw.polygon(points([(46, 21), (58, 32), (46, 43)]), fill=WHITE)
    save_downsampled(image, ICON_ROOT / "PB_UI_IconExit64.png", (64, 64))

    image, draw = icon_canvas()
    draw.rounded_rectangle(box(13, 8, 51, 48), radius=s(18), fill=WHITE)
    draw.polygon(points([(13, 37), (21, 55), (29, 47), (37, 55), (45, 47), (51, 55), (51, 37)]), fill=WHITE)
    draw.ellipse(box(23, 24, 28, 30), fill=TRANSPARENT)
    draw.ellipse(box(36, 24, 41, 30), fill=TRANSPARENT)
    save_downsampled(image, ICON_ROOT / "PB_UI_IconGhost64.png", (64, 64))

    image, draw = icon_canvas()
    draw.rounded_rectangle(box(17, 10, 27, 54), radius=s(4), fill=WHITE)
    draw.rounded_rectangle(box(37, 10, 47, 54), radius=s(4), fill=WHITE)
    save_downsampled(image, ICON_ROOT / "PB_UI_IconPause64.png", (64, 64))

    image, draw = icon_canvas()
    draw.polygon(points([(19, 10), (53, 32), (19, 54)]), fill=WHITE)
    save_downsampled(image, ICON_ROOT / "PB_UI_IconPlay64.png", (64, 64))

    image, draw = icon_canvas()
    draw.ellipse(box(23, 8, 41, 26), fill=WHITE)
    draw.rounded_rectangle(box(13, 29, 51, 56), radius=s(14), fill=WHITE)
    save_downsampled(image, ICON_ROOT / "PB_UI_IconPlayer64.png", (64, 64))

    image, draw = icon_canvas()
    draw.arc(box(9, 9, 55, 55), start=38, end=330, fill=WHITE, width=s(6))
    draw.polygon(points([(45, 7), (58, 14), (46, 23)]), fill=WHITE)
    save_downsampled(image, ICON_ROOT / "PB_UI_IconRestart64.png", (64, 64))

    image, draw = icon_canvas()
    draw.polygon(points([(14, 12), (50, 12), (46, 33), (38, 41), (26, 41), (18, 33)]), fill=WHITE)
    draw.line(points([(14, 17), (7, 17), (10, 31), (20, 34)]), fill=WHITE, width=s(4), joint="curve")
    draw.line(points([(50, 17), (57, 17), (54, 31), (44, 34)]), fill=WHITE, width=s(4), joint="curve")
    draw.rectangle(box(28, 40, 36, 52), fill=WHITE)
    draw.rounded_rectangle(box(20, 50, 44, 57), radius=s(2), fill=WHITE)
    save_downsampled(image, ICON_ROOT / "PB_UI_IconScore64.png", (64, 64))

    image, draw = icon_canvas()
    gear_points = []
    for index in range(32):
        angle = -math.pi / 2 + index * math.pi / 16
        radius = (27, 23, 23, 27)[index % 4]
        gear_points.append((32 + math.cos(angle) * radius, 32 + math.sin(angle) * radius))
    draw.polygon(points(gear_points), fill=WHITE)
    draw.ellipse(box(18, 18, 46, 46), fill=WHITE)
    draw.ellipse(box(27, 27, 37, 37), fill=TRANSPARENT)
    save_downsampled(image, ICON_ROOT / "PB_UI_IconSettings64.png", (64, 64))

    image, draw = icon_canvas()
    draw.polygon(points([(8, 25), (18, 25), (30, 14), (30, 50), (18, 39), (8, 39)]), fill=WHITE)
    draw.arc(box(28, 19, 49, 45), start=-55, end=55, fill=WHITE, width=s(4))
    draw.arc(box(30, 12, 59, 52), start=-55, end=55, fill=WHITE, width=s(4))
    save_downsampled(image, ICON_ROOT / "PB_UI_IconSound64.png", (64, 64))


def texture_meta(path: Path, border: tuple[int, int, int, int] | None, repeat: bool = False) -> str:
    sprite = border is not None
    border_value = border or (0, 0, 0, 0)
    texture_type = 8 if sprite else 0
    sprite_mode = 1 if sprite else 0
    wrap = 0 if repeat else 1
    return f"""fileFormatVersion: 2
guid: {stable_guid(path)}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 0
    sRGBTexture: 1
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
  isReadable: 0
  streamingMipmaps: 0
  vTOnly: 0
  ignoreMipmapLimit: 0
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: {wrap}
    wrapV: {wrap}
    wrapW: {wrap}
  nPOTScale: 0
  lightmap: 0
  compressionQuality: 50
  spriteMode: {sprite_mode}
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {{x: 0.5, y: 0.5}}
  spritePixelsToUnits: 64
  spriteBorder: {{x: {border_value[0]}, y: {border_value[1]}, z: {border_value[2]}, w: {border_value[3]}}}
  spriteGenerateFallbackPhysicsShape: 0
  alphaUsage: 1
  alphaIsTransparency: 1
  spriteTessellationDetail: -1
  textureType: {texture_type}
  textureShape: 1
  singleChannelComponent: 0
  flipbookRows: 1
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 2048
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    customData:
    physicsShape: []
    bones: []
    spriteID: 5e97eb03825dee720800000000000000
    internalID: 0
    vertices: []
    indices:
    edges: []
    weights: []
    secondaryTextures: []
    spriteCustomMetadata:
      entries: []
    nameFileIdTable: {{}}
  mipmapLimitGroupName:
  pSDRemoveMatte: 0
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def folder_meta(path: Path) -> str:
    return f"""fileFormatVersion: 2
guid: {stable_guid(path)}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def font_meta(path: Path) -> str:
    return f"""fileFormatVersion: 2
guid: {stable_guid(path)}
TrueTypeFontImporter:
  externalObjects: {{}}
  serializedVersion: 4
  fontSize: 16
  forceTextureCase: -2
  characterSpacing: 0
  characterPadding: 1
  includeFontData: 1
  fontNames:
  - Bree Serif
  fallbackFontReferences: []
  customCharacters:
  fontRenderingMode: 0
  ascentCalculationMode: 1
  useLegacyBoundsCalculation: 0
  shouldRoundAdvanceValue: 1
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def default_meta(path: Path) -> str:
    return f"""fileFormatVersion: 2
guid: {stable_guid(path)}
DefaultImporter:
  externalObjects: {{}}
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def write_unity_meta() -> None:
    for directory in (UNITY_ROOT, COMPONENT_ROOT, ICON_ROOT, BREE_PARENT, BREE_ROOT):
        Path(f"{directory}.meta").write_text(folder_meta(directory), encoding="utf-8")

    for name, spec in COMPONENTS.items():
        path = COMPONENT_ROOT / name
        meta = texture_meta(path, spec["border"], repeat=name.endswith("Noise128.png"))
        Path(f"{path}.meta").write_text(meta, encoding="utf-8")

    for name in ICONS:
        path = ICON_ROOT / name
        Path(f"{path}.meta").write_text(texture_meta(path, (0, 0, 0, 0)), encoding="utf-8")

    unity_readme = UNITY_ROOT / "README.md"
    if unity_readme.exists():
        Path(f"{unity_readme}.meta").write_text(default_meta(unity_readme), encoding="utf-8")

    if BREE_FONT.exists():
        Path(f"{BREE_FONT}.meta").write_text(font_meta(BREE_FONT), encoding="utf-8")
    for support_name in ("OFL.txt", "README.md"):
        path = BREE_ROOT / support_name
        if path.exists():
            Path(f"{path}.meta").write_text(default_meta(path), encoding="utf-8")


def clean_hud_reference(source: Path) -> Path:
    image = Image.open(source).convert("RGB")
    if image.size != (1536, 1024):
        raise ValueError(f"HUD reference must be 1536x1024, got {image.size}")

    # Reconstruct only the approved app bars instead of retaining any excluded
    # concept-board content. This intentionally omits the disconnected-network
    # glyph and the mobile DEFAULT/HOVER demo below the game frame.
    crop = Image.new("RGB", (1536, 248), (250, 247, 241))
    draw = ImageDraw.Draw(crop)
    font_root = ROOT / "UnityProject/Assets/PolarityBrawl/Art/Project/Fonts"
    bold_28 = ImageFont.truetype(str(font_root / "AtkinsonHyperlegible-Bold.otf"), 28)
    bold_18 = ImageFont.truetype(str(font_root / "AtkinsonHyperlegible-Bold.otf"), 18)
    bold_15 = ImageFont.truetype(str(font_root / "AtkinsonHyperlegible-Bold.otf"), 15)
    bold_13 = ImageFont.truetype(str(font_root / "AtkinsonHyperlegible-Bold.otf"), 13)
    bold_11 = ImageFont.truetype(str(font_root / "AtkinsonHyperlegible-Bold.otf"), 11)
    cocoa = (68, 53, 44)
    outline = (115, 79, 43)
    paper = (248, 237, 216)
    paper_top = (255, 248, 234)
    shadow = (151, 116, 73)
    terracotta = (198, 107, 78)
    butter = (231, 189, 98)
    track_empty = (215, 199, 173)

    labels = (
        ("DESKTOP 1440×900", 230),
        ("TABLET 1024×1366", 855),
        ("MOBILE 390×844", 1240),
    )
    for label, x in labels:
        draw.text((x, 24), label, font=bold_28, fill=cocoa)

    def paste_icon(name: str, x: int, y: int, size: int, color: tuple[int, int, int, int] = (*cocoa, 255)) -> None:
        icon = tint_sprite(ICON_ROOT / name, color).resize((size, size), Image.Resampling.LANCZOS)
        crop.paste(icon, (x, y), icon)

    def panel(bounds: tuple[int, int, int, int], radius: int) -> None:
        left, top, right, bottom = bounds
        draw.rounded_rectangle((left, top + 6, right, bottom + 6), radius=radius, fill=shadow)
        draw.rounded_rectangle(bounds, radius=radius, fill=paper, outline=outline, width=2)
        draw.rounded_rectangle((left + 2, top + 2, right - 2, top + 24), radius=max(4, radius - 2), fill=paper_top)

    def divider(x: int, top: int, bottom: int) -> None:
        draw.line((x, top, x, bottom), fill=(167, 135, 98), width=1)

    def pause_button(cx: int, cy: int, radius: int) -> None:
        draw.ellipse((cx - radius, cy - radius + 5, cx + radius, cy + radius + 5), fill=shadow)
        draw.ellipse((cx - radius, cy - radius, cx + radius, cy + radius), fill=paper_top, outline=outline, width=2)
        bar_width = max(4, radius // 5)
        bar_height = round(radius * 0.9)
        for offset in (-bar_width, bar_width):
            draw.rounded_rectangle(
                (cx + offset - bar_width // 2, cy - bar_height // 2, cx + offset + bar_width // 2, cy + bar_height // 2),
                radius=max(2, bar_width // 2),
                fill=cocoa,
            )

    def turbo(x: int, y: int, segment_width: int, segment_height: int, gap: int) -> None:
        paste_icon("PB_UI_IconBolt64.png", x, y - 3, segment_height + 8, (*terracotta, 255))
        start = x + segment_height + 12
        for index in range(4):
            fill = butter if index == 0 else track_empty
            left = start + index * (segment_width + gap)
            draw.rounded_rectangle(
                (left, y, left + segment_width, y + segment_height),
                radius=3,
                fill=fill,
                outline=(172, 135, 83),
                width=1,
            )

    # Desktop: full single-row app bar from the approved second concept.
    panel((20, 82, 722, 172), 18)
    draw.rounded_rectangle((38, 96, 94, 158), radius=12, fill=(251, 241, 222), outline=(187, 151, 105), width=2)
    draw.text((53, 114), "L1", font=bold_28, fill=cocoa)
    draw.text((112, 97), "SCORE", font=bold_15, fill=cocoa)
    draw.text((125, 120), "0", font=bold_28, fill=cocoa)
    divider(178, 100, 156)
    turbo(194, 119, 24, 18, 5)
    divider(342, 100, 156)
    draw.text((360, 97), "GHOST BATTLE", font=bold_18, fill=cocoa)
    draw.text((381, 120), "01:29", font=bold_28, fill=cocoa)
    divider(492, 100, 156)
    paste_icon("PB_UI_IconPlayer64.png", 510, 112, 25)
    draw.text((541, 116), "0/3", font=bold_18, fill=terracotta)
    divider(588, 100, 156)
    pause_button(669, 127, 31)

    # Tablet: same information, proportionally condensed in one row.
    panel((744, 82, 1182, 160), 16)
    draw.rounded_rectangle((756, 96, 795, 147), radius=10, fill=(251, 241, 222), outline=(187, 151, 105), width=2)
    draw.text((764, 112), "L1", font=bold_18, fill=cocoa)
    draw.text((802, 96), "SCORE", font=bold_11, fill=cocoa)
    draw.text((811, 116), "0", font=bold_18, fill=cocoa)
    divider(844, 99, 145)
    turbo(854, 114, 13, 13, 3)
    divider(961, 99, 145)
    draw.text((972, 96), "GHOST BATTLE", font=bold_11, fill=cocoa)
    draw.text((986, 115), "01:29", font=bold_18, fill=cocoa)
    divider(1064, 99, 145)
    paste_icon("PB_UI_IconPlayer64.png", 1072, 112, 20)
    draw.text((1093, 114), "0/3", font=bold_15, fill=terracotta)
    pause_button(1153, 121, 24)

    # Mobile: icon/value pairs keep the exact same data without long labels.
    panel((1200, 82, 1516, 154), 16)
    draw.rounded_rectangle((1211, 95, 1249, 142), radius=9, fill=(251, 241, 222), outline=(187, 151, 105), width=2)
    draw.text((1219, 108), "L1", font=bold_15, fill=cocoa)
    paste_icon("PB_UI_IconScore64.png", 1256, 99, 19)
    draw.text((1262, 121), "0", font=bold_11, fill=cocoa)
    divider(1282, 98, 141)
    turbo(1288, 110, 8, 8, 2)
    divider(1350, 98, 141)
    paste_icon("PB_UI_IconGhost64.png", 1357, 96, 19)
    draw.text((1352, 119), "01:29", font=bold_11, fill=cocoa)
    divider(1392, 98, 141)
    paste_icon("PB_UI_IconPlayer64.png", 1398, 98, 18)
    draw.text((1398, 120), "0/3", font=bold_11, fill=terracotta)
    divider(1423, 98, 141)
    pause_button(1474, 118, 24)

    output = REFERENCE_ROOT / "PB_UI_Reference_HUD_TopAppBar_Approved.png"
    output.parent.mkdir(parents=True, exist_ok=True)
    crop.save(output, optimize=True)
    return output


def tint_sprite(path: Path, color: tuple[int, int, int, int]) -> Image.Image:
    source = Image.open(path).convert("RGBA")
    tinted = Image.new("RGBA", source.size, color)
    tinted.putalpha(source.getchannel("A"))
    return tinted


def build_asset_sheet() -> None:
    width, height = 1200, 760
    sheet = Image.new("RGB", (width, height), (244, 239, 230))
    draw = ImageDraw.Draw(sheet)
    font_root = ROOT / "UnityProject/Assets/PolarityBrawl/Art/Project/Fonts"
    bold = ImageFont.truetype(str(font_root / "AtkinsonHyperlegible-Bold.otf"), 30)
    regular = ImageFont.truetype(str(font_root / "AtkinsonHyperlegible-Regular.otf"), 20)
    small = ImageFont.truetype(str(font_root / "AtkinsonHyperlegible-Regular.otf"), 16)
    cocoa = (68, 53, 44, 255)
    palette = (
        ("Parchment", "#F4EFE6", (244, 239, 230)),
        ("Oat", "#E7DDCE", (231, 221, 206)),
        ("Cocoa", "#44352C", (68, 53, 44)),
        ("Terracotta", "#C66B4E", (198, 107, 78)),
        ("Sage", "#7F936C", (127, 147, 108)),
        ("Butter", "#E7BD62", (231, 189, 98)),
    )

    draw.text((48, 36), "Polarity Brawl — Warm Paper UI handoff", font=bold, fill=cocoa[:3])
    draw.text((48, 82), "Tintable Unity sprites • fixed-radius components • no network-status glyph", font=regular, fill=(99, 78, 64))

    x = 48
    for label, value, rgb in palette:
        draw.rounded_rectangle((x, 128, x + 152, 202), radius=14, fill=rgb, outline=(93, 67, 45), width=2)
        text_color = (255, 249, 238) if label == "Cocoa" else (68, 53, 44)
        draw.text((x + 12, 143), label, font=small, fill=text_color)
        draw.text((x + 12, 172), value, font=small, fill=text_color)
        x += 174

    draw.text((48, 242), "Component layers", font=bold, fill=cocoa[:3])
    component_names = (
        ("Body", "PB_UI_WarmRounded64.png", (231, 221, 206, 255)),
        ("Outline", "PB_UI_WarmOutline64.png", cocoa),
        ("Highlight", "PB_UI_WarmHighlight64.png", (255, 255, 255, 255)),
        ("Focus", "PB_UI_WarmFocus64.png", (231, 189, 98, 255)),
        ("Circle", "PB_UI_WarmCircle64.png", (244, 239, 230, 255)),
        ("Track", "PB_UI_WarmTrack64x16.png", (198, 107, 78, 255)),
    )
    x = 48
    for label, filename, color in component_names:
        preview = tint_sprite(COMPONENT_ROOT / filename, color)
        if filename.endswith("64x16.png"):
            preview = preview.resize((128, 32), Image.Resampling.NEAREST)
            y = 334
        else:
            preview = preview.resize((96, 96), Image.Resampling.NEAREST)
            y = 302
        if label == "Highlight":
            base = tint_sprite(
                COMPONENT_ROOT / "PB_UI_WarmRounded64.png", (127, 147, 108, 255)
            ).resize((96, 96), Image.Resampling.NEAREST)
            sheet.paste(base, (x + 14, y), base)
        elif label == "Circle":
            preview = tint_sprite(
                COMPONENT_ROOT / "PB_UI_WarmCircle64.png", (231, 221, 206, 255)
            ).resize((96, 96), Image.Resampling.NEAREST)
            ring = tint_sprite(
                COMPONENT_ROOT / "PB_UI_WarmCircleOutline64.png", cocoa
            ).resize((96, 96), Image.Resampling.NEAREST)
            sheet.paste(preview, (x + 14, y), preview)
            sheet.paste(ring, (x + 14, y), ring)
            preview = None
        if preview is not None:
            sheet.paste(preview, (x + 14, y), preview)
        draw.text((x, 410), label, font=small, fill=cocoa[:3])
        x += 170

    draw.text((48, 464), "Tintable 64×64 icons", font=bold, fill=cocoa[:3])
    for index, name in enumerate(ICONS):
        column = index % 6
        row = index // 6
        x = 48 + column * 186
        y = 520 + row * 108
        icon = tint_sprite(ICON_ROOT / name, cocoa)
        sheet.paste(icon, (x, y), icon)
        label = name.removeprefix("PB_UI_Icon").removesuffix("64.png")
        draw.text((x + 76, y + 20), label, font=small, fill=cocoa[:3])

    output = HANDOFF_ROOT / "PB_UI_WarmPaper_AssetSheet.png"
    output.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(output, optimize=True)


def copy_reference(source: Path | None, target_name: str) -> None:
    if source is None:
        return
    target = REFERENCE_ROOT / target_name
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source, target)


def build_manifest() -> None:
    assets = []
    for root in (COMPONENT_ROOT, ICON_ROOT, REFERENCE_ROOT, HANDOFF_ROOT):
        for path in sorted(root.glob("*.png")):
            assets.append(
                {
                    "path": path.relative_to(ROOT).as_posix(),
                    "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
                    "size": list(Image.open(path).size),
                }
            )
    manifest = {
        "schemaVersion": 1,
        "designSystem": "Polarity Brawl Warm Paper UI",
        "approvedScope": ["settings", "gameplay-top-app-bar", "pause"],
        "excluded": [
            "quality-performance-setting",
            "hud-network-or-disconnected-wifi-indicator",
            "mobile-default-hover-demo-buttons",
        ],
        "fontSources": [
            {
                "path": BREE_FONT.relative_to(ROOT).as_posix(),
                "sha256": hashlib.sha256(BREE_FONT.read_bytes()).hexdigest(),
                "license": "SIL Open Font License 1.1",
                "use": "display titles only",
            }
        ] if BREE_FONT.exists() else [],
        "assets": assets,
    }
    (HANDOFF_ROOT / "asset-manifest.json").write_text(
        json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8"
    )


def validate() -> list[str]:
    errors: list[str] = []

    def file_hash(path: Path) -> str:
        return hashlib.sha256(path.read_bytes()).hexdigest()

    def require_meta_values(path: Path, expected_values: tuple[str, ...]) -> None:
        meta_path = Path(f"{path}.meta")
        if not meta_path.exists():
            errors.append(f"missing meta: {path.relative_to(ROOT)}.meta")
            return
        contents = meta_path.read_text(encoding="utf-8")
        for value in expected_values:
            if value not in contents:
                errors.append(f"invalid meta for {path.name}: missing `{value}`")

    for name, spec in COMPONENTS.items():
        path = COMPONENT_ROOT / name
        if not path.exists():
            errors.append(f"missing component: {path.relative_to(ROOT)}")
            continue
        try:
            size, mode = png_info(path)
        except ValueError as error:
            errors.append(f"invalid PNG for {name}: {error}")
            continue
        if size != spec["size"]:
            errors.append(f"wrong size for {name}: {size} != {spec['size']}")
        if mode != "RGBA":
            errors.append(f"wrong mode for {name}: {mode} != RGBA")
        if spec["border"] is None:
            require_meta_values(path, ("textureType: 0", "spriteMode: 0", "wrapU: 0", "wrapV: 0"))
        else:
            left, bottom, right, top = spec["border"]
            require_meta_values(
                path,
                (
                    "textureType: 8",
                    "spriteMode: 1",
                    f"spriteBorder: {{x: {left}, y: {bottom}, z: {right}, w: {top}}}",
                    "enableMipMap: 0",
                    "textureCompression: 0",
                ),
            )

    for name in ICONS:
        path = ICON_ROOT / name
        if not path.exists():
            errors.append(f"missing icon: {path.relative_to(ROOT)}")
            continue
        try:
            size, mode = png_info(path)
        except ValueError as error:
            errors.append(f"invalid PNG for {name}: {error}")
            continue
        if size != (64, 64) or mode != "RGBA":
            errors.append(f"invalid icon: {name} ({size}, {mode})")
        require_meta_values(
            path,
            (
                "textureType: 8",
                "spriteMode: 1",
                "spriteBorder: {x: 0, y: 0, z: 0, w: 0}",
                "enableMipMap: 0",
            ),
        )

    if any("wifi" in path.name.lower() for path in UNITY_ROOT.rglob("*")):
        errors.append("forbidden Wi-Fi asset found")

    if not BREE_FONT.exists():
        errors.append(f"missing display font: {BREE_FONT.relative_to(ROOT)}")
    elif not Path(f"{BREE_FONT}.meta").exists():
        errors.append(f"missing meta: {BREE_FONT.relative_to(ROOT)}.meta")

    expected_references = {
        "PB_UI_Reference_Settings_Approved.png": (1536, 1024),
        "PB_UI_Reference_Pause_Approved.png": (1536, 1024),
        "PB_UI_Reference_HUD_TopAppBar_Approved.png": (1536, 248),
    }
    for name, expected_size in expected_references.items():
        path = REFERENCE_ROOT / name
        if not path.exists():
            errors.append(f"missing reference: {path.relative_to(ROOT)}")
            continue
        try:
            size, _ = png_info(path)
        except ValueError as error:
            errors.append(f"invalid reference PNG for {name}: {error}")
            continue
        if size != expected_size:
            errors.append(f"wrong reference size for {name}: {size} != {expected_size}")
        actual_hash = file_hash(path)
        if actual_hash != APPROVED_REFERENCE_SHA256[name]:
            errors.append(f"approved reference hash mismatch for {name}: {actual_hash}")

    tokens_path = HANDOFF_ROOT / "tokens.json"
    manifest_path = HANDOFF_ROOT / "asset-manifest.json"
    try:
        tokens = json.loads(tokens_path.read_text(encoding="utf-8"))
        settings = tokens["settings"]
        app_bar = tokens["gameplayTopAppBar"]
        if settings.get("qualityControlEnabled") is not False:
            errors.append("tokens must disable the Quality/Performance setting")
        if app_bar.get("networkStatusIndicatorEnabled") is not False:
            errors.append("tokens must disable the HUD network-status indicator")
        if app_bar.get("secondaryStatusCardEnabled") is not False:
            errors.append("tokens must disable the second-row HUD status card")
        if app_bar.get("mobileStateDemoEnabled") is not False:
            errors.append("tokens must disable the mobile state-demo controls")
        if app_bar.get("singleRowAllViewports") is not True:
            errors.append("tokens must require a single-row app bar at all viewports")
    except (FileNotFoundError, json.JSONDecodeError, KeyError) as error:
        errors.append(f"invalid tokens.json: {error}")

    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        if set(manifest.get("excluded", [])) != REQUIRED_EXCLUSIONS:
            errors.append("manifest exclusions do not match the approved scope")
        manifest_assets = {entry["path"]: entry for entry in manifest["assets"]}
        expected_asset_paths = {
            path.relative_to(ROOT).as_posix()
            for root in (COMPONENT_ROOT, ICON_ROOT, REFERENCE_ROOT, HANDOFF_ROOT)
            for path in root.glob("*.png")
        }
        if set(manifest_assets) != expected_asset_paths:
            errors.append("manifest PNG inventory does not match the handoff files")
        for relative, entry in manifest_assets.items():
            path = ROOT / relative
            if not path.exists():
                errors.append(f"manifest path is missing: {relative}")
                continue
            if file_hash(path) != entry.get("sha256"):
                errors.append(f"manifest SHA-256 mismatch: {relative}")
            try:
                size, _ = png_info(path)
            except ValueError as error:
                errors.append(f"manifest PNG is invalid: {relative}: {error}")
                continue
            if list(size) != entry.get("size"):
                errors.append(f"manifest dimensions mismatch: {relative}")

        font_entries = {entry["path"]: entry for entry in manifest.get("fontSources", [])}
        font_relative = BREE_FONT.relative_to(ROOT).as_posix()
        if font_relative not in font_entries:
            errors.append("Bree Serif is missing from the manifest")
        elif file_hash(BREE_FONT) != font_entries[font_relative].get("sha256"):
            errors.append("Bree Serif manifest SHA-256 mismatch")
    except (FileNotFoundError, json.JSONDecodeError, KeyError, TypeError) as error:
        errors.append(f"invalid asset-manifest.json: {error}")

    return errors


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser()
    parser.add_argument("--hud-reference", type=Path)
    parser.add_argument("--settings-reference", type=Path)
    parser.add_argument("--pause-reference", type=Path)
    parser.add_argument("--validate-only", action="store_true")
    return parser.parse_args()


def main() -> int:
    args = parse_args()
    if not args.validate_only:
        require_pillow()
        generate_components()
        draw_icons()
        write_unity_meta()
        if args.hud_reference:
            clean_hud_reference(args.hud_reference)
        copy_reference(args.settings_reference, "PB_UI_Reference_Settings_Approved.png")
        copy_reference(args.pause_reference, "PB_UI_Reference_Pause_Approved.png")
        build_asset_sheet()
        build_manifest()

    errors = validate()
    if errors:
        for error in errors:
            print(f"ERROR: {error}")
        return 1
    print("Warm Paper UI handoff validation: PASS")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
