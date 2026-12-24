import { check, fail } from "k6";
import type { JSONObject, JSONValue } from "k6";
import exec from "k6/execution";
import type { Response } from "k6/http";
import { accountForVu } from "./accounts.ts";
import type { Account } from "./accounts.ts";
import { createClient, isJsonObject } from "./client.ts";

export interface IdentityTarget {
  identityUrl: string;
  rateLimitClientId: string;
  clientVersion: string;
}

export interface ClientCredentials {
  clientId: string;
  clientSecret: string;
}

export function passwordLogin(target: IdentityTarget, account: Account): string {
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

// Call this at the top of a scenario file. k6 runs that code once per VU, so each VU gets its own cache.
export function createTokenCache(target: IdentityTarget, accounts: Account[]): () => string {
  let accessToken: string | undefined;
  return () => (accessToken ??= passwordLogin(target, accountForVu(accounts)));
}

export function organizationApiKeyLogin(target: IdentityTarget, credentials: ClientCredentials): string {
  return requestToken(target, {
    scope: "api.organization",
    grant_type: "client_credentials",
    client_id: credentials.clientId,
    client_secret: credentials.clientSecret,
  });
}

function requestToken(target: IdentityTarget, payload: Record<string, string>): string {
  const identity = createClient({
    baseUrl: target.identityUrl,
    rateLimitClientId: target.rateLimitClientId,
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

  const accessToken = jsonObjectBody(res)?.access_token;

  check(accessToken, {
    "login access token is available": isNonEmptyString,
  });
  if (!isNonEmptyString(accessToken)) {
    // k6 logs an error thrown in an iteration and carries on, and http_req_failed doesn't count a 200.
    exec.test.fail("login returned 200 without an access token");
    fail("login access token was *not* available");
  }

  return accessToken;
}

function jsonObjectBody(res: Response): JSONObject | undefined {
  try {
    const json = res.json();
    return isJsonObject(json) ? json : undefined;
  } catch {
    return undefined;
  }
}

function isNonEmptyString(value: JSONValue | undefined): value is string {
  return typeof value === "string" && value !== "";
}

// A rejected grant can carry the user's email and a 2FA session token, so
// report only the OAuth error fields rather than the whole body.
function oauthErrorDetail(res: Response): string {
  const body = jsonObjectBody(res);
  if (!body) {
    return "<body is not a JSON object>";
  }
  const detail = `${body.error ?? ""} ${body.error_description ?? ""}`.trim();
  return detail || "<no OAuth error fields in body>";
}
