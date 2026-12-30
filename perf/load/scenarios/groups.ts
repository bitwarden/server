import { check, fail } from "k6";
import type { Options } from "k6/options";
import { uuidv4 } from "https://jslib.k6.io/k6-utils/1.4.0/index.js";
import { clientCredentialsLogin } from "../framework/auth.ts";
import { createClient, isJsonObject } from "../framework/client.ts";
import { requireEnv } from "../framework/env.ts";
import { selectScenario } from "../framework/profiles.ts";
import { thresholdsFor } from "../framework/thresholds.ts";

const env = requireEnv("IDENTITY_URL", "API_URL", "CLIENT_ID", "CLIENT_VERSION", "AUTH_CLIENT_ID", "AUTH_CLIENT_SECRET");

export const options: Options = {
  scenarios: selectScenario({
    constant: {
      executor: "constant-arrival-rate",
      rate: 30,
      timeUnit: "1m",
      duration: "10m",
      preAllocatedVUs: 5,
    },
    ramping: {
      executor: "ramping-arrival-rate",
      startRate: 30,
      timeUnit: "1m",
      stages: [
        { duration: "30s", target: 30 },
        { duration: "2m", target: 75 },
        { duration: "1m", target: 60 },
        { duration: "2m", target: 100 },
        { duration: "2m", target: 90 },
        { duration: "1m", target: 120 },
        { duration: "30s", target: 150 },
        { duration: "30s", target: 60 },
        { duration: "30s", target: 0 },
      ],
      preAllocatedVUs: 20,
    },
  }),
  thresholds: thresholdsFor("provisional"),
};

export function setup(): { accessToken: string } {
  const { accessToken } = clientCredentialsLogin(
    { identityUrl: env.IDENTITY_URL, clientId: env.CLIENT_ID, clientVersion: env.CLIENT_VERSION },
    { clientId: env.AUTH_CLIENT_ID, clientSecret: env.AUTH_CLIENT_SECRET },
  );
  return { accessToken };
}

export default function (token: { accessToken: string }): void {
  const api = createClient({
    baseUrl: env.API_URL,
    clientId: env.CLIENT_ID,
    accessToken: token.accessToken,
    contentType: "application/json",
  });

  let name = `Name ${uuidv4()}`;
  const createPayload = {
    name: name,
    accessAll: true,
    externalId: `External ${uuidv4()}`,
  };

  const createRes = api.postJson("/public/groups", createPayload, "Groups");
  if (
    !check(createRes, {
      "group create status is 200": (r) => r.status === 200,
    })
  ) {
    fail("group create status code was *not* 200");
  }

  const createJson = createRes.json();
  const id = isJsonObject(createJson) ? createJson.id : undefined;

  if (
    !check(id, {
      "group create id is available": (i) => i !== "",
    })
  ) {
    fail("group create id was *not* available");
  }

  const getRes = api.get(`/public/groups/${id}`, "Groups");
  if (
    !check(getRes, {
      "group get status is 200": (r) => r.status === 200,
    })
  ) {
    fail("group get status code was *not* 200");
  }

  if (
    !check(getRes.json(), {
      "group get name matches": (j) => isJsonObject(j) && j.name === name,
    })
  ) {
    fail("group get name did *not* match");
  }

  name = `Name ${uuidv4()}`;
  const updatePayload = {
    name: name,
    accessAll: createPayload.accessAll,
    externalId: createPayload.externalId,
  };

  const updateRes = api.putJson(`/public/groups/${id}`, updatePayload, "Groups");
  if (
    !check(updateRes, {
      "group update status is 200": (r) => r.status === 200,
    })
  ) {
    fail("group update status code was *not* 200");
  }

  const deleteRes = api.del(`/public/groups/${id}`, "Groups");
  if (
    !check(deleteRes, {
      "group delete status is 200": (r) => r.status === 200,
    })
  ) {
    fail("group delete status code was *not* 200");
  }
}
