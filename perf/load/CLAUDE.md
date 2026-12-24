# Load tests - Claude Code Configuration

`README.md` covers running and adding scenarios.

## Verify

Run `pnpm install --frozen-lockfile && pnpm run typecheck && pnpm run lint && pnpm test` from `perf/load`. k6 strips types without checking them, so `tsc` is the only type check.

## Load shape

- Pick the profile with `LOAD_PROFILE`, never `--scenario`. Keep load numbers out of env vars so a run is reproducible from its commit.
- Don't rename the `constant_load` and `ramping_load` scenarios, or new runs can't be compared with past Datadog results.
- `--iterations`, `--duration` and `--vus` replace the profiles entirely. `--vus` gives no warning.
- Ask before changing load numbers or a latency budget, even to make a failing run pass.

## Requests

- Every request goes through `createClient` with a `name`. Scenarios contain only requests and response checks.
- The client must not log or throw on status codes.

## TypeScript under k6

Import local files with `.ts`. tsc accepts imports without it; k6 doesn't.

`ci/` runs under Node instead, with Node built-ins only, because the workflow installs no packages.

## Adding a scenario

Two mistakes don't fail CI: a file missing from `suites.json` never runs, and a variable in the "Check every suite file starts" env block but not "Run k6 tests" makes the k6 action drop that file without failing the job. A variable missing from both fails the startup check.

## Tests

Only `framework/` and `ci/` behavior gets tests, not profile numbers or thresholds.

## Secrets and data leaking

- Never use `--http-debug`. It prints bearer tokens.
- Never log tokens, credentials or response bodies.
- k6 writes `setup()` data into `--summary-export` files: return only fields requests use, and strip `setup_data` before keeping one.
- `requireEnv` errors name missing variables and never print values.
- Treat the Seeder's `--output json` as secret. It prints password hashes and an organization API key.
- Never print or store the whole SeederApi seed response. It also holds decrypted user and organization keys.
- Never commit or print the file `SEED_CREDENTIALS_FILE` points to. Errors about it carry counts and variable names only.
- User logins take their account from `framework/accounts.ts`. Don't read a user's email or password hash from an environment variable.

## Dependencies

Install with `pnpm install --frozen-lockfile`, and commit `pnpm-lock.yaml` with any dependency change.

## Words

Don't use "tier". The names are `LoadProfile` (`constant`, `ramping`) and `LatencyBudget` (`light`, `heavy`, `provisional`).

## Keep the docs current

When commands, env vars, workflow inputs or the framework API change, update `README.md` and check the contributing.bitwarden.com Load Tests page (`docs/contributing/testing/load.md` in bitwarden/contributing-docs).
