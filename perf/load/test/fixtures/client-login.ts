import type { Options, Scenario } from "k6/options";
import { loadAccounts } from "../../framework/accounts.ts";
import { loginOncePerClient } from "../../framework/auth.ts";
import { requireEnv } from "../../framework/env.ts";

const env = requireEnv("STUB_URL", "SEED_CREDENTIALS_FILE");

const scenarios: Record<string, Scenario> = {
  clients: { executor: "per-vu-iterations", vus: 50, iterations: 1 },
};

export const options: Options = { scenarios };

const accounts = loadAccounts(env.SEED_CREDENTIALS_FILE, scenarios);

export default function (): void {
  loginOncePerClient({ identityUrl: env.STUB_URL, clientId: "test", clientVersion: "2026.9.0" }, accounts);
}
