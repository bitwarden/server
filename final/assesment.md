# Bitwarden authentication security assessment
## Objective
Objective of this assessment is to evaluate the Bitwarden's sign in function and identify security controls to protect the user's information and prevent unauthorized accesses.

## Client side

## Repository
https://github.com/bitwarden/clients

## Source file 1
libs/auth/src/common/login-strategies/password-login.strategy.ts

### Function- logIn(), makePasswordPreloginMasterKey() 
#### line 88- 104 and line 142- 153
Bitwarden derives the ky using user's password, key derivation function (KDF) configuration, it supports the PBKDF2 and Argon2id for key derivation.

### Function- buildTwoFactor(), logInTwoFactor(), evaluateMasterPasswordIfRequired()
#### lines 123-126, 185-194

Bitwarden implements two factor authentication in its password login process. the function buildTwoFactor accpets two argument parameters "twoFactor" which is the two factor authentication information andd "email" to verify the account being authenticated. The execution flow of this function is buildTwoFactor() -> prepare 2FA -> construct PasswordTokenRequest -> proceed with server authentication.

The evaluateMasterPasswordIfRequired() function evaluates user's master password from the security policy.
This mitigates the threat of weak password and password guessing by implementing minimum length passwords and special characters.

## Source file 2
libs/auth/src/common/abstractions/login-strategy.service.ts

This file defines and declares authentication functions, which establishes the interface for Bitwarden's authentication services.

### Function- getMasterPasswordHash() , getAccessCode()

The function getAccessCode() makes sure to retrive the access code that is associated with the user's account. this makes sure only the access code sent to the user for verification gets accepted. This prevents information disclosure in STRIDE model.  The function getMasterPasswordHash() retrieves the master password hash during the authentication phase. 

## Server side

## Source file 3

src/Identity/IdentityServer/RequestValidators/ResourceOwnerPasswordValidator.cs

### Function - ValidateAsync(), ValidateContextAsync(), SetErrorResult()

The function ValidateAsync() on lines 78-94 identifies the user logging in, GetDeviceFromRequest makes sure the device is known when logging in and delegates the authentication validation. This function prevents spoofing from attackers. 

The function ValidateContextAsync() from line 134-138 verifies the submitted authentication from the user with the user's stored credential. This prevents giving access from incorrect credentials.

The function SetErrorResult() in line 160- 164 maes sure the invalid log in attempt and returns invalid attempt if authentication fails. This prevents unauthorized access in users.

 





