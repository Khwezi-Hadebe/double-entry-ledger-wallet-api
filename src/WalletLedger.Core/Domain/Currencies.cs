namespace WalletLedger.Core.Domain;

/// <summary>
/// The currencies this ledger supports, each with a settlement account that mirrors the business's bank account.
/// Both use two decimal places, so amounts are whole cents (or haléře).
/// </summary>
public static class Currencies
{
    public const string Zar = "ZAR";
    public const string Czk = "CZK";

    private static readonly Dictionary<string, Guid> SettlementAccountIds = new()
    {
        [Zar] = new Guid("00000000-0000-7000-8000-000000000001"),
        [Czk] = new Guid("00000000-0000-7000-8000-000000000002"),
    };

    public static IReadOnlyCollection<string> All => SettlementAccountIds.Keys;

    public static bool IsSupported(string? currency) => currency is not null && SettlementAccountIds.ContainsKey(currency);

    public static Guid SettlementAccountId(string currency) => SettlementAccountIds[currency];
}
