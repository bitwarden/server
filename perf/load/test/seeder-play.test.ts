import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync, statSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import type { IncomingHttpHeaders } from "node:http";
import type { AddressInfo } from "node:net";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import type { TestContext } from "node:test";

const script = join(import.meta.dirname, "..", "ci", "seeder-play.ts");

const basicPassword = "sentinel-basic-password";

const seedResponse = {
  mangleMap: {},
  result: {
    credentials: {
      organizationApi: { clientId: "organization.stub-id", clientSecret: "sentinel-client-secret" },
      organizationKeyB64: "sentinel-organization-key",
      users: [
        {
          email: "owner@seeded.example",
          masterPasswordHash: "sentinel-hash-1",
          userKeyB64: "sentinel-user-key-1",
          kdfIterations: 5000,
          status: "Confirmed",
        },
        {
          email: "invited@seeded.example",
          masterPasswordHash: "sentinel-hash-2",
          userKeyB64: "sentinel-user-key-2",
          kdfIterations: 5000,
          status: "Invited",
        },
      ],
    },
  },
};

interface StubRequest {
  method: string | undefined;
  url: string | undefined;
  headers: IncomingHttpHeaders;
  body: string;
}

interface CommandRun {
  code: number | null;
  output: string;
  requests: StubRequest[];
  accountsFile: string;
  githubOutput: string;
}

async function runCommand(
  t: TestContext,
  command: "seed" | "delete",
  {
    status = 200,
    location,
    body = JSON.stringify(seedResponse),
    env = {},
  }: { status?: number; location?: string; body?: string; env?: Record<string, string> } = {},
): Promise<CommandRun> {
  const requests: StubRequest[] = [];
  const stub = createServer((req, res) => {
    let raw = "";
    req.on("data", (chunk) => (raw += chunk));
    req.on("end", () => {
      requests.push({ method: req.method, url: req.url, headers: req.headers, body: raw });
      res.writeHead(status, { "Content-Type": "application/json", ...(location && { Location: location }) });
      res.end(body);
    });
  });
  await new Promise<void>((resolve) => stub.listen(0, "127.0.0.1", resolve));
  const outputDir = mkdtempSync(join(tmpdir(), "seeder-play-"));
  t.after(() => {
    stub.close();
    rmSync(outputDir, { recursive: true, force: true });
  });
  const { port } = stub.address() as AddressInfo;
  const accountsFile = join(outputDir, "accounts.json");
  const githubOutput = join(outputDir, "github-output");

  const { code, output } = await new Promise<{ code: number | null; output: string }>((resolve, reject) => {
    const node = spawn(process.execPath, [script, command], {
      env: {
        SEEDER_URL: `http://127.0.0.1:${port}`,
        SEEDER_USERNAME: "stub-user",
        SEEDER_PASSWORD: basicPassword,
        PLAY_ID: "load-test-1/2",
        SEED_PRESET: "stub.preset",
        SEED_CREDENTIALS_FILE: accountsFile,
        GITHUB_OUTPUT: githubOutput,
        ...env,
      },
    });
    let text = "";
    node.stdout.on("data", (chunk) => (text += chunk));
    node.stderr.on("data", (chunk) => (text += chunk));
    node.on("error", reject);
    node.on("close", (exitCode) => resolve({ code: exitCode, output: text }));
  });
  return { code, output, requests, accountsFile, githubOutput };
}

function basicCredential(request: StubRequest): string {
  return Buffer.from(request.headers.authorization?.replace("Basic ", "") ?? "", "base64").toString();
}

test("seed sends the preset, the play ID and the Basic credential", async (t) => {
  const { code, output, requests } = await runCommand(t, "seed");

  assert.equal(code, 0, output);
  assert.equal(requests.length, 1);
  const [request] = requests;
  assert.equal(`${request.method} ${request.url}`, "POST /seed");
  assert.equal(request.headers["x-play-id"], "load-test-1/2");
  assert.equal(basicCredential(request), `stub-user:${basicPassword}`);
  assert.deepEqual(JSON.parse(request.body), {
    template: "PresetScene",
    arguments: { presetName: "stub.preset" },
  });
});

test("the accounts file holds only the fields the load tests read", async (t) => {
  const { code, output, accountsFile } = await runCommand(t, "seed");

  assert.equal(code, 0, output);
  assert.deepEqual(JSON.parse(readFileSync(accountsFile, "utf8")), {
    users: [
      { email: "owner@seeded.example", masterPasswordHash: "sentinel-hash-1", status: "Confirmed" },
      { email: "invited@seeded.example", masterPasswordHash: "sentinel-hash-2", status: "Invited" },
    ],
  });
});

test("only the current user can read the accounts file, even when it replaces an open one", async (t) => {
  const dir = mkdtempSync(join(tmpdir(), "seeder-play-"));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const accountsFile = join(dir, "accounts.json");
  writeFileSync(accountsFile, "from an earlier run", { mode: 0o644 });

  const { code, output } = await runCommand(t, "seed", { env: { SEED_CREDENTIALS_FILE: accountsFile } });

  assert.equal(code, 0, output);
  assert.equal(statSync(accountsFile).mode & 0o777, 0o600);
});

test("seed passes the organization API key to later workflow steps", async (t) => {
  const { code, output, githubOutput } = await runCommand(t, "seed");

  assert.equal(code, 0, output);
  assert.equal(
    readFileSync(githubOutput, "utf8"),
    "organization-client-id=organization.stub-id\norganization-client-secret=sentinel-client-secret\n",
  );
});

test("in a workflow, seed prints its secrets only as mask commands", async (t) => {
  const { code, output } = await runCommand(t, "seed");

  assert.equal(code, 0, output);
  const secretLines = output.split("\n").filter((line) => line.includes("sentinel"));
  assert.deepEqual(secretLines, [
    "::add-mask::sentinel-hash-1",
    "::add-mask::sentinel-hash-2",
    "::add-mask::sentinel-client-secret",
  ]);
});

test("outside a workflow, seed prints no secrets", async (t) => {
  const { code, output } = await runCommand(t, "seed", { env: { GITHUB_OUTPUT: "" } });

  assert.equal(code, 0, output);
  assert.doesNotMatch(output, /sentinel/);
});

test("an HTTP error fails the command with the status and not the body", async (t) => {
  const { code, output } = await runCommand(t, "seed", { status: 403, body: "sentinel-error-body" });

  assert.notEqual(code, 0);
  assert.match(output, /403/);
  assert.doesNotMatch(output, /sentinel/);
});

test("a 200 response that is not JSON fails without printing it", async (t) => {
  const { code, output } = await runCommand(t, "seed", { body: "sentinel-html-page" });

  assert.notEqual(code, 0);
  assert.match(output, /seed response has no users/);
  assert.doesNotMatch(output, /sentinel/);
});

test("a remote URL without HTTPS is refused", async (t) => {
  const { code, output } = await runCommand(t, "seed", { env: { SEEDER_URL: "http://seeder.invalid" } });

  assert.notEqual(code, 0);
  assert.match(output, /SEEDER_URL must use https/);
  assert.doesNotMatch(output, /sentinel/);
});

test("a redirect is refused", async (t) => {
  const { code, requests } = await runCommand(t, "seed", { status: 307, location: "/elsewhere" });

  assert.notEqual(code, 0);
  assert.equal(requests.length, 1);
});

test("a missing variable is named without printing the others", async (t) => {
  const { code, output, requests } = await runCommand(t, "seed", { env: { PLAY_ID: "" } });

  assert.notEqual(code, 0);
  assert.match(output, /Missing required environment variables: PLAY_ID/);
  assert.doesNotMatch(output, /sentinel/);
  assert.equal(requests.length, 0);
});

test("delete sends the play ID and the Basic credential", async (t) => {
  const { code, output, requests } = await runCommand(t, "delete");

  assert.equal(code, 0, output);
  assert.equal(requests.length, 1);
  const [request] = requests;
  assert.equal(`${request.method} ${request.url}`, "DELETE /seed/load-test-1%2F2");
  assert.equal(basicCredential(request), `stub-user:${basicPassword}`);
});
