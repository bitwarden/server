import type { Options } from "k6/options";
import { createClient } from "../../framework/client.ts";
import { requireEnv } from "../../framework/env.ts";

const env = requireEnv("STUB_URL");

export const options: Options = {
  iterations: 1,
  vus: 1,
  // Thresholds make k6 export these tagged submetrics in the summary.
  thresholds: {
    "rate_limited{name:RateLimited}": ["rate>=0"],
    "server_errors{name:Unavailable}": ["rate>=0"],
  },
};

export default function (): void {
  const client = createClient({ baseUrl: env.STUB_URL, rateLimitClientId: "test" });
  client.get("/429", "RateLimited");
  client.get("/503", "Unavailable");
  client.get("/200", "Ok");
}
