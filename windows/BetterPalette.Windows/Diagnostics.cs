// Diagnostics (ROADMAP 6.21, Raycast's "Send Feedback" bundle without the sending): a .zip the user saves where they
// choose, with what helps answer "why doesn't it work on my PC?". Nothing is sent anywhere; there's no telemetry.
//   about.txt     version, Windows edition and build, .NET, memory, elevation, the folders (your name as %USERPROFILE%)
//   hotkeys.txt   the keyboard hooks' state (double-tap / left-right hook, snippet expansion), what's registered, and
//                 hotkeys Windows refused or two commands share (HotkeyClashes)
//   settings.json settings.json as Exchange's settings export has it (no secret-named keys), then every value from the
//                 secret store and anything shaped like a key or token replaced by "[redacted]"
//   logs/…        the last 256 KB of each log in %LOCALAPPDATA%\BetterPalette\Logs, redacted the same way
//   selftest.json the checks of the last --selftest run on this PC (windows/test.ps1's report), if there is one
// Made off the UI thread except Live(), which reads the App's hooks.

using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BetterPalette;

internal static partial class Diagnostics
{
    public const string Redacted = "[redacted]";
    private const int LogTail = 256 * 1024;

    public static string DefaultFileName(DateTime now) => $"BetterPalette diagnostics {now:yyyy-MM-dd HHmm}.zip";

    /// <summary>The live state only the UI thread can read (the App's hooks and hotkeys), as text for hotkeys.txt.</summary>
    public static string Live(SettingsData s)
    {
        var sb = new StringBuilder();
        if (System.Windows.Application.Current is App app) sb.Append(app.HotkeyStatus());
        var problems = HotkeyClashes.Problems(s);
        sb.AppendLine();
        sb.AppendLine(problems.Count == 0 ? "Hotkey problems: none (no duplicates, nothing refused by Windows)" : "Hotkey problems:");
        foreach (var p in problems) sb.AppendLine("  - " + p.Message);
        return sb.ToString();
    }

    /// <summary>The Diagnostics command and Settings → About: asks where to save (a save dialog), then writes it off the UI
    /// thread. Null when cancelled; else the path, or "⚠ why" when it couldn't be saved.</summary>
    public static async Task<string?> SaveAsync(System.Windows.Window? owner)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save BetterPalette diagnostics", Filter = "Zip (*.zip)|*.zip", AddExtension = true, DefaultExt = ".zip",
            FileName = DefaultFileName(DateTime.Now),
        };
        if ((owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog()) != true) return null;
        var settings = Settings.Data;
        var live = Live(settings);
        try
        {
            await Task.Run(() => Write(dialog.FileName, settings, live));
            return dialog.FileName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return "⚠ " + e.Message; }
    }

    /// <summary>Writes the .zip (call off the UI thread). `live`: Live()'s text, read on the UI thread first.</summary>
    public static void Write(string zipPath, SettingsData settings, string live)
    {
        var entries = Entries(settings, live, SecretValues(), Path.Combine(Settings.LocalDirectory, "Logs"), LastSelfTest());
        var tmp = zipPath + ".tmp";
        using (var file = File.Create(tmp))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            foreach (var (name, text) in entries)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                w.Write(text);
            }
        }
        File.Move(tmp, zipPath, overwrite: true);
    }

    /// <summary>The files in the bundle, by name. Pure but for reading `logs` and `selfTest`, so the self-test feeds it.</summary>
    internal static List<(string Name, string Text)> Entries(SettingsData settings, string live, IReadOnlyCollection<string> secrets, string? logs, string? selfTest)
    {
        var list = new List<(string, string)>
        {
            ("about.txt", Redact(About(), secrets)),
            ("hotkeys.txt", Redact(live, secrets)),
            ("settings.json", Redact(SettingsText(settings), secrets)),
        };
        if (logs != null && Directory.Exists(logs))
        {
            foreach (var f in Directory.EnumerateFiles(logs).Where(f => f.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".log.1", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (Tail(f) is { } text) list.Add(("logs/" + Path.GetFileName(f), Redact(text, secrets)));
            }
        }
        if (selfTest != null && SelfTestSummary(selfTest) is { } summary) list.Add(("selftest.json", Redact(summary, secrets)));
        return list;
    }

    // ---- The parts ----------------------------------------------------------------------------------------------

    private static string About()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"BetterPalette {typeof(App).Assembly.GetName().Version?.ToString(3)} for Windows");
        sb.AppendLine($"Saved {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"Windows: {WindowsName()} ({Environment.OSVersion.VersionString}, {RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET {Environment.Version} ({RuntimeInformation.ProcessArchitecture}), {Environment.ProcessorCount} logical processors");
        using (var me = System.Diagnostics.Process.GetCurrentProcess())
        {
            sb.AppendLine($"Running for {DateTime.Now - me.StartTime:d\\.hh\\:mm\\:ss}; private memory {me.PrivateMemorySize64 / (1024 * 1024)} MB, working set {me.WorkingSet64 / (1024 * 1024)} MB");
        }
        sb.AppendLine($"Elevated (as administrator): {(IsElevated() ? "yes" : "no: hotkeys and snippet expansion don't see keys typed into elevated windows")}");
        sb.AppendLine($"Culture: {System.Globalization.CultureInfo.CurrentCulture.Name}, UI {System.Globalization.CultureInfo.CurrentUICulture.Name}");
        sb.AppendLine($"Settings folder: {Settings.Directory}");
        sb.AppendLine($"Data folder: {Settings.LocalDirectory}");
        sb.AppendLine($"Managed policy: {(ManagedPolicy.Current.IsActive ? $"{ManagedPolicy.Current.Source}: {ManagedPolicy.Current.Summary}" : "none")}");
        return sb.ToString();
    }

    /// <summary>"Windows 11 Pro 24H2 (build 26100.2033)" from the registry; the version string when it can't be read.</summary>
    private static string WindowsName()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var product = k?.GetValue("ProductName") as string ?? "Windows";
            // ProductName still says "Windows 10" on Windows 11; the build number tells.
            if (Environment.OSVersion.Version.Build >= 22000) product = product.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);
            return $"{product} {k?.GetValue("DisplayVersion")} (build {k?.GetValue("CurrentBuild")}.{k?.GetValue("UBR")})";
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return Environment.OSVersion.VersionString; }
    }

    private static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>The settings as a settings export has them: the user's own values (not a policy's), no secret-named keys.</summary>
    private static string SettingsText(SettingsData settings)
    {
        var node = JsonSerializer.SerializeToNode(ManagedOverlay.Current.ForFile(settings), Settings.Json) as JsonObject ?? new JsonObject();
        Exchange.Scrub(node);
        return node.ToJsonString(Settings.Json);
    }

    private static string? Tail(string file)
    {
        try
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (f.Length > LogTail) f.Seek(-LogTail, SeekOrigin.End);
            var text = new StreamReader(f, Encoding.UTF8).ReadToEnd();
            int cut = f.Length > LogTail ? text.IndexOf('\n') + 1 : 0; // from a whole line
            return (cut > 0 ? $"[the last {LogTail / 1024} KB]\n" : "") + text[cut..];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The newest --selftest report test.ps1 left in %TEMP% (BetterPalette-tests*\selftest.json), or null.</summary>
    private static string? LastSelfTest()
    {
        try
        {
            return new DirectoryInfo(Path.GetTempPath()).EnumerateDirectories("BetterPalette-tests*")
                .Select(d => new FileInfo(Path.Combine(d.FullName, "selftest.json"))).Where(f => f.Exists)
                .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Only the outcome of a self-test report: when, the OS, how many checks passed, the failing ones, the notes.</summary>
    internal static string? SelfTestSummary(string file)
    {
        try
        {
            if (new FileInfo(file).Length > 16 << 20 || JsonNode.Parse(File.ReadAllText(file)) is not JsonObject report) return null;
            var checks = report["checks"] as JsonObject ?? new JsonObject();
            var failed = new JsonObject();
            foreach (var (name, result) in checks) if (result?.ToString() != "ok") failed[name] = result?.DeepClone();
            var summary = new JsonObject
            {
                ["written"] = File.GetLastWriteTime(file).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
                ["os"] = report["os"]?.DeepClone(),
                ["checks"] = checks.Count,
                ["passed"] = checks.Count - failed.Count,
                ["failed"] = failed,
                ["notes"] = report["checkNotes"]?.DeepClone(),
            };
            return summary.ToJsonString(Settings.Json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    // ---- Redaction ----------------------------------------------------------------------------------------------

    /// <summary>Every value in the secret store (the AI keys, MCP headers and environments, OAuth tokens, extension
    /// passwords), only to take them out of the bundle. Many are JSON (environments, headers, OAuth state): their
    /// string leaves count too, since a log line would hold one value rather than the whole blob.</summary>
    internal static IReadOnlyCollection<string> SecretValues() =>
        Flatten(SecretStore.AllValues().Concat(ManagedPolicy.Current.AiKey is { } managed ? new[] { managed } : Array.Empty<string>())); // the managed AIAPIKey too

    internal static List<string> Flatten(IEnumerable<string> values)
    {
        var output = new List<string>();
        void Leaves(JsonNode? n)
        {
            if (n is JsonObject o) foreach (var (_, v) in o) Leaves(v);
            else if (n is JsonArray a) foreach (var v in a) Leaves(v);
            // A blob's addresses (an OAuth server's endpoints) aren't secret, and taking them out would hide the MCP
            // server's URL in settings.json too.
            else if (n is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 && !s.StartsWith("http", StringComparison.OrdinalIgnoreCase)) output.Add(s);
        }
        foreach (var value in values)
        {
            output.Add(value);
            if (value.TrimStart() is ['{' or '[', ..])
            {
                try { Leaves(JsonNode.Parse(value)); } catch (JsonException) { }
            }
        }
        return output.Distinct().ToList();
    }

    [GeneratedRegex(@"\b(?:sk-(?:ant-|proj-)?[A-Za-z0-9_\-]{12,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|xox[abprs]-[A-Za-z0-9\-]{10,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_\-]{30,}|glpat-[A-Za-z0-9_\-]{16,}|eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,})")]
    private static partial Regex KnownTokens();

    [GeneratedRegex(@"(?i)\b(bearer|basic|token)\s+[A-Za-z0-9._~+/\-]{8,}=*")]
    private static partial Regex AuthSchemes();

    [GeneratedRegex(@"(?i)([?&](?:api[_-]?key|key|token|access_token|refresh_token|id_token|secret|client_secret|password|sig|signature|auth|code)=)[^&\s""']+")]
    private static partial Regex QuerySecrets();

    [GeneratedRegex(@"(?i)\b([a-z][a-z0-9+.\-]*://)[^/\s:@""']+:[^/\s@""']+@")]
    private static partial Regex UrlCredentials();

    [GeneratedRegex(@"(?i)(""(?:[a-z]*(?:key|token|secret|password|authorization))""\s*:\s*"")[^""]+")]
    private static partial Regex SecretFields();

    /// <summary>A long run of letters and digits (a key, a token, a hash), not a UUID.</summary>
    [GeneratedRegex(@"[A-Za-z0-9_\-]{32,}")]
    private static partial Regex LongRuns();

    /// <summary>The text without the secret store's values, anything shaped like a key or token, credentials in links,
    /// and with the user's profile folder as %USERPROFILE%.</summary>
    internal static string Redact(string text, IReadOnlyCollection<string> secrets)
    {
        foreach (var secret in secrets.Where(v => v.Length >= 8).OrderByDescending(v => v.Length)) // shorter ones would take words with them
        {
            text = text.Replace(secret, Redacted, StringComparison.Ordinal);
            var escaped = JsonSerializer.Serialize(secret, Settings.Json)[1..^1]; // as it reads inside settings.json
            if (escaped != secret) text = text.Replace(escaped, Redacted, StringComparison.Ordinal);
        }
        text = KnownTokens().Replace(text, Redacted);
        text = AuthSchemes().Replace(text, m => m.Groups[1].Value + " " + Redacted);
        text = QuerySecrets().Replace(text, m => m.Groups[1].Value + Redacted);
        text = UrlCredentials().Replace(text, m => m.Groups[1].Value + Redacted + "@");
        text = SecretFields().Replace(text, m => m.Groups[1].Value + Redacted);
        text = LongRuns().Replace(text, m => Guid.TryParse(m.Value, out _) || !m.Value.Any(char.IsAsciiDigit) || !m.Value.Any(char.IsAsciiLetter) ? m.Value : Redacted);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 3)
        {
            text = text.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
            text = text.Replace(home.Replace(@"\", @"\\", StringComparison.Ordinal), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase); // inside JSON
        }
        return text;
    }
}
