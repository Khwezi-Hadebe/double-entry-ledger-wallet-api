// A thin wrapper around fetch. The key stays in this tab's session storage.

const STORAGE_KEY = "ledger-api-key";

export const apiKey = {
  get: () => sessionStorage.getItem(STORAGE_KEY) ?? "",
  set: (value) => sessionStorage.setItem(STORAGE_KEY, value),
};

async function send(method, path, body, idempotencyKey) {
  const headers = { "X-Api-Key": apiKey.get() };
  if (body) headers["Content-Type"] = "application/json";
  if (idempotencyKey) headers["Idempotency-Key"] = idempotencyKey;
  return fetch(`/api/v1${path}`, { method, headers, body: body && JSON.stringify(body) });
}

async function readJson(response) {
  if (response.ok) return response.json();
  if (response.status === 401) throw new Error("That API key was not recognised.");
  if (response.status === 403) throw new Error("This console needs an operator key.");
  const problem = await response.json().catch(() => ({}));
  throw new Error(problem.detail ?? `The API returned status ${response.status}.`);
}

export const get = async (path) => readJson(await send("GET", path));
export const post = async (path, body, idempotencyKey) => readJson(await send("POST", path, body, idempotencyKey));

/** Sends a withdrawal and reports how it ended: posted, replayed, declined or failed. */
export async function withdraw(walletId, amountMinor, idempotencyKey) {
  const response = await send("POST", "/withdrawals", { walletId, amountMinor, reference: "Console race" }, idempotencyKey);
  if (response.status === 422) return "declined";
  if (!response.ok) return "failed";
  return response.headers.has("Idempotency-Replayed") ? "replayed" : "posted";
}
