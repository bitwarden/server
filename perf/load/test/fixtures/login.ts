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
    { identityUrl: env.STUB_URL, clientId: "test", clientVersion: "2026.9.0" },
    { username: "user@example.com", password: "test-hash" },
  );
}

export default function (): void {}
