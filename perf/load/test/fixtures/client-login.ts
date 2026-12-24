import type { Options, Scenario } from "k6/options";
import { loadAccounts } from "../../framework/accounts.ts";
import { createTokenCache } from "../../framework/auth.ts";
import { requireEnv } from "../../framework/env.ts";

const env = requireEnv("STUB_URL");

const scenarios: Record<string, Scenario> = {
  clients: { executor: "per-vu-iterations", vus: 50, iterations: 1 },
};

export const options: Options = { scenarios };

const accounts = loadAccounts(scenarios);
const accessToken = createTokenCache(
  { identityUrl: env.STUB_URL, rateLimitClientId: "test", clientVersion: "2026.9.0" },
  accounts,
);

export default function (): void {
  accessToken();
}
