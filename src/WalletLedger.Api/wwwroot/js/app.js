import { apiKey, get, post, withdraw } from "./api.js";

const RACE_SIZE = 20;
const OPENING_BALANCE_MINOR = 10_000;
const WITHDRAWAL_MINOR = 3_000;
const LETTERS = { posted: "P", declined: "D", replayed: "R", failed: "!" };

const byId = (id) => document.getElementById(id);
let selectedWalletId = null;

function element(tag, { className, text, ...properties } = {}, children = []) {
  const node = Object.assign(document.createElement(tag), properties);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  node.append(...children);
  return node;
}

const formatMoney = (minor, currency) =>
  new Intl.NumberFormat("en-ZA", { style: "currency", currency }).format(minor / 100);
const formatTime = (value) => new Date(value).toLocaleString("en-ZA", { dateStyle: "medium", timeStyle: "medium" });
/** Turns "walletBalanceMismatch" or "deposit.posted" into plain words. */
const toWords = (value) => value.replace(/([A-Z])/g, " $1").replace(/[._]/g, " ").toLowerCase();

function renderList(id, items, emptyText, renderItem) {
  const children = items.length ? items.map(renderItem) : [element("li", { className: "empty", text: emptyText })];
  byId(id).replaceChildren(...children);
}

function row(tag, title, subtitle, amount, note = "") {
  return element(tag, { className: "row" }, [
    element("span", { text: title }),
    element("span", { className: "amount", text: amount }),
    element("small", { text: subtitle }),
    element("small", { className: "amount", text: note }),
  ]);
}

function metric(label, value, note) {
  return element("article", { className: "card" }, [
    element("p", { className: "metric__label", text: label }),
    element("p", { className: "metric__value", text: value }),
    element("p", { className: "hint", text: note }),
  ]);
}

async function refreshMetrics() {
  const lines = await get("/trial-balance");
  const currencies = [...new Set(lines.map((line) => line.currency))];
  const cards = currencies.flatMap((currency) => {
    const ofCurrency = lines.filter((line) => line.currency === currency);
    const sum = (rows, field) => rows.reduce((total, line) => total + line[field], 0);
    const owed = ofCurrency.filter((line) => line.accountType === "liability");
    const difference = sum(ofCurrency, "debitsMinor") - sum(ofCurrency, "creditsMinor");
    return [
      metric(`Debits minus credits (${currency})`, formatMoney(difference, currency), difference === 0 ? "The books balance" : "The books do not balance"),
      metric(`Owed to customers (${currency})`, formatMoney(sum(owed, "creditsMinor") - sum(owed, "debitsMinor"), currency), "Total of all wallets"),
    ];
  });
  byId("metrics").replaceChildren(...(cards.length ? cards : [metric("Trial balance", "Empty", "No money has moved yet")]));
}

async function refreshWallets() {
  const wallets = await get("/wallets?limit=50");
  renderList("wallets", wallets, "No wallets yet. Start a race to create one.", (wallet) => {
    const button = row("button", wallet.ownerName, wallet.id, formatMoney(wallet.balanceMinor, wallet.currency), wallet.status);
    button.type = "button";
    button.setAttribute("aria-pressed", String(wallet.id === selectedWalletId));
    button.addEventListener("click", () => run(() => selectWallet(wallet)));
    return element("li", {}, [button]);
  });
}

async function selectWallet(wallet) {
  selectedWalletId = wallet.id;
  byId("statement-title").textContent = `Statement: ${wallet.ownerName}`;
  await Promise.all([refreshStatement(wallet), refreshWallets()]);
}

async function refreshStatement(wallet) {
  const lines = await get(`/wallets/${wallet.id}/statement?limit=100`);
  renderList("statement", lines, "No postings yet.", (line) => {
    const signed = line.direction === "credit" ? line.amountMinor : -line.amountMinor;
    return row("li", `${line.type}: ${line.reference}`, `#${line.sequence}, ${line.valueDate}`,
      formatMoney(signed, wallet.currency), formatMoney(line.balanceAfterMinor, wallet.currency));
  });
}

async function refreshRuns() {
  const runs = await get("/reconciliations?limit=10");
  renderList("runs", runs, "No checks yet. Run the first one.", (item) => {
    const firstBreak = item.breaks[0];
    return row("li", `${item.kind} check`, `${formatTime(item.ranAt)} by ${item.runBy}`,
      item.breakCount === 0 ? "clean" : `${item.breakCount} breaks`,
      firstBreak ? `first: ${toWords(firstBreak.type)}` : `${item.itemsChecked.toLocaleString("en-ZA")} items checked`);
  });
}

async function refreshAudit() {
  const events = await get("/audit-events?limit=50");
  renderList("audit", events, "Nothing has happened yet.", (event) =>
    row("li", toWords(event.action), `${toWords(event.entityType)} ${event.entityId}`, event.actor, formatTime(event.occurredAt)));
}

const refreshAll = () => Promise.all([refreshMetrics(), refreshWallets(), refreshRuns(), refreshAudit()]);

async function race(sameKey) {
  const cells = Array.from({ length: RACE_SIZE }, () => element("div", { className: "race__cell" }));
  byId("race-grid").replaceChildren(...cells);
  byId("race-result").textContent = "Racing...";

  const wallet = await post("/wallets", { ownerName: sameKey ? "Retry demo" : "Race demo", currency: "ZAR" });
  await post("/deposits", { walletId: wallet.id, amountMinor: OPENING_BALANCE_MINOR, reference: "Opening deposit" }, crypto.randomUUID());

  const sharedKey = crypto.randomUUID();
  const results = await Promise.all(cells.map(async (cell) => {
    const result = await withdraw(wallet.id, WITHDRAWAL_MINOR, sameKey ? sharedKey : crypto.randomUUID());
    cell.classList.add(`race__cell--${result}`);
    cell.textContent = LETTERS[result];
    return result;
  }));

  const count = (name) => results.filter((result) => result === name).length;
  const summary = Object.keys(LETTERS).filter((name) => count(name) > 0).map((name) => `${count(name)} ${name}`).join(", ");
  const after = await get(`/wallets/${wallet.id}`);
  byId("race-result").textContent = `${summary}. The wallet went from ${formatMoney(OPENING_BALANCE_MINOR, "ZAR")} to ${formatMoney(after.balanceMinor, "ZAR")}.`;
  await Promise.all([refreshAll(), selectWallet(after)]);
}

async function connect() {
  await refreshAll();
  byId("welcome").hidden = true;
  for (const id of ["console", "panels", "audit-panel"]) byId(id).hidden = false;
  renderList("statement", [], "Select a wallet to see its statement.");
}

/** Runs an action with the buttons disabled, and shows any error at the top of the page. */
async function run(action) {
  const buttons = [...document.querySelectorAll("button")];
  buttons.forEach((button) => { button.disabled = true; });
  byId("alert").hidden = true;
  try {
    await action();
  } catch (error) {
    byId("alert").textContent = error instanceof TypeError ? "The API is not reachable. Is it running?" : error.message;
    byId("alert").hidden = false;
  } finally {
    buttons.forEach((button) => { button.disabled = false; });
  }
}

byId("connect-form").addEventListener("submit", (event) => {
  event.preventDefault();
  apiKey.set(byId("api-key").value.trim());
  run(connect);
});
byId("race-different").addEventListener("click", () => run(() => race(false)));
byId("race-same").addEventListener("click", () => run(() => race(true)));
byId("reconcile").addEventListener("click", () => run(async () => {
  await post("/reconciliations/ledger");
  await Promise.all([refreshRuns(), refreshAudit()]);
}));

if (apiKey.get()) run(connect);
