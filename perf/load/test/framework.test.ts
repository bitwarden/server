import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import type { IncomingHttpHeaders } from "node:http";
import type { AddressInfo } from "node:net";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, test } from "node:test";
import type { TestContext } from "node:test";

const loadDir = join(import.meta.dirname, "..");
const configScenario = join(loadDir, "scenarios", "config.ts");

interface SeededUser {
  email: string;
  masterPasswordHash: string;
  kdfIterations: number;
  status: string | null;
}

const seedDir = mkdtempSync(join(tmpdir(), "k6-seed-"));
after(() => rmSync(seedDir, { recursive: true, force: true }));

function seededUsers(count: number, status: string | null = "Confirmed"): SeededUser[] {
  return Array.from({ length: count }, (_, index) => ({
    email: `${status}-${index}@seeded.example`,
    masterPasswordHash: `hash-of-${status}-${index}`,
    kdfIterations: 5000,
    status,
  }));
}

let seedFileCount = 0;

function writeSeedFile(content: string): string {
  const path = join(seedDir, `seed-${seedFileCount++}.json`);
  writeFileSync(path, content);
  return path;
}

function writeSeededUsers(users: SeededUser[]): string {
  return writeSeedFile(JSON.stringify({ organizationApi: null, users }));
}

const configEnv = {
  LOAD_PROFILE: "constant",
  IDENTITY_URL: "http://127.0.0.1:1",
  API_URL: "http://127.0.0.1:1",
  CLIENT_ID: "test",
  CLIENT_VERSION: "2026.9.0",
  SEED_CREDENTIALS_FILE: writeSeededUsers(seededUsers(40)),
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
  const sentinel = "sentinel-client-id-7f3a";
  const result = await inspect({ ...without("API_URL"), CLIENT_ID: sentinel });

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

interface LoginRequest {
  headers: IncomingHttpHeaders;
  form: URLSearchParams;
}

interface LoginRun {
  result: K6Result;
  request: LoginRequest;
}

async function startIdentityStub(
  t: TestContext,
  status: number,
  body: object | string,
): Promise<{ url: string; requests: LoginRequest[] }> {
  const requests: LoginRequest[] = [];
  const stub = createServer((req, res) => {
    let raw = "";
    req.on("data", (chunk) => (raw += chunk));
    req.on("end", () => {
      requests.push({ headers: req.headers, form: new URLSearchParams(raw) });
      res.writeHead(status, { "Content-Type": "application/json" });
      res.end(typeof body === "string" ? body : JSON.stringify(body));
    });
  });
  await new Promise<void>((resolve) => stub.listen(0, "127.0.0.1", resolve));
  t.after(() => stub.close());
  const { port } = stub.address() as AddressInfo;
  return { url: `http://127.0.0.1:${port}`, requests };
}

async function runLogin(t: TestContext, status: number, body: object): Promise<LoginRun> {
  const { url, requests } = await startIdentityStub(t, status, body);

  const result = await runK6(["run", "--quiet", join(loadDir, "test", "fixtures", "login.ts")], { STUB_URL: url });
  return { result, request: requests[0] };
}

async function runClients(
  t: TestContext,
  users: SeededUser[],
  ...overrides: string[]
): Promise<{ result: K6Result; logins: URLSearchParams[] }> {
  const { url, requests } = await startIdentityStub(t, 200, { access_token: "stub-access-token" });

  const result = await runK6(
    ["run", "--quiet", ...overrides, join(loadDir, "test", "fixtures", "client-login.ts")],
    { STUB_URL: url, SEED_CREDENTIALS_FILE: writeSeededUsers(users) },
  );
  return { result, logins: requests.map(({ form }) => form) };
}

function distinct(logins: URLSearchParams[], field: string): Set<string | null> {
  return new Set(logins.map((form) => form.get(field)));
}

function devicesByUsername(logins: URLSearchParams[]): Record<string, string | null> {
  return Object.fromEntries(logins.map((form) => [form.get("username"), form.get("deviceIdentifier")]));
}

test("postJson and putJson send a JSON content type", async (t) => {
  const { url, requests } = await startIdentityStub(t, 200, {});

  const result = await runK6(["run", "--quiet", join(loadDir, "test", "fixtures", "json-requests.ts")], {
    STUB_URL: url,
  });

  assert.equal(result.code, 0, result.output);
  assert.deepEqual(
    requests.map(({ headers }) => headers["content-type"]),
    ["application/json", "application/json"],
  );
});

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

test("50 clients log in as 50 accounts with 50 device identifiers", async (t) => {
  const { result, logins } = await runClients(t, seededUsers(50));

  assert.equal(result.code, 0, result.output);
  assert.equal(distinct(logins, "username").size, 50);
  assert.equal(distinct(logins, "deviceIdentifier").size, 50);
});

test("fewer Confirmed accounts than the profile's clients fails at startup and names both numbers", async () => {
  const users = [...seededUsers(3), ...seededUsers(4, "Invited")];
  const result = await inspect({ ...configEnv, SEED_CREDENTIALS_FILE: writeSeededUsers(users) });

  assert.notEqual(result.code, 0);
  assert.match(result.output, /SEED_CREDENTIALS_FILE has 3 Confirmed accounts for 5 VUs, 2 too few/);
  assert.doesNotMatch(result.output, /@seeded\.example|hash-of-/);
});

test("members who are not Confirmed are never logged in", async (t) => {
  const confirmed = seededUsers(50);
  const others = ["Invited", "Accepted", "Staged", "Revoked", null].flatMap((status) => seededUsers(2, status));
  const { result, logins } = await runClients(t, [...others, ...confirmed]);

  assert.equal(result.code, 0, result.output);
  assert.deepEqual(distinct(logins, "username"), new Set(confirmed.map(({ email }) => email)));
});

test("an account sends the same device identifier on two runs", async (t) => {
  const users = seededUsers(50);
  const first = await runClients(t, users);
  const second = await runClients(t, [...users].reverse());

  assert.equal(first.result.code, 0, first.result.output);
  assert.equal(second.result.code, 0, second.result.output);
  assert.deepEqual(devicesByUsername(second.logins), devicesByUsername(first.logins));
});

test("a client that runs three iterations logs in once", async (t) => {
  const { result, logins } = await runClients(t, seededUsers(50), "--vus", "1", "--iterations", "3");

  assert.equal(result.code, 0, result.output);
  assert.equal(logins.length, 1);
});

test("two token caches in one scenario each log in once", async (t) => {
  const { url, requests } = await startIdentityStub(t, 200, { access_token: "stub-access-token" });

  const result = await runK6(["run", "--quiet", join(loadDir, "test", "fixtures", "two-token-caches.ts")], {
    STUB_URL: url,
    SEED_CREDENTIALS_FILE: writeSeededUsers(seededUsers(1)),
  });

  assert.equal(result.code, 0, result.output);
  assert.equal(requests.length, 2);
});

for (const [problem, body] of [
  ["has no access token", { token_type: "sentinel-body-5e8c" }],
  ["is not JSON", "<html>sentinel-body-5e8c</html>"],
] as const) {
  test(`a 200 login response that ${problem} during an iteration fails the run`, async (t) => {
    const { url } = await startIdentityStub(t, 200, body);

    const result = await runK6(
      ["run", "--quiet", "--vus", "1", "--iterations", "1", join(loadDir, "test", "fixtures", "client-login.ts")],
      { STUB_URL: url, SEED_CREDENTIALS_FILE: writeSeededUsers(seededUsers(50)) },
    );

    assert.notEqual(result.code, 0, result.output);
    assert.match(result.output, /login returned 200 without an access token/);
    assert.doesNotMatch(result.output, /sentinel/);
  });
}

test("a --vus override above the account count aborts the run and names the shortfall", async (t) => {
  const { result } = await runClients(t, seededUsers(50), "--vus", "52", "--duration", "5s");

  assert.notEqual(result.code, 0);
  assert.match(result.output, /test aborted: SEED_CREDENTIALS_FILE has 50 Confirmed accounts for 52 VUs, 2 too few/);
  assert.doesNotMatch(result.output, /@seeded\.example|hash-of-/);
});

for (const [problem, content, error] of [
  ["is not JSON", "sentinel-hash-4d2b", /SEED_CREDENTIALS_FILE must be a JSON file/],
  [
    "has no users array",
    JSON.stringify({ masterPasswordHash: "sentinel-hash-4d2b" }),
    /SEED_CREDENTIALS_FILE must have a users array/,
  ],
] as const) {
  test(`a credentials file that ${problem} fails at startup without printing its contents`, async () => {
    const result = await inspect({ ...configEnv, SEED_CREDENTIALS_FILE: writeSeedFile(content) });

    assert.notEqual(result.code, 0);
    assert.match(result.output, error);
    assert.doesNotMatch(result.output, /sentinel/);
  });
}

test("every path in suites.json exists", () => {
  const suites: Record<string, string[]> = JSON.parse(readFileSync(join(loadDir, "suites.json"), "utf8"));

  for (const path of Object.values(suites).flat()) {
    assert.ok(existsSync(join(loadDir, path)), `${path} is listed in suites.json but does not exist`);
  }
});
