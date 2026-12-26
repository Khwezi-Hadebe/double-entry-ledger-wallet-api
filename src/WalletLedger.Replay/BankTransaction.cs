using System.Globalization;

namespace WalletLedger.Replay;

/// <summary>One row of the bank's file. Money in is positive, money out is negative, both in haléře (cents).</summary>
public sealed record BankTransaction(int Id, int AccountId, DateOnly Date, long AmountMinor, long BalanceMinor)
{
    private const string MoneyIn = "PRIJEM";

    public string Reference => $"berka-{Id:D7}";

    /// <summary>
    /// Parses a line such as <c>695247;2378;930101;"PRIJEM";"VKLAD";700.00;700.00;"";;</c>.
    /// Every other type (VYDAJ and VYBER) is money out.
    /// </summary>
    public static BankTransaction Parse(string line)
    {
        var fields = line.Split(';');
        var amount = ToMinor(fields[5]);
        return new BankTransaction(
            int.Parse(fields[0], CultureInfo.InvariantCulture),
            int.Parse(fields[1], CultureInfo.InvariantCulture),
            DateOnly.ParseExact(fields[2], "yyMMdd", CultureInfo.InvariantCulture),
            fields[3].Trim('"') == MoneyIn ? amount : -amount,
            ToMinor(fields[6]));
    }

    private static long ToMinor(string value) => decimal.ToInt64(decimal.Parse(value, CultureInfo.InvariantCulture) * 100);
}
