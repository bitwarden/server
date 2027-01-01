# Seeder CLI

This file holds the rules for changing `util/SeederUtility`, the command line over the `util/Seeder` library. `README.md` documents the commands and flags. Read `util/Seeder/CLAUDE.md` before you change the library, and `test/SeederApi.IntegrationTest/CLAUDE.md` before you change a test. Argument tests go in that project's `Cli/` folder.

## Output

- stdout carries only the result: the summary rows, the `preset --list` catalog, or the `--output json` document. Scripts and the AppHost read it.
- Everything else goes to stderr: the banner, progress, logs, the mangle map, the SSO wiring and errors. This replaces "Log to standard output" in `.claude/CLAUDE.md` for the CLI.
- A handled failure prints a line that starts with `Error:` and exits with code 1. The AppHost looks for that prefix.

## When a command, flag or console output changes

Search for the flag's name without the dashes, then check each of these:

- `README.md`, and the `*.md` files under `util/Seeder/Seeds/`.
- `AppHost/Resources/SeederResource.cs`. Each input's `Name` becomes a flag, and the choice lists are copied by hand, so the compiler catches neither.
- The Seeding section of `AppHost/README.md`.
- `SKILL.md` and `evals/evals.json` in the `seeding-bitwarden-data` and `live-testing-seeder-changes` skills, and the `references/` folder of `live-testing-seeder-changes`.
- `util/Seeder/Seeds/docs/scenarios/`: a new flag may change a scenario or make a new one possible.
- The Seeder page on contributing.bitwarden.com. Remind the engineer to review it, as `util/Seeder/CLAUDE.md` describes.

## Dependencies

Never change `src/Core` or `src/SharedWeb` for a Seeder-only DI need. Register the service in `Configuration/`, or in `util/Seeder/Extensions/` when the SeederApi needs it too.
