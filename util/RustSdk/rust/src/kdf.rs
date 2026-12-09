//! Master-password KDF changes for the Seeder.
//!
//! Mirrors what a client does when it changes an account's KDF settings: derive the current master key,
//! unwrap the existing user key with it, derive the new master key, and re-wrap the same user key. The user
//! key never changes, so everything already encrypted under it stays readable.

use std::{
    ffi::{c_char, CStr, CString},
    num::NonZeroU32,
};

use bitwarden_crypto::{EncString, HashPurpose, Kdf, MasterKey};
use serde::Deserialize;

use crate::crypto_util::error_response;

/// KDF settings in the server's shape: `kdfType` 0 = PBKDF2-SHA256, 1 = Argon2id. Argon2id memory is in MiB.
#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct KdfSettings {
    kdf_type: u32,
    iterations: u32,
    memory: Option<u32>,
    parallelism: Option<u32>,
}

impl TryFrom<KdfSettings> for Kdf {
    type Error = String;

    fn try_from(settings: KdfSettings) -> Result<Self, Self::Error> {
        let non_zero = |value: u32, name: &str| {
            NonZeroU32::new(value).ok_or(format!("{name} must be non-zero"))
        };

        match settings.kdf_type {
            0 => Ok(Kdf::PBKDF2 {
                iterations: non_zero(settings.iterations, "iterations")?,
            }),
            1 => Ok(Kdf::Argon2id {
                iterations: non_zero(settings.iterations, "iterations")?,
                memory: non_zero(settings.memory.ok_or("Argon2id requires memory")?, "memory")?,
                parallelism: non_zero(
                    settings
                        .parallelism
                        .ok_or("Argon2id requires parallelism")?,
                    "parallelism",
                )?,
            }),
            other => Err(format!("Unknown kdfType {other}")),
        }
    }
}

/// Re-wrap a user's existing user key under a master key derived with new KDF settings.
///
/// # Arguments
/// * `password` - The plaintext master password
/// * `salt` - The master password salt (the account email unless the user has a stored salt)
/// * `encrypted_user_key` - The user's current master-key-wrapped user key (`User.Key`)
/// * `current_kdf_json` - The KDF settings `encrypted_user_key` was wrapped with, as `KdfSettings` JSON
/// * `new_kdf_json` - The KDF settings to change to, as `KdfSettings` JSON
///
/// # Returns
/// JSON `{ "masterPasswordHash": <b64>, "encryptedUserKey": <EncString> }` for the new KDF, or
/// `{ "error": ... }` when the password or current KDF settings do not unwrap the current user key.
///
/// # Safety
/// All pointers must be valid null-terminated strings.
#[no_mangle]
pub unsafe extern "C" fn change_user_kdf(
    password: *const c_char,
    salt: *const c_char,
    encrypted_user_key: *const c_char,
    current_kdf_json: *const c_char,
    new_kdf_json: *const c_char,
) -> *const c_char {
    let Ok(password) = CStr::from_ptr(password).to_str() else {
        return error_response("Invalid UTF-8 in password");
    };
    let Ok(salt) = CStr::from_ptr(salt).to_str() else {
        return error_response("Invalid UTF-8 in salt");
    };
    let Ok(encrypted_user_key) = CStr::from_ptr(encrypted_user_key).to_str() else {
        return error_response("Invalid UTF-8 in encrypted_user_key");
    };
    let Ok(current_kdf_json) = CStr::from_ptr(current_kdf_json).to_str() else {
        return error_response("Invalid UTF-8 in current_kdf_json");
    };
    let Ok(new_kdf_json) = CStr::from_ptr(new_kdf_json).to_str() else {
        return error_response("Invalid UTF-8 in new_kdf_json");
    };

    match change_user_kdf_internal(
        password,
        salt,
        encrypted_user_key,
        current_kdf_json,
        new_kdf_json,
    ) {
        Ok(json) => CString::new(json).unwrap().into_raw(),
        Err(msg) => error_response(&msg),
    }
}

fn parse_kdf(json: &str, name: &str) -> Result<Kdf, String> {
    let settings: KdfSettings =
        serde_json::from_str(json).map_err(|_| format!("Failed to parse {name}"))?;
    settings.try_into()
}

fn change_user_kdf_internal(
    password: &str,
    salt: &str,
    encrypted_user_key: &str,
    current_kdf_json: &str,
    new_kdf_json: &str,
) -> Result<String, String> {
    let current_kdf = parse_kdf(current_kdf_json, "current_kdf_json")?;
    let new_kdf = parse_kdf(new_kdf_json, "new_kdf_json")?;

    let encrypted_user_key: EncString = encrypted_user_key
        .parse()
        .map_err(|_| "Failed to parse encrypted user key EncString".to_string())?;

    let current_master_key = MasterKey::derive(password, salt, &current_kdf)
        .map_err(|_| "Failed to derive the current master key".to_string())?;
    let user_key = current_master_key
        .decrypt_user_key(encrypted_user_key)
        .map_err(|_| {
            "Failed to unwrap the user key: the password does not match the user's current master password"
                .to_string()
        })?;

    let new_master_key = MasterKey::derive(password, salt, &new_kdf).map_err(|_| {
        "Failed to derive the new master key: KDF settings are below the minimum".to_string()
    })?;
    let new_encrypted_user_key = new_master_key
        .encrypt_user_key(&user_key)
        .map_err(|_| "Failed to wrap the user key".to_string())?;
    let master_password_hash = new_master_key
        .derive_master_key_hash(password.as_bytes(), HashPurpose::ServerAuthorization);

    Ok(serde_json::json!({
        "masterPasswordHash": master_password_hash,
        "encryptedUserKey": new_encrypted_user_key.to_string(),
    })
    .to_string())
}

#[cfg(test)]
mod tests {
    use super::*;

    const PASSWORD: &str = "asdfasdfasdf";
    const SALT: &str = "user@example.com";
    const PBKDF2_5K: &str = r#"{"kdfType":0,"iterations":5000}"#;
    const PBKDF2_600K: &str = r#"{"kdfType":0,"iterations":600000}"#;
    const ARGON2ID: &str = r#"{"kdfType":1,"iterations":3,"memory":64,"parallelism":4}"#;

    fn seed_user(kdf_json: &str) -> (String, String) {
        let kdf = parse_kdf(kdf_json, "kdf").unwrap();
        let master_key = MasterKey::derive(PASSWORD, SALT, &kdf).unwrap();
        let (user_key, encrypted_user_key) = master_key.make_user_key().unwrap();
        (
            user_key.0.to_base64().into(),
            encrypted_user_key.to_string(),
        )
    }

    fn unwrap_with(kdf_json: &str, encrypted_user_key: &str) -> String {
        let kdf = parse_kdf(kdf_json, "kdf").unwrap();
        let master_key = MasterKey::derive(PASSWORD, SALT, &kdf).unwrap();
        let user_key = master_key
            .decrypt_user_key(encrypted_user_key.parse().unwrap())
            .unwrap();
        user_key.to_base64().into()
    }

    #[test]
    fn change_user_kdf_rewraps_the_same_user_key() {
        let (user_key_b64, encrypted_user_key) = seed_user(PBKDF2_600K);

        let json =
            change_user_kdf_internal(PASSWORD, SALT, &encrypted_user_key, PBKDF2_600K, PBKDF2_5K)
                .unwrap();
        let parsed: serde_json::Value = serde_json::from_str(&json).unwrap();
        let new_encrypted_user_key = parsed["encryptedUserKey"].as_str().unwrap();

        assert_ne!(new_encrypted_user_key, encrypted_user_key);
        assert_eq!(unwrap_with(PBKDF2_5K, new_encrypted_user_key), user_key_b64);
    }

    #[test]
    fn change_user_kdf_returns_the_new_kdf_master_password_hash() {
        let (_, encrypted_user_key) = seed_user(PBKDF2_5K);

        let json =
            change_user_kdf_internal(PASSWORD, SALT, &encrypted_user_key, PBKDF2_5K, ARGON2ID)
                .unwrap();
        let parsed: serde_json::Value = serde_json::from_str(&json).unwrap();

        let new_kdf = parse_kdf(ARGON2ID, "kdf").unwrap();
        let expected: String = MasterKey::derive(PASSWORD, SALT, &new_kdf)
            .unwrap()
            .derive_master_key_hash(PASSWORD.as_bytes(), HashPurpose::ServerAuthorization)
            .into();
        assert_eq!(parsed["masterPasswordHash"].as_str().unwrap(), expected);
    }

    #[test]
    fn change_user_kdf_rejects_wrong_password() {
        let (_, encrypted_user_key) = seed_user(PBKDF2_5K);

        let err = change_user_kdf_internal(
            "wrong-password",
            SALT,
            &encrypted_user_key,
            PBKDF2_5K,
            PBKDF2_600K,
        )
        .unwrap_err();

        assert!(err.contains("does not match"), "{err}");
    }
}
