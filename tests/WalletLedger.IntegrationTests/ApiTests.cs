using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace WalletLedger.IntegrationTests;

/// <summary>Drives the API over HTTP: status codes, headers, validation and access control.</summary>
public sealed class ApiTests : IClassFixture<LedgerDatabaseFixture>, IDisposable
{
    private readonly LedgerDatabaseFixture _database;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly HttpClient _operator;

    public ApiTests(LedgerDatabaseFixture database)
    {
        _database = database;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Ledger", database.ConnectionString);
        });
        _client = CreateClient("dev-client-key");
        _operator = CreateClient("dev-operator-key");
    }

    public void Dispose()
    {
        _client.Dispose();
        _operator.Dispose();
        _factory.Dispose();
    }

    [Theory]
    [InlineData("/health", HttpStatusCode.OK)]
    [InlineData("/openapi/v1.json", HttpStatusCode.OK)]
    [InlineData("/", HttpStatusCode.OK)]
    [InlineData("/api/v1/trial-balance", HttpStatusCode.Unauthorized)]
    public async Task Only_the_ledger_endpoints_need_a_key(string path, HttpStatusCode expected)
    {
        using var anonymous = _factory.CreateClient();

        Assert.Equal(expected, (await GetAsync(anonymous, path)).StatusCode);
    }

    [Fact]
    public async Task Clients_cannot_use_operator_endpoints()
    {
        var walletId = await OpenWalletAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(_client, "/api/v1/audit-events")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(_client, $"/api/v1/wallets/{walletId}/freeze", new { })).StatusCode);
    }

    [Fact]
    public async Task Retry_returns_the_same_body_and_says_it_was_replayed()
    {
        var walletId = await OpenWalletAsync();
        var request = new { walletId, amountMinor = 5_000, reference = "EFT 1" };

        var first = await PostAsync(_client, "/api/v1/deposits", request, "deposit-0001");
        var second = await PostAsync(_client, "/api/v1/deposits", request, "deposit-0001");

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (first.StatusCode, second.StatusCode));
        Assert.False(first.Headers.Contains("Idempotency-Replayed"));
        Assert.True(second.Headers.Contains("Idempotency-Replayed"));
        Assert.Equal(await first.Content.ReadAsStringAsync(Token), await second.Content.ReadAsStringAsync(Token));
    }

    [Fact]
    public async Task Same_key_with_a_different_amount_is_refused()
    {
        var walletId = await OpenWalletAsync();
        await PostAsync(_client, "/api/v1/deposits", new { walletId, amountMinor = 100, reference = "a" }, "deposit-0002");

        var response = await PostAsync(_client, "/api/v1/deposits", new { walletId, amountMinor = 999, reference = "a" }, "deposit-0002");

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "idempotency_key_reused");
    }

    [Fact]
    public async Task Overdraft_is_declined_with_a_machine_readable_code()
    {
        var walletId = await OpenWalletAsync();

        var response = await PostAsync(_client, "/api/v1/withdrawals", new { walletId, amountMinor = 1, reference = "ATM" }, "withdrawal-0001");

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "insufficient_funds");
    }

    [Theory]
    [InlineData(0, "ok", "key-is-fine")]
    [InlineData(-5, "ok", "key-is-fine")]
    [InlineData(100, "", "key-is-fine")]
    [InlineData(100, "null\0byte", "key-is-fine")]
    [InlineData(100, "ok", "short")]
    [InlineData(100, "ok", null)]
    public async Task Invalid_deposits_are_rejected(long amountMinor, string reference, string? key)
    {
        var response = await PostAsync(_client, "/api/v1/deposits", new { walletId = Guid.NewGuid(), amountMinor, reference }, key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Transfer_to_the_same_wallet_is_rejected()
    {
        var walletId = await OpenWalletAsync();

        var response = await PostAsync(
            _client, "/api/v1/transfers", new { fromWalletId = walletId, toWalletId = walletId, amountMinor = 1, reference = "x" }, "transfer-0001");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_wallet_is_not_found()
    {
        await AssertProblemAsync(await GetAsync(_client, $"/api/v1/wallets/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "not_found");
        await AssertProblemAsync(
            await PostAsync(_client, "/api/v1/deposits", new { walletId = Guid.NewGuid(), amountMinor = 1, reference = "x" }, "deposit-0003"),
            HttpStatusCode.NotFound,
            "not_found");
    }

    [Fact]
    public async Task Statement_pages_backwards_through_the_running_balance()
    {
        var walletId = await OpenWalletAsync();
        for (var i = 1; i <= 3; i++)
        {
            await PostAsync(_client, "/api/v1/deposits", new { walletId, amountMinor = 100, reference = $"EFT {i}" }, $"statement-{i}");
        }

        var newest = await ReadAsync(await GetAsync(_client, $"/api/v1/wallets/{walletId}/statement?limit=2"));
        var oldest = await ReadAsync(await GetAsync(_client, $"/api/v1/wallets/{walletId}/statement?limit=2&beforeSequence=2"));

        Assert.Equal([300L, 200L], newest.EnumerateArray().Select(line => line.GetProperty("balanceAfterMinor").GetInt64()));
        Assert.Equal([100L], oldest.EnumerateArray().Select(line => line.GetProperty("balanceAfterMinor").GetInt64()));
    }

    [Fact]
    public async Task Operator_can_freeze_reverse_reconcile_and_read_the_audit_trail()
    {
        var walletId = await OpenWalletAsync();
        var deposit = await ReadAsync(await PostAsync(
            _client, "/api/v1/deposits", new { walletId, amountMinor = 100, reference = "EFT" }, "operator-0001"));
        var entryId = deposit.GetProperty("id").GetGuid();

        var reversal = await PostAsync(_operator, $"/api/v1/entries/{entryId}/reversal", new { reference = "bounced" }, "operator-0002");
        var frozen = await ReadAsync(await PostAsync(_operator, $"/api/v1/wallets/{walletId}/freeze", new { }));
        var run = await ReadAsync(await PostAsync(_operator, "/api/v1/reconciliations/ledger", new { }));
        var audit = await ReadAsync(await GetAsync(_operator, $"/api/v1/audit-events?entityId={walletId}"));

        Assert.Equal(HttpStatusCode.Created, reversal.StatusCode);
        Assert.Equal("frozen", frozen.GetProperty("status").GetString());
        Assert.Equal(0, run.GetProperty("breakCount").GetInt32());
        Assert.Equal(
            [("wallet.frozen", "ops-console"), ("deposit.posted", "demo-app"), ("wallet.opened", "demo-app")],
            audit.EnumerateArray().Select(item => (item.GetProperty("action").GetString(), item.GetProperty("actor").GetString())));
    }

    [Fact]
    public async Task Settlement_reconciliation_reports_breaks()
    {
        var response = await PostAsync(
            _operator,
            "/api/v1/reconciliations/settlement",
            new { currency = "CZK", from = "1995-01-01", to = "1995-01-31", lines = new[] { new { reference = "bank-1", amountMinor = 100 } } });

        var run = await ReadAsync(response);
        Assert.Equal("missingInLedger", run.GetProperty("breaks")[0].GetProperty("type").GetString());
    }

    [Fact]
    public async Task Request_that_waits_too_long_for_a_locked_wallet_gets_503()
    {
        var walletId = await OpenWalletAsync();
        await using var blocker = _database.CreateContext();
        await using var transaction = await blocker.Database.BeginTransactionAsync(Token);
        await blocker.Database.ExecuteSqlAsync($"SELECT 1 FROM wallets WHERE id = {walletId} FOR UPDATE", Token);

        var response = await PostAsync(_client, "/api/v1/deposits", new { walletId, amountMinor = 1, reference = "x" }, "busy-wallet");

        await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "busy");
        Assert.True(response.Headers.Contains("Retry-After"));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient CreateClient(string apiKey)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    private async Task<Guid> OpenWalletAsync()
    {
        var response = await PostAsync(_client, "/api/v1/wallets", new { ownerName = "Nomsa Dlamini" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) =>
        client.GetAsync(new Uri(path, UriKind.Relative), Token);

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await client.SendAsync(request, Token);
    }

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await ReadAsync(response)).GetProperty("code").GetString());
    }
}
