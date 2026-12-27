---
name: bump-rust-sdk
description: Bump the `bitwarden-seeder-server` git-rev pin in util/Seeder/rust to a bitwarden/clients release — map the client's sdk-internal version to a commit, regenerate the C# bindings, fix breaking changes, then verify.
when_to_use: When asked to bump the Rust SDK, the Seeder SDK, sdk-internal, or bitwarden-seeder-server, or to align the server SDK with clients. Not client-side @bitwarden/sdk-internal npm/package.json bumps.
---

# Bump the Seeder SDK

## Overview

`util/Seeder/rust/Cargo.toml` pins `bitwarden-seeder-server` from `bitwarden/sdk-internal` at a git rev. Bump it
periodically to track a `bitwarden/clients` release, so that the Seeder encrypts test data with the SDK code that
clients run. The C# bindings in `util/Seeder/Sdk` are generated from the crate and committed, one file for each Seeder
build. The `seeder-sdk-bindings.yml` workflow fails when they do not match the crate.

## NPM → git-rev mapping

Clients consume sdk-internal as npm (`@bitwarden/sdk-internal`, e.g. `0.2.0-main.841`); the server
pins a git rev. The `.NNN` suffix is an opaque counter from a private Azure publish task — **not** a
GitHub Actions `run_number`, and it does not track `main` commits 1:1. Do not infer the SHA from a run
number or timestamp; both pick the wrong commit (verified: `841→c5d5bba`, `842→c9f9dba`, `840→1e45444`
— no time correlation). Read the commit the build bakes into the published WASM instead:

```bash
# <VERSION> is the npm version from the clients release tag (Step 1), e.g. 0.2.0-main.841
cd "$(mktemp -d)"
curl -sSL "https://registry.npmjs.org/@bitwarden/sdk-internal/-/sdk-internal-<VERSION>.tgz" -o pkg.tgz
tar xzf pkg.tgz
grep -ao "main ([0-9a-f]\{7\})" package/bitwarden_wasm_internal_bg.wasm | sort -u   # -> main (c5d5bba)
cd /path/to/sdk-internal && git rev-parse c5d5bba   # -> full rev to pin in Cargo.toml
```

That full SHA is the exact source the production client runs. `@bitwarden/commercial-sdk-internal`
ships the same commit, so the open-source tarball's embedded SHA is authoritative for both.

## Process

1. **Identify target** — latest `web-v*` release tag from clients, then its npm version:
   ```bash
   gh release list --repo bitwarden/clients --limit 5 | grep web-v
   git -C /path/to/clients show <tag>:package.json | grep sdk-internal   # -> 0.2.0-main.841
   ```
2. **Map npm → git SHA** — the mapping section above. Then check that the commit has the crate and is newer than the
   current pin. If a check fails, stop and report it, because the release is too old for the Seeder:
   ```bash
   cd /path/to/sdk-internal
   git cat-file -e <new-rev>:crates/bitwarden-seeder-server/Cargo.toml
   git merge-base --is-ancestor <old-rev> <new-rev>
   ```
3. **Review the changes** — the crate's public functions and types become the C# API:
   ```bash
   cd /path/to/sdk-internal
   git log --oneline <old-rev>..<new-rev> -- crates/bitwarden-seeder-server
   git diff <old-rev>..<new-rev> -- crates/bitwarden-seeder-server
   ```
   Some types cross the bindings as JSON strings, so a changed property of these types changes neither the bindings nor
   the C# build. Compare each of them between the two revs, and update the C# code that reads or writes the JSON:

   | SDK type | Defined in `crates/` | C# code |
   | --- | --- | --- |
   | `CipherView` | `bitwarden-vault/src` | `CipherViewDto` |
   | `CipherRequestModel` | `bitwarden-api-api/src/models` | `EncryptedCipherDto` |
   | `SecretCreateRequestModel` | `bitwarden-api-api/src/models` | `SecretSeeder` |
   | `*ResponseModel` | `bitwarden-api-api/src/models` | `CipherAttachmentScene`, and `ServerResponses` and `SeederSdkTests` in `test/SeederApi.IntegrationTest` |

   `crates/bitwarden-seeder-server/src/uniffi_support.rs` in sdk-internal has the full list: the `custom_type!` entries
   that use `serde_json`.
4. **Apply** —
   - Update the `rev` in `util/Seeder/rust/Cargo.toml`.
   - **MSRV check:** compare the target's workspace `rust-version` against `util/Seeder/rust/rust-toolchain.toml`.
     If the MSRV rose above our channel, bump the channel to the **MSRV** (not sdk-internal's dev toolchain), and set
     the same version in the "Install rust" step of `.github/workflows/test.yml`. Otherwise the build fails with
     "requires rustc X or newer".
   - **UniFFI check:** if the crate's `uniffi` pin changed, update `UNIFFI_BINDGEN_CS_TAG` in
     `util/Seeder/rust/generate-bindings.sh`. The suffix of the tag is the UniFFI version.
   - Run `cargo update -p bitwarden-seeder-server` in `util/Seeder/rust` (targeted — re-resolves only what the new rev
     needs; a bare `cargo update` churns the lockfile). Run it before the next step, which builds with `--locked`.
   - Run `util/Seeder/rust/generate-bindings.sh`. Do not edit the generated files.
   - Fix the C# compile errors in `util/Seeder` and `test/SeederApi.IntegrationTest`.
5. **Build & verify** — from the repository root:
   ```bash
   util/Seeder/rust/generate-bindings.sh --check
   dotnet test test/SeederApi.IntegrationTest
   dotnet test test/SeederApi.IntegrationTest /p:DefineConstants="OSS"
   ```
   Run the two test commands one after the other, because both builds write to the same output folders. `VaultCryptoTests`
   and `SecretsManagerSceneTests` decrypt the seeded data and compare it with the seeded values.
   If the fixes changed `Data/`, `Factories/`, `Pipeline/`, `Steps/`, `Scenes/` or `Recipes/` in `util/Seeder`, also run
   the `live-testing-seeder-changes` skill.
   Review the `Cargo.lock` diff for unexpected transitive crypto crates (`rsa`, `aes`, `sha2`).

## Security notes

- The Seeder is `util/` test tooling, not `src/` production; the server never decrypts Vault Data, so the
  zero-knowledge invariant is unaffected.

## Files typically modified

| File | Change |
| --- | --- |
| `util/Seeder/rust/Cargo.toml` | `bitwarden-seeder-server` rev |
| `util/Seeder/rust/Cargo.lock` | re-resolved (`cargo update -p bitwarden-seeder-server`) |
| `util/Seeder/Sdk/bitwarden_seeder_server.cs`, `bitwarden_seeder_server.oss.cs` | regenerated |
| `util/Seeder/**/*.cs`, `test/SeederApi.IntegrationTest/**/*.cs` | breaking-change fixes |
| `util/Seeder/rust/rust-toolchain.toml`, `.github/workflows/test.yml` | Rust version, only if the MSRV rose |
| `util/Seeder/rust/generate-bindings.sh` | `UNIFFI_BINDGEN_CS_TAG`, only if the UniFFI version changed |
