import type { JSONObject, JSONValue } from "k6";
import http from "k6/http";
import type { Params, Response } from "k6/http";
import { Rate } from "k6/metrics";

const rateLimited = new Rate("rate_limited");
const serverErrors = new Rate("server_errors");

export interface ClientOptions {
  baseUrl: string;
  rateLimitClientId: string;
  accessToken?: string;
  clientVersion?: string;
}

export interface HttpClient {
  get(path: string, name: string): Response;
  del(path: string, name: string): Response;
  postJson(path: string, body: unknown, name: string): Response;
  putJson(path: string, body: unknown, name: string): Response;
  postForm(path: string, body: Record<string, string>, name: string): Response;
}

export function createClient(options: ClientOptions): HttpClient {
  const headers: Record<string, string> = {
    Accept: "application/json",
    "X-ClientId": options.rateLimitClientId,
  };
  if (options.accessToken) {
    headers["Authorization"] = `Bearer ${options.accessToken}`;
  }
  if (options.clientVersion) {
    headers["Bitwarden-Client-Version"] = options.clientVersion;
  }

  const url = (path: string): string => `${options.baseUrl}${path}`;
  const params = (name: string): Params => ({ headers, tags: { name } });
  const jsonParams = (name: string): Params => ({
    headers: { ...headers, "Content-Type": "application/json" },
    tags: { name },
  });
  const record = (res: Response, name: string): Response => {
    rateLimited.add(res.status === 429, { name });
    serverErrors.add(res.status >= 500 && res.status < 600, { name });
    return res;
  };

  return {
    get: (path, name) => record(http.get(url(path), params(name)), name),
    del: (path, name) => record(http.del(url(path), null, params(name)), name),
    postJson: (path, body, name) => record(http.post(url(path), JSON.stringify(body), jsonParams(name)), name),
    putJson: (path, body, name) => record(http.put(url(path), JSON.stringify(body), jsonParams(name)), name),
    postForm: (path, body, name) => record(http.post(url(path), body, params(name)), name),
  };
}

export function isJsonObject(value: JSONValue): value is JSONObject {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}
