# SeederApi Integration Tests - Claude Code Configuration

Tests for `util/Seeder`, `util/SeederApi`, `util/SeederUtility` and `util/RustSdk`. Read `test/INTEGRATION_TEST.md` before adding or changing a test that starts the SeederApi host. `util/Seeder/CLAUDE.md` describes the code under test.

## Where a test goes

Put each test in the folder named after the top-level source folder of the code it tests (a test of `util/Seeder/Steps/CreateCiphersStep.cs` goes in `Steps/`). Only shared test infrastructure belongs at the project root.

Three folders predate this rule and keep their names: `Cli/` holds the `util/SeederUtility` argument tests, `Crypto/` holds the `util/RustSdk` tests, and `DensityModel/` holds the density tests for steps and distributions. Add to them instead of starting a second home.

## Scene tests

Scenes are a test harness. Automated test runners call them to set up data. They are not end-user product endpoints, so do not test them like one.

Add a test to `Scenes/` only when the scene is complex or at risk of breaking: it computes or derives values, or it writes several entities that must agree with each other. Every other scene goes without a test.

Do not write:

- A test that asserts a request property was copied to an entity or to the response.
- A test that asserts a scene throws, or returns an error status, for bad input. This covers missing, malformed or unknown values, and an organization on the wrong plan or hosting mode.

A rejection test is allowed in three cases, and it must assert what was left untouched, not only the status:

- The scene writes several entities, and the test proves none of them were written.
- The request crosses organizations, such as a project, member or key from another organization.
- The scene would bill an account that must not be billed.

## Fixtures

- A test that sends requests to the SeederApi takes a fixture from `Fixtures/Hosts/` through `IClassFixture<T>`.
- A host with different configuration gets a new parameterless fixture there.
- A read the API doesn't expose becomes a method on the read class for its domain in `Fixtures/Reads/` (`factory.Providers`, `factory.Pam`, and so on). A write becomes an intent method on `SeederApiApplicationFactory`. Use `POST /query` when an `IQuery` already covers the read.
- Seed and post scenes through the fixture's methods (`PostSceneAsync`, `PostSceneRequestAsync`). A test class creates its own `HttpClient` only for a request the fixture has no method for, such as `DELETE /seed/{playId}`.
- A fixture implements `IAsyncLifetime`. xUnit 2.6.6 never disposes a class fixture that implements only `IAsyncDisposable`, which is what the samples in `test/INTEGRATION_TEST.md` show.
- Keep the hand-built `DbContextOptions` registration in `SeederApiApplicationFactory`. The `AddDbContext` recipe in `test/INTEGRATION_TEST.md` fails about a tenth of this suite with "Value could not be protected."

## Style

- Put the opening and closing tags of an XML doc `<summary>` on their own lines, never on a line with its text.
