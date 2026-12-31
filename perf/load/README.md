# Load tests

[k6](https://grafana.com/docs/k6/latest/) load tests that measure the Bitwarden server's latency and availability.

## Layout

- `framework/` holds shared code: environment variables, load profiles, thresholds, the HTTP client and logins.
- `scenarios/` holds one file per scenario.
- `suites.json` lists each suite's scenarios.
- `ci/` holds the Node script that seeds and deletes a workflow run's accounts.
- `test/` holds tests for `framework/` and `ci/`. They start the real k6 or Node and need no Bitwarden server.

## Run locally

You need k6 (tested with 2.4). Run commands from `perf/load`.

A run missing a variable it needs fails at startup, naming the variable. The scenarios share these:

| Variable                                     | What it is                                                                 |
| -------------------------------------------- | -------------------------------------------------------------------------- |
| `LOAD_PROFILE`                               | `constant` or `ramping`                                                    |
| `IDENTITY_URL`, `API_URL`                    | Base URLs of the servers under test                                        |
| `CLIENT_ID`                                  | `X-ClientId` header value, such as `web`                                   |
| `CLIENT_VERSION`                             | `Bitwarden-Client-Version` header value. Password logins fail without it.  |
| `SEED_CREDENTIALS_FILE`                      | Absolute path to a file of seeded accounts, for password logins            |
| `AUTH_CLIENT_ID`, `AUTH_CLIENT_SECRET`       | An organization API key, for client credentials logins                     |

For credentials, seed an organization with the Seeder's [`preset --output json`](../../util/SeederUtility/README.md#credentials-as-json) and save the output as `perf/load/seed-credentials.json`, which git ignores. Build the Seeder first, because `dotnet run` writes compiler warnings into the file when it has to compile.

```bash
dotnet build ../../util/SeederUtility
dotnet run --no-build --project ../../util/SeederUtility -- \
preset --name scale.md-balanced-sterling-cooper --mangle --output json > seed-credentials.json
```

Take `AUTH_CLIENT_ID` and `AUTH_CLIENT_SECRET` from `clientId` and `clientSecret` in the file's `organizationApi`. The file holds password hashes and the organization's API key, so don't share it.

Each simulated client logs in as its own Confirmed member from `SEED_CREDENTIALS_FILE`, and the run fails at startup if the file has too few. Pass an absolute path, because k6 resolves a relative one against the scenario file's directory instead of the directory you run it from.

```bash
LOAD_PROFILE=constant IDENTITY_URL=http://localhost:33656 API_URL=http://localhost:4000 \
CLIENT_ID=web CLIENT_VERSION=2026.9.0 SEED_CREDENTIALS_FILE="$PWD/seed-credentials.json" \
k6 run scenarios/sync.ts
```

Each profile runs for about 10 minutes. Press Ctrl+C to stop early; k6 still prints the summary.

Two problems can stop a local run:

- **Login gets 429 responses.** Add this allowlist to `dev/secrets.json`, at the top level next to `globalSettings`, and restart the AppHost. Without the AppHost, run `dev/setup_secrets.ps1` and restart the servers.

  ```json
  "IpRateLimitOptions": {
    "IpWhitelist": ["127.0.0.1", "::1"]
  }
  ```

- **Login gets a 500, and the Identity log says a key "was not found in the key ring".** Restart Identity. The Seeder's [`preset` documentation](../../util/SeederUtility/README.md#preset---fixture-based-seeding) explains the cause.

## Load profiles and thresholds

Each scenario defines its `constant` and `ramping` load shapes in code, and `LOAD_PROFILE` picks one, so a run is reproducible from its commit.

A run passes with under 1% failed requests and p95 latency within the scenario's budget (`light`, `heavy` or `provisional`) from `framework/thresholds.ts`.

## CI

[`load-test.yml`](../../.github/workflows/load-test.yml) runs the `weekly` suite against QA every Monday at 00:00 UTC with the `constant` profile. A manual run can choose the suite, profile, target URLs and preset. Each run seeds its own preset through the [SeederApi](../../util/SeederApi/README.md), and the scenarios log in with that preset's accounts or its organization API key. The run deletes the seeded data when it ends. Before any load, a startup check fails the job if a suite file is missing a variable. Results go to Datadog through OpenTelemetry, tagged with `test-id`.

[`load-test-check.yml`](../../.github/workflows/load-test-check.yml) runs the type check, lint and tests on pull requests that change this directory or the load test workflows.

## Add a scenario

1. Copy `scenarios/config.ts` for a single authenticated GET, or `scenarios/groups.ts` for CRUD calls with an organization API key.
2. Declare the scenario's variables with `requireEnv`.
3. Define both load shapes with `selectScenario`.
4. Pick a latency budget with `thresholdsFor`.
5. Send every request through `createClient` with a `name`. Metrics are grouped by that name.
6. Add the file to a suite in `suites.json`. Unlisted files never run in CI.
7. Add any new variable to both env blocks in `load-test.yml`: "Check every suite file starts" and "Run k6 tests". Add any new secret to `AZURE_KEY_VAULT_SECRETS`; it must already exist in that Key Vault.

## Checks

```bash
nvm use
npm i -g corepack@"$(jq -r .devDependencies.corepack package.json)"
pnpm install --frozen-lockfile
pnpm run typecheck
pnpm run lint
pnpm test
```
