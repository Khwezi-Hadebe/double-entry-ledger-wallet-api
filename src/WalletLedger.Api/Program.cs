using System.Text.Json;
using System.Text.Json.Serialization;
using WalletLedger.Api;
using WalletLedger.Api.Endpoints;
using WalletLedger.Api.Security;
using WalletLedger.Core.Data;
using WalletLedger.Core.Reconciliation;
using WalletLedger.Core.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<LedgerDbContext>((services, options) =>
    options.UseLedgerDatabase(
        services.GetRequiredService<IConfiguration>().GetConnectionString("Ledger")
        ?? throw new InvalidOperationException("ConnectionStrings:Ledger is not configured.")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<PostingService>();
builder.Services.AddScoped<WalletService>();
builder.Services.AddScoped<ReconciliationService>();

builder.Services.AddApiKeySecurity();
builder.Services.AddValidation();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<LedgerExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");
app.MapOpenApi();

var api = app.MapGroup("/api/v1").RequireAuthorization();
api.MapWalletEndpoints();
api.MapPostingEndpoints();
api.MapOperationsEndpoints();

app.Run();
