# Seeder library

This file holds only the rules for changing `util/Seeder` that Claude would break without being told. Facts belong in the document that covers the topic, such as those listed below. Keep this file under 120 lines. If a new rule would push it past that, cut or shorten an existing one first. Write rules as bullets, never as a table.

- `README.md`: when to use each pattern, pipeline, step order, Recipe rules
- `Seeds/docs/architecture.md` and `Seeds/docs/fixtures.md`: how presets and fixtures fit together
- `Seeds/docs/presets.md` and `Seeds/docs/access-shape.md`: preset catalog, organization blocks, `accessShape`
- `Data/README.md`: generators, distributions, calibrated rates
- `Seeds/docs/regression.md`: which preset proves a change
- `test/SeederApi.IntegrationTest/CLAUDE.md`: where tests go and which to write

## Pipeline

- Build a new bulk operation from Pipeline steps. Don't copy the older Recipes that write to the database directly.
- Each organization preset block has one class in `Pipeline/Presets/` that implements `IPresetRegistration`: rules in `Validate`, steps in `Register`, JSON keys in `OrganizationOnlyFields`. To add a block, add the class and one line in `OrganizationPresetRegistrations.InStepOrder`. Don't add block code to `PresetLoader` or `PresetValidator`.
- A value that two registrations need goes on `OrganizationPreset`. A block that needs generated data also goes in the `GeneratorRegistration` condition.
- A block that individual presets also support needs an entry in `PresetValidator.ValidateOnlyProviderFields`, or provider presets ignore it silently.
- A new organization feature or subscription setting goes on `OrganizationOverrides`. Don't add a parameter to `CreateOrganizationStep` or the builder methods.
- A new optional service goes on `SeederDependencies` as an `init` property, not in its positional list.
- Use `IAsyncStep` only for real I/O. Don't merge it with `IStep`: CS1998 is a build error here, so every synchronous step would need `return Task.CompletedTask`.
- A step never writes to stdout, which carries only the CLI's result.

## Parallelism

- Never batch steps with `Task.WhenAll`. Each one reads state written by the steps before it.
- Call `GeneratorContext.InitializeGenerators()` before a `Parallel.For`, and add each new generator to it. Otherwise the loop's threads race to create it.
- `ManglerService` and `SeederContext` are not thread-safe. Read what you need from them before the loop.
- A generator that uses `Faker` holds it in a `ThreadLocal<Faker>`.

## Generated data

- Unless a seed is set, it comes from the domain, so the same domain gives the same data. Seed each item with `ItemSeedMixer.Mix(seed, index)`, never `seed + index`.
- Pass the number of logins (`CipherComposer.CountLogins`) as the `total` of `CipherComposer.Compose`, not the number of ciphers. A larger total leaves out the strongest passwords.
- The `*Per100` constants in `CipherComposer` are calibrated to production. Re-measure before you change one, and update `Data/README.md`.
- A null `DensityProfile` means density is off, and a step's output for it must not change. Keep the null path separate.
- New files under `Data/` go in a subfolder, never at the top level. Enums that configure generation go in `Data/Enums/`. Enums that describe encryption go in `Enums/`, one per file.

## Encryption

- Run `RustSdkCipherTests` before you change how the Seeder calls the SDK. The Rust shim must not depend on `bitwarden_vault`. To bump its crates, use the `bump-rust-sdk` skill.
- A `v2` attachment needs a `cipherKey` host. `AttachmentSeeder.WrappedCipherKeyFor` and `Seeds/schemas/cipher.schema.json` both enforce it, so change them together.
- The `AttachmentSchemeType` value is the version number that `util/RustSdk/rust/src/attachment.rs` matches. Don't add an offset.
- Attachment `v0`, `v1` and `v2` are not account Encryption V1 and V2. Support for account V2 would be a new enum, not a new attachment version.
- `LoginCipherSeeder` sets `uriChecksum` on every login URI. The SDK silently drops a URI without one when the item has its own key.

## Fixture fields

`Models/SeedModels.cs`, `Seeds/schemas/*.schema.json` and `Seeds/docs/fixtures.md` describe the same fields. A field missing from one of them is ignored without an error. When you add, rename or remove a field:

1. Change the `SeedModels.cs` record, the schema, and the step that reads the field.
2. Update its bullet in `fixtures.md`, and any other line the field makes conditional.
3. Give an identifier string `"minLength": 1`, and treat whitespace as absent in the step so it falls back to the derived value.
4. Keep every organization domain on `.example`.

## When you change something

- **What a seed writes to the database:** update the matching row in `regression.md`.
- **A new preset:** add it to `presets.md`, and to any scenario it is a variation of.
- **A renamed or removed preset:** search the whole repository for its full name (`scale.xl-broad-initech`), and `util/` for the name without its folder (`xl-broad-initech`). The second search finds `presets.md`, file paths and image tags. Update each reference to the preset.
- **A command, flag or console output:** follow `util/SeederUtility/CLAUDE.md`.
- **A scene or query:** follow `util/SeederApi/CLAUDE.md`.
- **A command, flag, entry point or document:** remind the engineer to review the Seeder page on contributing.bitwarden.com and its diagram (`docs/getting-started/server/seeder.md` in `bitwarden/contributing-docs`). If the page is out of date and they can't fix it now, tell them to file a work item and mark the page stale.

Scenarios in `Seeds/docs/scenarios/` say why, and READMEs say how. Link to the CLI README for flags and to `presets.md` for presets instead of copying them.

## Before a PR

After a change to `Data/`, `Factories/`, `Pipeline/`, `Steps/`, `Scenes/` or `Recipes/`, name the `regression.md` rows and presets that cover it, or say that no row does. Offer the `live-testing-seeder-changes` skill. Don't start a live pass unless the developer asks for one.

## Limits

- Never change `src/Core`, `src/SharedWeb` or other production code for a Seeder-only DI need. Repeat the registration in Seeder-owned code instead, as `Extensions/StripeBillingServiceCollectionExtensions.cs` does. Use `TryAdd*` for new ones, or `TryAddEnumerable` when several implementations are injected as a list.
- Never commit a database dump that holds seeded data.
