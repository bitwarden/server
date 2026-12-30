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
  }),
  thresholds: thresholdsFor("light"),
};

export function setup(): { accessToken: string } {
  const { accessToken } = passwordLogin(
    { identityUrl: env.IDENTITY_URL, clientId: env.CLIENT_ID, clientVersion: env.CLIENT_VERSION },
    { username: env.AUTH_USER_EMAIL, password: env.AUTH_USER_PASSWORD_HASH },
  );
  return { accessToken };
}

export default function (token: { accessToken: string }): void {
  const api = createClient({ baseUrl: env.API_URL, clientId: env.CLIENT_ID, accessToken: token.accessToken });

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
