# Load tests - Claude Code Configuration

k6 load tests for the Bitwarden server, written in TypeScript. Read `README.md` for how to run the suite and add a scenario. This file lists the rules that the code and CI can't enforce.

## Verify

Run `npm ci && npm run typecheck && npm run lint && npm test` from `perf/load`. k6 strips types without checking them, so `tsc` is the only type check.

## Load shape

- `LOAD_PROFILE` selects the load shape. Never use k6's `--scenario` flag, and never make load numbers configurable through environment variables. A run has to be reproducible from its commit alone.
- k6 tags every metric with the scenario name, and past results in Datadog carry `constant_load` and `ramping_load`. Renaming them breaks comparison with those results.
- `--iterations`, `--duration` and `--vus` on the command line replace the scenarios entirely, so a run that uses them never tests a profile. `--vus` does this without a warning.
- Ask before changing a scenario's load numbers or a latency budget, including to make a failing run pass. Later runs are compared against them.

## Requests

- Every request goes through `createClient` with a `name`. Scenarios contain only requests and response checks.
- The client never throws on a status code and never logs. Keep it that way.

## TypeScript under k6

Import local files with the `.ts` extension. tsc accepts an import without it, but k6 then fails to load the file.

## Adding a scenario

Follow the "Add a scenario" list in `README.md`. Its last two steps fail silently when skipped: a file missing from `suites.json` never runs in CI, and a variable missing from the "Run k6 tests" env block makes the k6 action drop that file without failing the job.

## Tests

`test/framework.test.ts` starts the real k6 through `node --test`. Test framework behavior there. Profile numbers and thresholds are data and get no tests.

## Secrets and data leaking

- Never use `--http-debug`. It prints bearer tokens.
- Never log a token, a credential or a response body. `scenarios/sync.ts` already logs the response body on a non-200 status; that is a known data leak, so don't copy it.
- `setup()` returns only the fields the requests use, because k6 writes setup data into `--summary-export` files. Remove `setup_data` from a summary export before keeping it.
- `requireEnv` errors name the missing variables and never print values.
- Treat the Seeder's `--output json` as secret. It prints password hashes and an organization API key.

## Dependencies

Install with `npm ci`, and commit `package-lock.json` with any dependency change.

## Words

Don't use "tier" in code or docs. The names are `LoadProfile` (`constant`, `ramping`) and `LatencyBudget` (`light`, `heavy`, `provisional`).

## Keep the docs current

When commands, environment variables, workflow inputs or the framework API change, update `README.md`. Also check the Load Tests page on contributing.bitwarden.com (source: `docs/contributing/testing/load.md` in bitwarden/contributing-docs).
