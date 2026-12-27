#!/usr/bin/env bash
# Generates the bindings in util/Seeder/Sdk from the native library of this crate, one file for each Seeder build:
#   bitwarden_seeder_server.cs        the licensed build, with the bitwarden-license feature
#   bitwarden_seeder_server.oss.cs    the OSS build
#
# Usage:
#   generate-bindings.sh            Regenerate the committed bindings.
#   generate-bindings.sh --check    Fail if the committed bindings differ.
set -euo pipefail

# The tag suffix is the UniFFI version. It must match the version that bitwarden-seeder-server pins.
UNIFFI_BINDGEN_CS_TAG="v0.12.0+v0.32.0"

CRATE_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
TARGET_DIR="$CRATE_DIR/target"
# Outside target/, because the CI cache drops everything there that cargo did not build.
TOOLS_DIR="$CRATE_DIR/.tools"
BINDGEN="$TOOLS_DIR/bin/uniffi-bindgen-cs"
SDK_DIR="$CRATE_DIR/../Sdk"

cd "$CRATE_DIR"

if ! "$BINDGEN" --version 2> /dev/null | grep -qF "${UNIFFI_BINDGEN_CS_TAG#v}"; then
    cargo install uniffi-bindgen-cs \
        --git https://github.com/NordSecurity/uniffi-bindgen-cs \
        --tag "$UNIFFI_BINDGEN_CS_TAG" --locked --force --root "$TOOLS_DIR"
fi

case "$(uname -s)" in
    Darwin) LIBRARY="libseeder_sdk.dylib" ;;
    Linux) LIBRARY="libseeder_sdk.so" ;;
    *) LIBRARY="seeder_sdk.dll" ;;
esac

OUT_DIR="$(mktemp -d)"
trap 'rm -rf "$OUT_DIR"' EXIT

MODE="${1:-}"
STALE=0

# Usage: generate <committed file> [cargo build arguments]
generate() {
    local committed="$SDK_DIR/$1"
    local generated="$OUT_DIR/bitwarden_seeder_server.cs"
    shift

    cargo build --release --locked --target-dir "$TARGET_DIR" "$@"
    "$BINDGEN" --library "$TARGET_DIR/release/$LIBRARY" --no-format --out-dir "$OUT_DIR"

    if [ "$MODE" != "--check" ]; then
        cp "$generated" "$committed"
    elif ! diff "$committed" "$generated" > "$OUT_DIR/diff"; then
        echo "$(basename "$committed") does not match the crate." >&2
        head -n 40 "$OUT_DIR/diff" >&2
        STALE=1
    fi
}

generate bitwarden_seeder_server.oss.cs
generate bitwarden_seeder_server.cs --features bitwarden-license

if [ "$STALE" -ne 0 ]; then
    echo "Run util/Seeder/rust/generate-bindings.sh and commit the result." >&2
    exit 1
fi

if [ "$MODE" = "--check" ]; then
    echo "The bindings are up to date."
else
    echo "Bindings generated."
fi
