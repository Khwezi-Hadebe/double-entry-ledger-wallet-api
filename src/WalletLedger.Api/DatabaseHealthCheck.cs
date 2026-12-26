using Microsoft.Extensions.Diagnostics.HealthChecks;
using WalletLedger.Core.Data;

namespace WalletLedger.Api;

internal sealed class DatabaseHealthCheck(LedgerDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("PostgreSQL is not reachable.");
}
