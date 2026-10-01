// BetterPalette for Windows: tray app entry point. Wires settings, hotkeys, providers, the clipboard
// monitor and the palette (mirrors macos/Sources/main.swift).

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using BetterPalette.Core;
using BetterPalette.Native;
using Microsoft.Win32;

namespace BetterPalette;

public partial class App : Application
{
    private const int HotkeyMain = 1, HotkeyClipboard = 2;

    private Mutex? single;
    private MessageWindow? messages;
    private PaletteWindow? palette;
    private TrayIcon? tray;
    private CurrencyRates? rates;
    private SettingsWindow? settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int test = Array.IndexOf(e.Args, "--selftest");
        Settings.IsTestRun = test >= 0;

        if (!Settings.IsTestRun)
        {
            single = new Mutex(true, @"Local\BetterPalette-" + Environment.UserName, out bool first);
            if (!first)
            {
                // Already running: ask that instance to show itself, then leave.
                Win32.PostMessage(Win32.HWND_BROADCAST, MessageWindow.ShowMessage, IntPtr.Zero, IntPtr.Zero);
                Shutdown();
                return;
            }
        }

        Settings.Load();
        try
        {
            palette = new PaletteWindow();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            MessageBox.Show($"bp_core.dll (the Rust core) is missing, outdated or not x64.\nRebuild it with windows\\build.ps1.\n\n{ex.Message}",
                "BetterPalette", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        if (Settings.IsTestRun)
        {
            RunSelfTest(test + 1 < e.Args.Length ? e.Args[test + 1] : "selftest.json");
            return;
        }

        messages = new MessageWindow();
        messages.ShowRequested += () => palette.ShowPalette(Mode.Root);
        palette.OpenSettingsRequested += OpenSettings;
        palette.QuitRequested += Quit;
        palette.Prewarm();
        palette.ReloadIndexes(_ => WarmAnswers());

        RegisterHotkeys();
        UpdateTray();
        if (Settings.Data.ClipboardHistory) ClipboardHistory.Shared.Start(messages, Dispatcher);
        rates = new CurrencyRates();
        rates.Start((date, r) => palette.SetRates(date, r));
        Settings.Changed += Apply;

        // Rescan apps a little after something is installed or removed (Start Menu changes).
        WatchStartMenu();
    }

    private void Apply(SettingsData old, SettingsData now)
    {
        if (palette == null || messages == null) return;
        if (now.Hotkey != old.Hotkey || now.ClipboardHotkey != old.ClipboardHotkey || now.ClipboardHistory != old.ClipboardHistory) RegisterHotkeys();
        if (!now.Aliases.OrderBy(k => k.Key).SequenceEqual(old.Aliases.OrderBy(k => k.Key))) palette.ApplyAliases();
        if (now.ShowTrayIcon != old.ShowTrayIcon) UpdateTray();
        if (now.DefaultCurrency != old.DefaultCurrency) palette.SetDefaultCurrency(now.DefaultCurrency);
        if (now.Translucency != old.Translucency) palette.ApplyBackdrop(now.Translucency);
        if (Math.Abs(now.PaletteScale - old.PaletteScale) > 0.001) palette.ApplyScale();
        if (now.ClipboardHistory != old.ClipboardHistory)
        {
            if (now.ClipboardHistory) ClipboardHistory.Shared.Start(messages, Dispatcher); else ClipboardHistory.Shared.Stop(messages);
        }
        if (now.ClipboardRetentionDays != old.ClipboardRetentionDays) ClipboardHistory.Shared.Prune();
        if (now.Bangs != old.Bangs || now.SystemSettings != old.SystemSettings || now.SystemCommands != old.SystemCommands
            || now.ClipboardHistory != old.ClipboardHistory || JsonSerializer.Serialize(now.Quicklinks) != JsonSerializer.Serialize(old.Quicklinks))
        {
            palette.ReloadIndexes();
        }
    }

    private void RegisterHotkeys()
    {
        var s = Settings.Data;
        var main = Hotkey.Parse(s.Hotkey);
        if (main == null || !messages!.RegisterHotkey(HotkeyMain, main, () => palette!.PrimaryHotkey()))
        {
            Hud.Show($"{s.Hotkey} is taken by another app (or invalid). Pick another in Settings");
        }
        var clip = s.ClipboardHistory ? Hotkey.Parse(s.ClipboardHotkey) : null;
        if (!messages!.RegisterHotkey(HotkeyClipboard, clip, () => palette!.Toggle(Mode.Clipboard)) && clip != null)
        {
            Hud.Show($"{clip} is taken by another app. Pick another in Settings");
        }
        UpdateTray();
    }

    private void UpdateTray()
    {
        if (messages == null) return;
        if (!Settings.Data.ShowTrayIcon) { tray?.Hide(); return; }
        if (tray == null)
        {
            tray = new TrayIcon(messages, Path.Combine(AppContext.BaseDirectory, "BetterPalette.ico"))
            {
                OnClick = () => palette?.ShowPalette(Mode.Root),
                MenuBuilder = TrayMenu,
            };
        }
        tray.Show($"BetterPalette ({Settings.Data.Hotkey})");
    }

    private IReadOnlyList<(string, Action?)> TrayMenu()
    {
        var s = Settings.Data;
        var summary = palette?.IndexSummary ?? new Dictionary<string, int>();
        var items = new List<(string, Action?)>
        {
            ($"Open BetterPalette\t{s.Hotkey}", () => palette?.ShowPalette(Mode.Root)),
        };
        if (s.ClipboardHistory) items.Add(($"Clipboard History\t{s.ClipboardHotkey}", () => palette?.ShowPalette(Mode.Clipboard)));
        items.Add(("-", null));
        items.Add(($"{summary.GetValueOrDefault("apps")} apps · {summary.GetValueOrDefault("settings")} settings · {summary.GetValueOrDefault("bangs")} bangs", null));
        items.Add(("Reload", () => palette?.ReloadIndexes()));
        items.Add(("Settings…", OpenSettings));
        items.Add(("-", null));
        items.Add(("Quit BetterPalette", Quit));
        return items;
    }

    private void OpenSettings()
    {
        if (settingsWindow == null)
        {
            settingsWindow = new SettingsWindow(() => palette?.IndexSummary ?? new Dictionary<string, int>(), () => palette?.CommandCatalog ?? Array.Empty<Hit>());
            settingsWindow.Closed += (_, _) => settingsWindow = null;
            settingsWindow.SuspendHotkeys = on =>
            {
                if (on) messages?.UnregisterAll(); else RegisterHotkeys();
            };
        }
        settingsWindow.Show();
        settingsWindow.Activate();
    }

    private bool answersWarmed;

    /// <summary>Time-zone city names and currency names for the answer cards: built once, at low
    /// priority, after the first index load, so no keystroke ever waits for them.</summary>
    private void WarmAnswers()
    {
        if (answersWarmed) return;
        answersWarmed = true;
        var thread = new Thread(() =>
        {
            try
            {
                Answers.WorldClock.Warm();
                Answers.AnswerCards.Warm();
            }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or System.Globalization.CultureNotFoundException or ArgumentException)
            {
                // Answers fall back to the built-in alias table.
            }
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false); // the culture scan is garbage now
        })
        { IsBackground = true, Name = "BetterPalette answers", Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }

    private FileSystemWatcher[] watchers = Array.Empty<FileSystemWatcher>();
    private DispatcherTimer? rescan;

    private void WatchStartMenu()
    {
        rescan = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => { rescan!.Stop(); palette?.ReloadIndexes(); }, Dispatcher);
        rescan.Stop();
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) };
        watchers = roots.Where(Directory.Exists).Select(root =>
        {
            var w = new FileSystemWatcher(root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
            FileSystemEventHandler kick = (_, _) => Dispatcher.BeginInvoke(() => { rescan.Stop(); rescan.Start(); });
            w.Created += kick;
            w.Deleted += kick;
            w.Renamed += (s, a) => kick(s, a);
            w.EnableRaisingEvents = true;
            return w;
        }).ToArray();
    }

    private void Quit()
    {
        palette?.HidePalette();
        if (palette != null) palette.AllowClose = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        foreach (var w in watchers) w.Dispose();
        tray?.Dispose();
        rates?.Dispose();
        if (messages != null) ClipboardHistory.Shared.Stop(messages);
        messages?.Dispose();
        single?.Dispose();
        base.OnExit(e);
    }

    // ---- Launch at login (HKCU Run key) --------------------------------------------------------

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool LaunchAtLogin
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("BetterPalette") is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("BetterPalette", $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue("BetterPalette", throwOnMissingValue: false);
        }
    }

    // ---- Selftest --------------------------------------------------------------------------------

    /// <summary>BetterPalette.exe --selftest out.json: builds the indexes (own temp data folder, never the
    /// user's), runs sample queries and writes the top results, then exits. No window, no hotkeys.</summary>
    private void RunSelfTest(string output)
    {
        palette!.ReloadIndexes(counts =>
        {
            var report = new JsonObject { ["counts"] = JsonSerializer.SerializeToNode(counts) };
            var queries = new JsonObject();
            foreach (var q in new[] { "notepad", "calc", "settings", "bluetooth", "display", "wifi", "!yt lofi", "2*(3+4)", "100 usd", "5 km to mi", "google.com", "ddg cats", "lock", "cb", "e" })
            {
                queries[q] = new JsonArray(palette.TestQuery(q).Select(h => (JsonNode)new JsonObject
                {
                    ["kind"] = h.Kind.ToString(), ["title"] = h.Title, ["subtitle"] = h.Subtitle, ["action"] = h.Action,
                }).ToArray());
            }
            report["queries"] = queries;
            report["emoji:heart"] = new JsonArray(palette.TestQuery("heart", Mode.Emoji).Select(h => (JsonNode)JsonValue.Create(h.Title + " " + h.Subtitle)!).ToArray());

            // Answers built in the shell (not the core), in the Mac's format: "title [subtitle]", plus " card"
            // when the first row is drawn as an answer card. scripts/test.sh checks the same strings on the Mac.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Answers.WorldClock.Warm();
            Answers.AnswerCards.Warm();
            report["answersWarmMs"] = sw.ElapsedMilliseconds;
            report["timeZones"] = new JsonObject
            {
                ["cities"] = Answers.WorldClock.CityCount,
                // IANA ids need ICU (Windows 10 1903+); null here means time-zone answers can't work on this PC.
                ["Asia/Tokyo"] = Answers.WorldClock.FindZone("Asia/Tokyo")?.Id,
                ["Europe/Paris"] = Answers.WorldClock.FindZone("Europe/Paris")?.Id,
                ["local"] = TimeZoneInfo.Local.Id,
            };
            var answers = new JsonObject();
            foreach (var q in new[]
            {
                "#ff8800", "#f80", "rgb(255 136 0)", "hsl(32, 100%, 50%)",
                "3pm paris in tokyo", "9:30 in london", "paris vs tokyo", "diff new york paris", "time in tokyo", "pst time",
                "days until 25 dec", "days since 1 jan", "today + 3 weeks", "in 45 days", "3 weeks ago", "days between 1 mar and 30 jun",
                "friday + 10 days", "dec 25 - 2 weeks", "days until 2026-12-25", "weeks until 25 dec",
                "25% off 399", "399 + 13%", "399 - 25%",
                "100 usd", "5 km to mi", "2*(3+4)", "notepad",
            })
            {
                var (hit, section, card) = palette.TestAnswer(q);
                answers[q] = (hit == null ? "-" : $"{hit.Title} [{hit.Subtitle}]") + (card != null ? " card" : "")
                    + (card != null ? $" <{card.Left} | {card.LeftLabel} → {card.Right} | {card.RightLabel}>" : section != null ? $" §{section}" : "");
            }
            report["answers"] = answers;
            report["colours"] = new JsonArray(palette.TestQuery("#ff8800").Select(h => (JsonNode)JsonValue.Create($"{h.Subtitle}: {h.Title}")!).ToArray());
            report["sections:notepad"] = new JsonArray(palette.TestSections("notepad").Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());
            report["sections:2*(3+4)"] = new JsonArray(palette.TestSections("2*(3+4)").Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());
            report["actions:notepad"] = new JsonArray(palette.TestActions("notepad").Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());
            report["actions:2*(3+4)"] = new JsonArray(palette.TestActions("2*(3+4)").Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());

            // Settings defaults that must match the Mac's keys (macos/Sources/Settings.swift).
            var d = new SettingsData();
            report["defaults"] = new JsonObject
            {
                ["paletteScale"] = d.PaletteScale, ["hideOnBlur"] = d.HideOnBlur, ["keepQuery"] = d.KeepQuery,
                ["keepQueryFor"] = d.KeepQueryFor, ["escapeCloses"] = d.EscapeCloses,
            };

            // Quicklinks to folders (no keyword, no {argument}) are indexed and open the folder; tags search.
            var folder = new Quicklink { Name = "BP Home Folder", Url = "~", Keyword = "", Tags = new() { "bptesttag" } };
            var withArg = new Quicklink { Name = "BP Test Search", Url = "https://example.com/?q={argument}", Keyword = "bpq" };
            var next = Settings.Data.Clone();
            next.Quicklinks.Add(folder);
            next.Quicklinks.Add(withArg);
            Settings.Update(next); // the test run's own settings.json, in its temp folder
            palette.ReloadIndexes(_ =>
            {
                var byName = palette.TestQuery("bp home folder").FirstOrDefault();
                var byTag = palette.TestQuery("#bptesttag").FirstOrDefault();
                var typed = palette.TestQuery("bpq hello world").FirstOrDefault();
                report["quicklinks"] = new JsonObject
                {
                    ["folder"] = (byName?.Action == "quicklink:" + folder.Id ? "indexed " : "missing ") + folder.Target() + $" [{byName?.Subtitle}]",
                    ["tag"] = byTag?.Action == "quicklink:" + folder.Id ? "found" : "missing",
                    ["typed"] = typed == null ? "-" : $"{typed.Title} → {withArg.Target("hello world")}",
                    ["isFile"] = $"{new Quicklink { Url = @"C:\Projects" }.IsFile} {new Quicklink { Url = @"%USERPROFILE%\Downloads" }.IsFile} {new Quicklink { Url = "notion://x" }.IsFile}",
                };
                report["backdrop"] = Dwm.SupportsBackdrop;
                report["os"] = Environment.OSVersion.VersionString;
                File.WriteAllText(output, report.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                Shutdown();
            });
        });
    }
}
