// Stock quotes (Windows first): "$nvda" opens the Stocks view (PaletteWindow.Stocks.cs) and "nvidia stock" puts a price
// card on top of root search, X's cashtags in the palette. A company's name works as well as its ticker.
//
// One source, Yahoo Finance's public search and chart endpoints (no key, no account; what finance.yahoo.com's pages call):
//   GET https://query1.finance.yahoo.com/v1/finance/search?q=nvidia&quotesCount=8&newsCount=0&listsCount=0
//   GET https://query1.finance.yahoo.com/v8/finance/chart/NVDA?range=1d&interval=5m
// They're unofficial: if Yahoo changes them, the view says it couldn't load and nothing else breaks. Only the name or
// ticker you typed after "$" or around "stock" is sent, and only while Settings → General → Stock quotes is on
// (`windowsStockQuotes`, on by default). Answers stay in memory (a minute for 1D and 5D, ten for the rest), never on disk.
// Every chart answer carries the quote itself (price, previous close, day and 52-week ranges, volume), so one request
// draws the chart, its header and the Information table.

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace BetterPalette;

/// <summary>A search answer: "NVDA", "NVIDIA Corporation", "NASDAQ", "EQUITY".</summary>
internal sealed record StockMatch(string Symbol, string Name, string Exchange, string Type);

/// <summary>A chart answer: the quote, then the closes over the range (gaps dropped). `Reference` is the close before the
/// range starts (yesterday's for 1D), which the change is measured from. `SessionStart`/`SessionEnd` bound today's
/// regular session (Unix seconds), so a 1D line stops where the day is.</summary>
internal sealed record StockSeries(string Symbol, string Name, string Exchange, string Currency, int Decimals, double Price, double Reference,
    double? DayLow, double? DayHigh, double? YearLow, double? YearHigh, long? Volume, long At, long[] Times, double[] Closes, long SessionStart, long SessionEnd)
{
    public double Change => Price - Reference;
    public double Percent => Reference == 0 ? 0 : Change / Reference * 100;
}

/// <summary>A range button: its label, Yahoo's range and interval, and what the header calls it.</summary>
internal readonly record struct StockRange(string Label, string Range, string Interval, string Caption);

/// <summary>What's known for a lookup: the answer, why there's none, or neither while it loads.</summary>
internal readonly record struct StockLookup<T>(T? Value, string? Error) where T : class
{
    public bool Loading => Value == null && Error == null;
}

internal static partial class StockQuotes
{
    public static readonly StockRange[] Ranges =
    {
        new("1D", "1d", "5m", "today"), new("5D", "5d", "15m", "past 5 days"), new("1M", "1mo", "60m", "past month"),
        new("6M", "6mo", "1d", "past 6 months"), new("YTD", "ytd", "1d", "year to date"), new("1Y", "1y", "1d", "past year"),
        new("5Y", "5y", "1wk", "past 5 years"), new("Max", "max", "1mo", "all time"),
    };

    /// <summary>The API's base; the self-test answers instead through `Fetch`.</summary>
    internal static string BaseUrl { get; set; } = "https://query1.finance.yahoo.com";
    /// <summary>For the self-test: answers a URL instead of the network (status, body).</summary>
    internal static Func<Uri, Task<(HttpStatusCode Status, byte[] Body)>>? Fetch { get; set; }
    /// <summary>Requests started, for the self-test.</summary>
    internal static int Requests { get; private set; }

    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);
    private const int CacheLimit = 48;
    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BetterPalette"); // Yahoo turns an empty one away (429)
        return http;
    });

    private sealed class Entry<T> where T : class
    {
        public T? Value;
        public string? Error;
        public bool Loading;
        public DateTime At;
        public Action? Ready;
    }

    private static readonly Dictionary<string, Entry<List<StockMatch>>> Searches = new();
    private static readonly Dictionary<string, Entry<StockSeries>> Charts = new();

    // ---- Lookups (UI thread) -----------------------------------------------------------------------------------------

    /// <summary>Stocks, funds and indices matching a name or ticker. `fetch` false only reads what's cached (typing waits a
    /// moment before asking). `ready` runs on the UI thread when an answer lands.</summary>
    public static StockLookup<List<StockMatch>> Search(string term, Dispatcher ui, Action ready, bool fetch = true)
    {
        var key = term.Trim().ToLowerInvariant();
        var url = $"{BaseUrl}/v1/finance/search?q={Uri.EscapeDataString(key)}&quotesCount=8&newsCount=0&listsCount=0&enableFuzzyQuery=false";
        return Get(Searches, key, TimeSpan.FromMinutes(10), url, ParseSearch, $"Nothing on Yahoo Finance matches “{term.Trim()}”", ui, ready, fetch);
    }

    /// <summary>The quote and its closes over `Ranges[range]`.</summary>
    public static StockLookup<StockSeries> Chart(string symbol, int range, Dispatcher ui, Action ready)
    {
        var r = Ranges[Math.Clamp(range, 0, Ranges.Length - 1)];
        var url = $"{BaseUrl}/v8/finance/chart/{Uri.EscapeDataString(symbol)}?range={r.Range}&interval={r.Interval}&includePrePost=false";
        var fresh = r.Range is "1d" or "5d" ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(10);
        return Get(Charts, $"{symbol}|{r.Range}", fresh, url, ParseChart, $"Yahoo Finance has no prices for {symbol}", ui, ready, fetch: true);
    }

    /// <summary>The 1D answer if it's already here (a row's price), without asking.</summary>
    public static StockSeries? Peek(string symbol) =>
        Charts.TryGetValue($"{symbol}|{Ranges[0].Range}", out var e) ? e.Value : null;

    /// <summary>Forgets everything (Settings turned it off; the self-test).</summary>
    public static void Clear()
    {
        Searches.Clear();
        Charts.Clear();
    }

    private static StockLookup<T> Get<T>(Dictionary<string, Entry<T>> cache, string key, TimeSpan fresh, string url, Func<byte[], T?> parse, string notFound,
        Dispatcher ui, Action ready, bool fetch) where T : class
    {
        if (!cache.TryGetValue(key, out var e))
        {
            if (!fetch) return default;
            if (cache.Count >= CacheLimit) cache.Remove(cache.MinBy(p => p.Value.At).Key);
            cache[key] = e = new Entry<T>();
        }
        e.Ready = ready; // the latest asker: the screen it would refresh is the one showing now
        bool stale = e.At == default || DateTime.UtcNow - e.At > (e.Error == null ? fresh : RetryAfter);
        if (fetch && stale && !e.Loading) Start(e, url, parse, notFound, ui);
        return new(e.Value, e.Value == null ? e.Error : null);
    }

    private static void Start<T>(Entry<T> e, string url, Func<byte[], T?> parse, string notFound, Dispatcher ui) where T : class
    {
        e.Loading = true;
        if (e.Value == null) e.Error = null; // "Loading…" rather than the last failure while it tries again
        Requests++;
        Task.Run<(T? Value, string? Error)>(async () =>
        {
            try
            {
                var (status, body) = await Download(new Uri(url)).ConfigureAwait(false);
                if (status == HttpStatusCode.TooManyRequests) return (null, "Yahoo Finance is busy: try again in a minute");
                var value = parse(body);
                if (value != null) return (value, null);
                return (null, status is HttpStatusCode.OK or HttpStatusCode.NotFound ? notFound : $"Yahoo Finance answered {(int)status}");
            }
            catch (TaskCanceledException) { return (null, "Yahoo Finance didn't answer in time"); }
            catch (HttpRequestException) { return (null, "Couldn't reach Yahoo Finance: are you online?"); }
        }).ContinueWith(t => ui.BeginInvoke(() =>
        {
            var (value, error) = t.IsCompletedSuccessfully ? t.Result : (null, "Couldn't load from Yahoo Finance");
            e.Loading = false;
            e.At = DateTime.UtcNow;
            if (value != null) { e.Value = value; e.Error = null; }
            else if (e.Value == null) e.Error = error; // a failed refresh keeps the last answer on screen
            e.Ready?.Invoke();
        }), TaskScheduler.Default);
    }

    private static async Task<(HttpStatusCode, byte[])> Download(Uri url)
    {
        if (Fetch is { } fake) return await fake(url).ConfigureAwait(false);
        using var response = await Http.Value.GetAsync(url).ConfigureAwait(false);
        return (response.StatusCode, await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
    }

    // ---- Answers ------------------------------------------------------------------------------------------------------

    /// <summary>The kinds worth a chart; Yahoo's search also lists futures and options under a company's name.</summary>
    private static readonly HashSet<string> Listed = new(StringComparer.OrdinalIgnoreCase) { "EQUITY", "ETF", "INDEX", "MUTUALFUND", "CRYPTOCURRENCY" };

    internal static List<StockMatch>? ParseSearch(byte[] data)
    {
        try
        {
            if (JsonNode.Parse(data)?["quotes"] is not JsonArray quotes) return null;
            var list = new List<StockMatch>();
            foreach (var q in quotes)
            {
                if (Text(q?["symbol"]) is not { } symbol || !Listed.Contains(Text(q!["quoteType"]) ?? "")) continue;
                var name = Text(q["longname"]) ?? Text(q["shortname"]) ?? symbol;
                list.Add(new StockMatch(symbol, name, Text(q["exchDisp"]) ?? Text(q["exchange"]) ?? "", Text(q["quoteType"])!.ToUpperInvariant()));
            }
            return list.Count == 0 ? null : list;
        }
        catch (JsonException) { return null; }
    }

    internal static StockSeries? ParseChart(byte[] data)
    {
        try
        {
            if (JsonNode.Parse(data)?["chart"]?["result"]?[0] is not JsonObject result || result["meta"] is not JsonObject meta) return null;
            if (Text(meta["symbol"]) is not { } symbol) return null;
            var stamps = result["timestamp"] as JsonArray;
            var closes = result["indicators"]?["quote"]?[0]?["close"] as JsonArray;
            var times = new List<long>();
            var values = new List<double>();
            for (int i = 0; stamps != null && closes != null && i < Math.Min(stamps.Count, closes.Count); i++)
            {
                // Yahoo pads the minutes nothing traded with nulls.
                if (Number(closes[i]) is { } close && Number(stamps[i]) is { } t) { times.Add((long)t); values.Add(close); }
            }
            var price = Number(meta["regularMarketPrice"]);
            if (price == null && values.Count == 0) return null;
            var last = price ?? values[^1];
            var reference = Number(meta["chartPreviousClose"]) ?? Number(meta["previousClose"]) ?? (values.Count > 0 ? values[0] : last);
            var regular = meta["currentTradingPeriod"]?["regular"];
            return new StockSeries(
                symbol, Text(meta["longName"]) ?? Text(meta["shortName"]) ?? symbol, Text(meta["fullExchangeName"]) ?? Text(meta["exchangeName"]) ?? "",
                Text(meta["currency"]) ?? "", (int)Math.Clamp(Number(meta["priceHint"]) ?? 2, 0, 6), last, reference,
                Number(meta["regularMarketDayLow"]), Number(meta["regularMarketDayHigh"]), Number(meta["fiftyTwoWeekLow"]), Number(meta["fiftyTwoWeekHigh"]),
                Number(meta["regularMarketVolume"]) is { } v ? (long)v : null, (long)(Number(meta["regularMarketTime"]) ?? 0),
                times.ToArray(), values.ToArray(), (long)(Number(regular?["start"]) ?? 0), (long)(Number(regular?["end"]) ?? 0));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;

    private static double? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    // ---- What was typed ----------------------------------------------------------------------------------------------

    /// <summary>"$nvda" typed first in root search ("$100" stays the calculator's dollars).</summary>
    public static bool IsCashtag(string text) => text.Length >= 2 && text[0] == '$' && (char.IsAsciiLetter(text[1]) || text[1] == '^');

    private static readonly string[] Suffixes = { " stock price", " share price", " stock quote", " stocks", " stock", " shares", " share" };

    /// <summary>Words that come before "stock" without meaning a company: "chicken stock", "take stock".</summary>
    private static readonly HashSet<string> NotCompanies = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "the", "my", "in", "of", "out of", "take", "taking", "best", "top", "cheap", "penny", "buy", "sell", "market", "price", "live",
        "chicken", "beef", "vegetable", "veggie", "fish", "bone", "soup", "photo", "photos", "image", "images", "footage", "video", "laughing",
        "rolling", "common", "preferred", "blue chip", "growth", "dividend", "tech", "ai", "us", "free",
    };

    /// <summary>"nvidia stock", "aapl stock price", "tesla shares", "$msft stock": the company or ticker; null otherwise.</summary>
    public static string? Phrase(string query)
    {
        var q = Spaces().Replace(query.Trim(), " ");
        string? term = null;
        foreach (var suffix in Suffixes)
        {
            if (q.Length > suffix.Length && q.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { term = q[..^suffix.Length]; break; }
        }
        if (term == null) return null;
        term = term.Trim().TrimStart('$').Trim();
        return term.Length is >= 1 and <= 40 && term.Any(char.IsLetter) && !NotCompanies.Contains(term) ? term : null;
    }

    /// <summary>The match a card shows: the one whose ticker was typed, else Yahoo's first.</summary>
    public static StockMatch Best(List<StockMatch> matches, string term) =>
        matches.FirstOrDefault(m => string.Equals(m.Symbol, term.Trim(), StringComparison.OrdinalIgnoreCase)) ?? matches[0];

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    // ---- Writing them ------------------------------------------------------------------------------------------------

    public static string Price(StockSeries s, double? value = null) => (value ?? s.Price).ToString("N" + s.Decimals, CultureInfo.CurrentCulture);

    /// <summary>"▲ 2.31 (1.40%)": the change, its arrow, and its percentage.</summary>
    public static string Change(StockSeries s) =>
        $"{(s.Change >= 0 ? "▲" : "▼")} {Math.Abs(s.Change).ToString("N" + s.Decimals, CultureInfo.CurrentCulture)} ({Math.Abs(s.Percent).ToString("N2", CultureInfo.CurrentCulture)}%)";

    /// <summary>"▼ 3.94%".</summary>
    public static string Percent(StockSeries s) => $"{(s.Change >= 0 ? "▲" : "▼")} {Math.Abs(s.Percent).ToString("N2", CultureInfo.CurrentCulture)}%";

    /// <summary>"468.1M", "12.4K", "3.20B".</summary>
    public static string Compact(double n) => Math.Abs(n) switch
    {
        >= 1e12 => (n / 1e12).ToString("0.##", CultureInfo.CurrentCulture) + "T",
        >= 1e9 => (n / 1e9).ToString("0.##", CultureInfo.CurrentCulture) + "B",
        >= 1e6 => (n / 1e6).ToString("0.#", CultureInfo.CurrentCulture) + "M",
        >= 1e3 => (n / 1e3).ToString("0.#", CultureInfo.CurrentCulture) + "K",
        _ => n.ToString("0", CultureInfo.CurrentCulture),
    };

    public static string QuoteUrl(string symbol) => $"https://finance.yahoo.com/quote/{Uri.EscapeDataString(symbol)}";
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: stock quotes from Yahoo Finance ("$nvda", "nvidia stock"; Stocks.cs). On by default: nothing is
    /// asked until you type one.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("windowsStockQuotes")]
    public bool StockQuotes { get; set; } = true;
}
