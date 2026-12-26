namespace WalletLedger.Core.Domain;

/// <summary>What the account means to the business that runs the ledger.</summary>
public enum AccountType
{
    /// <summary>Money the business holds, such as its settlement account at a bank.</summary>
    Asset,

    /// <summary>Money the business owes, such as customer wallet balances.</summary>
    Liability,
}

/// <summary>One line in the chart of accounts. Accounts are never deleted.</summary>
public sealed class Account
{
    private Account()
    {
    }

    public Account(Guid id, string code, string name, AccountType type, string currency)
    {
        Id = id;
        Code = code;
        Name = name;
        Type = type;
        Currency = currency;
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; } = "";

    public string Name { get; private set; } = "";

    public AccountType Type { get; private set; }

    public string Currency { get; private set; } = "";
}
