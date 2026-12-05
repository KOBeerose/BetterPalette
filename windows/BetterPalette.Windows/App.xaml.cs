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
    private const int HotkeyMain = 1, HotkeyClipboard = 2, HotkeyCommandBase = 100;
    private int registeredCommandHotkeys;

    private Mutex? single;
    private MessageWindow? messages;
    private PaletteWindow? palette;
    private TrayIcon? tray;
    private CurrencyRates? rates;
    private readonly CryptoRates crypto = new();
    private SettingsWindow? settingsWindow;
    private readonly KeyHook keyHook = new(); // double-taps and left/right hotkeys (App.Hotkeys.cs)
    private readonly ScreenZoom screenZoom = new(); // Alt + scroll zooms the screen (App.Hotkeys.cs)
    private Inhibit? inhibit;
    private readonly SnippetExpander expander = new();
    private DispatcherTimer? snippetReload;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (LiveHelper.TryRun(e.Args, this)) return; // --live-helper: a window with a menu for --verify-live to read
        int test = Array.IndexOf(e.Args, "--selftest");
        int perf = Array.IndexOf(e.Args, "--perf");
        int snapshot = Array.IndexOf(e.Args, "--snapshot-settings");
        int paletteSnapshot = Array.IndexOf(e.Args, "--snapshot");
        int onboardingSnapshot = Array.IndexOf(e.Args, "--snapshot-onboarding");
        int emojiPack = Array.IndexOf(e.Args, "--render-emoji-pack");
        if (emojiPack >= 0)
        {
            // Build step (build.ps1): every emoji in colour as a PNG, packed into the given data folder.
            Settings.IsTestRun = true;
            string dir = emojiPack + 1 < e.Args.Length ? e.Args[emojiPack + 1] : Providers.DataDirectory;
            var list = EmojiTones.WithVariants(Providers.Emoji(new CoreIndex(), everyEmoji: true).Select(h => h.Title)); // and each skin tone
            int n = EmojiArt.RenderPack(list, dir);
            Console.WriteLine($"{n} emoji");
            Shutdown();
            return;
        }
        Settings.IsTestRun = test >= 0 || perf >= 0 || snapshot >= 0 || paletteSnapshot >= 0 || onboardingSnapshot >= 0 || Extensions.ExtensionTesting.IsTestFlag(e.Args) || LiveChecks.IsFlag(e.Args);

        if (!Settings.IsTestRun)
        {
            single = new Mutex(true, @"Local\BetterPalette-" + Environment.UserName, out bool first);
            if (!first)
            {
                // Already running: hand it the betterpalette:// link we were started with, or ask it to show itself; then leave.
                if (DeepLinks.FromArgs(e.Args) is not { } link || !MessageWindow.SendLink(link))
                    Win32.PostMessage(Win32.HWND_BROADCAST, MessageWindow.ShowMessage, IntPtr.Zero, IntPtr.Zero);
                Shutdown();
                return;
            }
        }

        Settings.Load();
        // Software rendering by default: the palette is small and mostly text, so WPF's rasteriser keeps up (it runs
        // on the render thread, not the UI thread), and the hidden app no longer holds the GPU driver's private
        // allocations: 106 → 63 MB private working set on the first PC (Intel iGPU). The acrylic is DWM's either way.
        if (!Settings.Data.GpuRendering) System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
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

        if (Extensions.ExtensionTesting.TryRun(e.Args, palette, Shutdown)) return; // --ext-test, --ext-snapshot, --sandbox-probe
        if (LiveChecks.TryRun(e.Args, palette, Shutdown)) return; // --verify-live: real checks against this PC (LiveChecks.cs)
        if (paletteSnapshot >= 0)
        {
            // --snapshot <dir> [names,…]: the palette's states as PNGs, from the cloaked window.
            string dir = paletteSnapshot + 1 < e.Args.Length ? e.Args[paletteSnapshot + 1] : "snapshots";
            string? only = paletteSnapshot + 2 < e.Args.Length && !e.Args[paletteSnapshot + 2].StartsWith("--", StringComparison.Ordinal) ? e.Args[paletteSnapshot + 2] : null;
            // --snapshot <dir> [names,…] light|dark: the palette in that theme (PaletteTheme.cs) instead of the test run's dark.
            if (only is "light" or "dark") only = null;
            foreach (var theme in new[] { "light", "dark" }.Where(e.Args.Contains))
            {
                var next = Settings.Data.Clone();
                next.Theme = theme;
                Settings.Update(next);
                palette.ApplyTheme();
            }
            palette.Prewarm();
            palette.ReloadIndexes(_ => Dispatcher.InvokeAsync(async () =>
            {
                try { await Snapshots.Run(palette, Dispatcher, dir, only); }
                catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString()); }
                Shutdown();
            }));
            return;
        }
        if (onboardingSnapshot >= 0)
        {
            // --snapshot-onboarding <dir>: every page of the welcome tour as a PNG, rendered off-screen.
            string dir = onboardingSnapshot + 1 < e.Args.Length ? e.Args[onboardingSnapshot + 1] : "onboarding-snapshots";
            var w = new OnboardingWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
            // --snapshot-onboarding <dir> light|dark: that theme instead of the system's.
            if (e.Args.Contains("light")) w.ThemeMode = ThemeMode.Light;
            if (e.Args.Contains("dark")) w.ThemeMode = ThemeMode.Dark;
            w.Show();
            try { w.Snapshot(dir); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString()); }
            w.Close();
            Shutdown();
            return;
        }
        if (snapshot >= 0)
        {
            // Every Settings page as a PNG, rendered off-screen (nothing shows, nothing takes the focus).
            string dir = snapshot + 1 < e.Args.Length ? e.Args[snapshot + 1] : "settings-snapshots";
            Extensions.ExtensionTesting.InstallFixture(); // the test extension, in this run's own folder: an extension's page to draw
            palette.ReloadIndexes(_ =>
            {
                var w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false,
                };
                // --snapshot-settings <dir> light|dark: that theme instead of the system's.
                if (e.Args.Contains("light")) w.ThemeMode = ThemeMode.Light;
                if (e.Args.Contains("dark")) w.ThemeMode = ThemeMode.Dark;
                w.Show();
                w.Snapshot(dir);
                w.Close();
                Shutdown();
            });
            return;
        }
        if (perf >= 0)
        {
            // The real window, but none of the system hooks; stays up if something else takes the focus.
            var next = Settings.Data.Clone();
            next.HideOnBlur = false;
            Settings.Update(next);
            string output = perf + 1 < e.Args.Length ? e.Args[perf + 1] : "perf.json";
            palette.Prewarm();
            palette.ReloadIndexes(_ => Dispatcher.InvokeAsync(async () =>
            {
                palette.WarmTyping(); // as a normal start does
                try { await Perf.Run(palette, Dispatcher, output); }
                catch (Exception ex) { File.WriteAllText(output, "{\"error\": " + JsonSerializer.Serialize(ex.ToString()) + "}"); }
                Shutdown();
            }));
            return;
        }
        if (Settings.IsTestRun)
        {
            RunSelfTest(test + 1 < e.Args.Length ? e.Args[test + 1] : "selftest.json");
            return;
        }

        messages = new MessageWindow();
        messages.ShowRequested += () => palette.ShowPalette(Mode.Root);
        messages.LinkReceived += OpenLink;
        DeepLinks.Register();
        inhibit = new Inhibit(app => { RegisterHotkeys(); screenZoom.Paused = app != null; UpdateTray(); });
        palette.Messages = messages;          // Copy Text from Screen waits for the clipboard through it
        SystemCommands.Owner = messages.Handle; // Turn Off Displays (WM_SYSCOMMAND to a window of ours)
        palette.OpenSettingsRequested += OpenSettings;
        palette.WelcomeTourRequested += ShowOnboarding;
        palette.SuspendHotkeys = SuspendAllHotkeys; // while Record Hotkey… records (PaletteWindow.HotkeyRecord.cs)
        palette.QuitRequested += Quit;
        palette.Prewarm();
        palette.ReloadIndexes(_ => { WarmAnswers(); palette.WarmTyping(); });
        ScriptWatcher.Start(() => Dispatcher.BeginInvoke(() => palette?.ReloadIndexes())); // script folders, live

        inhibit.Start();
        RegisterHotkeys();
        ConfigureScreenZoom();
        UpdateTray();
        if (Settings.Data.ClipboardHistory) ClipboardHistory.Shared.Start(messages, Dispatcher);
        rates = new CurrencyRates();
        rates.Start((date, r) => palette.SetRates(date, r));
        crypto.Configure(Settings.Data.CryptoPrices, r => palette?.SetCryptoRates(r)); // nothing while off (CryptoRates.cs)
        Settings.Changed += Apply;
        Caffeinate.Changed += UpdateTray;
        AutoQuit.Shared.Configure(Settings.Data, Dispatcher);
        ScheduledExport.Configure(Settings.Data, Dispatcher); // a timer only while scheduled exports are on (ScheduledExport.cs)
        ScheduledPrompts.Configure(Settings.Data, Dispatcher); // a timer only while a scheduled AI prompt is on (ScheduledPrompts.cs)
        WireSnippets();

        // Rescan apps a little after something is installed or removed (Start Menu changes).
        WatchApps();
        if (e.Args.Contains("--settings")) OpenSettings();
        // The welcome tour, the first time (never in test runs or with BP_HOME).
        if (OnboardingWindow.ShouldShow(Settings.Data)) Dispatcher.BeginInvoke(ShowOnboarding, DispatcherPriority.ApplicationIdle);
        if (DeepLinks.FromArgs(e.Args) is { } startLink) Dispatcher.BeginInvoke(() => OpenLink(startLink), DispatcherPriority.ApplicationIdle);
    }

    private void Apply(SettingsData old, SettingsData now)
    {
        if (palette == null || messages == null) return;
        if (now.Hotkey != old.Hotkey || now.ClipboardHotkey != old.ClipboardHotkey || now.ClipboardHistory != old.ClipboardHistory
            || !now.CommandHotkeys.OrderBy(k => k.Key).SequenceEqual(old.CommandHotkeys.OrderBy(k => k.Key))) RegisterHotkeys();
        if (!now.HiddenApps.SequenceEqual(old.HiddenApps) || now.ScriptsDirectory != old.ScriptsDirectory || !now.AppFolders.SequenceEqual(old.AppFolders)) palette.ReloadIndexes();
        if (!now.Aliases.OrderBy(k => k.Key).SequenceEqual(old.Aliases.OrderBy(k => k.Key))) palette.ApplyAliases();
        if (now.ShowTrayIcon != old.ShowTrayIcon) UpdateTray();
        if (now.DefaultCurrency != old.DefaultCurrency) palette.SetDefaultCurrency(now.DefaultCurrency);
        if (now.Translucency != old.Translucency) palette.ApplyBackdrop(now.Translucency);
        if (now.Theme != old.Theme || now.Accent != old.Accent) palette.ApplyTheme(); // swapped now, while hidden (PaletteWindow.Theme.cs)
        if (Math.Abs(now.PaletteScale - old.PaletteScale) > 0.001) palette.ApplyScale();
        if (now.ClipboardHistory != old.ClipboardHistory)
        {
            if (now.ClipboardHistory) ClipboardHistory.Shared.Start(messages, Dispatcher); else ClipboardHistory.Shared.Stop(messages);
        }
        if (now.ClipboardRetentionDays != old.ClipboardRetentionDays || now.ClipboardKeepForever != old.ClipboardKeepForever) ClipboardHistory.Shared.Prune();
        if (now.DoubleTap != old.DoubleTap) ConfigureKeyHook();
        if (now.ScreenZoom != old.ScreenZoom) ConfigureScreenZoom();
        if (now.SnippetExpansion != old.SnippetExpansion || JsonSerializer.Serialize(now.SnippetOptions, Settings.Json) != JsonSerializer.Serialize(old.SnippetOptions, Settings.Json))
        {
            expander.Configure(now, Dispatcher);
        }
        AutoQuit.Shared.Configure(now, Dispatcher); // cheap: only (un)installs when rules appear or go
        if (JsonSerializer.Serialize(now.ScheduledExport) != JsonSerializer.Serialize(old.ScheduledExport)) ScheduledExport.Configure(now, Dispatcher);
        if (JsonSerializer.Serialize(now.ScheduledPrompts) != JsonSerializer.Serialize(old.ScheduledPrompts)) ScheduledPrompts.Configure(now, Dispatcher);
        if (now.CryptoPrices != old.CryptoPrices) crypto.Configure(now.CryptoPrices, r => palette?.SetCryptoRates(r));
        if (now.Bangs != old.Bangs || now.SystemSettings != old.SystemSettings || now.SystemCommands != old.SystemCommands
            || now.ClipboardHistory != old.ClipboardHistory || JsonSerializer.Serialize(now.Quicklinks) != JsonSerializer.Serialize(old.Quicklinks)
            || now.WindowCommands != old.WindowCommands || JsonSerializer.Serialize(now.CustomLayouts) != JsonSerializer.Serialize(old.CustomLayouts)
            || JsonSerializer.Serialize(now.WindowLayouts) != JsonSerializer.Serialize(old.WindowLayouts)
            || SettingsData.AiIndexChanged(old, now) || JsonSerializer.Serialize(now.RunCommands) != JsonSerializer.Serialize(old.RunCommands))
        {
            palette.ReloadIndexes();
        }
    }

    private void RegisterHotkeys()
    {
        var s = Settings.Data;
        // A VM or remote desktop in front: every key goes to it (the Mac's inhibitApps).
        if (inhibit?.IsActive == true) { messages!.UnregisterAll(); registeredCommandHotkeys = 0; ConfigureKeyHook(); return; }
        var main = Hotkey.Parse(s.Hotkey);
        // On the welcome tour's last page, the hotkey ends the tour (which then opens the palette).
        if (main == null) messages!.UnregisterHotkey(HotkeyMain); // none, or the keyboard hook's ("Ctrl Ctrl")
        if (main == null ? !IsHookHotkey(s.Hotkey) : !messages!.RegisterHotkey(HotkeyMain, main, MainHotkeyPressed))
        {
            Hud.Show($"{s.Hotkey} is taken by another app (or invalid). Pick another in Settings");
        }
        var clip = s.ClipboardHistory ? Hotkey.Parse(s.ClipboardHotkey) : null;
        if (!messages!.RegisterHotkey(HotkeyClipboard, clip, () => palette!.Toggle(Mode.Clipboard)) && clip != null)
        {
            Hud.Show($"{clip} is taken by another app. Pick another in Settings");
        }
        // Per-command hotkeys: ids from 100 up, in a stable order.
        for (int id = HotkeyCommandBase; id < HotkeyCommandBase + registeredCommandHotkeys; id++) messages.UnregisterHotkey(id);
        registeredCommandHotkeys = 0;
        var taken = new List<string>();
        foreach (var (action, text) in s.CommandHotkeys.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (Hotkey.Parse(text) is not { } hk) continue;
            var a = action;
            if (!messages.RegisterHotkey(HotkeyCommandBase + registeredCommandHotkeys++, hk, () => palette!.RunCommand(a))) taken.Add(text);
        }
        if (taken.Count > 0) Hud.Show($"{string.Join(", ", taken)} {(taken.Count == 1 ? "is" : "are")} taken by another app");
        ConfigureKeyHook(); // the hotkeys RegisterHotKey can't take: double-taps, left/right
        UpdateTray();
    }

    /// <summary>Snippets: root search follows snippets.json (re-indexed 0.6 s after the last change, as on the Mac),
    /// the expander's keyword hook exists only while snippetExpansion is on, and a typed keyword whose snippet has
    /// {argument}s opens the palette to ask for them.</summary>
    private void WireSnippets()
    {
        snippetReload = new DispatcherTimer(TimeSpan.FromSeconds(0.6), DispatcherPriority.Background, (_, _) => { snippetReload!.Stop(); palette?.ReloadIndexes(); }, Dispatcher);
        snippetReload.Stop();
        SnippetStore.Shared.Changed += () =>
        {
            snippetReload.Stop();
            snippetReload.Start();
            expander.SnippetsChanged();
        };
        expander.OnNeedsArguments = (s, suffix) => palette?.InsertSnippetFromKeyword(s, suffix);
        expander.Configure(Settings.Data, Dispatcher);
        palette!.EditSnippetRequested += id =>
        {
            OpenSettings();
            settingsWindow?.EditSnippet(id);
        };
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
        tray.Show($"BetterPalette ({Settings.Data.Hotkey})" + (Caffeinate.IsOn ? " · Caffeinated" : "") + (inhibit?.IsActive == true ? " · paused while a remote desktop or VM is in front" : ""));
    }

    private IReadOnlyList<TrayItem> TrayMenu()
    {
        var s = Settings.Data;
        var summary = palette?.IndexSummary ?? new Dictionary<string, int>();
        var items = new List<TrayItem>
        {
            new($"Open BetterPalette\t{s.Hotkey}", () => palette?.ShowPalette(Mode.Root)),
        };
        if (s.ClipboardHistory) items.Add(new($"Clipboard History\t{s.ClipboardHotkey}", () => palette?.ShowPalette(Mode.Clipboard)));
        // Recent Copies, as in the Mac's menu bar: the last six text items; choosing one copies it again.
        if (s.ClipboardHistory)
        {
            var recent = ClipboardHistory.Shared.Items(limit: 12).Where(c => c.Kind != ClipKind.Image).Take(6).Select(c =>
            {
                var line = c.Text.Trim().Split('\n').FirstOrDefault()?.Trim() ?? "";
                if (line.Length > 50) line = line[..50] + "…";
                return new TrayItem(line.Replace("&", "&&", StringComparison.Ordinal), () => { ClipboardHistory.Shared.Copy(c); Hud.Show("Copied to clipboard"); });
            }).ToList();
            if (recent.Count > 0) items.Add(new("Recent Copies", null, Children: recent));
        }
        items.Add(new("-", null));
        items.AddRange(Extensions.ExtensionMenuBar.TrayItems()); // activated Raycast menu-bar commands, a submenu each
        // Quick access, as in the Mac's menu bar: Caffeinate with a checkmark while it's on.
        items.Add(new("Caffeinate", () => Hud.Show(Caffeinate.Toggle() ? "Caffeinated: the PC and its display stay awake" : "Caffeinate off"), Caffeinate.IsOn));
        items.Add(new("-", null));
        items.Add(new($"{summary.GetValueOrDefault("apps")} apps · {summary.GetValueOrDefault("settings")} settings · {summary.GetValueOrDefault("bangs")} bangs", null));
        items.Add(new("Reload", () => { AppCatalog.Forget(); palette?.ReloadIndexes(); })); // a fresh look at every app
        items.Add(new("Welcome Tour…", ShowOnboarding));
        items.Add(new("Settings…", OpenSettings));
        items.Add(new("-", null));
        items.Add(new("Quit BetterPalette", Quit));
        return items;
    }

    private void OpenSettings()
    {
        if (settingsWindow == null)
        {
            settingsWindow = new SettingsWindow(() => palette?.IndexSummary ?? new Dictionary<string, int>(), () => palette?.CommandCatalog ?? Array.Empty<Hit>());
            // Released on close; its garbage goes back to Windows as the palette's does after hiding.
            settingsWindow.Closed += (_, _) => { settingsWindow = null; palette?.TrimAfterSettings(); };
            settingsWindow.WelcomeTourRequested += ShowOnboarding;
            settingsWindow.SuspendHotkeys = SuspendAllHotkeys;
        }
        settingsWindow.Show();
        settingsWindow.Activate();
    }

    private OnboardingWindow? onboarding;

    /// <summary>The welcome tour (Onboarding.cs): one at a time; finishing it opens the palette.</summary>
    private void ShowOnboarding()
    {
        if (onboarding == null)
        {
            onboarding = new OnboardingWindow();
            onboarding.SuspendHotkeys = SuspendAllHotkeys;
            onboarding.Finished += () => palette?.ShowPalette(Mode.Root);
            onboarding.Closed += (_, _) => onboarding = null;
        }
        onboarding.Show();
        onboarding.Activate();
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
    private global::Windows.ApplicationModel.PackageCatalog? packages;
    private DispatcherTimer? rescan;

    /// <summary>Apps installed or removed while running show up without a restart. Nothing is polled: Windows tells us.
    /// Win32 installers add Start Menu shortcuts; Store (MSIX) apps live only in the AppsFolder and touch no folder (seen
    /// with QuickLook from the Store, 2026-12-02), so the package catalog is followed too. 5 seconds after the last change
    /// the apps are read again (AppCatalog keeps what didn't change, so ~5 ms) and the index is rebuilt only if they differ.</summary>
    private void WatchApps()
    {
        rescan = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => { rescan!.Stop(); palette?.RefreshAppsIfChanged(); }, Dispatcher);
        rescan.Stop();
        void Kick() => Dispatcher.BeginInvoke(() => { rescan.Stop(); rescan.Start(); });
        var roots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) };
        watchers = roots.Where(Directory.Exists).Select(root =>
        {
            var w = new FileSystemWatcher(root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
            // Only shortcuts and folders can change the apps: a temp file or desktop.ini wakes nothing.
            w.Created += (_, a) => { if (AppCatalog.Relevant(a.FullPath)) Kick(); };
            w.Deleted += (_, a) => { if (AppCatalog.Relevant(a.FullPath)) Kick(); };
            w.Renamed += (_, a) => { if (AppCatalog.Relevant(a.FullPath) || AppCatalog.Relevant(a.OldFullPath)) Kick(); };
            w.Changed += (_, a) => { if (AppCatalog.Relevant(a.FullPath) && !Directory.Exists(a.FullPath)) Kick(); }; // a shortcut rewritten in place
            w.Error += (_, _) => Kick(); // a burst overflowed the buffer: changes were lost, so look again
            w.EnableRaisingEvents = true;
            return w;
        }).ToArray();
        try
        {
            packages = global::Windows.ApplicationModel.PackageCatalog.OpenForCurrentUser();
            void Store() { AppCatalog.StoreChanged(); Kick(); } // the Store list is read again only now
            packages.PackageInstalling += (_, a) => { if (a.IsComplete) Store(); };
            packages.PackageUninstalling += (_, a) => { if (a.IsComplete) Store(); };
            packages.PackageUpdating += (_, a) => { if (a.IsComplete) Store(); }; // a new version may rename the app or add one
            AppCatalog.StoreWatched = true;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            packages = null; // the Store apps are then listed on every rebuild, as before
        }
    }

    /// <summary>betterpalette:// links (DeepLinks.cs), from a second launch or the command line.</summary>
    private void OpenLink(string link)
    {
        if (palette == null) return;
        if (McpOAuth.Handle(link)) return; // betterpalette://oauth/mcp?code=…: a remote MCP server's sign-in coming back
        if (Extensions.ExtensionOAuth.Handle(link)) return; // betterpalette://oauth?code=…: an extension's sign-in coming back
        switch (DeepLinks.Parse(link))
        {
            case ("open", _): palette.ShowPalette(Mode.Root); break;
            case ("search", var q): palette.ShowWithQuery(q); break;
            case ("mode", var id):
                if (Enum.GetValues<Mode>().FirstOrDefault(m => m is not (Mode.Root or Mode.Prompt or Mode.ScriptOutput) && m.Id() == id) is var mode && mode != Mode.Root) palette.ShowPalette(mode);
                else Hud.Show($"Unknown mode: {id}");
                break;
            case ("run", var action): palette.RunCommand(action); break;
            case ("settings", var page):
                OpenSettings();
                settingsWindow?.ShowPage(page switch { _ when page.StartsWith("extensions/", StringComparison.Ordinal) => "ext:" + page["extensions/".Length..], "palette" => "Palette", "clipboard" => "Clipboard", "quicklinks" => "Quicklinks", "keywords" => "Keywords", "commands" => "Commands", "snippets" => "Snippets", "windows" => "Windows", "extensions" => "Extensions", "ai" => "Ai", "import" => "Import", "privacy" => "Privacy", "about" => "About", _ => "General" });
                break;
            default: Hud.Show($"Unknown link: {link}"); break;
        }
    }

    private void Quit()
    {
        palette?.HidePalette();
        if (palette != null) palette.AllowClose = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Settings.RemoveTestFolder();
        keyHook.Dispose();
        screenZoom.Dispose(); // the screen goes back to 1× with us
        inhibit?.Dispose();
        expander.Dispose();
        AutoQuit.Shared.Dispose();
        McpHub.Shared.StopAll(); // the MCP servers Ask AI started end with us
        Extensions.ExtensionMenuBar.StopAll(); // and so does a menu-bar command's refresh, if one is mid-run
        if (Caffeinate.IsOn) Caffeinate.Toggle(); // the state ends with the thread anyway; be explicit
        foreach (var w in watchers) w.Dispose();
        tray?.Dispose();
        rates?.Dispose();
        crypto.Dispose();
        if (messages != null) ClipboardHistory.Shared.Stop(messages);
        ScriptWatcher.Stop();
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

    /// <summary>The 2026-10-01 round 3 ports: history, pins, favourites, Reset Ranking, fonts, Caffeinate, Quit All
    /// (listed, never run), Auto Quit, double-tap, image conversion, OCR and Ask AI (wire format only, no network).
    /// Expected values are in windows/README.md, checklist item 2.</summary>
    private void RoundThreeSelfTest(JsonObject report)
    {
        foreach (var (k, v) in palette!.TestHistoryAndPins()) report[k] = v;
        report["fonts:arial"] = palette.TestFonts("arial");
        report["fonts:count"] = FontCatalog.LoadNow().Count;

        // Caffeinate on, then off again (the PC is left as it was).
        report["caffeinate"] = $"{Caffeinate.Toggle()} {Caffeinate.Toggle()}";

        // Quit All: what it would close right now. Nothing is closed here.
        var windows = AppWindows.List();
        report["quitAll"] = $"{windows.Count} windows in {windows.Select(w => w.ExePath.ToLowerInvariant()).Distinct().Count()} apps: "
            + string.Join(", ", windows.Select(w => w.ExeName).Distinct(StringComparer.OrdinalIgnoreCase).Take(12));

        // Switch Windows: what it would list right now, by group (read only: nothing is focused or moved).
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var switchable = SwitchWindows.Sorted(SwitchWindows.Enumerate());
        report["switchWindows"] = $"{switchable.Count} windows in {sw.ElapsedMilliseconds} ms (desktop {switchable.Count(w => w.Group == 0)}, minimized {switchable.Count(w => w.Group == 1)}, "
            + $"other desktops {switchable.Count(w => w.Group == 2)}): " + string.Join(", ", SwitchWindows.Apps(switchable).Select(a => $"{a.Name} ×{a.Windows.Count}").Take(12));

        // Auto Quit's rule: idle past the limit and not in front.
        var now = DateTime.UtcNow;
        var rules = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) { [@"C:\A\a.exe"] = 30, [@"C:\B\b.exe"] = 5 };
        var last = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase) { [@"C:\A\a.exe"] = now.AddMinutes(-31), [@"C:\B\b.exe"] = now.AddMinutes(-2) };
        var due = AutoQuit.Due(rules, last, new[] { (@"C:\A\a.exe", false), (@"C:\B\b.exe", false), (@"C:\C\c.exe", false) }, now);
        var dueActive = AutoQuit.Due(rules, last, new[] { (@"c:\a\A.EXE", true) }, now);
        var macRules = new SettingsData { AutoQuit = new() { ["com.apple.Safari"] = 30, [@"C:\A\a.exe"] = 15 } };
        report["autoQuit"] = $"due [{string.Join(",", due)}] active [{string.Join(",", dueActive)}] windowsRules {AutoQuit.Rules(macRules).Count}";

        // Double-tap: synthetic key timings through the real detector (VK_LCONTROL 0xA2, VK_RMENU 0xA5, 'A' 0x41).
        bool Taps(DoubleTap.Mods key, params (uint Vk, bool Down, uint T)[] events)
        {
            var detector = new DoubleTap.Detector(key);
            bool fired = false;
            foreach (var (vk, down, t) in events) fired |= detector.Feed(vk, down, t);
            return fired;
        }
        report["doubleTap"] = string.Join(" ", new[]
        {
            Taps(DoubleTap.Mods.Control, (0xA2, true, 1000), (0xA2, false, 1100), (0xA2, true, 1200), (0xA2, false, 1290)),          // tap tap: fires
            Taps(DoubleTap.Mods.Control, (0xA2, true, 1000), (0xA2, true, 1030), (0xA2, false, 1100), (0xA2, true, 1200), (0xA2, false, 1300)), // auto-repeat down: still fires
            Taps(DoubleTap.Mods.Control, (0xA2, true, 1000), (0xA2, false, 1400), (0xA2, true, 1500), (0xA2, false, 1600)),          // held too long
            Taps(DoubleTap.Mods.Control, (0xA2, true, 1000), (0xA2, false, 1100), (0xA2, true, 1600), (0xA2, false, 1700)),          // taps too far apart
            Taps(DoubleTap.Mods.Control, (0xA2, true, 1000), (0xA2, false, 1100), (0x41, true, 1150), (0xA2, true, 1200), (0xA2, false, 1300)), // a key between
            Taps(DoubleTap.Mods.Control, (0xA2, true, 1000), (0xA5, true, 1001), (0xA5, false, 1050), (0xA2, false, 1051),
                 (0xA2, true, 1100), (0xA5, true, 1101), (0xA5, false, 1150), (0xA2, false, 1151)),                                     // AltGr (Ctrl+RAlt)
            Taps(DoubleTap.Mods.Alt, (0xA4, true, 1000), (0xA4, false, 1100), (0xA4, true, 1200), (0xA4, false, 1300)),              // Alt Alt
        }.Select(b => b ? "fire" : "-")) + $" | parse {DoubleTap.Parse("control")} {DoubleTap.Parse("option")} {DoubleTap.Parse("shift")} {DoubleTap.Parse("command")} {DoubleTap.Parse("")}";

        // Image conversion in a scratch folder: a 64×64 PNG with a transparent half.
        var dir = Path.Combine(Path.GetTempPath(), "bp-convert-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var src = Path.Combine(dir, "pic.png");
            var pixels = new byte[64 * 64 * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                bool left = (i / 4) % 64 < 32;
                pixels[i] = 0x00; pixels[i + 1] = 0x88; pixels[i + 2] = 0xFF; pixels[i + 3] = left ? (byte)0 : (byte)255; // BGRA: orange, left half transparent
            }
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, 64 * 4)));
            using (var f = File.Create(src)) png.Save(f);
            var jpg = ImageConvert.Convert(new[] { src }, ImageConvert.Target.Jpeg);
            var half = ImageConvert.Convert(new[] { src }, null, 0.5);
            var again = ImageConvert.Convert(new[] { src }, ImageConvert.Target.Jpeg);
            var tiff = ImageConvert.Convert(new[] { src }, ImageConvert.Target.Tiff);
            var bmp = ImageConvert.Convert(new[] { src }, ImageConvert.Target.Bmp);
            var names = jpg.Concat(half).Concat(again).Concat(tiff).Concat(bmp).Select(Path.GetFileName);
            // Width, and one pixel: the opaque (right) edge of the half-size PNG, the transparent (left) corner of the JPEG.
            string Probe(string file, bool rightEdge)
            {
                var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri(file), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
                var px = new byte[4];
                int x = rightEdge ? frame.PixelWidth - 1 : 0;
                new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(new System.Windows.Int32Rect(x, 0, 1, 1), px, 4, 0);
                bool white = px[0] >= 0xF0 && px[1] >= 0xF0 && px[2] >= 0xF0; // JPEG may round 255 down a little
                return $"{frame.PixelWidth}px " + (white && !rightEdge ? "white" : $"#{px[2]:X2}{px[1]:X2}{px[0]:X2}");
            }
            report["convert"] = string.Join(",", names) + $" | half {(half.Count > 0 ? Probe(half[0], true) : "-")} | jpg corner {(jpg.Count > 0 ? Probe(jpg[0], false) : "-")}";
            report["imageActions"] = string.Join(", ", palette.TestImageActions(src));
            report["imageActions:jpg"] = string.Join(", ", palette.TestImageActions(Path.Combine(dir, "pic.jpg")));
        }
        catch (Exception e) when (e is IOException or NotSupportedException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            report["convert"] = "failed: " + e.Message;
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }

        // OCR: render a line of text, then read it back through Windows.Media.Ocr.
        report["ocr"] = SelfTestOcr();

        // Ask AI: the Mac's wire formats (no network), the fallback row and hint, the chat pane, the DPAPI key store.
        foreach (var p in new[] { "ollama", "openai", "anthropic" })
        {
            var (url, headers, body) = AiChat.Request(p, AiProviders.DefaultBaseUrl(p) + "/", AiProviders.DefaultModel(p), "SYS", new[] { ("user", "hi") }, "test-key");
            report["ai:" + p] = $"{url} [{string.Join(",", headers.Select(h => h.Name))}] {body.ToJsonString()}";
        }
        report["ai:parse"] = string.Join("|", new[]
        {
            AiChat.Parse("{\"message\":{\"role\":\"assistant\",\"content\":\"Hel\"},\"done\":false}", "ollama"),
            AiChat.Parse("data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"lo\"}}]}", "openai"),
            AiChat.Parse("data: [DONE]", "openai"),
            AiChat.Parse("data: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\" world\"}}", "anthropic"),
            AiChat.Parse("event: content_block_delta", "anthropic"),
            AiChat.Parse("data: {\"type\":\"message_start\",\"message\":{}}", "anthropic"),
        }.Select(x => x ?? "null"));
        var withAi = Settings.Data.Clone();
        withAi.AiProvider = "ollama";
        Settings.Update(withAi);
        report["askAi:notepad"] = palette.TestAskAi("notepad");
        report["actions:ai"] = palette.TestChatRender();
        var noAi = Settings.Data.Clone();
        noAi.AiProvider = "none";
        Settings.Update(noAi);
        try
        {
            SecretStore.Set("bp-selftest", "s3cret-value");
            bool roundtrip = SecretStore.Get("bp-selftest") == "s3cret-value";
            var raw = File.ReadAllBytes(Path.Combine(Settings.LocalDirectory, "secrets.dat"));
            bool sealedOk = !System.Text.Encoding.UTF8.GetString(raw).Contains("s3cret", StringComparison.Ordinal);
            SecretStore.Set("bp-selftest", null);
            report["secrets"] = $"roundtrip {roundtrip}, sealed {sealedOk}, removed {!SecretStore.Has("bp-selftest")}";
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            report["secrets"] = "failed: " + e.Message;
        }
    }

    /// <summary>"BetterPalette 2026" drawn black on white, OCR'd: "lang: text", or why not.</summary>
    private static string SelfTestOcr()
    {
        try
        {
            var visual = new System.Windows.Media.DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, 640, 120));
                var text = new System.Windows.Media.FormattedText("BetterPalette 2026", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new System.Windows.Media.Typeface("Segoe UI"), 56, System.Windows.Media.Brushes.Black, 1.0);
                dc.DrawText(text, new Point(24, 22));
            }
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(640, 120, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            var bytes = ms.ToArray();
            // Off the UI thread (no SynchronizationContext there), so waiting here can't deadlock.
            var task = Task.Run(() => Ocr.RecognizeAsync(bytes));
            if (!task.Wait(TimeSpan.FromSeconds(30))) return "timed out";
            return $"{Task.Run(Ocr.EngineLanguage).Result}: {task.Result.Replace('\n', ' ')}";
        }
        catch (AggregateException e) when (e.GetBaseException() is Ocr.UnavailableException)
        {
            return "unavailable (no OCR language installed)";
        }
        catch (Exception e)
        {
            return $"failed: {e.GetBaseException().GetType().Name}: {e.GetBaseException().Message}";
        }
    }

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
                ["doubleTap"] = d.DoubleTap, ["aiProvider"] = d.AiProvider, ["aiBaseURL"] = d.AiBaseUrl, ["aiModel"] = d.AiModel,
                ["favorites"] = d.Favorites.Count, ["queryPins"] = d.QueryPins.Count, ["autoQuit"] = d.AutoQuit.Count,
                ["keywords:ai"] = string.Join(",", d.Keywords.GetValueOrDefault("ai") ?? new()),
            };
            // The Mac's JSON key names for the new settings (macos/Sources/Settings.swift).
            report["settingsKeys"] = string.Join(",", (JsonSerializer.SerializeToNode(d, Settings.Json) as JsonObject)!
                .Select(p => p.Key).Where(k => k is "queryPins" or "favorites" or "doubleTap" or "autoQuit" or "aiProvider" or "aiBaseURL" or "aiModel"));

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
                    ["folder"] = (byName?.Action == folder.Action ? "indexed " : "missing ") + folder.Target() + $" [{byName?.Subtitle}]",
                    ["tag"] = byTag?.Action == folder.Action ? "found" : "missing",
                    ["typed"] = typed == null ? "-" : $"{typed.Title} → {withArg.Target("hello world")}",
                    ["isFile"] = $"{new Quicklink { Url = @"C:\Projects" }.IsFile} {new Quicklink { Url = @"%USERPROFILE%\Downloads" }.IsFile} {new Quicklink { Url = "notion://x" }.IsFile}",
                };
                RoundThreeSelfTest(report);
                report["checks"] = SelfTestChecks.Run(palette, report);
                report["checkNotes"] = SelfTestChecks.Notes;
                report["backdrop"] = Dwm.SupportsBackdrop;
                report["os"] = Environment.OSVersion.VersionString;
                File.WriteAllText(output, report.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                Shutdown();
            });
        });
    }
}
