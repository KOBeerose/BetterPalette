// Daily ECB reference rates (base EUR), cached on disk so conversions work offline
// (mirrors macos/Sources/Currency.swift). The only network call BetterPalette makes on its own;
// nothing is sent but the GET.

using System.Globalization;
using System.Net.Http;
using System.Windows.Threading;
using System.Xml;

namespace BetterPalette;

internal sealed class CurrencyRates : IDisposable
{
    private static readonly Uri Url = new("https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml");
    private readonly string cache = Path.Combine(Settings.LocalDirectory, "ecb-rates.xml");
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private DispatcherTimer? timer;
    private Action<string, Dictionary<string, double>> onUpdate = (_, _) => { };

    public void Start(Action<string, Dictionary<string, double>> update)
    {
        onUpdate = update;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BetterPalette");
        if (File.Exists(cache) && Parse(File.ReadAllBytes(cache)) is { } cached) onUpdate(cached.Date, cached.Rates);
        _ = RefreshIfStale();
        // ECB publishes around 16:00 CET on working days; checking every 6 hours is plenty.
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromHours(6) };
        timer.Tick += (_, _) => _ = RefreshIfStale();
        timer.Start();
    }

    private async Task RefreshIfStale()
    {
        var modified = File.Exists(cache) ? File.GetLastWriteTimeUtc(cache) : DateTime.MinValue;
        if (DateTime.UtcNow - modified < TimeSpan.FromHours(6)) return;
        try
        {
            var data = await http.GetByteArrayAsync(Url).ConfigureAwait(true); // resumes on the UI thread
            if (Parse(data) is not { } parsed) return;
            var tmp = cache + ".tmp";
            await File.WriteAllBytesAsync(tmp, data).ConfigureAwait(true);
            File.Move(tmp, cache, overwrite: true);
            onUpdate(parsed.Date, parsed.Rates);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            // Offline: keep the cached rates.
        }
    }

    /// <summary>&lt;Cube time="2026-09-30"&gt;&lt;Cube currency="USD" rate="1.0812"/&gt;…</summary>
    private static (string Date, Dictionary<string, double> Rates)? Parse(byte[] data)
    {
        var rates = new Dictionary<string, double>();
        string date = "";
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(data), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Cube") continue;
                if (reader.GetAttribute("time") is { } time) date = time;
                var code = reader.GetAttribute("currency");
                if (code != null && double.TryParse(reader.GetAttribute("rate"), NumberStyles.Float, CultureInfo.InvariantCulture, out var rate)) rates[code] = rate;
            }
        }
        catch (XmlException) { return null; }
        return rates.Count == 0 ? null : (date, rates);
    }

    public void Dispose()
    {
        timer?.Stop();
        http.Dispose();
    }
}
