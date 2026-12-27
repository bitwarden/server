//! Builds `bitwarden-seeder-server` as a native library for the Seeder. Cargo builds a git
//! dependency only as a Rust library, so the server needs its own `cdylib` crate.

bitwarden_seeder_server::uniffi_reexport_scaffolding!();
