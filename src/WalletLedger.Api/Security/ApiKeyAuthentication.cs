using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace WalletLedger.Api.Security;

public enum ClientRole
{
    /// <summary>An application that opens wallets and moves money.</summary>
    Client,

    /// <summary>Back-office staff, who can also freeze, reverse, reconcile and read the audit trail.</summary>
    Operator,
}

/// <summary>One entry in the <c>Clients</c> configuration section.</summary>
public sealed class ApiClient
{
    public required string Name { get; init; }

    public required string ApiKey { get; init; }

    public ClientRole Role { get; init; }
}

/// <summary>Turns the <c>X-Api-Key</c> header into a named identity. The name goes on every entry and audit event.</summary>
internal sealed class ApiKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string HeaderName = "X-Api-Key";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var header))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var clients = configuration.GetSection("Clients").Get<ApiClient[]>() ?? [];
        var client = clients.FirstOrDefault(candidate => KeysMatch(candidate.ApiKey, header.ToString()));
        if (client is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("Unknown API key."));
        }

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, client.Name), new Claim(ClaimTypes.Role, client.Role.ToString())],
            SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    /// <summary>Compares in constant time, so response times do not leak how much of a key was right.</summary>
    private static bool KeysMatch(string expected, string actual) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(expected)), SHA256.HashData(Encoding.UTF8.GetBytes(actual)));
}

internal static class Policies
{
    public const string OperatorOnly = nameof(OperatorOnly);

    public static IServiceCollection AddApiKeySecurity(this IServiceCollection services)
    {
        services.AddAuthentication(ApiKeyHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyHandler>(ApiKeyHandler.SchemeName, configureOptions: null);
        services.AddAuthorizationBuilder()
            .AddPolicy(OperatorOnly, policy => policy.RequireRole(nameof(ClientRole.Operator)));
        return services;
    }

    public static string ClientName(this ClaimsPrincipal user) =>
        user.Identity?.Name ?? throw new InvalidOperationException("The endpoint must require authorization.");
}
