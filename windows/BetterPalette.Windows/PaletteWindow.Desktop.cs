// The desktop modes (PARITY items 16-20), ported from macos/Sources/Palette.swift: Search Menu Items (`m`, `menu`) with
// per-app pins, Search Screenshots, Change Display Resolution with presets, Uninstall (Ctrl+K on an app), CPU and
// memory pills on app rows, dragging a file or app out of the palette, dropping files on it, and Explorer's context
// menu on Ctrl+M (the Mac's ⌘M). The work is in MenuItems.cs, Screenshots.cs, DisplayModes.cs, Uninstaller.cs,
// AppStats.cs and Native/ShellContextMenu.cs; this file turns it into rows and actions. Same class as
// PaletteWindow.xaml.cs, split only to keep files readable.
//
// Shortcuts, the Mac's with Ctrl for ⌘: menu items ↵ run, Ctrl+Shift+P pin (⌘⇧P); displays ↵ switch or load a preset,
// Ctrl+S save the current resolutions as a preset (⌘S), Ctrl+D delete a preset (⌘D); Ctrl+M the context menu (⌘M).

using System.Globalization;
using System.Windows;
using System.Windows.Input;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    private const string GlyphMenu = "\uE700", GlyphScreenshot = "\uE722", GlyphDisplay = "\uE7F4", GlyphPreset = "\uE8A9",
        GlyphCurrent = "\uE73E", GlyphUninstall = "\uE74D", GlyphChecked = "\uE73A", GlyphUnchecked = "\uE739";

    // ---- Hooks from PaletteWindow.xaml.cs ------------------------------------------------------------

    /// <summary>Once, from the constructor: drag and drop, and the pills' updates.</summary>
    private void WireDesktop()
    {
        Results.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnDragDown), handledEventsToo: true);
        Results.PreviewMouseMove += OnDragMove;
        AllowDrop = true;
        // Tunnelling, so a drop on the search field (which only takes text) lands here too.
        PreviewDragOver += OnDragOverPalette;
        PreviewDragEnter += OnDragOverPalette;
        PreviewDrop += OnDropOnPalette;
        AppStats.Shared.Updated += () => { if ((shown || statsForSnapshot) && Mode is Mode.Root or Mode.Running) ApplyStatBadges(); };
    }

    /// <summary>Entering a mode (before its first Refresh): start what it reads in the background.</summary>
    private void OnEnterDesktop(Mode next)
    {
        droppedFiles = null;
        if (next != Mode.Uninstall) uninstall = null;
        switch (next)
        {
            case Mode.Menu: StartMenuLoad(); break;
            case Mode.Screenshots: Screenshots.Shared.Refresh(Dispatcher, () => { if (Mode == Mode.Screenshots) RefreshKeepingSelection(); }); break;
            case Mode.Displays: LoadDisplays(); break;
        }
    }

    /// <summary>The palette came on screen (`kept`: reopened in the same mode): pills start sampling; a kept mode that
    /// reads the app in front or the folder reads again.</summary>
    private void DesktopShown(bool kept)
    {
        if (Settings.Data.AppStats) AppStats.Shared.Start(Dispatcher, () => Mode is Mode.Root or Mode.Running && hits.Any(h => h.Kind == Kind.App));
        frontApp = default;
        if (!kept) return;
        if (Mode is Mode.Menu or Mode.Screenshots or Mode.Displays) { OnEnterDesktop(Mode); Refresh(keepSelection: true); }
    }

    private void DesktopHidden()
    {
        AppStats.Shared.Stop();
        dragStart = null;
    }

    private string DesktopFooter() => Mode switch
    {
        Mode.Menu => menuLoading ? "Reading menus…" : menuSet is { Commands.Count: > 0 } set ? $"{set.AppName} · {set.Commands.Count} menu item{(set.Commands.Count == 1 ? "" : "s")}" : "",
        Mode.Screenshots => Screenshots.Shared.OcrUnavailable ? $"{Screenshots.Shared.Shots.Count} screenshots · no OCR language: names and dates only"
            : Screenshots.Shared.Pending is > 0 and var n ? $"Reading text in {n} screenshot{(n == 1 ? "" : "s")}…" : $"{Screenshots.Shared.Shots.Count} screenshots",
        Mode.Displays => displaysLoaded ? $"{displays.Count} display{(displays.Count == 1 ? "" : "s")}" : "Reading displays…",
        Mode.Uninstall => "Nothing is deleted: leftovers go to the Recycle Bin",
        _ => "",
    };

    private void RefreshDesktop()
    {
        switch (Mode)
        {
            case Mode.Menu: RefreshMenu(); break;
            case Mode.Screenshots: RefreshScreenshots(); break;
            case Mode.Displays: RefreshDisplays(); break;
            case Mode.Uninstall: RefreshUninstall(); break;
        }
    }

    private List<PaletteAction> DesktopModeActions() => Mode switch
    {
        Mode.Menu => MenuActions(),
        Mode.Displays => DisplayActions(),
        Mode.Uninstall => UninstallActions(),
        _ => new(),
    };

    /// <summary>↵ on a root row the desktop features own (a pinned menu item on the empty search). True when handled.</summary>
    private bool OpenDesktop(Hit hit)
    {
        if (hit.Action == "uninstall:pending" && pendingUninstall is { } pending)
        {
            Enter(Mode.Uninstall);
            uninstall = pending;
            ModeChipText.Text = $"Uninstall {pending.Name}";
            Refresh();
            Select(pending.Entry != null ? 1 : 0); // the leftovers' row: the uninstaller has run
            SelectionChanged();
            return true;
        }
        if (!hit.Action.StartsWith("menupin:", StringComparison.Ordinal)) return false;
        RunPinnedMenuItem(hit.Action[8..]);
        return true;
    }

    /// <summary>The empty search's rows from these features: pinned menu items of the app in front, and the leftovers of an
    /// app whose uninstaller was started (until they're recycled).</summary>
    private IEnumerable<Hit> DesktopGlance()
    {
        foreach (var h in MenuPinGlance()) yield return h;
        if (pendingUninstall is { } p && p.Items.Any(i => i.Checked))
            yield return new Hit(Kind.Command, $"Move {p.Name}'s Leftovers to the Recycle Bin…", "after its uninstaller", "uninstall:pending") { Detail = "Uninstall" };
    }

    /// <summary>Actions added to any list: Uninstall… on apps, the context menu on files and apps, Copy Text on screenshots.</summary>
    private void AddDesktopActions(List<PaletteAction> list)
    {
        var hit = SelectedHit;
        if (Mode == Mode.Root && hit is { Kind: Kind.App } app)
        {
            bool store = app.Action.StartsWith(Providers.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase);
            var exe = store ? "" : AppExe(app);
            if (store || Uninstaller.CanUninstall(exe)) list.Add(new($"Uninstall {app.Title}…", "", () => StartUninstall(app)));
        }
        if (Mode == Mode.Screenshots && hit is { Kind: Kind.File } shot && Screenshots.Shared.TextOf(shot.Action) is { Length: > 0 } read)
        {
            list.Add(new("Copy Text in Screenshot", "", () => Copy(read, "Copied the text in the screenshot")));
        }
        if (SelectedFilePath() != null && Mode != Mode.Uninstall) list.Add(new("Show Context Menu…", "Ctrl+M", ShowShellMenu));
    }

    /// <summary>The exe behind an app row: itself, or the Start Menu shortcut's target (resolved with the index).</summary>
    private string AppExe(Hit app) =>
        app.Action.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app.Action : appTargets.GetValueOrDefault(app.Action) ?? "";

    // ---- Search Menu Items ------------------------------------------------------------------------------

    private MenuSet? menuSet;
    private bool menuLoading;
    private int menuGeneration;
    private List<MenuCommand> menuShown = new();
    /// <summary>The self-test's (and --snapshot's) made-up menus: used instead of reading a real window.</summary>
    private MenuSet? testMenus;
    /// <summary>The app in front, for the pinned menu items on the empty search (looked up once per opening).</summary>
    private (IntPtr Window, string Key, string Name) frontApp;

    private void StartMenuLoad()
    {
        int generation = ++menuGeneration;
        if (testMenus != null) { menuSet = testMenus; menuLoading = false; return; }
        menuSet = null;
        menuLoading = true;
        var window = previousForeground;
        Task.Run(() => MenuItems.Load(window)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (generation != menuGeneration) return;
            menuLoading = false;
            // UI Automation opens each menu to read it, and a WPF app activates itself for that (seen with --verify-live):
            // the palette stayed up meanwhile, and takes the keys back now.
            if (shown && !IsActive && Mode == Mode.Menu) { Win32.ForceForeground(hwnd); Activate(); }            menuSet = t.IsCompletedSuccessfully ? t.Result : new MenuSet(window, PreviousAppName() ?? "the app", "", "", new(), "Couldn't read the menus");
            if (Mode == Mode.Menu) RefreshKeepingSelection();
        }), TaskScheduler.Default);
    }

    private static List<string> MenuPinsFor(string appKey) =>
        appKey.Length == 0 ? new() : Settings.Data.MenuPins.FirstOrDefault(p => string.Equals(p.Key, appKey, StringComparison.OrdinalIgnoreCase)).Value ?? new();

    private void RefreshMenu()
    {
        var appName = menuSet?.AppName ?? PreviousAppName() ?? "the app";
        hits = new();
        menuShown = new();
        if (menuLoading) { rows = new() { new Row { Title = $"Reading {appName}'s menus…", Glyph = GlyphMenu } }; return; }
        if (menuSet is not { Commands.Count: > 0 } set)
        {
            rows = new() { new Row { Title = menuSet?.Problem ?? $"{appName} has no menus to search", Subtitle = "Open the palette over an app with a menu bar", Glyph = GlyphMenu } };
            return;
        }
        var pins = MenuPinsFor(set.AppKey);
        var found = MenuItems.Search(set.Commands, Query);
        if (Query.Trim().Length == 0 && found.Count > 300) found = found.Take(300).ToList();
        menuShown = MenuItems.PinnedFirst(found, pins);
        hits = menuShown.Select(m => new Hit(Kind.Command, m.Title, m.Path, "menu:" + m.Path)).ToList();
        rows = new List<Row>(menuShown.Count);
        bool? lastPinned = null;
        var exe = set.ExePath;
        foreach (var m in menuShown)
        {
            bool pinned = pins.Contains(m.Path);
            var row = new Row
            {
                Title = m.Title, Subtitle = m.Parent, Accessory = m.Shortcut, Glyph = GlyphMenu,
                LazyIcon = exe.Length > 0 ? r => icons?.Request(exe, r) : null,
            };
            if (pins.Count > 0 && pinned != lastPinned) { row.Section = pinned ? "Pinned" : $"{set.AppName} Menus"; lastPinned = pinned; }
            rows.Add(row);
        }
        if (rows.Count == 0) rows.Add(new Row { Title = "No menu items match", Glyph = GlyphMenu });
    }

    private List<PaletteAction> MenuActions()
    {
        int i = Results.SelectedIndex;
        if (menuSet is not { } set || i < 0 || i >= menuShown.Count) return new();
        var m = menuShown[i];
        var list = new List<PaletteAction>
        {
            new($"Run “{m.Title}”" + (m.Shortcut.Length > 0 ? $"  ({m.Shortcut})" : ""), "↵", () => RunMenuCommand(set.Window, m)),
        };
        if (set.AppKey.Length > 0)
        {
            bool pinned = MenuPinsFor(set.AppKey).Contains(m.Path);
            list.Add(new(pinned ? "Unpin" : $"Pin to Top for {set.AppName}", "Ctrl+Shift+P", () =>
            {
                var next = Settings.Data.Clone();
                var key = next.MenuPins.Keys.FirstOrDefault(k => string.Equals(k, set.AppKey, StringComparison.OrdinalIgnoreCase)) ?? set.AppKey;
                var pins = next.MenuPins.GetValueOrDefault(key) ?? new();
                if (pinned) pins.Remove(m.Path); else if (!pins.Contains(m.Path)) pins.Add(m.Path);
                if (pins.Count == 0) next.MenuPins.Remove(key); else next.MenuPins[key] = pins;
                Settings.Update(next);
                Hud.Show(pinned ? "Unpinned" : $"Pinned: first here, and on the empty search while {set.AppName} is in front");
                Refresh(keepSelection: true);
            }));
        }
        list.Add(new("Copy Menu Path", "", () => Copy(m.Path)));
        return list;
    }

    /// <summary>Leaves the palette (so the app is in front again), then runs it off the UI thread.</summary>
    private void RunMenuCommand(IntPtr window, MenuCommand m)
    {
        HidePalette();
        Task.Run(async () =>
        {
            if (m.ViaAutomation) await Task.Delay(150).ConfigureAwait(false); // the app's window takes the foreground back first
            return MenuItems.Run(window, m);
        }).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            var problem = t.IsCompletedSuccessfully ? t.Result : "Couldn't run that menu item";
            if (problem != null) Hud.Show(problem);
        }), TaskScheduler.Default);
    }

    /// <summary>A pin from the empty search: the menus change, so they're read again now, then the item is run.</summary>
    private void RunPinnedMenuItem(string path)
    {
        var window = previousForeground;
        HidePalette();
        Task.Run(async () =>
        {
            var set = await MenuItems.Load(window).ConfigureAwait(false);
            var command = set.Commands.FirstOrDefault(c => c.Path == path);
            return command == null ? $"“{path}” isn't in {set.AppName}'s menus right now" : MenuItems.Run(window, command);
        }).ContinueWith(t => Dispatcher.BeginInvoke(() => { if (!t.IsCompletedSuccessfully || t.Result != null) Hud.Show(t.IsCompletedSuccessfully ? t.Result! : "Couldn't run that menu item"); }), TaskScheduler.Default);
    }

    /// <summary>The empty search's "commands for this app": up to six pinned menu items of the app in front, under its name.</summary>
    private IEnumerable<Hit> MenuPinGlance()
    {
        if (Settings.Data.MenuPins.Count == 0 || previousForeground == IntPtr.Zero) yield break;
        if (frontApp.Window != previousForeground)
        {
            var (key, name, _) = MenuItems.AppOf(previousForeground);
            frontApp = (previousForeground, key, name);
        }
        foreach (var path in MenuPinsFor(frontApp.Key).Take(6))
        {
            var title = path.Split(MenuItems.Separator).Last();
            yield return new Hit(Kind.Command, title, path, "menupin:" + path) { Detail = frontApp.Name };
        }
    }

    // ---- Search Screenshots -----------------------------------------------------------------------------

    private void RefreshScreenshots()
    {
        var s = Screenshots.Shared;
        var shots = s.Search(Query);
        hits = shots.Select(x => new Hit(Kind.File, x.Name, x.Modified.ToLocalTime().ToString("g", CultureInfo.CurrentCulture), x.Path)).ToList();
        int px = Math.Max(32, IconPixels() * 2);
        rows = shots.Select(x =>
        {
            var path = x.Path;
            return new Row { Title = x.Name, Accessory = Relative(x.Modified), Glyph = GlyphImage, LazyIcon = r => Screenshots.Thumbnail(path, px, r) };
        }).ToList();
        if (rows.Count == 0)
        {
            var title = !s.Scanned ? "Reading the Screenshots folder…" : s.Shots.Count == 0 ? $"No screenshots in {FileSearch.Tilde(Screenshots.Folder)}" : "No screenshots match";
            rows.Add(new Row { Title = title, Subtitle = s.Pending > 0 ? $"reading text in {s.Pending} more…" : "", Glyph = GlyphScreenshot });
        }
    }

    /// <summary>The file preview (thumbnail, Kind, Size, Modified, Where), plus whether its text has been read.</summary>
    private void ShowScreenshotDetail()
    {
        var path = SelectedHit is { Kind: Kind.File } f ? f.Action : null;
        ShowFileDetail(path);
        if (path == null || InfoRows.ItemsSource is not List<InfoRow> meta) return;
        var text = Screenshots.Shared.TextOf(path);
        var value = Screenshots.Shared.OcrUnavailable ? "No OCR language installed"
            : text == null ? "Reading…"
            : text.Length == 0 ? "None found"
            : $"{text.Split('\n').Length:N0} line{(text.Contains('\n') ? "s" : "")} (Ctrl+K copies it)";
        meta.Insert(Math.Max(0, meta.Count - 1), new InfoRow("Text", value));
        InfoRows.ItemsSource = null;
        InfoRows.ItemsSource = meta;
    }

    // ---- Change Display Resolution ----------------------------------------------------------------------

    private List<DisplayDevice> displays = new();
    private List<DisplayOption> displayOptions = new();
    private bool displaysLoaded;
    private int displayGeneration;
    private (List<DisplayDevice>, List<DisplayOption>)? testDisplays;

    private void LoadDisplays()
    {
        int generation = ++displayGeneration;
        if (testDisplays is { } fake) { (displays, displayOptions) = fake; displaysLoaded = true; return; }
        displaysLoaded = false;
        Task.Run(DisplayModes.Options).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (generation != displayGeneration) return;
            (displays, displayOptions) = t.IsCompletedSuccessfully ? t.Result : (new(), new());
            displaysLoaded = true;
            if (Mode == Mode.Displays) RefreshKeepingSelection();
        }), TaskScheduler.Default);
    }

    private void RefreshDisplays()
    {
        if (!displaysLoaded) { hits = new(); rows = new() { new Row { Title = "Reading displays…", Glyph = GlyphDisplay } }; return; }
        var q = Query.Trim();
        var presets = Settings.Data.DisplayPresets.Keys.Order(StringComparer.CurrentCultureIgnoreCase)
            .Where(n => q.Length == 0 || n.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        var options = displayOptions.Select((o, i) => (o, i))
            .Where(x => q.Length == 0 || (x.o.Label + " " + x.o.Detail).Contains(q, StringComparison.CurrentCultureIgnoreCase)
                        || (x.o.Width + "x" + x.o.Height).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        hits = presets.Select(n => new Hit(Kind.Command, n, "Preset", "displaypreset:" + n))
            .Concat(options.Select(x => new Hit(Kind.Command, x.o.Label, x.o.Detail, "display:" + x.i))).ToList();
        rows = new List<Row>(hits.Count);
        foreach (var n in presets)
        {
            rows.Add(new Row { Title = n, Subtitle = DisplayModes.Describe(Settings.Data.DisplayPresets[n], displays), Accessory = "Preset", Glyph = GlyphPreset, Section = rows.Count == 0 ? "Presets" : null });
        }
        string? lastDisplay = null;
        foreach (var (o, _) in options)
        {
            var row = new Row
            {
                Title = o.Label,
                Subtitle = o.Detail[o.DisplayName.Length..].TrimStart(' ', '·'),
                Accessory = o.IsCurrent ? "Current" : "",
                Glyph = o.IsCurrent ? GlyphCurrent : GlyphDisplay,
            };
            if (o.DisplayName != lastDisplay) { row.Section = o.DisplayName; lastDisplay = o.DisplayName; }
            rows.Add(row);
        }
        if (rows.Count == 0) rows.Add(new Row { Title = displayOptions.Count == 0 ? "No display modes to list" : "No resolutions match", Glyph = GlyphDisplay });
    }

    private List<PaletteAction> DisplayActions()
    {
        var list = new List<PaletteAction>();
        if (SelectedHit is { } hit)
        {
            if (hit.Action.StartsWith("display:", StringComparison.Ordinal) && int.TryParse(hit.Action.AsSpan(8), out int i) && i >= 0 && i < displayOptions.Count)
            {
                var o = displayOptions[i];
                list.Add(new($"Switch to {o.Label}", "↵", () => ApplyDisplays(new List<(string, DisplayModeSpec)> { (o.Device, o.Spec) }, $"{o.DisplayName}: {o.Label}")));
            }
            else if (hit.Action.StartsWith("displaypreset:", StringComparison.Ordinal))
            {
                var name = hit.Title;
                list.Add(new($"Load Preset “{name}”", "↵", () =>
                {
                    if (Settings.Data.DisplayPresets.GetValueOrDefault(name) is not { } preset) return;
                    var changes = DisplayModes.Changes(preset, displays);
                    if (changes.Count == 0) { HidePalette(); Hud.Show("Those displays aren't connected"); return; }
                    ApplyDisplays(changes, "Display Preset Loaded");
                }));
                list.Add(new("Delete Preset", "Ctrl+D", () =>
                {
                    var next = Settings.Data.Clone();
                    next.DisplayPresets.Remove(name);
                    Settings.Update(next);
                    Refresh(keepSelection: true);
                }));
            }
        }
        if (displays.Count > 0)
        {
            var current = DisplayModes.PresetOf(displays);
            list.Add(new("Save Current Resolutions as Preset…", "Ctrl+S", () => Ask("Preset name", "", null, name =>
            {
                if (name.Length == 0) return;
                var next = Settings.Data.Clone();
                next.DisplayPresets[name] = current;
                Settings.Update(next);
                Hud.Show($"Saved display preset “{name}”");
            })));
        }
        return list;
    }

    /// <summary>Leaves the palette, switches off the UI thread (a mode change takes a moment), then asks to keep it.</summary>
    private void ApplyDisplays(List<(string Device, DisplayModeSpec Spec)> changes, string done)
    {
        var before = changes.Select(c => (c.Device, displays.FirstOrDefault(d => d.Device == c.Device)?.Current)).Where(x => x.Current != null).Select(x => (x.Device, x.Current!)).ToList();
        HidePalette();
        Task.Run(() => DisplayModes.Apply(changes)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            displaysLoaded = false;
            var (changed, problem) = t.IsCompletedSuccessfully ? t.Result : (0, "Couldn't change the display settings");
            if (changed == 0) { Hud.Show(problem ?? "Nothing changed"); return; }
            DisplayModes.ConfirmOrRevert(before, kept => Hud.Show(kept ? done : "Display settings put back"));
        }), TaskScheduler.Default);
    }

    // ---- Uninstall --------------------------------------------------------------------------------------

    private sealed class UninstallState
    {
        public string Name { get; init; } = "";
        public string Exe { get; init; } = "";
        public string Action { get; init; } = "";
        public UninstallEntry? Entry { get; set; }
        public List<LeftoverItem> Items { get; set; } = new();
        public bool Loading { get; set; } = true;
    }

    private UninstallState? uninstall;
    /// <summary>An app whose uninstaller was started: its leftovers wait on the empty search.</summary>
    private UninstallState? pendingUninstall;

    /// <summary>Store apps: Settings → Apps. Others: the app's uninstaller and its leftovers, found in the background.</summary>
    private void StartUninstall(Hit app)
    {
        if (app.Action.StartsWith(Providers.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            HidePalette();
            ShellOpen("ms-settings:appsfeatures");
            Hud.Show($"Uninstall {app.Title} from Installed apps (… next to it)");
            return;
        }
        var state = new UninstallState { Name = app.Title, Exe = AppExe(app), Action = app.Action };
        Enter(Mode.Uninstall);
        uninstall = state;
        ModeChipText.Text = $"Uninstall {app.Title}";
        Refresh();
        Task.Run(() =>
        {
            var entry = Uninstaller.Find(state.Name, new[] { state.Action, state.Exe }, Uninstaller.Entries());
            return (entry, Uninstaller.Leftovers(state.Name, state.Exe, entry));
        }).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            state.Loading = false;
            if (t.IsCompletedSuccessfully) (state.Entry, state.Items) = t.Result;
            if (uninstall == state && Mode == Mode.Uninstall) Refresh(keepSelection: true);
            MeasureLeftovers(state);
        }), TaskScheduler.Default);
    }

    private void MeasureLeftovers(UninstallState state)
    {
        var items = state.Items.ToList();
        if (items.Count == 0) return;
        Task.Run(() => items.Select(i => Uninstaller.Size(i.Path)).ToList()).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (!t.IsCompletedSuccessfully) return;
            for (int i = 0; i < items.Count; i++) items[i].Size = t.Result[i];
            if (uninstall == state && Mode == Mode.Uninstall) Refresh(keepSelection: true);
        }), TaskScheduler.Default);
    }

    private void RefreshUninstall()
    {
        hits = new();
        rows = new();
        if (uninstall is not { } u) return;
        if (u.Loading)
        {
            rows.Add(new Row { Title = $"Looking for {u.Name}'s uninstaller…", Glyph = GlyphUninstall });
            return;
        }
        if (u.Entry is { } entry)
        {
            hits.Add(new Hit(Kind.Command, $"Run {entry.DisplayName}'s Uninstaller…", FileSearch.Tilde(Uninstaller.Command(entry).File), "uninstall:run"));
            rows.Add(new Row { Title = hits[^1].Title, Subtitle = hits[^1].Subtitle, Accessory = "↵", Glyph = GlyphUninstall });
        }
        else
        {
            hits.Add(new Hit(Kind.Command, "Open Installed Apps in Settings", $"No uninstaller registered for {u.Name}", "uninstall:settings"));
            rows.Add(new Row { Title = hits[^1].Title, Subtitle = hits[^1].Subtitle, Accessory = "↵", Glyph = GlyphSetting });
        }
        if (u.Items.Count == 0) return;
        var checkedItems = u.Items.Where(i => i.Checked).ToList();
        bool measuring = u.Items.Any(i => i.Size < 0);
        hits.Add(new Hit(Kind.Command, $"Move {checkedItems.Count} Leftover{(checkedItems.Count == 1 ? "" : "s")} to the Recycle Bin…",
            measuring ? "measuring…" : Bytes(checkedItems.Sum(i => Math.Max(0, i.Size))), "uninstall:go"));
        rows.Add(new Row { Title = hits[^1].Title, Subtitle = hits[^1].Subtitle, Accessory = "↵", Glyph = GlyphUninstall });
        for (int i = 0; i < u.Items.Count; i++)
        {
            var item = u.Items[i];
            var path = item.Path;
            hits.Add(new Hit(Kind.Command, Path.GetFileName(path), FileSearch.Tilde(Path.GetDirectoryName(path) ?? ""), "uninstall:" + i));
            rows.Add(new Row
            {
                Title = hits[^1].Title, Subtitle = hits[^1].Subtitle,
                Accessory = (item.Checked ? "☑  " : "☐  ") + (item.Size >= 0 ? Bytes(item.Size) : "…"),
                Glyph = item.Checked ? GlyphChecked : GlyphUnchecked,
                LazyIcon = r => icons?.Request(path, r),
                Section = i == 0 ? $"{u.Name}'s leftovers · ↵ includes or leaves out one" : null,
            });
        }
    }

    private List<PaletteAction> UninstallActions()
    {
        if (uninstall is not { Loading: false } u || SelectedHit is not { } hit) return new();
        switch (hit.Action)
        {
            case "uninstall:run" when u.Entry is { } entry:
                return new() { new("Run Uninstaller…", "↵", () =>
                {
                    var answer = MessageBox.Show($"Run {entry.DisplayName}'s own uninstaller?\n\n{Uninstaller.Command(entry).File}", "BetterPalette",
                        MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                    if (answer != MessageBoxResult.OK) return;
                    HidePalette();
                    if (Uninstaller.Run(entry) is { } problem) { Hud.Show(problem); return; }
                    if (u.Items.Count > 0) pendingUninstall = u;
                    Hud.Show(u.Items.Count > 0 ? $"When it's done, the empty search offers {u.Name}'s leftovers" : $"Uninstalling {entry.DisplayName}");
                }) };
            case "uninstall:settings":
                return new() { new("Open Installed Apps", "↵", () => { HidePalette(); ShellOpen("ms-settings:appsfeatures"); }) };
            case "uninstall:go":
                return new() { new("Move to the Recycle Bin…", "↵", () => RecycleLeftovers(u)) };
            default:
                if (!hit.Action.StartsWith("uninstall:", StringComparison.Ordinal) || !int.TryParse(hit.Action.AsSpan(10), out int i) || i < 0 || i >= u.Items.Count) return new();
                var item = u.Items[i];
                return new()
                {
                    new(item.Checked ? "Leave Out" : "Include", "↵", () => { item.Checked = !item.Checked; Refresh(keepSelection: true); }),
                    new("Show in Explorer", "Ctrl+↵", () => { HidePalette(); ShowInExplorer(item.Path); }),
                };
        }
    }

    private void RecycleLeftovers(UninstallState u)
    {
        var paths = u.Items.Where(i => i.Checked).Select(i => i.Path).ToList();
        if (paths.Count == 0) { Hud.Show("Nothing checked"); return; }
        var answer = MessageBox.Show($"Move {paths.Count} item{(paths.Count == 1 ? "" : "s")} to the Recycle Bin?\n\n{string.Join("\n", paths.Take(8).Select(FileSearch.Tilde))}{(paths.Count > 8 ? "\n…" : "")}",
            "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK) return;
        HidePalette();
        Uninstaller.Recycle(paths, IntPtr.Zero, (moved, problem) => Dispatcher.BeginInvoke(() =>
        {
            Hud.Show(problem ?? $"Moved {moved} item{(moved == 1 ? "" : "s")} of {u.Name} to the Recycle Bin");
            if (problem == null && pendingUninstall == u) pendingUninstall = null;
            ReloadIndexes();
        }));
    }

    // ---- CPU and memory pills ---------------------------------------------------------------------------

    /// <summary>"CPU 1.2%", "Mem 312 MB" on app rows (root search) and Running Applications, while sampling.</summary>
    private IReadOnlyList<string>? StatBadges(Hit hit)
    {
        if (!Settings.Data.AppStats || !AppStats.Shared.Running) return null;
        string exe = hit.Kind == Kind.App ? AppExe(hit)
            : hit.Action.StartsWith("run:", StringComparison.Ordinal) && !hit.Action.StartsWith("run:winid:", StringComparison.Ordinal) ? hit.Action[4..] : "";
        return exe.Length > 0 && AppStats.Shared.For(exe) is { } stat ? AppStats.Badges(stat) : null;
    }

    /// <summary>Sets (or updates in place) the pills on the rows on display; only drawn rows repaint.</summary>
    private void ApplyStatBadges()
    {
        if (Mode is not (Mode.Root or Mode.Running) || hits.Count != rows.Count) return;
        for (int i = 0; i < hits.Count; i++)
        {
            if (rows[i].Card != null) continue;
            rows[i].Badges = StatBadges(hits[i]);
        }
    }

    // ---- Context menu (Ctrl+M) --------------------------------------------------------------------------

    /// <summary>The file behind the selection: an app (its shortcut or exe), a file, a screenshot, a running app's exe, a copied file.</summary>
    private string? SelectedFilePath()
    {
        if (SelectedClip is { Kind: ClipKind.File } c) return c.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (SelectedHit is not { } hit) return null;
        if (hit.Kind is Kind.App or Kind.File && !hit.Action.StartsWith(Providers.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase)
            && Path.IsPathFullyQualified(hit.Action)) return hit.Action;
        if (Mode == Mode.Running && hit.Action.StartsWith("run:", StringComparison.Ordinal) && Path.IsPathFullyQualified(hit.Action[4..])) return hit.Action[4..];
        return null;
    }

    private void ShowShellMenu()
    {
        if (SelectedFilePath() is not { } path) return;
        CloseActions();
        HideHints();
        var others = Actions().Where(a => a.Shortcut != "Ctrl+M").ToList();
        var bounds = Results.RowBounds(Results.SelectedIndex) ?? new Rect(0, 0, Results.ActualWidth, 38);
        var at = Results.PointToScreen(new Point(bounds.X + 48, bounds.Bottom - 4));
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var choice = ShellContextMenu.Show(hwnd, path, (int)at.X, (int)at.Y, others.Select(a => a.Title).ToList(), shift, HidePalette);
        if (choice == null) { Hud.Show("No context menu for that item"); return; }
        if (choice.Value.Extra >= 0 && choice.Value.Extra < others.Count) { NoteUse(); others[choice.Value.Extra].Run(); }
    }

    // ---- Drag out, drop in --------------------------------------------------------------------------

    private Point? dragStart;
    private int dragIndex = -1;
    private bool dragging;
    private List<string>? droppedFiles;

    /// <summary>What dragging row `i` carries: an app's shortcut or exe, or a file (not in clipboard history, as on the Mac).</summary>
    private string? DragPathFor(int i)
    {
        if (Mode == Mode.Clipboard || i < 0 || i >= hits.Count) return null;
        var hit = hits[i];
        if (hit.Kind is not (Kind.App or Kind.File) || hit.Action.StartsWith(Providers.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        return Path.IsPathFullyQualified(hit.Action) ? hit.Action : null;
    }

    private void OnDragDown(object sender, MouseButtonEventArgs e)
    {
        dragStart = e.GetPosition(Results);
        dragIndex = Results.IndexAt(dragStart.Value);
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (dragStart is not { } start) return;
        if (e.LeftButton != MouseButtonState.Pressed) { dragStart = null; return; }
        var p = e.GetPosition(Results);
        if (Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragStart = null;
        if (DragPathFor(dragIndex) is not { } path || (!File.Exists(path) && !Directory.Exists(path))) return;
        dragging = true;
        try { DragDrop.DoDragDrop(Results, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Link); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        finally { dragging = false; }
    }

    private void OnDragOverPalette(object sender, DragEventArgs e)
    {
        // Files: ours to take (never our own row coming back). Anything else (text into the field) is left to WPF.
        if (dragging) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDropOnPalette(object sender, DragEventArgs e)
    {
        if (dragging) { e.Handled = true; return; }
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        e.Handled = true;
        ShowDroppedFiles(files);
        if (!shown) return;
        Win32.ForceForeground(hwnd); // the drop came from another app: take the keys back for ↵ and Ctrl+K
        Activate();
        Keyboard.Focus(SearchBox);
    }

    /// <summary>Files dropped on the palette: shown as file results, with their actions and context menu (the Mac's showDroppedFiles).</summary>
    public void ShowDroppedFiles(IReadOnlyList<string> paths)
    {
        Enter(Mode.Files);
        droppedFiles = paths.ToList();
        ModeChipText.Text = paths.Count == 1 ? "Dropped File" : $"{paths.Count} Files";
        Refresh();
    }

    /// <summary>RefreshFiles' first step: the dropped files, until something is typed.</summary>
    private bool RefreshDropped()
    {
        if (droppedFiles == null || Query.Length > 0) return false;
        hits = droppedFiles.Select(FileHit).ToList();
        rows = hits.Select(FileRow).ToList();
        ModeChipText.Text = droppedFiles.Count == 1 ? "Dropped File" : $"{droppedFiles.Count} Files";
        return true;
    }

    // ---- Snapshots and self-test --------------------------------------------------------------------

    private bool statsForSnapshot;

    /// <summary>--snapshot: a mode opened by its command ("cmd:displays"); menus are a made-up Notepad's.</summary>
    internal void SnapshotCommand(string action, bool actions)
    {
        CloseActions();
        if (action == "cmd:menu") testMenus = SampleMenus();
        if (action == "cmd:running" && Settings.Data.AppStats) { statsForSnapshot = true; AppStats.Shared.Start(Dispatcher); } // pills, sampled as if open
        Enter(Mode.Root);
        if (ModeInfo.ForCommand(action) is { } mode) Enter(mode);
        testMenus = null;
        if (actions) OpenActions();
    }

    /// <summary>A made-up Notepad's menus (the self-test and --snapshot).</summary>
    internal static MenuSet SampleMenus()
    {
        MenuNode Item(string raw, uint id, bool enabled = true) { var (t, s) = MenuItems.ParseWin32Text(raw); return new MenuNode(t, s, enabled, Array.Empty<MenuNode>(), id); }
        MenuNode Menu(string raw, params MenuNode[] children) => new(MenuItems.ParseWin32Text(raw).Title, "", true, children);
        var sep = new MenuNode("", "", true, Array.Empty<MenuNode>());
        var bar = new List<MenuNode>
        {
            Menu("&File", Item("&New\tCtrl+N", 1), Item("&Open...\tCtrl+O", 2), Item("&Save\tCtrl+S", 3), sep,
                Menu("&Export", Item("As &PDF...", 10), Item("As &HTML", 11, enabled: false)), sep, Item("E&xit", 4)),
            Menu("&Edit", Item("&Undo\tCtrl+Z", 20, enabled: false), Item("Cu&t\tCtrl+X", 21), Item("&Copy\tCtrl+C", 22), Item("&Find && Replace...\tCtrl+H", 23)),
            Menu("&View", Menu("&Zoom", Item("Zoom &In\tCtrl+Plus", 30), Item("Zoom &Out\tCtrl+Minus", 31)), Item("&Status Bar", 32)),
        };
        return new MenuSet(IntPtr.Zero, "Notepad", "notepad", @"C:\Windows\notepad.exe", MenuItems.Flatten(bar), null);
    }

    /// <summary>Search Menu Items on made-up menus, with `pins` for the app: "sections | rows | actions" for `query`.</summary>
    internal string TestMenuMode(MenuSet fake, string query)
    {
        testMenus = fake;
        Enter(Mode.Menu);
        SetQuery(query);
        Refresh();
        testMenus = null;
        Results.ItemsSource = rows;
        Results.SelectedIndex = rows.Count > 0 ? 0 : -1;
        var sections = string.Join(",", rows.Where(r => r.Section != null).Select(r => r.Section));
        var list = string.Join(",", rows.Select(r => (r.Subtitle.Length > 0 ? r.Subtitle + " › " : "") + r.Title + (r.Accessory.Length > 0 ? $" [{r.Accessory}]" : "")));
        var actions = string.Join(",", Actions().Select(a => a.Shortcut.Length == 0 ? a.Title : $"{a.Title} [{a.Shortcut}]"));
        Enter(Mode.Root);
        return $"{sections} | {list} | {actions}";
    }

    /// <summary>Which mode "keyword text" jumps into ("-" for none).</summary>
    internal static string TestJump(string text) => text.IndexOf(' ') is > 0 and var space && ModeForKeyword(text[..space].ToLowerInvariant()) is { } m ? m.ToString() : "-";

    /// <summary>The empty search's pinned menu items for a made-up app in front: "title [section]".</summary>
    internal string TestMenuGlance(string appKey, string appName)
    {
        previousForeground = (IntPtr)0x7FFF0001; // never a real window here: frontApp below stands in for it
        frontApp = (previousForeground, appKey, appName);
        TestQuery("");
        var found = string.Join(",", hits.Where(h => h.Action.StartsWith("menupin:", StringComparison.Ordinal)).Select(h => $"{h.Title} [{h.Detail}]"));
        previousForeground = IntPtr.Zero;
        frontApp = default;
        return found;
    }

    /// <summary>Change Display Resolution on made-up displays: "sections | rows | actions of the first row".</summary>
    internal string TestDisplayMode(List<DisplayDevice> fakeDisplays, List<DisplayOption> fakeOptions, string query)
    {
        testDisplays = (fakeDisplays, fakeOptions);
        Enter(Mode.Displays);
        SetQuery(query);
        Refresh();
        testDisplays = null;
        Results.ItemsSource = rows;
        Results.SelectedIndex = rows.Count > 0 ? 0 : -1;
        var sections = string.Join(",", rows.Where(r => r.Section != null).Select(r => r.Section));
        var list = string.Join(",", rows.Select(r => r.Title + (r.Subtitle.Length > 0 ? $" ({r.Subtitle})" : "") + (r.Accessory.Length > 0 ? $" [{r.Accessory}]" : "")));
        var actions = string.Join(",", Actions().Select(a => a.Shortcut.Length == 0 ? a.Title : $"{a.Title} [{a.Shortcut}]"));
        Enter(Mode.Root);
        return $"{sections} | {list} | {actions}";
    }

    /// <summary>The Uninstall list for a made-up app: "rows | actions per row" (nothing is run or moved).</summary>
    internal string TestUninstallMode(string name, UninstallEntry? entry, List<LeftoverItem> items)
    {
        Enter(Mode.Uninstall);
        uninstall = new UninstallState { Name = name, Entry = entry, Items = items, Loading = false };
        Refresh();
        Results.ItemsSource = rows;
        var list = string.Join(",", rows.Select(r => r.Title + (r.Accessory.Length > 0 ? $" [{r.Accessory.Trim()}]" : "")));
        var actions = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            Results.SelectedIndex = i;
            actions.Add(string.Join("+", Actions().Select(a => a.Title)));
        }
        // ↵ on a leftover leaves it out (or puts it back): the count in the row above them follows. Only ever a leftover
        // row's action: the others would run an uninstaller or open Settings.
        var after = "-";
        if (items.Count > 0)
        {
            Results.SelectedIndex = rows.Count - 1;
            Actions().FirstOrDefault()?.Run();
            after = rows[^(items.Count + 1)].Title;
        }
        // After its uninstaller starts, the leftovers wait on the empty search; ↵ there lands on their row.
        var pending = "-";
        if (items.Count > 0)
        {
            pendingUninstall = uninstall;
            TestQuery("");
            if (hits.FirstOrDefault(h => h.Action == "uninstall:pending") is { } row)
            {
                OpenDesktop(row);
                pending = $"{row.Title} [{row.Detail}] → {Mode.Id()} {SelectedHit?.Action}";
            }
            pendingUninstall = null;
        }
        Enter(Mode.Root);
        return $"{list} | {string.Join(",", actions)} | {after} | {pending}";
    }

    /// <summary>The Ctrl+K titles and the drag/context-menu paths for a made-up root list; files dropped on the palette.</summary>
    internal (string Actions, string Drag, string Dropped) TestFileHandling(string appLink, string exe, string file)
    {
        Enter(Mode.Root);
        appTargets[appLink] = exe;
        hits = new() { new Hit(Kind.App, "Fake App", "", appLink), new Hit(Kind.File, Path.GetFileName(file), "", file), new Hit(Kind.App, "Store App", "", Providers.AppsFolderPrefix + "Fake!App") };
        rows = hits.Select(h => new Row { Title = h.Title }).ToList();
        Results.ItemsSource = rows;
        Results.SelectedIndex = 0;
        var actions = string.Join(",", Actions().Select(a => a.Shortcut.Length == 0 ? a.Title : $"{a.Title} [{a.Shortcut}]").Where(t => t.StartsWith("Uninstall", StringComparison.Ordinal) || t.Contains("Context", StringComparison.Ordinal)));
        var drag = string.Join(",", Enumerable.Range(0, hits.Count).Select(i => DragPathFor(i) is { } p ? Path.GetFileName(p) : "-"));
        appTargets.Remove(appLink);
        ShowDroppedFiles(new[] { file, appLink });
        var dropped = $"{Mode.Id()} {ModeChipText.Text} {string.Join(",", hits.Select(h => h.Title))}";
        Results.ItemsSource = rows;
        Results.SelectedIndex = 0;
        dropped += " " + string.Join(",", Actions().Select(a => a.Title).Where(t => t is "Open" or "Show Context Menu…"));
        Enter(Mode.Root);
        return (actions, drag, dropped);
    }

    /// <summary>Pills on a made-up app row and a Running Applications key, from stats given here (no sampling).</summary>
    internal string TestStatBadges(string exe, AppStats.Stat stat)
    {
        Enter(Mode.Root);
        AppStats.Shared.UseForTest(new() { [exe.ToLowerInvariant()] = stat });
        hits = new() { new Hit(Kind.App, "Fake", "", exe), new Hit(Kind.Command, "Fake", "", "run:" + exe.ToLowerInvariant()), new Hit(Kind.App, "Other", "", @"C:\Other\other.exe") };
        rows = hits.Select(h => new Row { Title = h.Title }).ToList();
        ApplyStatBadges();
        var root = string.Join("|", rows.Select(r => r.Badges == null ? "-" : string.Join(" ", r.Badges)));
        AppStats.Shared.Stop();
        Enter(Mode.Root);
        return root;
    }

    /// <summary>Search Screenshots over made-up pictures and texts: the rows for `query` (nothing is read from disk).</summary>
    internal string TestScreenshotMode(List<Screenshot> fake, Dictionary<string, string> texts, string query)
    {
        Screenshots.Shared.UseForTest(fake, texts);
        Enter(Mode.Screenshots);
        SetQuery(query);
        Refresh();
        var list = string.Join(",", rows.Select(r => r.Title));
        Results.ItemsSource = rows;
        Results.SelectedIndex = 0;
        var actions = string.Join(",", Actions().Select(a => a.Title).Where(t => t is "Open" or "Copy Text in Screenshot" or "Show Context Menu…"));
        Enter(Mode.Root);
        return $"{list} | {actions}";
    }
}
