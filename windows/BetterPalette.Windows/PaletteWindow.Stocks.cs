// The Stocks view (Windows first; Stocks.cs, StockChart.cs), X's cashtags in the palette:
// - "$nvda" typed first in root search opens it with "nvda", as ">" opens Run; so do "stock nvidia" (the mode's keyword)
//   and Search Stocks. A name works as well as a ticker: "nvidia", "s&p 500", "vanguard total".
// - "nvidia stock" (or "aapl stock price", "tesla shares") in root search puts a price card on top; ↵ opens the view on it.
// - The matches on the left; the chart, its ranges (1D … Max: Tab / Shift+Tab or a click) and the Information table on
//   the right. ↵ opens the quote on Yahoo Finance, Ctrl+↵ copies the price, Shift+↵ the ticker.
// Typing waits 150 ms before searching, so "$nvda" asks once, not four times. Off in Settings, nothing is asked.

using System.Windows;
using System.Windows.Threading;
using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    private const string StockPrefix = "stock:", GlyphStock = "";
    /// <summary>The range shown, an index into StockQuotes.Ranges: 1D each time the view opens.</summary>
    private int stockRange;
    /// <summary>The search the pause in typing let through; the one shown while the next is typed.</summary>
    private string stockSearched = "";
    /// <summary>The search waiting for the pause: only a new one starts the wait again, not another refresh.</summary>
    private string stockPending = "";
    private DispatcherTimer? stockTimer;

    /// <summary>With nothing typed: the main US indices, a glance at the market.</summary>
    private static readonly (string Symbol, string Name)[] StockIndices = { ("^GSPC", "S&P 500"), ("^IXIC", "NASDAQ Composite"), ("^DJI", "Dow Jones Industrial Average") };

    /// <summary>OnTextChanged's hook: "$" and a letter typed first in root search opens the view with the rest.</summary>
    private bool StockJump(string text)
    {
        if (Mode != Mode.Root || !Settings.Data.StockQuotes || !StockQuotes.IsCashtag(text)) return false;
        Enter(Mode.Stocks, text[1..]);
        return true;
    }

    /// <summary>Enter's hook: the chart takes the preview frame's place, on 1D.</summary>
    private void OnEnterStocks(Mode next)
    {
        bool on = next == Mode.Stocks;
        StockView.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) { DetailText.Visibility = Visibility.Visible; return; }
        stockRange = 0;
        stockSearched = "";
        DetailText.Visibility = Visibility.Collapsed;
        DetailImage.Source = null;
        PreviewFrame.Visibility = Visibility.Visible;
    }

    private static string SymbolOf(string action)
    {
        var rest = action.AsSpan(StockPrefix.Length);
        int sep = rest.IndexOf('\u001f');
        return (sep >= 0 ? rest[..sep] : rest).ToString();
    }

    private string? SelectedSymbol => SelectedHit is { } hit && hit.Action.StartsWith(StockPrefix, StringComparison.Ordinal) ? SymbolOf(hit.Action) : null;

    private void RefreshStocks()
    {
        hits = new();
        rows = new();
        if (!Settings.Data.StockQuotes)
        {
            hits.Add(new Hit(Kind.Command, "Stock quotes are off", "Turn them on in Settings → General", "cmd:settings"));
            rows.Add(new Row { Title = hits[0].Title, Subtitle = hits[0].Subtitle, Glyph = GlyphStock });
            return;
        }
        var term = Query.Trim().TrimStart('$').Trim();
        if (term.Length == 0)
        {
            foreach (var (symbol, name) in StockIndices) AddStockRow(new StockMatch(symbol, name, "Index", "INDEX"), "Indices");
            return;
        }
        // A search already answered shows at once; asking (or asking again, once stale) waits for a pause in typing.
        bool settled = term.Equals(stockSearched, StringComparison.OrdinalIgnoreCase);
        var found = StockQuotes.Search(term, Dispatcher, StocksArrived, fetch: settled);
        if (!settled)
        {
            stockTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Input, (_, _) =>
            {
                stockTimer!.Stop();
                stockSearched = Query.Trim().TrimStart('$').Trim();
                if (Mode == Mode.Stocks) Refresh();
            }, Dispatcher);
            if (!stockTimer.IsEnabled || !term.Equals(stockPending, StringComparison.OrdinalIgnoreCase))
            {
                stockPending = term;
                stockTimer.Stop();
                stockTimer.Start();
            }
            if (found.Loading) found = StockQuotes.Search(stockSearched, Dispatcher, StocksArrived, fetch: false); // the last answer stays while typing
        }
        if (found.Value is { } matches)
        {
            foreach (var m in matches) AddStockRow(m, null);
            return;
        }
        hits.Add(new Hit(Kind.Command, found.Error ?? "Searching…", found.Error != null ? "Yahoo Finance" : "", "stock-none:" + term));
        rows.Add(new Row { Title = hits[0].Title, Subtitle = hits[0].Subtitle, Glyph = GlyphStock });
    }

    private void AddStockRow(StockMatch m, string? section)
    {
        hits.Add(new Hit(Kind.Command, m.Name, m.Symbol, StockPrefix + m.Symbol) { Detail = m.Exchange });
        var kind = m.Type switch { "ETF" => "ETF", "INDEX" => "Index", "MUTUALFUND" => "Fund", "CRYPTOCURRENCY" => "Crypto", _ => "" };
        // A price already loaded shows on its row; nothing is asked for rows that aren't selected.
        var accessory = StockQuotes.Peek(m.Symbol) is { } s ? $"{StockQuotes.Price(s)} {StockQuotes.Percent(s)}" : string.Join(" · ", new[] { kind, m.Exchange }.Where(p => p.Length > 0));
        rows.Add(new Row { Title = m.Name, Subtitle = m.Symbol, Accessory = accessory, Glyph = GlyphStock, Section = hits.Count == 1 ? section : null });
    }

    /// <summary>An answer landed: the list and the chart again, with the same row selected.</summary>
    private void StocksArrived()
    {
        if (Mode == Mode.Stocks) Refresh(keepSelection: true);
    }

    /// <summary>SelectionChanged's hook: the selected match's chart over the chosen range, then Information.</summary>
    private void ShowStockDetail()
    {
        if (SelectedSymbol is not { } symbol)
        {
            StockView.Show("", "", null, Settings.Data.StockQuotes ? "Type a company or a ticker: nvidia, AAPL, s&p 500" : "", stockRange);
            InfoRows.ItemsSource = null;
            InfoPanel.Visibility = Visibility.Collapsed;
            return;
        }
        var hit = SelectedHit!;
        var chart = StockQuotes.Chart(symbol, stockRange, Dispatcher, () => { if (Mode == Mode.Stocks && SelectedSymbol == symbol) Refresh(keepSelection: true); });
        var s = chart.Value;
        var name = s?.Name ?? hit.Title;
        var subtitle = string.Join(" · ", new[] { symbol, s?.Exchange ?? hit.Detail ?? "" }.Where(p => p.Length > 0));
        StockView.Show(name, subtitle, s, chart.Error ?? "Loading…", stockRange);
        if (s == null)
        {
            InfoRows.ItemsSource = null;
            InfoPanel.Visibility = Visibility.Collapsed;
            return;
        }
        var meta = new List<InfoRow> { new(stockRange == 0 ? "Previous close" : "Range starts at", StockQuotes.Price(s, s.Reference)) };
        if (s.DayLow is { } dl && s.DayHigh is { } dh) meta.Add(new("Day range", $"{StockQuotes.Price(s, dl)} – {StockQuotes.Price(s, dh)}"));
        if (s.YearLow is { } yl && s.YearHigh is { } yh) meta.Add(new("52-week range", $"{StockQuotes.Price(s, yl)} – {StockQuotes.Price(s, yh)}"));
        if (s.Volume is long volume and > 0) meta.Add(new("Volume", StockQuotes.Compact(volume)));
        InfoRows.ItemsSource = meta;
        InfoPanel.Visibility = Visibility.Visible;
    }

    /// <summary>Tab / Shift+Tab, or a click on a range button.</summary>
    private void PickStockRange(int index)
    {
        stockRange = (index % StockQuotes.Ranges.Length + StockQuotes.Ranges.Length) % StockQuotes.Ranges.Length;
        ShowStockDetail();
        UpdateFooter();
    }

    private string StockFooter()
    {
        if (!Settings.Data.StockQuotes) return "Stock quotes are off";
        var r = StockQuotes.Ranges[stockRange];
        var next = StockQuotes.Ranges[(stockRange + 1) % StockQuotes.Ranges.Length];
        return $"{r.Label} · Tab for {next.Label}";
    }

    /// <summary>The actions on a quote: in the view (↵ Yahoo Finance) and on root search's card (↵ the view).</summary>
    private List<PaletteAction>? StockActionsFor(Hit? hit)
    {
        if (hit != null && hit.Action.StartsWith("stock-none:", StringComparison.Ordinal)) return new(); // "Searching…", "Nothing matches"
        if (hit == null || !hit.Action.StartsWith(StockPrefix, StringComparison.Ordinal)) return null;
        var symbol = SymbolOf(hit.Action);
        var list = new List<PaletteAction>();
        if (Mode == Mode.Root) list.Add(new("Show Chart", "↵", () => OpenStockView(hit)));
        list.Add(new("Open in Yahoo Finance", list.Count == 0 ? "↵" : "Ctrl+↵", () => { HidePalette(); ShellOpen(StockQuotes.QuoteUrl(symbol)); }));
        if (StockQuotes.Peek(symbol) is { } s)
        {
            var quote = $"{symbol} {StockQuotes.Price(s)} {s.Currency} ({(s.Change >= 0 ? "+" : "−")}{Math.Abs(s.Percent).ToString("N2", System.Globalization.CultureInfo.CurrentCulture)}% today)".Replace("  ", " ");
            list.Add(new("Copy Price", Mode == Mode.Root ? "Shift+↵" : "Ctrl+↵", () => { CopyValue(quote); HidePalette(); Hud.Show("Copied " + quote); }));
        }
        list.Add(new("Copy Ticker", Mode == Mode.Root ? "" : "Shift+↵", () => { CopyValue(symbol); HidePalette(); Hud.Show("Copied " + symbol); }));
        return list;
    }

    /// <summary>Open's hook (a double-click on a row): the first action, as ↵.</summary>
    private bool OpenStock(Hit hit)
    {
        if (hit.Action.StartsWith("stock-none:", StringComparison.Ordinal)) return true;
        if (!hit.Action.StartsWith(StockPrefix, StringComparison.Ordinal)) return false;
        StockActionsFor(hit)?.FirstOrDefault()?.Run();
        return true;
    }

    /// <summary>The root card's ↵: the view on what was searched, that match selected.</summary>
    private void OpenStockView(Hit hit)
    {
        var symbol = SymbolOf(hit.Action);
        int sep = hit.Action.IndexOf('\u001f');
        var term = sep >= 0 ? hit.Action[(sep + 1)..] : symbol;
        Enter(Mode.Stocks, term); // the card's search is answered already: no wait
        int at = hits.FindIndex(h => h.Action.StartsWith(StockPrefix, StringComparison.Ordinal) && SymbolOf(h.Action) == symbol);
        if (at > 0) { Select(at); SelectionChanged(); }
    }

    // ---- Root search's card ------------------------------------------------------------------------------------------

    /// <summary>"nvidia stock": the price and today's change as an answer card, filled in as the answers land.</summary>
    private Hit? StockHit(string query)
    {
        if (!Settings.Data.StockQuotes || StockQuotes.Phrase(query) is not { } term) return null;
        void Again() { if (shown && Mode == Mode.Root && Query == query) Refresh(keepSelection: true); }
        var found = StockQuotes.Search(term, Dispatcher, Again);
        if (found.Value is not { Count: > 0 } matches)
        {
            var status = found.Error ?? "Looking up…";
            return new Hit(Kind.Glance, status, "Stocks", $"{StockPrefix}{term}\u001f{term}") { Detail = Answers.WorldClock.Card(term, "Stock", status, "Yahoo Finance") };
        }
        var best = StockQuotes.Best(matches, term);
        var chart = StockQuotes.Chart(best.Symbol, 0, Dispatcher, Again);
        var label = $"{best.Symbol} · {best.Exchange}".TrimEnd(' ', '·');
        var action = $"{StockPrefix}{best.Symbol}\u001f{term}";
        if (chart.Value is not { } s)
        {
            var status = chart.Error ?? "Loading…";
            return new Hit(Kind.Glance, $"{best.Symbol} {status}", best.Name, action) { Detail = Answers.WorldClock.Card(best.Name, label, status, "Yahoo Finance") };
        }
        var price = $"{StockQuotes.Price(s)} {s.Currency}".Trim();
        return new Hit(Kind.Glance, $"{best.Symbol} {price}", best.Name, action) { Detail = Answers.WorldClock.Card(best.Name, label, price, $"{StockQuotes.Percent(s)} today") };
    }

    /// <summary>HidePalette's hook: no search left waiting.</summary>
    private void StocksHidden() => stockTimer?.Stop();

    // ---- Self-test ---------------------------------------------------------------------------------------------------

    internal int TestStockRange => stockRange;
    internal StockChart TestStockChart => StockView;
    internal void TestPickStockRange(int index) => PickStockRange(index);
    internal void TestRefreshStocks() => Refresh(keepSelection: true);
    internal string TestStockFooter() => StockFooter();
}
