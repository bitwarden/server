# SeederApi Integration Tests - Claude Code Configuration

Tests for `util/Seeder`, `util/SeederApi` and `util/SeederUtility`. Read `test/INTEGRATION_TEST.md` before adding or changing a test that starts the SeederApi host. `util/Seeder/CLAUDE.md` describes the code under test.

## Commands

```bash
# Build
dotnet build test/SeederApi.IntegrationTest/

# Run tests
dotnet test test/SeederApi.IntegrationTest/

# Run single test
dotnet test test/SeederApi.IntegrationTest/ --filter "FullyQualifiedName~TestMethodName"
```

## Where a test goes

Put each test in the folder named after the top-level source folder of the code it tests (a test of `util/Seeder/Steps/CreateCiphersStep.cs` goes in `Steps/`). Only shared test infrastructure belongs at the project root.

## Scene tests

Scenes are a test harness. Automated test runners call them to set up data. They are not end-user product endpoints, so do not test them like one.

Add a test to `Scenes/` only when the scene is complex or at risk of breaking: it computes or derives values, or it writes several entities that must agree with each other. Every other scene goes without a test.

Do not write:

- A test that asserts a request property was copied to an entity or to the response.
- A test that asserts a scene throws, or returns an error status, for bad input.

## Fixtures

- A test that sends requests to the SeederApi takes a fixture from `ApplicationFactories/` through `IClassFixture<T>`.
- A host with different configuration gets a new parameterless fixture there.
- A read or write the API doesn't expose becomes an intent method on `SeederApiApplicationFactory`. Use `POST /query` when an `IQuery` already covers the read.
- Seed and post scenes through the fixture's methods. A test class creates its own `HttpClient` only for a request the fixture has no method for.
- A fixture implements `IAsyncLifetime`. xUnit 2.6.6 never disposes a class fixture that implements only `IAsyncDisposable`, which is what the samples in `test/INTEGRATION_TEST.md` show.

## Style

- Put the opening and closing tags of an XML doc `<summary>` on their own lines, never on a line with its text.
