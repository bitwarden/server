import { appendFileSync, rmSync, writeFileSync } from "node:fs";

interface SeededUser {
  email: string;
  masterPasswordHash: string;
  status: string | null;
}

interface SeedCredentials {
  organizationApi: { clientId: string; clientSecret: string } | null;
  users: SeededUser[];
}

const requestTimeoutMs = 5 * 60 * 1000;

const { SEEDER_URL, SEEDER_USERNAME, SEEDER_PASSWORD, PLAY_ID } = requireEnv(
  "SEEDER_URL",
  "SEEDER_USERNAME",
  "SEEDER_PASSWORD",
  "PLAY_ID",
);

switch (process.argv[2]) {
  case "seed":
    await seedPlay();
    break;
  case "delete":
    await sendRequest("DELETE", `seed/${encodeURIComponent(PLAY_ID)}`);
    console.log("Deleted the seeded data");
    break;
  default:
    throw new Error("Usage: node ci/seeder-play.ts <seed|delete>");
}

async function seedPlay(): Promise<void> {
  const { SEED_PRESET, SEED_CREDENTIALS_FILE } = requireEnv("SEED_PRESET", "SEED_CREDENTIALS_FILE");

  const response = await sendRequest("POST", "seed", {
    template: "PresetScene",
    arguments: { presetName: SEED_PRESET },
  });
  const { organizationApi, users } = await readCredentials(response);

  if (process.env.GITHUB_OUTPUT) {
    for (const { masterPasswordHash } of users) {
      console.log(`::add-mask::${masterPasswordHash}`);
    }
    if (organizationApi) {
      console.log(`::add-mask::${organizationApi.clientSecret}`);
      appendFileSync(
        process.env.GITHUB_OUTPUT,
        `organization-client-id=${organizationApi.clientId}\norganization-client-secret=${organizationApi.clientSecret}\n`,
      );
    }
  }

  const accounts = users.map(({ email, masterPasswordHash, status }) => ({ email, masterPasswordHash, status }));
  // The mode applies only to a new file.
  rmSync(SEED_CREDENTIALS_FILE, { force: true });
  writeFileSync(SEED_CREDENTIALS_FILE, JSON.stringify({ users: accounts }), { mode: 0o600 });
  console.log(`Seeded ${users.length} users`);
}

async function sendRequest(method: string, path: string, body?: unknown): Promise<Response> {
  const url = new URL(path, `${SEEDER_URL.replace(/\/$/, "")}/`);
  if (url.protocol !== "https:" && !["localhost", "127.0.0.1"].includes(url.hostname)) {
    throw new Error("SEEDER_URL must use https");
  }

  const response = await fetch(url, {
    method,
    headers: {
      Authorization: `Basic ${Buffer.from(`${SEEDER_USERNAME}:${SEEDER_PASSWORD}`).toString("base64")}`,
      "Content-Type": "application/json",
      "x-play-id": PLAY_ID,
    },
    body: JSON.stringify(body),
    // A redirect could move the exchange off HTTPS.
    redirect: "error",
    signal: AbortSignal.timeout(requestTimeoutMs),
  });
  if (!response.ok) {
    throw new Error(`SeederApi ${method} request failed with status ${response.status}`);
  }
  return response;
}

async function readCredentials(response: Response): Promise<SeedCredentials> {
  let credentials: SeedCredentials | undefined;
  try {
    const body = (await response.json()) as { result?: { credentials?: SeedCredentials } } | null;
    credentials = body?.result?.credentials;
  } catch (error) {
    // The message of a JSON parse error quotes the body, which holds credentials.
    if (!(error instanceof SyntaxError)) {
      throw error;
    }
  }
  if (!Array.isArray(credentials?.users)) {
    throw new Error("The seed response has no users");
  }
  return credentials;
}

function requireEnv<const Name extends string>(...names: Name[]): Record<Name, string> {
  const missing = names.filter((name) => !process.env[name]);
  if (missing.length > 0) {
    throw new Error(`Missing required environment variables: ${missing.join(", ")}`);
  }
  return Object.fromEntries(names.map((name) => [name, process.env[name]])) as Record<Name, string>;
}
