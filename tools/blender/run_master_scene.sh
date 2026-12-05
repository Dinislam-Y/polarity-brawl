#!/bin/sh
set -eu

PROJECT_ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)
BLENDER_BIN=/Applications/Blender.app/Contents/MacOS/Blender

"$BLENDER_BIN" --background --factory-startup --python-exit-code 1 --python "$PROJECT_ROOT/tools/blender/build_master_scene.py"
"$BLENDER_BIN" --background "$PROJECT_ROOT/art/blender/POLAR_SALVAGE_MASTER.blend" --python-exit-code 1 --python "$PROJECT_ROOT/tools/blender/validate_master_scene.py"
