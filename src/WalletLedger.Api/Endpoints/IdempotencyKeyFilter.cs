using Microsoft.AspNetCore.Http.HttpResults;

namespace WalletLedger.Api.Endpoints;

/// <summary>Rejects a money movement that has no usable Idempotency-Key header, before anything else runs.</summary>
internal sealed class IdempotencyKeyFilter : IEndpointFilter
{
    public const string HeaderName = "Idempotency-Key";
    private const int MinLength = 8;
    private const int MaxLength = 100;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var key = context.HttpContext.Request.Headers[HeaderName].ToString();
        return key.Length is >= MinLength and <= MaxLength ? await next(context) : MissingKey();
    }

    private static ValidationProblem MissingKey() => TypedResults.ValidationProblem(new Dictionary<string, string[]>
    {
        [HeaderName] = [$"Send an {HeaderName} header of {MinLength} to {MaxLength} characters, and reuse it when you retry."],
    });
}
