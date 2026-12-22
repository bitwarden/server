import type { Options } from "k6/options";
import { passwordLogin } from "../framework/auth.ts";
import { requireEnv } from "../framework/env.ts";
import { selectScenario } from "../framework/profiles.ts";
import { thresholdsFor } from "../framework/thresholds.ts";

const env = requireEnv("IDENTITY_URL", "CLIENT_ID", "CLIENT_VERSION", "AUTH_USER_EMAIL", "AUTH_USER_PASSWORD_HASH");

export const options: Options = {
  scenarios: selectScenario({
    constant: {
      executor: "constant-arrival-rate",
      rate: 2,
      timeUnit: "1s",
      duration: "10m",
      preAllocatedVUs: 10,
    },
    ramping: {
      executor: "ramping-arrival-rate",
      startRate: 60,
      timeUnit: "1m",
      stages: [
        { duration: "30s", target: 60 },
        { duration: "5m", target: 120 },
        { duration: "2m", target: 150 },
        { duration: "1m", target: 180 },
        { duration: "30s", target: 200 },
        { duration: "30s", target: 90 },
        { duration: "30s", target: 0 },
      ],
      preAllocatedVUs: 25,
    },
  }),
  thresholds: thresholdsFor("heavy"),
};

export default function (): void {
  passwordLogin(
    { identityUrl: env.IDENTITY_URL, clientId: env.CLIENT_ID, clientVersion: env.CLIENT_VERSION },
    { username: env.AUTH_USER_EMAIL, password: env.AUTH_USER_PASSWORD_HASH },
  );
}
