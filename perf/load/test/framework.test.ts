import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { existsSync, mkdtempSync, readFileSync, rmSync } from "node:fs";
import { createServer } from "node:http";
import type { AddressInfo } from "node:net";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";

const loadDir = join(import.meta.dirname, "..");
const configScenario = join(loadDir, "scenarios", "config.ts");

const configEnv = {
  LOAD_PROFILE: "constant",
  IDENTITY_URL: "http://127.0.0.1:1",
  API_URL: "http://127.0.0.1:1",
  CLIENT_ID: "test",
  CLIENT_VERSION: "2026.9.0",
  AUTH_USER_EMAIL: "user@example.com",
  AUTH_USER_PASSWORD_HASH: "test-hash",
};

interface K6Result {
  code: number | null;
  output: string;
}

function runK6(args: string[], env: Record<string, string>): Promise<K6Result> {
  return new Promise((resolve, reject) => {
    const k6 = spawn("k6", args, {
      env: { PATH: process.env.PATH ?? "", HOME: process.env.HOME ?? "", ...env },
    });
    let output = "";
    k6.stdout.on("data", (chunk) => (output += chunk));
    k6.stderr.on("data", (chunk) => (output += chunk));
    k6.on("error", reject);
    k6.on("close", (code) => resolve({ code, output }));
  });
}

function inspect(env: Record<string, string>): Promise<K6Result> {
  return runK6(["inspect", "--include-system-env-vars", configScenario], env);
}

function without(name: keyof typeof configEnv): Record<string, string> {
  const env: Record<string, string> = { ...configEnv };
  delete env[name];
  return env;
}

for (const [profile, scenario, executor] of [
  ["constant", "constant_load", "constant-arrival-rate"],
  ["ramping", "ramping_load", "ramping-arrival-rate"],
] as const) {
  test(`the ${profile} profile defines only the ${scenario} scenario`, async () => {
    const result = await inspect({ ...configEnv, LOAD_PROFILE: profile });

    assert.equal(result.code, 0, result.output);
    const scenarios = JSON.parse(result.output).scenarios;
    assert.deepEqual(Object.keys(scenarios), [scenario]);
    assert.equal(scenarios[scenario].executor, executor);
  });
}

test("an unset LOAD_PROFILE fails and names the variable", async () => {
  const result = await inspect(without("LOAD_PROFILE"));

  assert.notEqual(result.code, 0);
  assert.match(result.output, /Missing required environment variables: LOAD_PROFILE/);
});

test("an unknown LOAD_PROFILE fails and lists the valid profiles", async () => {
  const result = await inspect({ ...configEnv, LOAD_PROFILE: "spike" });

  assert.notEqual(result.code, 0);
  assert.match(result.output, /LOAD_PROFILE must be one of: constant, ramping/);
});

test("an unset API_URL fails and names the variable", async () => {
  const result = await inspect(without("API_URL"));

  assert.notEqual(result.code, 0);
  assert.match(result.output, /Missing required environment variables: API_URL/);
});

test("an empty variable counts as missing", async () => {
  const result = await inspect({ ...configEnv, API_URL: "" });

  assert.notEqual(result.code, 0);
  assert.match(result.output, /Missing required environment variables: API_URL/);
});

test("the missing-variable error does not print other variables' values", async () => {
  const sentinel = "sentinel-password-hash-7f3a";
  const result = await inspect({ ...without("API_URL"), AUTH_USER_PASSWORD_HASH: sentinel });

  assert.notEqual(result.code, 0);
  assert.match(result.output, /API_URL/);
  assert.doesNotMatch(result.output, new RegExp(sentinel));
});

test("the client records 429 as rate_limited and 5xx as server_errors", async (t) => {
  const stub = createServer((req, res) => {
    res.writeHead(Number(req.url?.slice(1)));
    res.end();
  });
  await new Promise<void>((resolve) => stub.listen(0, "127.0.0.1", resolve));
  const scratch = mkdtempSync(join(tmpdir(), "k6-summary-"));
  t.after(() => {
    stub.close();
    rmSync(scratch, { recursive: true, force: true });
  });
  const { port } = stub.address() as AddressInfo;
  const summaryPath = join(scratch, "summary.json");

  const result = await runK6(
    ["run", "--quiet", "--summary-export", summaryPath, join(loadDir, "test", "fixtures", "status-metrics.ts")],
    { STUB_URL: `http://127.0.0.1:${port}` },
  );

  assert.equal(result.code, 0, result.output);
  const { metrics } = JSON.parse(readFileSync(summaryPath, "utf8"));
  assert.equal(metrics.rate_limited.passes, 1);
  assert.equal(metrics["rate_limited{name:RateLimited}"].passes, 1);
  assert.equal(metrics.server_errors.passes, 1);
  assert.equal(metrics["server_errors{name:Unavailable}"].passes, 1);
});

test("every path in suites.json exists", () => {
  const suites: Record<string, string[]> = JSON.parse(readFileSync(join(loadDir, "suites.json"), "utf8"));

  for (const path of Object.values(suites).flat()) {
    assert.ok(existsSync(join(loadDir, path)), `${path} is listed in suites.json but does not exist`);
  }
});
