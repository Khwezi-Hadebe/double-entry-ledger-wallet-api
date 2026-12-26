using System.Security.Cryptography;

namespace WalletLedger.Replay;

/// <summary>
/// The transaction table from the PKDD'99 "Berka" dataset: real, anonymised transactions of a Czech bank, 1993 to 1998.
/// The original site is often offline, so this uses a GitHub copy pinned to one commit and checked by SHA-256.
/// </summary>
internal static class BankFile
{
    public const string FilePath = "data/raw/trans.csv";
    private const string Sha256 = "111c70dc6626411d1d6547245c318b507e0c2892093f092d579468b71619bd3e";
    private static readonly Uri Source = new(
        "https://raw.githubusercontent.com/Harold-mk/berka-analytics/365dc51fd1dc7f64a5f847c20b636937cf0e22fb/data/trans.csv");

    public static async Task DownloadAsync()
    {
        if (File.Exists(FilePath) && await HasExpectedHashAsync(FilePath))
        {
            Console.WriteLine($"{FilePath} is already there and its checksum is correct.");
            return;
        }

        Console.WriteLine("Downloading 68 MB...");
        var partialPath = FilePath + ".part";
        using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
        await using (var remote = await client.GetStreamAsync(Source))
        await using (var local = File.Create(partialPath))
        {
            await remote.CopyToAsync(local);
        }

        if (!await HasExpectedHashAsync(partialPath))
        {
            throw new InvalidDataException($"The checksum of {partialPath} is wrong. Delete it and try again.");
        }

        File.Move(partialPath, FilePath, overwrite: true);
        Console.WriteLine($"Saved {FilePath}.");
    }

    /// <summary>
    /// Reads every transaction of the accounts with the lowest ids. The file has dates but no times, so within a day
    /// money in goes before money out. Rows with a zero amount are skipped because nothing moved.
    /// </summary>
    public static Dictionary<int, List<BankTransaction>> ReadAccounts(int accountCount)
    {
        var accounts = File.ReadLines(FilePath).Skip(1).Select(BankTransaction.Parse).GroupBy(transaction => transaction.AccountId);
        return accounts.OrderBy(account => account.Key).Take(accountCount).ToDictionary(
            account => account.Key,
            account => account.Where(transaction => transaction.AmountMinor != 0)
                .OrderBy(transaction => transaction.Date)
                .ThenBy(transaction => transaction.AmountMinor < 0)
                .ToList());
    }

    private static async Task<bool> HasExpectedHashAsync(string path)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file)) == Sha256;
    }
}
