# SeederApi integration tests

This file holds the rules for testing `util/Seeder`, `util/SeederApi`, `util/SeederUtility` and `util/RustSdk`. Read `test/INTEGRATION_TEST.md` before you add or change a test that starts the SeederApi host.

## Exceptions to the repository's test rules

These rules replace what `.claude/CLAUDE.md`, `test/INTEGRATION_TEST.md` and the `writing-server-code` skill say:

- **Not every feature gets a test.** [Which tests to write](#which-tests-to-write) and [Scene tests](#scene-tests) say which do.
- **Name a new test class after the class it tests** (`CreateRosterStepTests`), and keep all of that class's tests in one file. In `Controllers/` and `Utilities/`, name it after the scenario. Older names vary; leave them.
- **Don't use `SutProvider` or `BitAutoData`.** Build the type under test directly, and use `Substitute.For<T>()` where a dependency needs a double.
- **A fixture implements `IAsyncLifetime`.** xUnit 2.6.6 never disposes a class fixture that implements only `IAsyncDisposable`, which the samples show.
- **Keep the hand-built `DbContextOptions` registration** in `SeederApiApplicationFactory`. The `AddDbContext` sample fails about a tenth of this suite with "Value could not be protected."
- **Each host configuration gets its own parameterless fixture** in `Fixtures/Hosts/`, derived from `SeederApiApplicationFactory`, not one factory class for the project.

## Where a test goes

Put a test in the folder named after the top-level source folder of the code it tests: a test of `util/Seeder/Steps/CreateCiphersStep.cs` goes in `Steps/`. Only shared test infrastructure goes at the project root. Three folders are exceptions:

- `Cli/`: `util/SeederUtility` arguments
- `Crypto/`: `util/RustSdk`
- `DensityModel/`: how steps and distributions behave with a density profile

## Which tests to write

- Test each rule once, at the type that owns it. Test a caller only for the logic it adds.
- Call the method that owns the behaviour. Don't build a recipe, options object or preset only to reach it.
- Pin a computed value with one exact assertion, not a pair of pass and fail boundary tests.
- Don't test that an option maps to a property or that a value is copied to an entity. Test a default only when other code depends on it and no other test would fail if it changed.
- A Theory row must change an input the code reads. A rejection Theory asserts each row's message, so a method that always throws can't pass.
- When a Theory row needs more than two inputs, use `[MemberData]` with a `TheoryData<T>` of a small case record. Older `[InlineData]` rows break this rule; leave them.

## Scene tests

Automated test runners call scenes to set up data. Scenes are not product endpoints, so don't test them like one.

Test a scene only when it computes or derives values, or writes several entities that must agree. Every other scene gets no test.

Don't test that a scene throws or returns an error status for bad input, including an organization on the wrong plan or hosting mode. A rejection test is allowed in three cases, and it asserts what was left untouched, not only the status:

- The scene writes several entities, and the test proves that none were written.
- The request crosses organizations, such as a key from another organization.
- The scene would bill an account that must not be billed.

## Fixtures

- A test that sends requests takes a fixture from `Fixtures/Hosts/` through `IClassFixture<T>`.
- Seed and post through the fixture's methods (`PostSceneAsync`, `PostSceneRequestAsync`). Create an `HttpClient` only for a request they don't cover, such as `DELETE /seed/{playId}`.
- A write is an intent method on `SeederApiApplicationFactory`.

## Reading seeded rows

The SeederApi has almost no read API, so its tests read the database. Use `POST /query` when an `IQuery` already covers the read. Otherwise use `ReadAsync`:

```csharp
var provider = await _factory.Data.ReadAsync(db => db.Providers.SingleAsync(p => p.Id == providerId));
```

- Write the query inline. When a class needs the same read twice, extract a private method in that class.
- Load results inside the callback (`SingleAsync`, `AnyAsync`, `ToListAsync`), and `Include` any navigation the test asserts on. The context is gone when the callback returns.
- Add a named read to `SeededDataSource` only when it has logic, goes through `POST /query`, or needs a host service.
- Never write in the callback. `SaveChanges` throws there, but `ExecuteUpdate`, `ExecuteDelete` and raw SQL get past that guard.

## Style

In C# XML doc comments, put the opening and closing `<summary>` tags on their own lines.
