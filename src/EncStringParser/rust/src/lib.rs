//! Cdylib shim that re-exports `bitwarden-enc-string-parser`'s uniffi surface. Exists because
//! cargo cannot produce a cdylib directly from a registry or git dep — some local manifest has
//! to declare `crate-type = ["cdylib"]` and depend on the crate. The dep already calls
//! `uniffi::setup_scaffolding!()`, and its `#[no_mangle] pub extern "C"` symbols survive linking
//! into this cdylib, so `pub use` is the entire shim.
//!
//! When the dep moves from the git branch to a crates.io release, only Cargo.toml changes; this
//! file and the rest of the shim stay in place.

pub use bitwarden_enc_string_parser::*;
