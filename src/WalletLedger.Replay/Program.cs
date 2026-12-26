using System.Globalization;
using WalletLedger.Replay;

const int DefaultAccountCount = 100;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

switch (args)
{
    case ["download"]:
        await BankFile.DownloadAsync();
        return 0;

    case ["run", .. var options]:
        var accountCount = options is [var count] ? int.Parse(count, CultureInfo.InvariantCulture) : DefaultAccountCount;
        var baseAddress = new Uri(Environment.GetEnvironmentVariable("LEDGER_API_URL") ?? "http://localhost:5080");
        var apiKey = Environment.GetEnvironmentVariable("LEDGER_API_KEY") ?? "dev-operator-key";
        using (var client = new LedgerClient(baseAddress, apiKey))
        {
            await new ReplayRunner(client, Console.Out).RunAsync(accountCount);
        }

        return 0;

    default:
        Console.Error.WriteLine("Usage: download | run [number of accounts]");
        return 1;
}
