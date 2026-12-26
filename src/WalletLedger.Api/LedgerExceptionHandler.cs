using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using Npgsql;
using WalletLedger.Core.Services;

namespace WalletLedger.Api;

/// <summary>Turns known exceptions into problem details. Anything else becomes a plain 500 without internals.</summary>
internal sealed class LedgerExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            WalletNotFoundException or EntryNotFoundException => Problem(StatusCodes.Status404NotFound, "not_found", exception.Message),
            IdempotencyKeyReusedException => Problem(StatusCodes.Status422UnprocessableEntity, "idempotency_key_reused", exception.Message),
            _ when IsLockTimeout(exception) => Problem(
                StatusCodes.Status503ServiceUnavailable, "busy", "The wallet is busy. Retry with the same idempotency key."),
            _ => null,
        };
        if (problem is null)
        {
            return false;
        }

        if (problem.StatusCode == StatusCodes.Status503ServiceUnavailable)
        {
            httpContext.Response.Headers.RetryAfter = "1";
        }

        await problem.ExecuteAsync(httpContext);
        return true;
    }

    private static ProblemHttpResult Problem(int status, string code, string detail) =>
        TypedResults.Problem(detail, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });

    /// <summary>EF Core wraps the PostgreSQL error, so look through the inner exceptions.</summary>
    private static bool IsLockTimeout(Exception? exception) =>
        exception is not null
        && (exception is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable } || IsLockTimeout(exception.InnerException));
}
