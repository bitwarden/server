#!/usr/bin/env bash
# Generates util/Seeder/Sdk/bitwarden_seeder_server.cs from the native library of this crate.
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
COMMITTED="$CRATE_DIR/../Sdk/bitwarden_seeder_server.cs"

cd "$CRATE_DIR"

if ! "$BINDGEN" --version 2> /dev/null | grep -qF "${UNIFFI_BINDGEN_CS_TAG#v}"; then
    cargo install uniffi-bindgen-cs \
        --git https://github.com/NordSecurity/uniffi-bindgen-cs \
        --tag "$UNIFFI_BINDGEN_CS_TAG" --locked --force --root "$TOOLS_DIR"
fi

cargo build --release --locked --target-dir "$TARGET_DIR"

case "$(uname -s)" in
    Darwin) LIBRARY="libseeder_sdk.dylib" ;;
    Linux) LIBRARY="libseeder_sdk.so" ;;
    *) LIBRARY="seeder_sdk.dll" ;;
esac

OUT_DIR="$(mktemp -d)"
trap 'rm -rf "$OUT_DIR"' EXIT

"$BINDGEN" --library "$TARGET_DIR/release/$LIBRARY" --no-format --out-dir "$OUT_DIR"
GENERATED="$OUT_DIR/bitwarden_seeder_server.cs"

if [ "${1:-}" != "--check" ]; then
    cp "$GENERATED" "$COMMITTED"
    echo "Bindings generated."
    exit 0
fi

if ! diff "$COMMITTED" "$GENERATED" > "$OUT_DIR/diff"; then
    echo "The committed bindings do not match the crate. Run util/Seeder/rust/generate-bindings.sh and commit the result." >&2
    head -n 40 "$OUT_DIR/diff" >&2
    exit 1
fi
echo "The bindings are up to date."
