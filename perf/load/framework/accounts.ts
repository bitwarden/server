import { sha256 } from "k6/crypto";
import { SharedArray } from "k6/data";
import exec from "k6/execution";
import type { Scenario } from "k6/options";
import { requireEnv } from "./env.ts";

export interface Account {
  email: string;
  masterPasswordHash: string;
  deviceIdentifier: string;
}

interface SeededUser {
  email: string;
  masterPasswordHash: string;
  status: string | null;
}

export function loadAccounts(scenarios: Record<string, Scenario>): Account[] {
  const { SEED_CREDENTIALS_FILE } = requireEnv("SEED_CREDENTIALS_FILE");
  const accounts = new SharedArray<Account>("accounts", () =>
    parseSeededUsers(open(SEED_CREDENTIALS_FILE))
      .filter(({ status }) => status === "Confirmed")
      .map(({ email, masterPasswordHash }) => ({
        email,
        masterPasswordHash,
        deviceIdentifier: deviceIdentifierFor(email),
      })),
  );

  const vus = Object.values(scenarios).reduce((total, scenario) => total + vuLimit(scenario), 0);
  if (accounts.length < vus) {
    throw new Error(shortfallMessage(accounts.length, vus));
  }
  return accounts;
}

export function accountForVu(accounts: Account[]): Account {
  if (exec.vu.idInTest > accounts.length) {
    exec.test.abort(shortfallMessage(accounts.length, exec.instance.vusInitialized));
  }
  return accounts[exec.vu.idInTest - 1];
}

function parseSeededUsers(json: string): SeededUser[] {
  let users: unknown;
  try {
    users = JSON.parse(json)?.users;
  } catch {
    throw new Error("SEED_CREDENTIALS_FILE must be a JSON file");
  }
  if (!Array.isArray(users)) {
    throw new Error("SEED_CREDENTIALS_FILE must have a users array");
  }
  return users;
}

function deviceIdentifierFor(email: string): string {
  const hash = sha256(email, "hex");
  return [hash.slice(0, 8), hash.slice(8, 12), hash.slice(12, 16), hash.slice(16, 20), hash.slice(20, 32)].join("-");
}

function vuLimit(scenario: Scenario): number {
  switch (scenario.executor) {
    case "constant-arrival-rate":
    case "ramping-arrival-rate":
      return scenario.maxVUs ?? scenario.preAllocatedVUs;
    case "constant-vus":
    case "per-vu-iterations":
    case "shared-iterations":
      return scenario.vus ?? 1;
    default:
      throw new Error(`Cannot tell how many accounts the ${scenario.executor} executor needs`);
  }
}

function shortfallMessage(accounts: number, vus: number): string {
  return `SEED_CREDENTIALS_FILE has ${accounts} Confirmed accounts for ${vus} VUs, ${vus - accounts} too few`;
}
