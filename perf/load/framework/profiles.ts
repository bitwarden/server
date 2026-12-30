import type { Scenario } from "k6/options";
import { requireEnv } from "./env.ts";

const scenarioNames = {
  constant: "constant_load",
  ramping: "ramping_load",
} as const;

export type LoadProfile = keyof typeof scenarioNames;

function isLoadProfile(value: string): value is LoadProfile {
  return Object.hasOwn(scenarioNames, value);
}

export function selectScenario(scenarios: Record<LoadProfile, Scenario>): Record<string, Scenario> {
  const { LOAD_PROFILE } = requireEnv("LOAD_PROFILE");
  if (!isLoadProfile(LOAD_PROFILE)) {
    throw new Error(`LOAD_PROFILE must be one of: ${Object.keys(scenarioNames).join(", ")}`);
  }
  return { [scenarioNames[LOAD_PROFILE]]: scenarios[LOAD_PROFILE] };
}
