import type { Options } from "k6/options";

const p95LimitMs = {
  light: 650,
  heavy: 1450,
  // Too few completed runs to calibrate against.
  provisional: 750,
} as const;

export type LatencyBudget = keyof typeof p95LimitMs;

export function thresholdsFor(budget: LatencyBudget): NonNullable<Options["thresholds"]> {
  return {
    http_req_failed: ["rate<0.01"],
    "http_req_duration{expected_response:true}": [`p(95)<${p95LimitMs[budget]}`],
  };
}
