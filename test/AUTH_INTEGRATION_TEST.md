# Auth Integration Tests

This page extends [Integration Testing](INTEGRATION_TEST.md). Follow that guide. This page lists only where the Auth suites add to it or differ from it. It applies to all auth integration tests.

## Folders

The repo guide names test classes after scenarios. Auth also organizes folders:

1. Name a folder after the domain that its tests cover, such as master password, email, registration, or two-step login. Do not name a folder after a controller or a route prefix: one prefix, such as `/accounts`, can hold many domains.
2. Exception: name a folder after a protocol surface when that surface serves several domains through shared machinery. The token endpoint (`/connect/token`) issues tokens for user login, session renewal, machine clients, and Send access, and one validation pipeline applies the same login rules (two-step login, new device verification, required SSO, client version, decryption options) to several grant types. Put its tests in one folder for the endpoint, grouped by grant type and by shared rule, so that the shared pipeline stays visible. SAML handler routes follow the same reasoning. The token endpoint layout:
   1. `TokenEndpoint/Grants/{Grant}/`: one class for each behavior area, such as `Response`, `Rejection`, or `UserClaims`.
   2. `TokenEndpoint/{Rule}/`: a login rule that several grant types share, such as `TwoFactor`. Test the rule there, not again in each grant folder. Make each test of the rule a theory over the grant types that apply the rule, so that a grant type that stops applying the rule fails its own case. A test of the user login pipeline reads its grant types from one shared list, which a test pins to the grant inventory, so that a new grant type cannot be left out without a reason. Test a grant type that the rule does not apply to in the rule folder too, so that the exemption is also checked. Put a part of a shared rule that only one grant type produces in the folder of that grant type. For example, only the `authorization_code` grant returns the trusted device decryption option, so its tests are in `Grants/AuthorizationCode/`.
3. A folder name becomes a namespace segment, which hides any type with the same name across the project. For example, a folder named `AuthenticationSchemes` breaks references to the Core `AuthenticationSchemes` class. Choose another name, such as `Authentication`.
4. Put test code that several suites share, such as data builders, assertions, and host setup, in a `Helpers/` folder.

## Names

1. Inside a protocol folder, the protocol noun can lead the class name, for example `RefreshTokenGrantLifetimeTests` or `Saml2AcsRequestPathTests`.
2. Keep class names unique within a project.
3. Name a test method `{Subject}_{Condition}_{Outcome}`, for example `RefreshToken_AfterSlidingWindow_IsRejected`. This is the [.NET naming standard](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-best-practices#follow-test-naming-standards), with the subject under test (a grant or a flow) in place of the method name. Leave out the condition for the normal success path, for example `Login_LogsLoginEvent`.
4. Use literal terms with one meaning each, for example "absolute lifetime" and "sliding window" with no synonyms.
5. A test can check several outcomes of one request, because each integration test pays for its own host and setup. When the outcomes are separate behaviors that can break on their own, consider one test for each, so that the name of a failed test shows which behavior broke.

## Summaries

1. Give every test a `<summary>` that states the behavior in product terms and why the product behaves that way. The reason tells a reader whose change fails the test whether the failure is a regression or an expected result. For example: "The sliding lifetime setting lets a deployment, such as a self-hosted or FedRAMP instance, set its own sliding window."
2. Do not repeat what the test data already shows, such as the cases of a theory.
