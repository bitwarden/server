# Load tests

[k6](https://grafana.com/docs/k6/latest/) load tests for the Bitwarden server. They measure latency and availability under load.

## Test types

Any of k6's [test types](https://grafana.com/docs/k6/latest/testing-guides/test-types/) belongs here. Checks validate status codes and returned data. Thresholds decide whether a run passes.

## Layout

- `framework/` holds the shared code: environment variables, load profiles, thresholds, the HTTP client and logins.
- `scenarios/` holds one file per scenario. A scenario contains only its requests and response checks.
- `suites.json` names the scenarios each suite runs. CI runs only the files listed there.
- `test/` holds tests for the framework. They start the real k6 and need no Bitwarden server.

## Run locally

You need k6 (tested with 2.4) and, for the checks, Node 24. Run commands from `perf/load`.

Each scenario lists the variables it needs in its `requireEnv` call. A run that is missing one fails at startup and names it. The scenarios share these:

| Variable                                     | What it is                                                                 |
| -------------------------------------------- | -------------------------------------------------------------------------- |
| `LOAD_PROFILE`                               | `constant` or `ramping`                                                    |
| `IDENTITY_URL`, `API_URL`                    | Base URLs of the servers under test                                        |
| `CLIENT_ID`                                  | `X-ClientId` header value, such as `web`                                   |
| `CLIENT_VERSION`                             | `Bitwarden-Client-Version` header value. Password logins fail without it.  |
| `AUTH_USER_EMAIL`, `AUTH_USER_PASSWORD_HASH` | A user's email and master password hash, for password logins               |
| `AUTH_CLIENT_ID`, `AUTH_CLIENT_SECRET`       | An organization API key, for client credentials logins                     |

To get credentials, seed an organization with the Seeder's `preset --output json`, described in [Credentials as JSON](../../util/SeederUtility/README.md#credentials-as-json). Take `email` and `masterPasswordHash` from one user, and `clientId` and `clientSecret` from `organizationApi`. The output includes the organization's API key, so don't share it.

```bash
LOAD_PROFILE=constant IDENTITY_URL=http://localhost:33656 API_URL=http://localhost:4000 \
CLIENT_ID=web CLIENT_VERSION=2026.9.0 AUTH_USER_EMAIL=<email> AUTH_USER_PASSWORD_HASH=<hash> \
k6 run scenarios/sync.ts
```

Each profile runs for about 10 minutes. Press Ctrl+C to stop early; k6 still prints the summary.

Two problems can stop a local run:

- **Login gets 429 responses.** Identity allows 10 token requests per minute per IP. Add the loopback addresses to the rate-limit allowlist in `dev/secrets.json`, at the top level next to `globalSettings`. Then restart the AppHost, which copies the file into each project's user secrets when it starts. Without the AppHost, run `dev/setup_secrets.ps1` and restart the servers.

  ```json
  "IpRateLimitOptions": {
    "IpWhitelist": ["127.0.0.1", "::1"]
  }
  ```

- **Login gets a 500, and the Identity log says a key "was not found in the key ring".** Identity's in-memory key ring lacks the data-protection key the Seeder used for the seeded users. Restart Identity. The Seeder's [`preset` documentation](../../util/SeederUtility/README.md#preset---fixture-based-seeding) explains why seeded users depend on those keys.

## Load profiles and thresholds

Each scenario defines two load shapes: `constant` and `ramping`. The numbers are checked in with the scenario, and `LOAD_PROFILE` only chooses between them, so a run can be reproduced from its commit. `selectScenario` names the running scenario `constant_load` or `ramping_load`, and k6 tags every metric with that name.

`thresholdsFor` sets the pass criteria: fewer than 1% failed requests, plus a p95 latency limit from the scenario's budget (`light`, `heavy` or `provisional`). The limits live in `framework/thresholds.ts`. The HTTP client also records two rates on every response: `rate_limited` for 429s and `server_errors` for 5xx.

## CI

[`load-test.yml`](../../.github/workflows/load-test.yml) runs the `weekly` suite every Monday at 00:00 UTC with the `constant` profile, against the QA environment. A manual run can choose the suite, the load profile and the target URLs. Before the run, a startup check fails the job if any file in the suite is missing a variable. Results go to Datadog through OpenTelemetry, tagged with `test-id`.

[`load-test-check.yml`](../../.github/workflows/load-test-check.yml) runs the type check, lint and tests on pull requests that change this directory or the load test workflows.

## Add a scenario

1. Copy `scenarios/config.ts` for a single authenticated GET, or `scenarios/groups.ts` for create, read, update and delete calls with an organization API key.
2. Declare the variables the scenario needs with `requireEnv`.
3. Define both load shapes with `selectScenario`.
4. Pick a latency budget with `thresholdsFor`.
5. Send every request through `createClient`, and give each request a `name`. Metrics are grouped by that name.
6. Add the file to a suite in `suites.json`. Unlisted files never run in CI.
7. Add any new variable to both env blocks in `load-test.yml`: "Check every suite file starts" and "Run k6 tests". Add any new secret to `AZURE_KEY_VAULT_SECRETS`; the secret must already exist in that Key Vault.

## Checks

k6 strips the types and runs the `.ts` files directly, so there is no build step. Type checking and linting run separately:

```bash
npm ci
npm run typecheck
npm run lint
npm test
```
