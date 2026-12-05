#!/bin/zsh
set -eu

PROJECT_ROOT=${0:A:h:h:h}
ARTIFACT_ROOT="$PROJECT_ROOT/artifacts/polar_salvage_foundry/06_asset_first_pilot"
MASTER_ROOT="$ARTIFACT_ROOT/role_master_768"
QA96="$ARTIFACT_ROOT/qa_96"
QA128="$ARTIFACT_ROOT/qa_128"
mkdir -p "$QA96" "$QA128"

roles=(
    01_CORE_PULL_PUSH
    02_GEAR
    03_HAZARD
    04_CENTER_REACTOR
    05_KAYKIT_SALVAGE
    06_QUATERNIUS_STRUCTURE
)

for role in $roles; do
    ffmpeg -y -loglevel error -i "$MASTER_ROOT/$role.png" \
        -vf 'scale=96:96:flags=lanczos' -frames:v 1 "$QA96/$role.png"
    ffmpeg -y -loglevel error -i "$MASTER_ROOT/$role.png" \
        -vf 'scale=128:128:flags=lanczos' -frames:v 1 "$QA128/$role.png"
done

stack_six() {
    size=$1
    input_root=$2
    output=$3
    ffmpeg -y -loglevel error \
        -i "$input_root/01_CORE_PULL_PUSH.png" \
        -i "$input_root/02_GEAR.png" \
        -i "$input_root/03_HAZARD.png" \
        -i "$input_root/04_CENTER_REACTOR.png" \
        -i "$input_root/05_KAYKIT_SALVAGE.png" \
        -i "$input_root/06_QUATERNIUS_STRUCTURE.png" \
        -filter_complex "[0:v][1:v][2:v][3:v][4:v][5:v]xstack=inputs=6:layout=0_0|${size}_0|$((size * 2))_0|0_${size}|${size}_${size}|$((size * 2))_${size}:fill=0x142536[out]" \
        -map '[out]' -frames:v 1 "$output"
}

stack_six 96 "$QA96" "$ARTIFACT_ROOT/PB_QA_96_SIX_ROLE.png"
stack_six 128 "$QA128" "$ARTIFACT_ROOT/PB_QA_128_SIX_ROLE.png"

ffmpeg -y -loglevel error \
    -i "$ARTIFACT_ROOT/PB_ASSET_FIRST_ARENA_1080x1920.png" \
    -vf 'scale=360:640:flags=lanczos' -frames:v 1 \
    "$ARTIFACT_ROOT/PB_QA_360x640.png"

ffmpeg -y -loglevel error \
    -i "$MASTER_ROOT/01_CORE_PULL_PUSH.png" \
    -i "$MASTER_ROOT/02_GEAR.png" \
    -i "$MASTER_ROOT/03_HAZARD.png" \
    -i "$MASTER_ROOT/04_CENTER_REACTOR.png" \
    -i "$MASTER_ROOT/05_KAYKIT_SALVAGE.png" \
    -i "$MASTER_ROOT/06_QUATERNIUS_STRUCTURE.png" \
    -filter_complex '[0:v]scale=512:512:flags=lanczos[a];[1:v]scale=512:512:flags=lanczos[b];[2:v]scale=512:512:flags=lanczos[c];[3:v]scale=512:512:flags=lanczos[d];[4:v]scale=512:512:flags=lanczos[e];[5:v]scale=512:512:flags=lanczos[f];[a][b][c][d][e][f]xstack=inputs=6:layout=0_0|512_0|1024_0|0_512|512_512|1024_512:fill=0x142536[out]' \
    -map '[out]' -frames:v 1 "$ARTIFACT_ROOT/PB_ASSET_FIRST_6_ROLE_BOARD.png"

print 'ASSET_FIRST_QA_COMPOSE PASS: 96, 128, 360x640'
