#!/bin/sh
set -eu

ENV_ZONE_PROJECT_ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)
ENV_ZONE_BLENDER_BIN=/Applications/Blender.app/Contents/MacOS/Blender
ENV_ZONE_ASSET=${1:-all}

if [ ! -x "$ENV_ZONE_BLENDER_BIN" ]; then
    echo "Blender 5.2 executable not found: $ENV_ZONE_BLENDER_BIN" >&2
    exit 1
fi

"$ENV_ZONE_BLENDER_BIN" \
    --background \
    --factory-startup \
    --python-exit-code 1 \
    --python "$ENV_ZONE_PROJECT_ROOT/tools/blender/build_environment_zone.py" \
    -- \
    --asset "$ENV_ZONE_ASSET"

echo "Environment vertical slice built with Blender 5.2 headless: $ENV_ZONE_ASSET"
