import { check, fail } from "k6";
import type { Options } from "k6/options";
import { loadAccounts } from "../framework/accounts.ts";
import { createTokenCache } from "../framework/auth.ts";
import { createClient, isJsonObject } from "../framework/client.ts";
import { requireEnv } from "../framework/env.ts";
import { selectScenario } from "../framework/profiles.ts";
import { thresholdsFor } from "../framework/thresholds.ts";

const env = requireEnv("IDENTITY_URL", "API_URL", "CLIENT_ID", "CLIENT_VERSION");

const scenarios = selectScenario({
  constant: {
    executor: "constant-arrival-rate",
    rate: 1,
    timeUnit: "1s",
    duration: "10m",
    preAllocatedVUs: 5,
  },
  ramping: {
    executor: "ramping-arrival-rate",
    startRate: 60,
    timeUnit: "1m",
    stages: [
      { duration: "30s", target: 60 },
      { duration: "2m", target: 150 },
      { duration: "1m", target: 90 },
      { duration: "2m", target: 200 },
      { duration: "2m", target: 120 },
      { duration: "1m", target: 180 },
      { duration: "30s", target: 250 },
      { duration: "30s", target: 90 },
      { duration: "30s", target: 0 },
    ],
    preAllocatedVUs: 40,
  },
});

export const options: Options = {
  scenarios,
  thresholds: thresholdsFor("light"),
};

const accounts = loadAccounts(scenarios);
const accessToken = createTokenCache(
  { identityUrl: env.IDENTITY_URL, rateLimitClientId: env.CLIENT_ID, clientVersion: env.CLIENT_VERSION },
  accounts,
);

export default function (): void {
  const api = createClient({ baseUrl: env.API_URL, rateLimitClientId: env.CLIENT_ID, accessToken: accessToken() });

  const res = api.get("/config", "Config");
  if (
    !check(res, {
      "config status is 200": (r) => r.status === 200,
    })
  ) {
    fail("config status code was *not* 200");
  }

  check(res.json(), {
    "config version is available": (j) => isJsonObject(j) && j.version !== "",
  });
}
