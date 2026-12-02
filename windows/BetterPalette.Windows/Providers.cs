// Platform-side data sources that feed the core's indexes (mirrors macos/Sources/Providers.swift).
// Everything here runs on the index thread (STA, for the shell COM calls), never on the UI thread.

using System.Diagnostics;
using System.Text.Json;
using BetterPalette.Core;
using BetterPalette.Native;
using Microsoft.Win32;

namespace BetterPalette;

internal static class Providers
{
    public static string DataDirectory => Path.Combine(AppContext.BaseDirectory, "data");

    // ---- Apps ---------------------------------------------------------------------------------

    /// <summary>"shell:AppsFolder\" + AUMID launches a Store app.</summary>
    public const string AppsFolderPrefix = @"shell:AppsFolder\";

    /// <summary>Start Menu shortcuts (all users + this user), App Paths, then Store apps from the AppsFolder.
    /// Deduped by target and by name, so a .lnk and its App Paths entry show once.</summary>
    public static int Apps(CoreIndex index, Dictionary<string, string>? linkTargets = null, ISet<string>? hidden = null)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;

        void Add(string title, string subtitle, string action, string keywords)
        {
            if (hidden != null && hidden.Contains(action)) return; // Hide from Search
            if (!names.Add(title)) return;
            index.Add(Kind.App, title, subtitle, action, keywords);
            count++;
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),        // %AppData%\Microsoft\Windows\Start Menu
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),  // %ProgramData%\Microsoft\Windows\Start Menu
        };
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r) && System.IO.Directory.Exists(r)))
        {
            IEnumerable<string> files;
            try
            {
                files = System.IO.Directory.EnumerateFiles(root, "*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                    .Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".url", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".appref-ms", StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files)
            {
                var title = Path.GetFileNameWithoutExtension(file);
                if (IsNoise(title)) continue;
                string arguments = "";
                string target = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Shell.LinkTarget(file, out arguments) : "";
                if (target.Length > 0)
                {
                    if (IsNoise(Path.GetFileNameWithoutExtension(target))) continue;
                    // The same program with other arguments is another app (browser web apps through chrome_proxy.exe, a
                    // launcher's games): only the same target with the same arguments is a duplicate.
                    if (!targets.Add(arguments.Length == 0 ? target : target + "\n" + arguments)) continue;
                    exes.Add(target); // so its App Paths entry doesn't show it again
                    // Shortcut → exe, so Ctrl+K (Auto Quit) knows the program without COM on the UI thread.
                    if (linkTargets != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) linkTargets[file] = target;
                }
                var exe = target.Length > 0 ? Path.GetFileNameWithoutExtension(target) : "";
                var keywords = exe.Length > 0 && !title.Contains(exe, StringComparison.OrdinalIgnoreCase) ? exe : "";
                var folder = Path.GetRelativePath(root, Path.GetDirectoryName(file) ?? root);
                Add(title, folder == "." ? "Start Menu" : folder, file, keywords);
            }
        }

        // App Paths: programs that register a name ("winword", "chrome") without always having a shortcut.
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
            if (key == null) continue;
            foreach (var name in key.GetSubKeyNames())
            {
                using var sub = key.OpenSubKey(name);
                if (sub?.GetValue(null) is not string raw) continue;
                var path = Environment.ExpandEnvironmentVariables(raw.Trim('"'));
                if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path) || !exes.Add(path)) continue;
                // A packaged app's exe (Notepad on Windows 11): the AppsFolder pass below lists it under its real
                // name, and its version info isn't readable here, so it would show again as "Notepad.exe".
                if (path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) continue;
                var exe = Path.GetFileNameWithoutExtension(path);
                if (IsNoise(exe)) continue;
                string title = exe;
                try
                {
                    var info = FileVersionInfo.GetVersionInfo(path);
                    var described = !string.IsNullOrWhiteSpace(info.FileDescription) ? info.FileDescription : info.ProductName;
                    if (!string.IsNullOrWhiteSpace(described) && described.Length <= 60) title = described.Trim();
                }
                catch (FileNotFoundException) { }
                Add(title, "App Paths", path, exe);
            }
        }

        // Store / packaged apps: AppsFolder entries whose parsing name is an AUMID (Family!App).
        foreach (var (name, parsing) in Shell.AppsFolder())
        {
            if (!parsing.Contains('!') || parsing.Contains('\\') || IsNoise(name)) continue;
            Add(name, "Microsoft Store app", AppsFolderPrefix + parsing, "");
        }
        return count;
    }

    private static bool IsNoise(string name) =>
        name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) || name.Contains("unins000", StringComparison.OrdinalIgnoreCase);

    // ---- Windows Settings pages (PowerToys' WindowsSettings.json, MIT) --------------------------

    public static int WindowsSettings(CoreIndex index)
    {
        var json = Path.Combine(DataDirectory, "WindowsSettings.json");
        var stringsFile = Path.Combine(DataDirectory, "WindowsSettings.strings.json");
        if (!File.Exists(json)) return 0;
        var strings = File.Exists(stringsFile)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(stringsFile)) ?? new()
            : new Dictionary<string, string>();
        string S(string key) => strings.TryGetValue(key, out var v) ? v : key;
        int build = Environment.OSVersion.Version.Build;
        int count = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(File.ReadAllText(json), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        foreach (var s in doc.RootElement.GetProperty("Settings").EnumerateArray())
        {
            if (s.TryGetProperty("DeprecatedInBuild", out var dep) && build >= dep.GetInt32()) continue;
            if (s.TryGetProperty("IntroducedInBuild", out var intro) && build < intro.GetInt32()) continue;
            var name = S(s.GetProperty("Name").GetString() ?? "");
            var command = s.GetProperty("Command").GetString() ?? "";
            if (name.Length == 0 || command.Length == 0 || !seen.Add(name + "|" + command)) continue;
            var type = s.TryGetProperty("Type", out var t) ? t.GetString() : "";
            var areas = s.TryGetProperty("Areas", out var a) ? a.EnumerateArray().Select(x => S(x.GetString() ?? "")).ToList() : new List<string>();
            var alt = s.TryGetProperty("AltNames", out var n) ? n.EnumerateArray().Select(x => S(x.GetString() ?? "")).ToList() : new List<string>();
            var app = type switch { "AppControlPanel" => "Control Panel", "AppMMC" => "Management Console", _ => "Settings" };
            var subtitle = areas.Count > 0 ? $"{app} › {string.Join(", ", areas)}" : app;
            index.Add(Kind.Setting, name, subtitle, "setting:" + command, string.Join(' ', alt.Concat(areas).Append("settings")));
            count++;
        }
        return count;
    }

    /// <summary>Runs a WindowsSettings.json command: an ms-settings: URI or a command line (control.exe …).</summary>
    public static void OpenSetting(string command)
    {
        command = command.Replace("%windir%", Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);
        if (command.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) || !command.Contains(' '))
        {
            Process.Start(new ProcessStartInfo(command) { UseShellExecute = true })?.Dispose();
            return;
        }
        var space = command.IndexOf(' ');
        Process.Start(new ProcessStartInfo(command[..space], command[(space + 1)..]) { UseShellExecute = true })?.Dispose();
    }

    // ---- Bangs ----------------------------------------------------------------------------------

    /// <summary>The bang list, copied in by build.ps1 (shared\bangs.json, Kagi's bangs; -Bangs picks another):
    /// {"b": [[triggers, name, category, rank, url], …]}.</summary>
    public static int Bangs(CoreIndex index)
    {
        var path = Path.Combine(DataDirectory, "bangs.json");
        if (!File.Exists(path)) return 0;
        int count = 0;
        using (var stream = File.OpenRead(path))
        using (var doc = JsonDocument.Parse(stream))
        {
            if (!doc.RootElement.TryGetProperty("b", out var rows)) return 0;
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 5) continue;
                var t = row[0];
                IEnumerable<string> triggers = t.ValueKind switch
                {
                    JsonValueKind.Array => t.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList(),
                    JsonValueKind.String => new[] { t.GetString()! },
                    _ => Array.Empty<string>(),
                };
                if (!triggers.Any() || row[1].ValueKind != JsonValueKind.String || row[4].ValueKind != JsonValueKind.String) continue;
                uint rank = row[3].ValueKind == JsonValueKind.Number && row[3].TryGetUInt32(out var r) ? r : 0;
                index.AddBang(triggers, row[1].GetString()!, row[4].GetString()!, rank);
                count++;
            }
        }
        GC.Collect(2, GCCollectionMode.Optimized, blocking: false); // the parsed document was ~10 MB of garbage
        return count;
    }

    // ---- Emoji (Unicode emoji-test.txt, generated into data/emoji.tsv) --------------------------

    /// <summary>Unicode's groups for the emoji grid's headers, found from emoji.tsv's keywords (Providers.emojiOrder on the Mac).</summary>
    private static readonly (string Word, string Group)[] EmojiGroups =
    {
        ("smileys", "Smileys & Emotion"), ("people", "People & Body"), ("body", "People & Body"), ("animals", "Animals & Nature"),
        ("nature", "Animals & Nature"), ("food", "Food & Drink"), ("drink", "Food & Drink"), ("travel", "Travel & Places"),
        ("places", "Travel & Places"), ("activities", "Activities"), ("objects", "Objects"), ("symbols", "Symbols"), ("flags", "Flags"),
    };

    public static List<Hit> Emoji(CoreIndex index, bool everyEmoji = false)
    {
        var all = new List<Hit>();
        var path = Path.Combine(DataDirectory, "emoji.tsv");
        if (!File.Exists(path)) return all;
        // Emoji newer than this PC's Segoe UI Emoji would be an empty tile: the build noted them (EmojiArt.RenderPack).
        var missing = everyEmoji ? new HashSet<string>() : EmojiArt.MissingFromFont();
        foreach (var line in File.ReadLines(path))
        {
            if (line.StartsWith('#')) continue;
            var f = line.Split('\t');
            if (f.Length < 2 || missing.Contains(f[0])) continue;
            index.Add(Kind.Emoji, f[0], f[1], "emoji:" + f[0], f[1] + (f.Length > 2 ? " " + f[2] : ""));
            var words = f.Length > 2 ? f[2].Split(' ') : Array.Empty<string>();
            var group = EmojiGroups.FirstOrDefault(g => words.Contains(g.Word)).Group ?? "Other";
            all.Add(new Hit(Kind.Emoji, f[0], f[1], "emoji:" + f[0]) { Detail = group });
        }
        return all;
    }

    // ---- Commands -------------------------------------------------------------------------------

    public static void Commands(CoreIndex index, SettingsData settings)
    {
        if (settings.ClipboardHistory) index.Add(Kind.Command, "Clipboard History", "BetterPalette", "cmd:clipboard", "paste history copy");
        index.Add(Kind.Command, "Search Emoji", "BetterPalette", "cmd:emoji", "emoji symbols smiley");
        index.Add(Kind.Command, "Ask AI", "BetterPalette", "cmd:ai", "chat gpt llm claude ollama assistant");
        AiCatalog.Add(index, settings); // agents, AI commands, Search Selection, Ask AI About Screen…
        index.Add(Kind.Command, "Calculator History", "BetterPalette", "cmd:calc-history", "calc math results past conversions history");
        index.Add(Kind.Command, "Search Fonts", "BetterPalette", "cmd:fonts", "font typeface family typography");
        index.Add(Kind.Command, "Search Files", "BetterPalette · Windows Search", "cmd:files", "find file folder document explorer everything");
        index.Add(Kind.Command, "Search Brand Icons", "BetterPalette · simple-icons", "cmd:logos", "svg logo icon brand svgl");
        index.Add(Kind.Command, "Keyboard Shortcuts", "BetterPalette", "cmd:shortcuts", "keys help cheat sheet hotkeys");
        index.Add(Kind.Command, "Search Stocks", "BetterPalette · or type $ and a ticker", "cmd:stocks", "stocks stock shares ticker market price chart quote nasdaq nyse finance cashtag"); // PaletteWindow.Stocks.cs
        index.Add(Kind.Command, "Search Snippets", "BetterPalette", "cmd:snippets", "snippet text expand template");
        index.Add(Kind.Command, "Create Snippet", "BetterPalette · from the clipboard", "cmd:snippet-create", "new snippet add save text template");
        PaletteWindow.AddQuicklinkCommands(index); // Create Quicklink from Browser Tab (PaletteWindow.Quicklinks.cs)
        // Every snippet is a root entry, by name, keyword, #tag or the start of its text (as on the Mac).
        foreach (var s in SnippetStore.Shared.All)
        {
            var keywords = string.Join(' ', new[] { s.Keyword }.Concat(s.Tags.Select(t => "#" + t)).Append(s.Text.Length > 80 ? s.Text[..80] : s.Text));
            index.Add(Kind.Snippet, s.Name, s.Keyword.Length == 0 ? "Snippet" : $"Snippet · {s.Keyword}", s.Action, keywords);
        }
        index.Add(Kind.Command, "Caffeinate", "BetterPalette · keep awake", "cmd:caffeinate", "awake sleep prevent amphetamine coffee display");
        index.Add(Kind.Command, "Copy Text from Screen", "BetterPalette · OCR", "cmd:ocr-screen", "ocr read recognize text image screenshot capture extract snip");
        index.Add(Kind.Command, "Copy Text from Clipboard Image", "BetterPalette · OCR", "cmd:ocr-clipboard", "ocr read recognize text image extract");
        index.Add(Kind.Command, "Running Applications", "BetterPalette", "cmd:running", "quit switch force apps task manager end task");
        index.Add(Kind.Command, "Switch Windows", "BetterPalette", "cmd:windows", "window switcher focus raise minimise minimize close tab alt virtual desktop");
        index.Add(Kind.Command, "Pick Color", "BetterPalette", "cmd:pick-color", "colour color picker eyedropper sample hex rgb");
        index.Add(Kind.Command, "Search Menu Items", "BetterPalette", "cmd:menu", "menu bar commands actions");
        index.Add(Kind.Command, "Change Display Resolution", "BetterPalette", "cmd:displays", "screen resolution scaled monitor refresh rate display preset");
        index.Add(Kind.Command, "Search Screenshots", "BetterPalette · by text in them", "cmd:screenshots", "screenshot capture find ocr image text snip");
        index.Add(Kind.Command, "Extension Store", "BetterPalette · Raycast extensions", "cmd:store", "store install raycast extensions browse plugins update"); // PaletteWindow.Store.cs
        RunTargets.Index(index, settings); // Run and your custom run commands (RunTargets.cs)
        Phase5Commands.Add(index); // Reset Search History, Paste Latest Screenshot (PaletteWindow.Ergonomics.cs)
        OpsCommands.Add(index, settings); // Diagnostics… (PaletteWindow.Ops.cs)
        ProductivityCommands.Add(index); // Create Script Command… (PaletteWindow.Productivity.cs)
        index.Add(Kind.Command, "BetterPalette Settings", "BetterPalette", "cmd:settings", "preferences config options");
        index.Add(Kind.Command, "Welcome Tour", "BetterPalette", "cmd:welcome", "onboarding tour intro getting started help import");
        index.Add(Kind.Command, "Reload BetterPalette", "BetterPalette", "cmd:reload", "refresh index rescan");
        index.Add(Kind.Command, "Quit BetterPalette", "BetterPalette", "cmd:quit", "exit close");
        if (settings.SystemCommands)
        {
            foreach (var c in SystemCommands.All) index.Add(Kind.System, c.Title, "System", "sys:" + c.Id, c.Keywords);
        }
        if (settings.WindowCommands)
        {
            foreach (var c in WindowCommands.All) index.Add(Kind.Window, c.Title, "Window", "window:" + c.Id, c.Keywords);
            foreach (var l in settings.CustomLayouts.Where(l => !string.IsNullOrWhiteSpace(l.Name))) index.Add(Kind.Window, l.Name, "Window · custom", l.Action, "window layout custom");
            // Multi-app layouts (WindowLayouts.cs): each one, and the command that records a new one.
            index.Add(Kind.Window, "Save Current Layout…", "Window · layouts", WindowLayouts.SaveAction, "window layout save record arrange workspace apps windows");
            foreach (var l in settings.WindowLayouts.Where(l => !string.IsNullOrWhiteSpace(l.Name) && l.Windows.Count > 0))
                index.Add(Kind.Window, l.Name, $"Window layout · {WindowLayouts.Summary(l)}", l.Action, "window layout arrange workspace apps " + string.Join(' ', l.Windows.Select(w => w.Name)));
        }
        // Every quicklink is a root entry (folders and deep links don't need a keyword); tags are
        // searchable as "#work" and "work", as on the Mac (macos/Sources/Providers.swift).
        foreach (var q in settings.Quicklinks.Where(q => !string.IsNullOrWhiteSpace(q.Name) && !string.IsNullOrWhiteSpace(q.Url)))
        {
            var subtitle = q.TakesArgument && q.Keyword.Length > 0 ? $"Quicklink · {q.Keyword} <query>" : $"Quicklink · {q.Place}";
            var keywords = string.Join(' ', new[] { q.Keyword }.Concat(q.Tags.Select(t => "#" + t)).Concat(q.Tags).Where(w => w.Length > 0));
            index.Add(Kind.Quicklink, q.Name, subtitle, q.Action, keywords);
        }
    }
}
