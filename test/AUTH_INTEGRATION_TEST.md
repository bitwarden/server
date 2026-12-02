# Auth Integration Tests

This page extends [Integration Testing](INTEGRATION_TEST.md). Follow that guide. This page lists only where the Auth suites add to it or differ from it. It applies to all auth integration tests.

## Folders

The repo guide names test classes after scenarios. Auth also organizes folders:

1. Name a folder after the domain that its tests cover, such as master password, email, registration, or two-step login. Do not name a folder after a controller or a route prefix: one prefix, such as `/accounts`, can hold many domains.
2. Exception: name a folder after a protocol surface when that surface serves several domains through shared machinery. The token endpoint (`/connect/token`) issues tokens for user login, session renewal, machine clients, and Send access, and one validation pipeline applies the same login rules (two-step login, new device verification, required SSO, client version, decryption options) to several grant types. Put its tests in one folder for the endpoint, grouped by grant type and by shared rule, so that the shared pipeline stays visible. SAML handler routes follow the same reasoning. The token endpoint folder uses this layout:
   1. `TokenEndpoint/Grants/{Grant}/` holds the tests for one grant type. Split them into one class for each behavior area, such as `Response`, `Rejection`, `UserClaims`, or `Lifetime`.
   2. `TokenEndpoint/{Rule}/` holds the tests for one login rule that applies to several grant types, such as `TwoFactor` or `RequireSso`. Test the rule in its own folder. Do not repeat its tests in each grant folder.
3. A folder name becomes a namespace segment, which hides any type with the same name across the project. For example, a folder named `AuthenticationSchemes` breaks references to the Core `AuthenticationSchemes` class. Choose another name, such as `Authentication`.
4. Put test code that several suites share, such as data builders, assertions, and host setup, in a `Helpers/` folder.

## Names

1. Inside a protocol folder, the protocol noun can lead the class name, for example `RefreshTokenGrantLifetimeTests` or `Saml2AcsRequestPathTests`.
2. Keep class names unique within a project.
3. Name a test method `{Subject}_{Condition}_{Outcome}`, for example `RefreshToken_AfterSlidingWindow_IsRejected`. This is the three-part name from the [.NET unit testing best practices](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-best-practices#follow-test-naming-standards), with one change: the first part names the subject under test, such as a grant or a flow, not a method. An integration test sends a request; it does not call a method.
   1. Leave out the condition when the test covers the normal success path, for example `PasswordGrant_LogsLoginEvent`.
   2. Use literal terms, and give each term one meaning. For example, the refresh token tests use "absolute lifetime" and "sliding window" and no synonyms for them.
   3. Do not join two outcomes with "And". Write one test for each outcome, so that the name of a failed test shows which behavior broke.

## Summaries

1. Give every test a `<summary>`. A test name is a short label with no room for the reason behind a behavior. The summary gives that reason, so that a reader whose change fails the test can tell whether the failure is a regression or an expected result of the change.
2. Describe the behavior in product terms, and state why the product behaves that way. For example: "The sliding lifetime setting lets a deployment, such as a self-hosted or FedRAMP instance, set its own sliding window."
3. Do not repeat what the test data already shows, such as the cases of a theory.
