# Bitwarden authentication security assessment
## Objective
Objective of this assessment is to evaluate the Bitwarden's sign in function and identify security controls to protect the user's information and prevent unauthorized accesses.

## Client side

## Repository
https://github.com/bitwarden/clients

## Source file 1
libs/auth/src/common/login-strategies/password-login.strategy.ts

### Function- logIn(), makePasswordPreloginMasterKey() 
#### line 88- 104 and line 151- 1171
Bitwarden derives the master key using user's password, salt and key derivation function (KDF) configuration, it supports the PBKDF2 and Argon2id for key derivation. On lines 100 -103, The hashMasterKey() function generates a hash using the master password and the master key. Hash is used for authentication instead of sending original master password to the server.

### Function- buildTwoFactor(), logInTwoFactor(), evaluateMasterPasswordIfRequired()
#### lines 123-126, 185-194

Bitwarden implements two factor authentication in its password login process. the function buildTwoFactor() accpets two argument parameters "twoFactor" which is the two factor authentication information andd "email" to identify the account being authenticated. The execution flow of this function is buildTwoFactor() -> prepare 2FA -> construct PasswordTokenRequest -> proceed with server authentication.

The evaluateMasterPasswordIfRequired() function evaluates user's master password from the security policy.
This mitigates the risks associated with weak password and password guessing by implementing password regulation configured by the organization's security requirements.

## Source file 2
libs/auth/src/common/abstractions/login-strategy.service.ts

This file defines and declares authentication functions, which establishes the interface for Bitwarden's authentication services.

### Function- getMasterPasswordHash() , getAccessCode()

The function getAccessCode() retrieves the access code that is associated with the user's authentication request. Since this files only declates authentication, This does not show how the access code is validated.  The function getMasterPasswordHash() retrieves the master password hash during the authentication phase. 

## Server side

## Source file 3

src/Identity/IdentityServer/RequestValidators/ResourceOwnerPasswordValidator.cs

### Function - ValidateAsync(), ValidateContextAsync(), SetErrorResult()

The function ValidateAsync() on lines 78-94 identifies the user logging in, GetDeviceFromRequest() retrieves the device information while GetKnownDeviceAsync() checks whether the device is known. It then delegates authentication validation. This function prevents spoofing from attackers. 

The function ValidateContextAsync() from line 134-138 verifies the submitted authentication from the user with the user's stored credential. This prevents giving access from incorrect credentials.

The function SetErrorResult() in line 160- 164 maes sure the invalid log in attempt and returns invalid attempt if authentication fails. This prevents unauthorized access in users.


## Security Findings

In the source-code review, Bitwarden uses multiple security controls on it's authentication processes. security controls such as hashing, key derivation function, two factor authentication and password evaluation are all used in both client and server side of the code. 

## Conclusions

From this assessment, I learned how Bitwarden uses both client and server side to protect users during the authentication and sign in processes. Rather than using single defense, Bitwarden implements Defense In Depth, Layered Defense and zero trust model to reduce the chances of unauthorized access. 

 





