// Crypto rates in the calculator (ROADMAP 6.30; Windows first): "0.5 btc to usd", "100 eur in eth", "1 sol". Off by
// default (`windowsCryptoRates`, Settings → General → Crypto rates): until it's switched on nothing is sent, no timer
// runs and no cached price is used.
//
// One documented free source, CoinGecko's public "simple price" API (no key, no account):
//   GET https://api.coingecko.com/api/v3/simple/price?ids=bitcoin,ethereum,…&vs_currencies=eur
// → {"bitcoin":{"eur":61234.5},…}. Nothing but that GET is sent (the coin list is fixed, nothing of yours is in it).
// Cached like the ECB rates (Currency.cs): crypto-rates.json beside ecb-rates.xml, used offline, refreshed when older
// than an hour while on. The prices go to the core as more EUR-based rates under each coin's three-letter ticker (units
// per euro), so the core's currency conversion handles them unchanged: only three-letter tickers, which none of the
// ECB's ISO codes clash with.

using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using BetterPalette.Core;

namespace BetterPalette;

internal sealed class CryptoRates : IDisposable
{
    /// <summary>Ticker → CoinGecko id. Three letters only: the core's currency codes are ISO-shaped.</summary>
    internal static readonly (string Ticker, string Id)[] Coins =
    {
        ("BTC", "bitcoin"), ("ETH", "ethereum"), ("SOL", "solana"), ("XRP", "ripple"), ("BNB", "binancecoin"),
        ("ADA", "cardano"), ("LTC", "litecoin"), ("DOT", "polkadot"), ("TRX", "tron"), ("XLM", "stellar"),
    };

    /// <summary>The API's base; the self-test points it at scripts/fixtures/crypto_mock.py.</summary>
    internal static string BaseUrl = "https://api.coingecko.com";
    internal static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);

    internal static Uri Url => new($"{BaseUrl.TrimEnd('/')}/api/v3/simple/price?ids={string.Join(",", Coins.Select(c => c.Id))}&vs_currencies=eur");

    private readonly string cache = Path.Combine(Settings.LocalDirectory, "crypto-rates.json");
    private HttpClient? http;
    private DispatcherTimer? timer;
    private Action<Dictionary<string, double>> onUpdate = _ => { };

    /// <summary>The rates last handed out (units per euro), empty while off.</summary>
    public Dictionary<string, double> Current { get; private set; } = new();

    /// <summary>App start and every change of the switch (UI thread). Off: no timer, no request, no rates.</summary>
    public void Configure(bool on, Action<Dictionary<string, double>> update)
    {
        onUpdate = update;
        if (!on)
        {
            timer?.Stop();
            timer = null;
            http?.Dispose();
            http = null;
            if (Current.Count > 0) { Current = new(); onUpdate(Current); }
            return;
        }
        if (timer != null) return;
        if (File.Exists(cache) && Parse(File.ReadAllBytes(cache)) is { } cached) Publish(cached);
        _ = RefreshIfStale();
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(20) };
        timer.Tick += (_, _) => _ = RefreshIfStale();
        timer.Start();
    }

    /// <summary>Whether a timer exists (the self-test: none while off).</summary>
    internal bool IsOn => timer != null;

    private void Publish(Dictionary<string, double> rates)
    {
        Current = rates;
        onUpdate(rates);
    }

    internal async Task RefreshIfStale(bool force = false)
    {
        var modified = File.Exists(cache) ? File.GetLastWriteTimeUtc(cache) : DateTime.MinValue;
        if (!force && DateTime.UtcNow - modified < MaxAge) return;
        if (http == null)
        {
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("BetterPalette");
        }
        try
        {
            var data = await http.GetByteArrayAsync(Url).ConfigureAwait(true); // resumes on the UI thread
            if (timer == null || Parse(data) is not { } parsed) return; // switched off meanwhile, or not the expected answer
            var tmp = cache + ".tmp";
            await File.WriteAllBytesAsync(tmp, data).ConfigureAwait(true);
            File.Move(tmp, cache, overwrite: true);
            Publish(parsed);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // Offline: keep the cached rates.
        }
    }

    /// <summary>{"bitcoin":{"eur":61234.5},…} → {"BTC": 1/61234.5, …} (units per euro); null when nothing usable.</summary>
    internal static Dictionary<string, double>? Parse(byte[] data)
    {
        try
        {
            if (JsonNode.Parse(data) is not JsonObject o) return null;
            var rates = new Dictionary<string, double>();
            foreach (var (ticker, id) in Coins)
            {
                if (o[id]?["eur"] is JsonValue v && v.TryGetValue<double>(out var price) && double.IsFinite(price) && price > 0) rates[ticker] = 1 / price;
            }
            return rates.Count == 0 ? null : rates;
        }
        catch (JsonException) { return null; }
    }

    public void Dispose()
    {
        timer?.Stop();
        http?.Dispose();
    }
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: crypto prices in the calculator from CoinGecko (CryptoRates.cs). Off by default.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("windowsCryptoRates")]
    public bool CryptoPrices { get; set; }
}

public partial class PaletteWindow
{
    /// <summary>Crypto prices as units per euro (CryptoRates.cs), laid over the ECB rates; empty while off.</summary>
    private Dictionary<string, double> cryptoRates = new();

    public void SetCryptoRates(Dictionary<string, double> crypto)
    {
        cryptoRates = crypto;
        var (date, ecb) = rates ?? ("", new Dictionary<string, double>());
        root.SetRates("EUR", date, WithCrypto(ecb));
        if (shown) Refresh();
    }

    /// <summary>Conversions into or out of a coin: the core writes money with two decimals ("0.00 BTC") and names the ECB;
    /// here a coin amount gets four significant digits ("0.001852 BTC") and the source says CoinGecko.</summary>
    internal void CryptoAnswers(List<Hit> found)
    {
        if (cryptoRates.Count == 0) return;
        var all = WithCrypto(rates?.Rates ?? new Dictionary<string, double>());
        all.TryAdd("EUR", 1);
        for (int i = 0; i < found.Count; i++)
        {
            var hit = found[i];
            if (hit.Kind != Kind.Convert) continue;
            var m = ConvertLine().Match(hit.Subtitle);
            if (!m.Success) continue;
            string from = m.Groups["from"].Value, to = m.Groups["to"].Value;
            bool toCoin = cryptoRates.ContainsKey(to);
            if (!toCoin && !cryptoRates.ContainsKey(from)) continue;
            if (!double.TryParse(m.Groups["amount"].Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var amount)
                || !all.TryGetValue(from, out var perFrom) || !all.TryGetValue(to, out var perTo)) continue;
            var text = toCoin ? CoinAmount(amount / perFrom * perTo) : m.Groups["value"].Value;
            found[i] = hit with { Title = $"{text} {to}", Subtitle = $"{m.Groups["amount"].Value} {from} = {text} {to} · CoinGecko", Action = $"copy:{text} {to}" };
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^(?<amount>[\d,]+(?:\.\d+)?) (?<from>[A-Z]{3}) = (?<value>[\d,.]+) (?<to>[A-Z]{3})(?: · .*)?$")]
    private static partial System.Text.RegularExpressions.Regex ConvertLine();

    /// <summary>A coin amount: four significant digits, grouped ("0.001852", "1.25", "12,345.68").</summary>
    internal static string CoinAmount(double v)
    {
        if (v == 0 || !double.IsFinite(v)) return "0";
        int decimals = Math.Clamp(3 - (int)Math.Floor(Math.Log10(Math.Abs(v))), 2, 10);
        return v.ToString("#,##0." + new string('#', decimals), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The ECB rates plus the crypto ones (an ECB code always wins).</summary>
    private Dictionary<string, double> WithCrypto(Dictionary<string, double> ecb)
    {
        if (cryptoRates.Count == 0) return ecb;
        var all = new Dictionary<string, double>(ecb);
        foreach (var (code, rate) in cryptoRates) all.TryAdd(code, rate);
        return all;
    }
}
