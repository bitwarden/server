# SeederApi

This file holds the rules for changing `util/SeederApi`, the HTTP host over the `util/Seeder` library. `README.md` documents the endpoints, configuration and scenes. Read `util/Seeder/CLAUDE.md` before you change the library, and `test/SeederApi.IntegrationTest/CLAUDE.md` before you change a test.

- Scenes and `IQuery` classes live in `util/Seeder/Scenes/` and `util/Seeder/Queries/`. `AddScenes` and `AddQueries` find them by reflection, so don't register one by hand.
- When a scene needs a service that nothing registers, register it and its dependencies in `Startup.cs`, or in `util/Seeder/Extensions/` when the CLI needs it too. Never change `src/Core` or `src/SharedWeb` for a Seeder-only DI need.
- Don't call `AddBillingOperations()`. It registers commands whose dependencies this host lacks, and startup validates every registration in Development.
- When a scene's request or result changes, update its entry in the README's Scene Reference if it has one.
- When an endpoint or document changes, remind the engineer to review the Seeder page on contributing.bitwarden.com, as `util/Seeder/CLAUDE.md` describes.
