import type { Options } from "k6/options";
import { createClient } from "../../framework/client.ts";
import { requireEnv } from "../../framework/env.ts";

const env = requireEnv("STUB_URL");

export const options: Options = {
  iterations: 1,
  vus: 1,
};

export default function (): void {
  const client = createClient({ baseUrl: env.STUB_URL, rateLimitClientId: "test" });
  client.postJson("/", { key: "value" }, "Post");
  client.putJson("/", { key: "value" }, "Put");
}
