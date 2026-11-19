// Self-test for stock quotes (Stocks.cs, StockChart.cs, PaletteWindow.Stocks.cs). Nothing goes to Yahoo: StockQuotes.Fetch
// answers every URL from the fixtures below and records it, so the checks see exactly what would have been asked.

using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Core;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void StockChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("stocks: Yahoo's search and chart answers parsed (futures left out, gaps dropped, the change from the close before)", StockParseCheck);
        Check("stocks: \"$nvda\", \"nvidia stock\", \"tesla shares\" read; \"$100\" and \"chicken stock\" left alone", StockPhraseCheck);
        Check("stocks: the chart draws its line, hover, ranges and messages", StockChartCheck);
        Check("stocks: $ opens the view, one search after a pause, Tab through ranges, actions, root's card, off asks nothing (fixtures)", () => StockViewCheck(palette));
    }

    private const string StockSearchFixture = """
        {"quotes":[{"symbol":"NVDA","quoteType":"EQUITY","exchDisp":"NASDAQ","shortname":"NVIDIA Corp","longname":"NVIDIA Corporation"},
                   {"symbol":"SNVDA=F","quoteType":"FUTURE","exchDisp":"CME","shortname":"NVIDIA futures"},
                   {"symbol":"NVDL","quoteType":"ETF","exchDisp":"NASDAQ","shortname":"GraniteShares 2x Long NVDA"}]}
        """;

    /// <summary>A day of five-minute closes for `symbol` that ends above yesterday's 100, with one gap (null).</summary>
    private static string StockChartFixture(string symbol, string range)
    {
        const long open = 1_794_493_800; // a 9:30 New York open
        var times = Enumerable.Range(0, 12).Select(i => open + i * 300).ToList();
        var closes = times.Select((_, i) => i == 5 ? "null" : (99 + i * 0.5).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var meta = $$$"""
            {"currency":"USD","symbol":"{{{symbol}}}","fullExchangeName":"NasdaqGS","regularMarketPrice":104.5,"chartPreviousClose":100,
             "previousClose":100,"regularMarketDayHigh":105,"regularMarketDayLow":98.5,"fiftyTwoWeekHigh":150,"fiftyTwoWeekLow":80,"regularMarketVolume":468123130,
             "regularMarketTime":{{{open + 3300}}},"longName":"NVIDIA Corporation","priceHint":2,"range":"{{{range}}}",
             "currentTradingPeriod":{"regular":{"start":{{{open}}},"end":{{{open + 23400}}} } } }
            """;
        var points = $$$"""{"timestamp":[{{{string.Join(",", times)}}}],"indicators":{"quote":[{"close":[{{{string.Join(",", closes)}}}]}]}}""";
        return $$$"""{"chart":{"result":[{"meta":{{{meta}}},{{{points[1..^1]}}}}],"error":null}}""";
    }

    private static string? StockParseCheck()
    {
        var matches = StockQuotes.ParseSearch(Encoding.UTF8.GetBytes(StockSearchFixture));
        if (matches is not { Count: 2 } || matches[0] is not { Symbol: "NVDA", Name: "NVIDIA Corporation", Exchange: "NASDAQ", Type: "EQUITY" } || matches[1].Type != "ETF") return "search: " + string.Join(", ", matches ?? new());
        if (StockQuotes.ParseSearch("""{"quotes":[]}"""u8.ToArray()) != null || StockQuotes.ParseSearch("nope"u8.ToArray()) != null) return "an empty search";
        var s = StockQuotes.ParseChart(Encoding.UTF8.GetBytes(StockChartFixture("NVDA", "1d")));
        if (s == null || s.Closes.Length != 11 || s.Times.Length != 11) return $"chart: {s?.Closes.Length} closes";
        if (s.Price != 104.5 || s.Reference != 100 || Math.Abs(s.Percent - 4.5) > 1e-9 || s.Volume != 468123130 || s.SessionEnd - s.SessionStart != 23400) return "quote";
        if (s.Name != "NVIDIA Corporation" || s.Exchange != "NasdaqGS" || s.Currency != "USD" || s.Decimals != 2) return "names";
        if (StockQuotes.ParseChart("""{"chart":{"result":null,"error":{"code":"Not Found"}}}"""u8.ToArray()) != null) return "an unknown ticker";
        if (StockQuotes.Compact(468123130) != (468.1).ToString(System.Globalization.CultureInfo.CurrentCulture) + "M" || StockQuotes.Compact(950) != "950") return "compact: " + StockQuotes.Compact(468123130);
        if (!StockQuotes.Change(s).StartsWith("▲ ", StringComparison.Ordinal) || !StockQuotes.Percent(s).StartsWith("▲ ", StringComparison.Ordinal)) return "change: " + StockQuotes.Change(s);
        return null;
    }

    private static string? StockPhraseCheck()
    {
        foreach (var (query, term) in new (string, string?)[]
        {
            ("nvidia stock", "nvidia"), ("NVDA stock price", "NVDA"), ("tesla  shares", "tesla"), ("$msft stock", "msft"), ("s&p 500 stocks", "s&p 500"),
            ("apple share price", "apple"), ("stock", null), ("chicken stock", null), ("take stock", null), ("stock nvidia", null), ("100 stock", null), ("nvidia", null),
        })
        {
            if (StockQuotes.Phrase(query) != term) return $"\"{query}\" → {StockQuotes.Phrase(query) ?? "null"}";
        }
        foreach (var (text, cashtag) in new[] { ("$nvda", true), ("$^GSPC", true), ("$100", false), ("$", false), ("$ nvda", false), ("nvda", false) })
        {
            if (StockQuotes.IsCashtag(text) != cashtag) return $"cashtag \"{text}\"";
        }
        var two = new List<StockMatch> { new("NVDL", "GraniteShares", "NASDAQ", "ETF"), new("NVDA", "NVIDIA", "NASDAQ", "EQUITY") };
        return StockQuotes.Best(two, "nvda").Symbol == "NVDA" && StockQuotes.Best(two, "nvidia").Symbol == "NVDL" ? null : "the best match";
    }

    private static string? StockChartCheck()
    {
        var s = StockQuotes.ParseChart(Encoding.UTF8.GetBytes(StockChartFixture("NVDA", "1d")))!;
        var chart = new StockChart();
        BitmapSource Draw()
        {
            chart.Measure(new Size(440, 260));
            chart.Arrange(new Rect(0, 0, 440, 260));
            chart.UpdateLayout();
            var bitmap = new RenderTargetBitmap(440, 260, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(chart);
            return bitmap;
        }
        int Tinted(BitmapSource b, Brush brush)
        {
            var c = ((SolidColorBrush)brush).Color;
            var px = new byte[440 * 260 * 4];
            b.CopyPixels(px, 440 * 4, 0);
            int n = 0;
            for (int i = 0; i < px.Length; i += 4) if (Math.Abs(px[i] - c.B) < 24 && Math.Abs(px[i + 1] - c.G) < 24 && Math.Abs(px[i + 2] - c.R) < 24 && px[i + 3] > 200) n++;
            return n;
        }
        var theme = PaletteTheme.Current;
        chart.Show(s.Name, "NVDA · NasdaqGS", s, "", 0);
        var up = Draw();
        if (Tinted(up, theme.DiffAdded) < 60) return "no green line for a stock that's up";
        if (Tinted(up, theme.DiffRemoved) > 0) return "red in a rising chart";
        chart.TestHover = 3;
        Draw();
        var down = s with { Price = 95, Closes = s.Closes.Reverse().ToArray() };
        chart.Show(s.Name, "", down, "", 5);
        if (Tinted(Draw(), theme.DiffRemoved) < 60) return "no red line for a stock that's down";
        chart.Show("NVDA", "", null, "Couldn't reach Yahoo Finance: are you online?", 0);
        Draw();
        chart.Show("NVDA", "", s with { Times = new[] { s.Times[0] }, Closes = new[] { s.Closes[0] } }, "", 0);
        Draw();
        // Eight buttons along the bottom, side by side.
        if (Enumerable.Range(0, 8).Any(i => chart.TestButton(i).IsEmpty || chart.TestButton(i).Bottom > 260) || chart.TestButton(1).Left <= chart.TestButton(0).Right - 1) return "the range buttons";
        return StockChart.Moment(s.Times[0], 0).Length > 0 && StockChart.Moment(s.Times[0], 7, axis: true).Length == 4 ? null : "times";
    }

    private static string? StockViewCheck(PaletteWindow palette)
    {
        var saved = Settings.Data.Clone();
        var asked = new List<string>();
        StockQuotes.Clear();
        StockQuotes.Fetch = url =>
        {
            lock (asked) asked.Add(url.PathAndQuery);
            var path = url.AbsolutePath;
            var body = path.EndsWith("/search", StringComparison.Ordinal) ? StockSearchFixture
                : StockChartFixture(Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]), System.Web.HttpUtility.ParseQueryString(url.Query)["range"] ?? "");
            return Task.FromResult((HttpStatusCode.OK, Encoding.UTF8.GetBytes(body)));
        };
        int Asked() { lock (asked) return asked.Count; }
        bool Saw(string part) { lock (asked) return asked.Any(a => a.Contains(part, StringComparison.Ordinal)); }
        try
        {
            var on = Settings.Data.Clone();
            on.StockQuotes = true;
            Settings.Update(on);
            if (!new SettingsData().StockQuotes) return "off by default";
            // "$100" is still the calculator's.
            palette.TestEnter(Mode.Root, "");
            palette.TestType("$100");
            if (!palette.TestState.StartsWith("root|", StringComparison.Ordinal) || Asked() != 0) return "$100 left root search: " + palette.TestState;
            // "$nvda": the view, nothing asked until the typing pauses, then one search.
            palette.TestEnter(Mode.Root, "");
            palette.TestType("$nvda");
            if (!palette.TestState.StartsWith("stocks|nvda|", StringComparison.Ordinal)) return "no jump: " + palette.TestState;
            if (Asked() != 0) return "asked before the pause";
            if (!PumpUntil(() => { palette.TestRefreshStocks(); return palette.TestHits.Any(h => h.Action == "stock:NVDA"); }, TimeSpan.FromSeconds(5))) return "no matches: " + string.Join(", ", palette.TestHits.Select(h => h.Title));
            if (!Saw("/v1/finance/search?q=nvda&") || palette.TestHits.Count != 2) return "search: " + string.Join(" ", asked);
            // The first match's chart (1D), then Information.
            if (!PumpUntil(() => { palette.TestRefreshStocks(); return palette.TestInfoRows.Count > 0; }, TimeSpan.FromSeconds(5))) return "no chart";
            if (!Saw("/v8/finance/chart/NVDA?range=1d&interval=5m")) return "chart request: " + string.Join(" ", asked);
            var info = string.Join(", ", palette.TestInfoRows.Select(r => r.Label));
            if (info != "Previous close, Day range, 52-week range, Volume") return "information: " + info;
            if (palette.TestStockFooter() != "1D · Tab for 5D") return "footer: " + palette.TestStockFooter();
            // Tab: 5D, asked for once; Shift+Tab back to 1D, already here.
            palette.TestKey(Key.Tab);
            if (palette.TestStockRange != 1 || !PumpUntil(() => Saw("range=5d&interval=15m"), TimeSpan.FromSeconds(5))) { lock (asked) return $"Tab: {palette.TestStockRange} {palette.TestState} asked {string.Join(" ", asked)}"; }
            int before = Asked();
            palette.TestKey(Key.Tab, ModifierKeys.Shift);
            Pump(Task.Delay(100), TimeSpan.FromSeconds(1));
            if (palette.TestStockRange != 0 || Asked() != before) return "Shift+Tab asked again";
            palette.TestKey(Key.Tab, ModifierKeys.Shift);
            if (palette.TestStockRange != 7) return "Shift+Tab from 1D isn't Max";
            palette.TestPickStockRange(0);
            var actions = palette.TestActionsOn("stock:NVDA");
            if (string.Join(", ", actions) != "Open in Yahoo Finance [↵], Copy Price [Ctrl+↵], Copy Ticker [Shift+↵]") return "actions: " + string.Join(", ", actions);
            // Root search: "nvidia stock" is a card with today's price, ↵ opens the view on it; not a calculation.
            var card = palette.TestAnswer("nvidia stock");
            if (card.Card?.Right is not ("Looking up…" or "Loading…")) return "card while loading: " + card.Card?.Right;
            if (!PumpUntil(() => palette.TestAnswer("nvidia stock").Card?.LeftLabel == "NVDA · NASDAQ", TimeSpan.FromSeconds(5))) return "card: " + palette.TestAnswer("nvidia stock").Card;
            card = palette.TestAnswer("nvidia stock");
            if (card.Card is not { Left: "NVIDIA Corporation" } c || !c.Right.EndsWith(" USD", StringComparison.Ordinal) || !c.RightLabel.EndsWith(" today", StringComparison.Ordinal)) return "card: " + card.Card;
            var rootActions = palette.TestActions("nvidia stock");
            if (rootActions.FirstOrDefault() != "Show Chart [↵]") return "root actions: " + string.Join(", ", rootActions);
            int calculations = History.Calculations.Count;
            palette.TestKey(Key.Enter); // as typed: through RunEnter, which notes calculations
            if (!palette.TestState.StartsWith("stocks|nvidia|", StringComparison.Ordinal)) return "↵ on the card: " + palette.TestState;
            if (History.Calculations.Count != calculations) return "the card went into Calculator History";
            // "stock " is the view's keyword.
            palette.TestEnter(Mode.Root, "");
            palette.TestType("stock ");
            if (!palette.TestState.StartsWith("stocks|", StringComparison.Ordinal)) return "the keyword: " + palette.TestState;
            // Off: no jump, no card, nothing asked.
            var off = Settings.Data.Clone();
            off.StockQuotes = false;
            Settings.Update(off);
            StockQuotes.Clear();
            before = Asked();
            palette.TestEnter(Mode.Root, "");
            palette.TestType("$amd");
            if (!palette.TestState.StartsWith("root|", StringComparison.Ordinal)) return "jumped while off";
            if (palette.TestQuery("amd stock").Any(h => h.Action.StartsWith("stock:", StringComparison.Ordinal))) return "a card while off";
            Pump(Task.Delay(250), TimeSpan.FromSeconds(1));
            return Asked() == before ? null : "asked while off";
        }
        finally
        {
            StockQuotes.Fetch = null;
            StockQuotes.Clear();
            Settings.Update(saved);
            palette.TestEnter(Mode.Root, "");
        }
    }
}
