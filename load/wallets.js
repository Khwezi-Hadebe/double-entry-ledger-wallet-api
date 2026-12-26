// k6 load test: tries to double spend under load, then checks that the books still balance.
// Run it with `make load-test` while `make run` is running.
import http from "k6/http";
import { check, fail } from "k6";
import { Counter } from "k6/metrics";
import { uuidv4 } from "./uuid.js";

const API = `${__ENV.LEDGER_API_URL || "http://localhost:5080"}/api/v1`;
const API_KEY = __ENV.LEDGER_API_KEY || "dev-operator-key";
const WALLETS = 100;
const WALLET_FUNDS = 100_000;
const HOT_WALLET_PAYMENTS = 500; // The hot wallet holds exactly enough for this many payments.
const PAYMENT = 100;

const hotWalletPaid = new Counter("hot_wallet_paid");
const hotWalletDeclined = new Counter("hot_wallet_declined");
const replayed = new Counter("replayed_retries");

// A decline (422) is a correct answer here, so it does not count as a failed request.
http.setResponseCallback(http.expectedStatuses(200, 201, 422));

export const options = {
  scenarios: {
    hot_wallet: { executor: "constant-vus", vus: 25, duration: "20s", exec: "spendFromHotWallet" },
    transfers: { executor: "constant-vus", vus: 25, duration: "20s", exec: "transferAtRandom", startTime: "21s" },
  },
  thresholds: {
    checks: ["rate==1"],
    http_req_failed: ["rate==0"],
    hot_wallet_paid: [`count==${HOT_WALLET_PAYMENTS}`],
    "http_req_duration{scenario:hot_wallet}": ["p(95)<1000"],
    "http_req_duration{scenario:transfers}": ["p(95)<1000"],
  },
};

function request(path, body, key) {
  const headers = { "X-Api-Key": API_KEY, "Content-Type": "application/json" };
  if (key) headers["Idempotency-Key"] = key;
  return { method: "POST", url: `${API}${path}`, body: JSON.stringify(body), params: { headers } };
}

function post(path, body, key) {
  const { url, body: payload, params } = request(path, body, key);
  return http.post(url, payload, params);
}

function openFundedWallet(name, amountMinor) {
  const walletId = post("/wallets", { ownerName: name }).json("id");
  const deposit = post("/deposits", { walletId, amountMinor, reference: "Load test funds" }, uuidv4());
  if (deposit.status !== 201) fail(`Could not fund ${name}: ${deposit.status}`);
  return walletId;
}

const balanceOf = (walletId) =>
  http.get(`${API}/wallets/${walletId}`, { headers: { "X-Api-Key": API_KEY } }).json("balanceMinor");

export function setup() {
  return {
    hotWallet: openFundedWallet("Load test hot wallet", HOT_WALLET_PAYMENTS * PAYMENT),
    wallets: Array.from({ length: WALLETS }, (_, i) => openFundedWallet(`Load test ${i + 1}`, WALLET_FUNDS)),
  };
}

/** Sends every withdrawal twice at the same moment, like a client that retries too eagerly. */
export function spendFromHotWallet({ hotWallet }) {
  const payment = request("/withdrawals", { walletId: hotWallet, amountMinor: PAYMENT, reference: "Hot wallet" }, uuidv4());
  const responses = http.batch([payment, payment]);

  check(responses, { "both copies get the same answer": ([a, b]) => a.status === b.status });
  const [first] = responses;
  if (first.status === 201) {
    hotWalletPaid.add(1);
    check(responses, { "both copies point to one entry": ([a, b]) => a.json("id") === b.json("id") });
  } else {
    hotWalletDeclined.add(1);
  }
  replayed.add(responses.filter((response) => response.headers["Idempotency-Replayed"]).length);
}

export function transferAtRandom({ wallets }) {
  const from = Math.floor(Math.random() * WALLETS);
  const to = (from + 1 + Math.floor(Math.random() * (WALLETS - 1))) % WALLETS;
  const amountMinor = 1 + Math.floor(Math.random() * 20_000);
  const response = post(
    "/transfers", { fromWalletId: wallets[from], toWalletId: wallets[to], amountMinor, reference: "Random" }, uuidv4());
  check(response, { "transfer is posted or declined": ({ status }) => status === 201 || status === 422 });
}

export function teardown({ hotWallet, wallets }) {
  const total = wallets.reduce((sum, walletId) => sum + balanceOf(walletId), 0);
  const run = post("/reconciliations/ledger", {});
  check(null, {
    "hot wallet ends at exactly zero": () => balanceOf(hotWallet) === 0,
    "transfers neither created nor destroyed money": () => total === WALLETS * WALLET_FUNDS,
    "ledger reconciles with no breaks": () => run.json("breakCount") === 0,
  });
}
