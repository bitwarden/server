# Auth Integration Tests

This page extends [Integration Testing](INTEGRATION_TEST.md). Follow that guide. This page lists only where the Auth suites add to it or differ from it. It applies to all auth integration tests.

## Folders

The repo guide names test classes after scenarios. Auth also organizes folders. This section uses these terms:

| Term | Meaning |
|---|---|
| Domain | A product area that users know, such as master password, registration, or two-step login. |
| Protocol endpoint | An endpoint that implements a standard protocol, such as OAuth 2.0 or SAML 2.0. The term is narrower than "endpoint": every protocol endpoint is an endpoint, but a Bitwarden API endpoint, such as `/accounts/register/finish`, is not a protocol endpoint. Only protocol endpoints get a protocol folder (rule 2). Other endpoints follow rule 1. |
| Protocol folder | A folder for a protocol endpoint, or a group of protocol endpoints, that several domains use through shared code, such as `TokenEndpoint/` or `Saml2/`. |
| Shared rule | A behavior that one shared code path applies, with the same result, to several grant types or endpoints, such as two-step login at the token endpoint. A behavior that can break for one grant type or endpoint only is not a shared rule. |

1. Name a folder after the domain that its tests cover, such as master password, email, registration, or two-step login. Do not name a folder after a controller or a route prefix: one prefix, such as `/accounts`, can hold many domains.
2. Exception: use a protocol folder when several domains use a protocol endpoint through shared code. The token endpoint (`/connect/token`) issues tokens for user login, session renewal, machine clients, and Send access, and one validation pipeline applies the same login rules (two-step login, new device verification, required SSO, client version, decryption options) to several grant types. Inside a protocol folder, group the tests by grant type or endpoint and by shared rule, so that the shared code stays visible:
   1. Grant type and endpoint folders: `TokenEndpoint/Grants/{Grant}/` and `Saml2/Endpoints/{Endpoint}/`. Put one class in each for each behavior area, such as `Response`, `Rejection`, or `UserClaims`.
   2. Shared rule folders: `TokenEndpoint/{Rule}/`, such as `TwoFactor/`, and `Saml2/{Rule}/`, such as `RequestMatching/`. Test the rule there, not again in each grant type or endpoint folder.
   3. Put a part of a shared rule that only one grant type or endpoint produces in the folder of that grant type or endpoint. For example, only the `authorization_code` grant returns the trusted device decryption option, so its tests are in `Grants/AuthorizationCode/`.
   4. When each grant type or endpoint applies a behavior in its own code, test the behavior in each of their folders, because it can break for one of them only. For example, the SAML sign-in and metadata endpoints each sign with the outbound signing algorithm in their own code, so `Endpoints/SignIn/` and `Endpoints/Metadata/` each have tests for it.
3. A folder name becomes a namespace segment, which hides any type with the same name across the project. For example, a folder named `AuthenticationSchemes` breaks references to the Core `AuthenticationSchemes` class. Choose another name, such as `Authentication`.
4. Put test code that several suites share, such as data builders, assertions, and host setup, in a `Helpers/` folder.

## Names

1. Inside a protocol folder, the protocol noun can lead the class name, for example `RefreshTokenGrantLifetimeTests` or `Saml2AcsRequestPathTests`.
2. Keep class names unique within a project.
3. Name a test method `{Subject}_{Condition}_{Outcome}`, for example `RefreshToken_AfterSlidingWindow_IsRejected`. This is the [.NET naming standard](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-best-practices#follow-test-naming-standards), with the subject under test (a grant or a flow) in place of the method name. Leave out the condition for the normal success path, for example `PasswordGrant_LogsLoginEvent`.
4. Use literal terms with one meaning each, for example "absolute lifetime" and "sliding window" with no synonyms.
5. A test can check several outcomes of one request, because each integration test pays for its own host and setup. When the outcomes are separate behaviors that can break on their own, consider one test for each, so that the name of a failed test shows which behavior broke.

## Summaries

1. Give every test a `<summary>` that states the behavior in product terms and why the product behaves that way. The reason tells a reader whose change fails the test whether the failure is a regression or an expected result. For example: "The sliding lifetime setting lets a deployment, such as a self-hosted or FedRAMP instance, set its own sliding window."
2. Do not repeat what the test data already shows, such as the cases of a theory.
