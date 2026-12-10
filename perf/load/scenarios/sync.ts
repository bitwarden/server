import { check, fail } from "k6";
import type { Options } from "k6/options";
import { passwordLogin } from "../framework/auth.ts";
import { createClient, isJsonObject } from "../framework/client.ts";
import { requireEnv } from "../framework/env.ts";
import { selectScenario } from "../framework/profiles.ts";
import { thresholdsFor } from "../framework/thresholds.ts";

const env = requireEnv(
  "IDENTITY_URL",
  "API_URL",
  "CLIENT_ID",
  "CLIENT_VERSION",
  "AUTH_USER_EMAIL",
  "AUTH_USER_PASSWORD_HASH",
);

export const options: Options = {
  scenarios: selectScenario({
    constant: {
      executor: "constant-arrival-rate",
      rate: 30,
      timeUnit: "1m",
      duration: "10m",
      preAllocatedVUs: 5,
    },
    ramping: {
      executor: "ramping-arrival-rate",
      startRate: 30,
      timeUnit: "1m",
      stages: [
        { duration: "30s", target: 30 },
        { duration: "2m", target: 75 },
        { duration: "1m", target: 60 },
        { duration: "2m", target: 100 },
        { duration: "2m", target: 90 },
        { duration: "1m", target: 120 },
        { duration: "30s", target: 150 },
        { duration: "30s", target: 60 },
        { duration: "30s", target: 0 },
      ],
      preAllocatedVUs: 20,
    },
  }),
  thresholds: thresholdsFor("heavy"),
};

export function setup(): { accessToken: string } {
  const { accessToken } = passwordLogin(
    { identityUrl: env.IDENTITY_URL, clientId: env.CLIENT_ID, clientVersion: env.CLIENT_VERSION },
    { username: env.AUTH_USER_EMAIL, password: env.AUTH_USER_PASSWORD_HASH },
  );
  return { accessToken };
}

export default function (token: { accessToken: string }): void {
  const api = createClient({
    baseUrl: env.API_URL,
    clientId: env.CLIENT_ID,
    accessToken: token.accessToken,
    contentType: "application/json",
  });

  const excludeDomains = Math.random() > 0.5;

  const syncRes = api.get(`/sync?excludeDomains=${excludeDomains}`, "Sync");
  if (
    !check(syncRes, {
      "sync status is 200": (r) => r.status === 200,
    })
  ) {
    console.error(`Sync failed with status ${syncRes.status}: ${syncRes.body}`);
    fail("sync status code was *not* 200");
  }

  check(syncRes.json(), {
    "sync response has profile": (j) => isJsonObject(j) && j.profile !== undefined,
    "sync response has folders": (j) => isJsonObject(j) && Array.isArray(j.folders),
    "sync response has collections": (j) => isJsonObject(j) && Array.isArray(j.collections),
    "sync response has ciphers": (j) => isJsonObject(j) && Array.isArray(j.ciphers),
    "sync response has policies": (j) => isJsonObject(j) && Array.isArray(j.policies),
    "sync response has sends": (j) => isJsonObject(j) && Array.isArray(j.sends),
    "sync response has correct object type": (j) => isJsonObject(j) && j.object === "sync",
  });
}
