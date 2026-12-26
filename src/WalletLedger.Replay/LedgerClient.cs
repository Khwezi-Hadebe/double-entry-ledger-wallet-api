using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WalletLedger.Replay;

internal sealed record StatementEntry(long Sequence, DateOnly ValueDate, long BalanceAfterMinor);

internal sealed record Break(string Type, string Subject);

internal sealed record ReconciliationResult(long ItemsChecked, int BreakCount, IReadOnlyList<Break> Breaks);

/// <summary>Calls the API like any outside system would. Uses the operator key because it also reconciles.</summary>
internal sealed class LedgerClient : IDisposable
{
    private const int PageSize = 200;
    private readonly HttpClient _http;

    public LedgerClient(Uri baseAddress, string apiKey)
    {
        _http = new HttpClient { BaseAddress = new Uri(baseAddress, "/api/v1/") };
        _http.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
    }

    public void Dispose() => _http.Dispose();

    public async Task<bool> HasPostingsInAsync(string currency)
    {
        var lines = await _http.GetFromJsonAsync<JsonElement>("trial-balance");
        return lines.EnumerateArray().Any(line => line.GetProperty("currency").GetString() == currency);
    }

    public async Task<Guid> OpenWalletAsync(string ownerName, string currency)
    {
        using var response = await _http.PostAsJsonAsync("wallets", new { ownerName, currency });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    /// <summary>Books the transaction as a deposit or withdrawal. Returns false when the ledger declined it.</summary>
    public async Task<bool> PostAsync(Guid walletId, BankTransaction transaction)
    {
        var path = transaction.AmountMinor > 0 ? "deposits" : "withdrawals";
        var body = new
        {
            walletId,
            amountMinor = Math.Abs(transaction.AmountMinor),
            reference = transaction.Reference,
            valueDate = transaction.Date,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", transaction.Reference);
        using var response = await _http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    /// <summary>Reads the whole statement, newest first, and keeps the closing balance of each day.</summary>
    public async Task<Dictionary<DateOnly, long>> GetClosingBalancesAsync(Guid walletId)
    {
        var balances = new Dictionary<DateOnly, long>();
        long? before = null;
        while (true)
        {
            var page = await _http.GetFromJsonAsync<List<StatementEntry>>(
                $"wallets/{walletId}/statement?limit={PageSize}{(before is null ? "" : $"&beforeSequence={before}")}") ?? [];
            foreach (var entry in page)
            {
                balances.TryAdd(entry.ValueDate, entry.BalanceAfterMinor);
            }

            if (page.Count < PageSize)
            {
                return balances;
            }

            before = page[^1].Sequence;
        }
    }

    public Task<ReconciliationResult> CheckLedgerAsync() => PostForResultAsync("reconciliations/ledger", new { });

    public Task<ReconciliationResult> CheckSettlementAsync(string currency, IReadOnlyCollection<(string Reference, long AmountMinor)> lines) =>
        PostForResultAsync("reconciliations/settlement", new
        {
            currency,
            from = "1993-01-01",
            to = "1998-12-31",
            lines = lines.Select(line => new { reference = line.Reference, amountMinor = line.AmountMinor }),
        });

    private async Task<ReconciliationResult> PostForResultAsync(string path, object body)
    {
        using var response = await _http.PostAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ReconciliationResult>())!;
    }
}
