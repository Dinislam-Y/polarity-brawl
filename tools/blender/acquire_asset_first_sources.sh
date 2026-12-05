#!/bin/sh
set -eu

PROJECT_ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)
SOURCE_ROOT="$PROJECT_ROOT/.codex-tmp/asset-first-sources"
ARCHIVE_ROOT="$SOURCE_ROOT/archives"
PAGE_ROOT="$SOURCE_ROOT/pages"
EXTRACT_ROOT="$SOURCE_ROOT/extracted"
SESSION_ROOT="$SOURCE_ROOT/sessions"

mkdir -p "$ARCHIVE_ROOT" "$PAGE_ROOT" "$EXTRACT_ROOT" "$SESSION_ROOT"

download_itch_free() {
    slug=$1
    archive_name=$2
    session="$SESSION_ROOT/$slug"
    cookies="$session/cookies.txt"
    purchase_html="$session/purchase.html"
    download_html="$session/download.html"
    asset_html="$PAGE_ROOT/kaykit_$slug.html"
    archive_path="$ARCHIVE_ROOT/$archive_name"

    mkdir -p "$session"
    curl -L --compressed --fail --silent --show-error \
        "https://kaylousberg.itch.io/$slug" -o "$asset_html"
    curl -L --compressed --fail --silent --show-error -c "$cookies" \
        "https://kaylousberg.itch.io/$slug/purchase" -o "$purchase_html"

    csrf=$(rg -o 'meta name="csrf_token" value="[^"]+' "$purchase_html" | sed 's/.*value="//')
    download_page=$(curl -L --compressed --fail --silent --show-error \
        -b "$cookies" -c "$cookies" -X POST \
        "https://kaylousberg.itch.io/$slug/download_url" \
        --data-urlencode "csrf_token=$csrf" \
        --data-urlencode 'reward_id=' | jq -r '.url')

    curl -L --compressed --fail --silent --show-error \
        -b "$cookies" -c "$cookies" "$download_page" -o "$download_html"
    upload_id=$(rg -o 'data-upload_id="[0-9]+"' "$download_html" \
        | sed -n '1s/.*data-upload_id="\([0-9]*\)".*/\1/p')
    csrf_download=$(rg -o 'meta name="csrf_token" value="[^"]+' "$download_html" | sed 's/.*value="//')
    signed_url=$(curl -L --compressed --fail --silent --show-error \
        -b "$cookies" -c "$cookies" -X POST \
        "https://kaylousberg.itch.io/$slug/file/$upload_id?source=game_download" \
        --data-urlencode "csrf_token=$csrf_download" | jq -r '.url')

    curl -L --compressed --fail --silent --show-error "$signed_url" -o "$archive_path"
    unzip -tq "$archive_path" >/dev/null
    mkdir -p "$EXTRACT_ROOT/$slug"
    unzip -oq "$archive_path" -d "$EXTRACT_ROOT/$slug"
}

download_itch_free space-base-bits kaykit_space_base_bits_free.zip
download_itch_free resource-bits kaykit_resource_bits_free.zip
download_itch_free prototype-bits kaykit_prototype_bits_free.zip
download_itch_free rpg-tools-bits kaykit_rpg_tools_bits_free.zip
download_itch_free block-bits kaykit_block_bits_free.zip

curl -L --compressed --fail --silent --show-error \
    'https://quaternius.com/packs/modularscifimegakit.html' \
    -o "$PAGE_ROOT/quaternius_modular_scifi_megakit.html"
curl -L --compressed --fail --silent --show-error \
    'https://opengameart.org/content/modular-sci-fi-megakit' \
    -o "$PAGE_ROOT/quaternius_standard_opengameart.html"
curl -L --compressed --fail --silent --show-error \
    'https://opengameart.org/sites/default/files/modular_scifi_megakitstandard.zip' \
    -o "$ARCHIVE_ROOT/quaternius_modular_scifi_megakit_standard.zip"
unzip -tq "$ARCHIVE_ROOT/quaternius_modular_scifi_megakit_standard.zip" >/dev/null
mkdir -p "$EXTRACT_ROOT/quaternius-modular-scifi-standard"
unzip -oq "$ARCHIVE_ROOT/quaternius_modular_scifi_megakit_standard.zip" \
    -d "$EXTRACT_ROOT/quaternius-modular-scifi-standard"

curl -L --compressed --fail --silent --show-error \
    'https://creativecommons.org/publicdomain/zero/1.0/' \
    -o "$PAGE_ROOT/cc0_1_0_deed.html"
curl -L --compressed --fail --silent --show-error \
    'https://creativecommons.org/publicdomain/zero/1.0/legalcode.en' \
    -o "$PAGE_ROOT/cc0_1_0_legalcode.html"

shasum -a 256 "$ARCHIVE_ROOT"/*.zip
