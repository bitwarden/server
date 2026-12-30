import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { existsSync, mkdtempSync, readFileSync, rmSync } from "node:fs";
import { createServer } from "node:http";
import type { IncomingHttpHeaders } from "node:http";
import type { AddressInfo } from "node:net";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import type { TestContext } from "node:test";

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

interface LoginRun {
  result: K6Result;
  request: { headers: IncomingHttpHeaders; form: URLSearchParams };
}

async function runLogin(t: TestContext, status: number, body: object): Promise<LoginRun> {
  const request = { headers: {} as IncomingHttpHeaders, form: new URLSearchParams() };
  const stub = createServer((req, res) => {
    let raw = "";
    req.on("data", (chunk) => (raw += chunk));
    req.on("end", () => {
      request.headers = req.headers;
      request.form = new URLSearchParams(raw);
      res.writeHead(status, { "Content-Type": "application/json" });
      res.end(JSON.stringify(body));
    });
  });
  await new Promise<void>((resolve) => stub.listen(0, "127.0.0.1", resolve));
  t.after(() => stub.close());
  const { port } = stub.address() as AddressInfo;

  const result = await runK6(["run", "--quiet", join(loadDir, "test", "fixtures", "login.ts")], {
    STUB_URL: `http://127.0.0.1:${port}`,
  });
  return { result, request };
}

test("a rejected login reports the OAuth error and not the response body", async (t) => {
  const sentinel = "sentinel-two-factor-token-9c1e";
  const { result } = await runLogin(t, 400, {
    error: "invalid_grant",
    error_description: "Two-factor authentication required.",
    TwoFactorToken: sentinel,
    Email: "sentinel-user@example.com",
  });

  assert.notEqual(result.code, 0);
  assert.match(result.output, /login failed with status 400: invalid_grant Two-factor authentication required\./);
  assert.doesNotMatch(result.output, new RegExp(sentinel));
  assert.doesNotMatch(result.output, /sentinel-user@example\.com/);
});

test("a login response without an access token fails the run", async (t) => {
  const { result } = await runLogin(t, 200, { token_type: "Bearer" });

  assert.notEqual(result.code, 0);
  assert.match(result.output, /login access token was \*not\* available/);
});

test("a password login sends the client version header and the password grant", async (t) => {
  const { result, request } = await runLogin(t, 200, { access_token: "stub-access-token" });

  assert.equal(result.code, 0, result.output);
  assert.equal(request.headers["bitwarden-client-version"], "2026.9.0");
  assert.equal(request.headers["x-clientid"], "test");
  assert.equal(request.form.get("grant_type"), "password");
  assert.equal(request.form.get("username"), "user@example.com");
  assert.equal(request.form.get("password"), "test-hash");
});

test("every path in suites.json exists", () => {
  const suites: Record<string, string[]> = JSON.parse(readFileSync(join(loadDir, "suites.json"), "utf8"));

  for (const path of Object.values(suites).flat()) {
    assert.ok(existsSync(join(loadDir, path)), `${path} is listed in suites.json but does not exist`);
  }
});
