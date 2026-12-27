# SeederApi Integration Tests - Claude Code Configuration

Tests for `util/Seeder`, `util/SeederApi`, `util/SeederUtility` and `util/RustSdk`. Read `test/INTEGRATION_TEST.md` before adding or changing a test that starts the SeederApi host. `util/Seeder/CLAUDE.md` describes the code under test.

## Where a test goes

Put each test in the folder named after the top-level source folder of the code it tests (a test of `util/Seeder/Steps/CreateCiphersStep.cs` goes in `Steps/`). Only shared test infrastructure belongs at the project root.

Three folders predate this rule and keep their names: `Cli/` holds the `util/SeederUtility` argument tests, `Crypto/` holds the `util/RustSdk` tests and the tests of the SDK bindings in `util/Seeder/Sdk`, and `DensityModel/` holds the density tests for steps and distributions. Add to them instead of starting a second home.

## Which tests to write

- Test each rule once, at the type that owns it. When several callers share a rule, do not test it again through each caller; test only the logic a caller adds.
- Call the method that owns the behaviour. Do not build a recipe, options object or preset only to reach it.
- Pin a computed value with one exact assertion on the method that computes it, not with a pair of pass/fail boundary tests.
- Do not test that an option maps to a property, that a value is copied to an entity, or that a default stays null, unless no other test fails when that default changes.
- A Theory row must change an input the code reads. A rejection Theory asserts each row's message, so a method that always throws cannot pass.
- When a Theory row needs more than two inputs, supply the rows from a `public static TheoryData<T>` member through `[MemberData]`, with a small case record whose properties name each input, instead of positional `[InlineData]`.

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
- A write becomes an intent method on `SeederApiApplicationFactory`. Reads follow the next section.
- Seed and post scenes through the fixture's methods (`PostSceneAsync`, `PostSceneRequestAsync`). A test class creates its own `HttpClient` only for a request the fixture has no method for, such as `DELETE /seed/{playId}`.
- A fixture implements `IAsyncLifetime`. xUnit 2.6.6 never disposes a class fixture that implements only `IAsyncDisposable`, which is what the samples in `test/INTEGRATION_TEST.md` show.
- Keep the hand-built `DbContextOptions` registration in `SeederApiApplicationFactory`. The `AddDbContext` recipe in `test/INTEGRATION_TEST.md` fails about a tenth of this suite with "Value could not be protected."

## Reading seeded rows

The SeederApi writes database rows and has almost no read API, so its tests read the database. This is a written exception to the `DbContext` rule in `test/INTEGRATION_TEST.md`.

- Read through `factory.Data.ReadAsync(db => …)`. Write the query inline, and extract a private method in the test class when the class uses the same read twice.
- Return loaded results. Materialize inside the callback (`SingleAsync`, `AnyAsync`, `ToListAsync`) and `Include` any navigation the test asserts on, because the context is gone when the callback returns.
- Do not add a read to the fixture. `SeededDataSource` holds a named read only when it has logic, goes through `POST /query`, or needs a host service, as the invite-link read does to get `Code` back unprotected. Use `POST /query` when an `IQuery` already covers the read.
- Never write through `ReadAsync`. A write is an intent method on `SeederApiApplicationFactory`. `SaveChanges` throws inside the callback, but `ExecuteUpdate`, `ExecuteDelete` and raw SQL bypass that guard, so do not call them.

```csharp
var provider = await _factory.Data.ReadAsync(db => db.Providers.SingleAsync(p => p.Id == providerId));
```

## Style

- Put the opening and closing tags of an XML doc `<summary>` on their own lines, never on a line with its text.
