#!/bin/zsh
set -eu

PROJECT_ROOT=${0:A:h:h:h}
CANDIDATES="$PROJECT_ROOT/artifacts/polar_salvage_foundry/06_asset_first_pilot/donor_candidates"
OUTPUT_ROOT="$PROJECT_ROOT/artifacts/polar_salvage_foundry/06_asset_first_pilot"
compose_sheet() {
    output=$1
    shift
    inputs=()
    filters=()
    stack_inputs=''
    index=0
    for item in "$@"; do
        label=${item%%=*}
        file=${item#*=}
        inputs+=(-i "$CANDIDATES/$file.png")
        filters+=("[$index:v]scale=384:384[v$index]")
        stack_inputs+="[v$index]"
        index=$((index + 1))
    done
    filter="${(j:;:)filters};${stack_inputs}xstack=inputs=12:layout=0_0|384_0|768_0|1152_0|0_384|384_384|768_384|1152_384|0_768|384_768|768_768|1152_768:fill=0x142536[out]"
    ffmpeg -y -loglevel error "${inputs[@]}" -filter_complex "$filter" -map '[out]' -frames:v 1 "$output"
}

compose_sheet "$OUTPUT_ROOT/KAYKIT_FREE_ARCHIVE_CONTACT_SHEET.png" \
    KK_SPACE_CARGO_A=KK_SPACE_CARGO_A \
    KK_SPACE_CARGO_B=KK_SPACE_CARGO_B \
    KK_SPACE_CONTAINER_B=KK_SPACE_CONTAINER_B \
    KK_SPACE_ROOF_CARGO=KK_SPACE_ROOF_CARGO \
    KK_RESOURCE_FUEL_BARREL=KK_RESOURCE_FUEL_BARREL \
    KK_RESOURCE_JERRYCAN=KK_RESOURCE_JERRYCAN \
    KK_RESOURCE_IRON_BAR=KK_RESOURCE_IRON_BAR \
    KK_RESOURCE_PARTS_PILE=KK_RESOURCE_PARTS_PILE \
    KK_PROTO_BEAM=KK_PROTO_BEAM \
    KK_PROTO_BOX_B=KK_PROTO_BOX_B \
    KK_RPG_BUCKET=KK_RPG_BUCKET \
    KK_BLOCK_METAL=KK_BLOCK_METAL

compose_sheet "$OUTPUT_ROOT/QUATERNIUS_STANDARD_ARCHIVE_CONTACT_SHEET.png" \
    QT_FLOOR_SIMPLE=QT_FLOOR_SIMPLE \
    QT_FLOOR_CENTER=QT_FLOOR_CENTER \
    QT_FLOOR_DARK=QT_FLOOR_DARK \
    QT_FLOOR_METAL2=QT_FLOOR_METAL2 \
    QT_SPAWN_ROUND=QT_SPAWN_ROUND \
    QT_FLOOR_SQUARES=QT_FLOOR_SQUARES \
    QT_WALL_SIMPLE=QT_WALL_SIMPLE \
    QT_WALL_DARK=QT_WALL_DARK \
    QT_WALL_PLATES=QT_WALL_PLATES \
    QT_WALL_WHITE=QT_WALL_WHITE \
    QT_WALL_ACCENT=QT_WALL_ACCENT \
    QT_WALL_BAND=QT_WALL_BAND

print 'DONOR_CONTACT_SHEETS PASS'
