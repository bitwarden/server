import type { Options } from "k6/options";
import { passwordLogin } from "../../framework/auth.ts";
import { requireEnv } from "../../framework/env.ts";

const env = requireEnv("STUB_URL");

export const options: Options = {
  iterations: 1,
  vus: 1,
};

export function setup(): void {
  passwordLogin(
    { identityUrl: env.STUB_URL, rateLimitClientId: "test", clientVersion: "2026.9.0" },
    {
      email: "user@example.com",
      masterPasswordHash: "test-hash",
      deviceIdentifier: "00000000-0000-0000-0000-000000000001",
    },
  );
}

export default function (): void {}
