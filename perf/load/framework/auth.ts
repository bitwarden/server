import { check, fail } from "k6";
import type { JSONObject, JSONValue } from "k6";
import exec from "k6/execution";
import type { Response } from "k6/http";
import { accountForVu } from "./accounts.ts";
import type { Account } from "./accounts.ts";
import { createClient, isJsonObject } from "./client.ts";

const deviceIdentifier = "a455f262-3d24-4bcd-b178-39dcd67d5c3f";

export interface IdentityTarget {
  identityUrl: string;
  clientId: string;
  // Identity rejects password grants that omit the Bitwarden-Client-Version
  // header (see ClientVersionValidator).
  clientVersion: string;
}

export interface ClientCredentials {
  clientId: string;
  clientSecret: string;
}

export interface KdfSettings {
  type: number;
  iterations: number;
  memory: number | null;
  parallelism: number | null;
}

// k6 writes whatever setup() returns into --summary-export files, so scenarios
// pass only the fields their requests need, never the whole TokenResponse.
export interface TokenResponse {
  accessToken: string;
  tokenType?: string;
  expiresIn?: number;
  scope?: string;
  refreshToken?: string;
  kdf?: KdfSettings;
}

export function passwordLogin(target: IdentityTarget, account: Account): TokenResponse {
  return requestToken(target, {
    deviceIdentifier: account.deviceIdentifier,
    scope: "api offline_access",
    grant_type: "password",
    client_id: "web",
    deviceType: "9",
    deviceName: "chrome",
    username: account.email,
    password: account.masterPasswordHash,
  });
}

// k6 gives each client its own copy of module state, so clients never share this token.
let cachedToken: TokenResponse | undefined;

export function loginOncePerClient(target: IdentityTarget, accounts: Account[]): TokenResponse {
  cachedToken ??= passwordLogin(target, accountForVu(accounts));
  return cachedToken;
}

export function clientCredentialsLogin(target: IdentityTarget, credentials: ClientCredentials): TokenResponse {
  return requestToken(target, {
    deviceIdentifier,
    scope: "api.organization",
    grant_type: "client_credentials",
    client_id: credentials.clientId,
    client_secret: credentials.clientSecret,
  });
}

function requestToken(target: IdentityTarget, payload: Record<string, string>): TokenResponse {
  const identity = createClient({
    baseUrl: target.identityUrl,
    clientId: target.clientId,
    clientVersion: target.clientVersion,
  });
  const res = identity.postForm("/connect/token", payload, "Login");

  if (
    !check(res, {
      "login status is 200": (r) => r.status === 200,
    })
  ) {
    console.error(`login failed with status ${res.status}: ${oauthErrorDetail(res)}`);
    fail(`login status code was *not* 200, got ${res.status}`);
  }

  const body = tokenBody(res);
  const accessToken = body.access_token;

  check(accessToken, {
    "login access token is available": isNonEmptyString,
  });
  if (!isNonEmptyString(accessToken)) {
    // k6 logs an error thrown in an iteration and carries on, and http_req_failed doesn't count a 200.
    exec.test.fail("login returned 200 without an access token");
    fail("login access token was *not* available");
  }

  return {
    accessToken,
    tokenType: optionalString(body.token_type),
    expiresIn: optionalNumber(body.expires_in),
    scope: optionalString(body.scope),
    refreshToken: optionalString(body.refresh_token),
    kdf: kdfSettings(body),
  };
}

function tokenBody(res: Response): JSONObject {
  try {
    const json = res.json();
    return isJsonObject(json) ? json : {};
  } catch {
    return {};
  }
}

// Identity adds the KDF fields only to password-grant responses.
function kdfSettings(body: JSONObject): KdfSettings | undefined {
  const type = optionalNumber(body.Kdf);
  const iterations = optionalNumber(body.KdfIterations);
  if (type === undefined || iterations === undefined) {
    return undefined;
  }
  return {
    type,
    iterations,
    memory: optionalNumber(body.KdfMemory) ?? null,
    parallelism: optionalNumber(body.KdfParallelism) ?? null,
  };
}

function isNonEmptyString(value: JSONValue | undefined): value is string {
  return typeof value === "string" && value !== "";
}

function optionalString(value: JSONValue | undefined): string | undefined {
  return typeof value === "string" ? value : undefined;
}

function optionalNumber(value: JSONValue | undefined): number | undefined {
  return typeof value === "number" ? value : undefined;
}

// A rejected grant can carry the user's email and a 2FA session token, so
// report only the OAuth error fields rather than the whole body.
function oauthErrorDetail(res: Response): string {
  let body: JSONValue;
  try {
    body = res.json();
  } catch {
    return "<non-JSON body omitted>";
  }
  const detail = isJsonObject(body) ? `${body.error ?? ""} ${body.error_description ?? ""}`.trim() : "";
  return detail || "<no OAuth error fields in body>";
}
