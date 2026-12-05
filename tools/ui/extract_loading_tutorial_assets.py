"""Lossless local slicing of the supplied ready PNGs. Originals are never modified."""
from pathlib import Path
import hashlib
import json
import shutil
import numpy as np
from PIL import Image, ImageOps, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
import os
SOURCE = Path(os.environ.get('PB_LOADING_ART_SOURCE', str(ROOT / 'references/loading_tutorial_art')))
OUTPUT = ROOT / 'UnityProject/Assets/PolarityBrawl/Resources/EntryUI/Art'
SHEETS = sorted(SOURCE.glob('*.png'))
# Non-overlapping authored regions. Crop alpha bounds retain 12 px of source padding/shadow.
PARTS = {
    'logo': (0, (0, 160, 1448, 900)),
    'loading-card': (1, (40, 40, 1390, 575)),
    'loading-track': (1, (70, 560, 1390, 730)),
    'loading-fill': (1, (300, 725, 1160, 880)),
    'tutorial-card': (2, (200, 220, 1280, 825)),
    'hand': (3, (0, 40, 555, 650)),
    'trajectory': (3, (550, 0, 980, 640)),
    'house': (3, (0, 650, 385, 1060)),
    'hole': (3, (395, 660, 965, 1050)),
    'grow': (3, (965, 410, 1448, 1070)),
    'step-arrow': (3, (1120, 450, 1270, 624)),
    'hud-mode': (4, (25, 275, 585, 540)),
    'hud-clock': (4, (590, 260, 840, 550)),
    'hud-skull': (4, (850, 275, 1118, 550)),
    'hud-pause': (4, (1120, 250, 1430, 565)),
    'hud-track': (4, (25, 585, 1420, 765)),
    'hud-fill': (4, (25, 780, 610, 970)),
    'joystick-base': (7, (0, 0, 648, 645)),
    'joystick-handle': (7, (650, 240, 993, 578)),
    'joystick-up': (7, (1140, 175, 1290, 300)),
}

def crop_region(image, box):
    piece = image.crop(box)
    alpha = np.asarray(piece.getchannel('A'))
    significant = alpha > 48
    rows = np.where(significant.sum(axis=1) > 8)[0]
    cols = np.where(significant.sum(axis=0) > 8)[0]
    if len(rows) == 0 or len(cols) == 0:
        raise ValueError('Empty significant alpha: ' + str(box))
    bounds = (max(0, int(cols[0]) - 12), max(0, int(rows[0]) - 12),
              min(piece.width, int(cols[-1]) + 13), min(piece.height, int(rows[-1]) + 13))
    return piece.crop(bounds), [box[0] + bounds[0], box[1] + bounds[1], box[0] + bounds[2], box[1] + bounds[3]]

def main():
    OUTPUT.mkdir(parents=True, exist_ok=True)
    records = []
    for name, (index, box) in PARTS.items():
        image = Image.open(SHEETS[index]).convert('RGBA')
        piece, actual = crop_region(image, box)
        target = OUTPUT / (name + '.png')
        piece.save(target)
        records.append({'asset': name, 'source': str(SHEETS[index]), 'sourceCrop': actual,
            'size': piece.size, 'sha256': hashlib.sha256(target.read_bytes()).hexdigest()})
    for name, index in [('loading-phone', 8), ('tutorial-street', 9), ('loading-desktop', 10), ('loading-tablet', 11)]:
        target = OUTPUT / (name + '.png')
        shutil.copyfile(SHEETS[index], target)
        records.append({'asset': name, 'source': str(SHEETS[index]), 'copy': True,
            'sha256': hashlib.sha256(target.read_bytes()).hexdigest()})
    report = ROOT / 'docs/tasks/loading-tutorial-minimal-hud/evidence'
    report.mkdir(parents=True, exist_ok=True)
    (report / 'asset-slices.json').write_text(json.dumps(records, ensure_ascii=False, indent=2) + '\n')
    board = Image.new('RGB', (1000, 320 * ((len(PARTS) + 2) // 3)), '#d6dbe5')
    draw = ImageDraw.Draw(board)
    for index, record in enumerate(records[:len(PARTS)]):
        image = Image.open(OUTPUT / (record['asset'] + '.png'))
        preview = ImageOps.contain(image, (320, 280))
        x, y = index % 3 * 333, index // 3 * 320
        board.paste(preview, (x, y), preview)
        draw.text((x + 5, y + 285), record['asset'], fill='black')
    board.save(report / 'asset-contact.png')
    print('Extracted', len(records), 'assets from the preserved ready sources')

if __name__ == '__main__':
    main()
