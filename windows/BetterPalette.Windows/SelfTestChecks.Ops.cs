// Self-test checks for the "ops" items: the Mac's shared settings keys read in place of Windows' first ones
// (Settings.Phase5.cs, SharedKeys). Pure logic over settings JSON written here; nothing touches the user's file.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography.X509Certificates;
using BetterPalette.Core;
using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void OpsChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        Check("settings: the Mac's shared keys, read from an older Windows file's windows* keys", () =>
        {
            // A file from a Windows build before 2026-10-11: only the windows* keys.
            var o = JsonNode.Parse("""
            {
              "windowsHotkey": "Ctrl+Space",
              "windowsRootFileSearch": false, "windowsRecentFiles": false, "windowsFileSearchScopes": ["~\\Work"], "windowsFileSearchHidden": true,
              "windowsFallbackCommands": ["web", "files"],
              "windowsEmojiSkinTone": "dark", "windowsEmojiSkinTones": {"👋": "light"}, "windowsEmojiPins": ["🚀"], "windowsEmojiKeywords": {"🚀": "ship"},
              "windowsScreenshotFolders": ["~\\Pictures\\ShareX"]
            }
            """)!.AsObject();
            Settings.Migrate(o);
            var d = o.Deserialize<SettingsData>(Settings.Json)!;
            if (d.RootFileSearch || d.RecentFiles || !d.FileSearchHidden || string.Join(",", d.FileSearchScopes) != @"~\Work") return "files: " + string.Join(",", d.FileSearchScopes);
            if (string.Join(",", d.Fallbacks()) != "web,files") return "fallbacks: " + string.Join(",", d.Fallbacks());
            if (d.EmojiSkinTone != "dark" || d.EmojiSkinTones.GetValueOrDefault("👋") != "light" || string.Join("", d.EmojiPins) != "🚀" || d.EmojiKeywords.GetValueOrDefault("🚀") != "ship") return "emoji";
            if (string.Join(",", d.ScreenshotFolders) != @"~\Pictures\ShareX") return "screenshots";
            // Written back: the shared keys with these values, and the old keys exactly as they were, never updated.
            d.EmojiPins.Add("👋");
            var back = JsonSerializer.SerializeToNode(d, Settings.Json)!.AsObject();
            if (back["emojiPins"] is not JsonArray { Count: 2 }) return "emojiPins: " + back["emojiPins"]?.ToJsonString();
            if (back["rootFileSearch"]?.GetValue<bool>() != false || back["fallbackCommands"] is not JsonArray { Count: 2 }) return "shared keys not written";
            if (back["windowsEmojiPins"] is not JsonArray { Count: 1 } || back["windowsRootFileSearch"]?.GetValue<bool>() != false) return "the old keys weren't kept as they were";
            // A file this build starts has none of the old keys, and leaves out the default fallbacks as the Mac does.
            var fresh = JsonSerializer.SerializeToNode(new SettingsData(), Settings.Json)!.AsObject();
            var stale = SharedKeys.Pairs.Select(p => p.Old).Where(fresh.ContainsKey).ToList();
            if (stale.Count > 0) return "a new file has " + string.Join(",", stale);
            if (fresh.ContainsKey("fallbackCommands")) return "the default fallbacks were written";
            return null;
        });

        Check("settings: a file written by the Mac (shared keys win, ~/ paths, an absent fallbackCommands is the default)", () =>
        {
            // The Mac's encoder: sorted keys, Carbon hotkeys, every non-optional key, fallbackCommands left out when
            // it's the default. This one went through an older Windows build too, so it also has stale windows* keys.
            var o = JsonNode.Parse("""
            {
              "aiProvider": "anthropic",
              "clipboardHotkey": {"keyCode": 9, "modifiers": 6144},
              "emojiKeywords": {"🎉": "party yay"},
              "emojiPins": ["🎉", "✅"],
              "emojiSkinTone": "medium",
              "emojiSkinTones": {"👍": "none"},
              "fileSearchHidden": false,
              "fileSearchScopes": ["~/Docs", "/Volumes/Work"],
              "hotkey": {"keyCode": 49, "modifiers": 6144},
              "recentFiles": true,
              "rootFileSearch": true,
              "screenshotFolders": ["~/Pictures/Shots"],
              "windowsEmojiPins": ["🐢"],
              "windowsFallbackCommands": ["web"],
              "windowsRootFileSearch": false
            }
            """)!.AsObject();
            Settings.Migrate(o);
            var d = o.Deserialize<SettingsData>(Settings.Json)!;
            if (!d.RootFileSearch || string.Join("", d.EmojiPins) != "🎉✅") return "the stale windows* keys won: " + string.Join("", d.EmojiPins);
            if (d.FallbackCommands != null) return "fallbacks from the stale key: " + string.Join(",", d.FallbackCommands);
            if (d.EmojiSkinTone != "medium" || d.EmojiSkinTones.GetValueOrDefault("👍") != "none" || d.EmojiKeywords.GetValueOrDefault("🎉") != "party yay") return "emoji";
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var scopes = d.FileScopes();
            if (scopes.Count != 1 || !string.Equals(scopes[0], home + @"\Docs", StringComparison.OrdinalIgnoreCase)) return "scopes: " + string.Join("|", scopes);
            var folders = Screenshots.Folders(d);
            if (folders.Count != 2 || !string.Equals(folders[1], home + @"\Pictures\Shots", StringComparison.OrdinalIgnoreCase)) return "screenshot folders: " + string.Join("|", folders);
            // The Mac's own hotkeys are untouched and the palette's stays Windows'.
            var back = JsonSerializer.SerializeToNode(d, Settings.Json)!.AsObject();
            if (back["hotkey"] is not JsonObject || d.Hotkey != "Ctrl+Space") return "hotkeys";
            return null;
        });

        Check("diagnostics: a .zip with no secret in it (secret store, tokens, links), logs, the last self-test, hooks", DiagnosticsCheck);
        Check("diagnostics: the root command", () => palette.CommandCatalog.Any(h => h.Action == "cmd:diagnostics" && h.Title == "Diagnostics") ? null : "no Diagnostics command");
        Check("scheduled export: when it's due, the file (settings and snippets, imports back), keep N, a missing folder, no timer when off", ScheduledExportCheck);
        Check("managed: AI memory forced, the organization's providers and key (parsed, laid over, never in settings.json, logs or diagnostics)", ManagedAiCheck);
        Check("extensions: corporate proxy and root certificates for Node (Windows' settings → variables, the PEM)", CorporateNetworkCheck);
        Check("extensions: Node goes through the proxy and around it for NO_PROXY (scripts/fixtures/proxy_mock.py)", ProxyAgainstMock);
        Check("games: Steam (both libraryfolders.vdf shapes, appmanifest .acf) and Epic manifests (windows/fixtures/games), root rows, actions", () => GamesCheck(palette));
        Check("system toggles: Hibernate only when it's on, Bluetooth and Wi-Fi through Windows.Devices.Radios (read only here)", () => SystemTogglesCheck(palette));
        Check("volume mixer: rows, filter, mute, ±10%, a typed level (stand-in sessions; this PC's only listed)", () => MixerCheck(palette));
        Check("ollama library: list, pull with progress, delete, errors, the Settings card (scripts/fixtures/ollama_mock.py)", () => OllamaCheck(palette));
    }

    private static string? OllamaCheck(PaletteWindow palette)
    {
        // Where it asks: the main provider's address without /v1, else the first Ollama among the others, else the default.
        if (OllamaLibrary.BaseUrl(new SettingsData { AiProvider = "ollama" }) != "http://localhost:11434") return "default address";
        if (OllamaLibrary.BaseUrl(new SettingsData { AiProvider = "ollama", AiBaseUrl = "http://gpu-box:11434/v1/" }) != "http://gpu-box:11434") return "/v1 kept";
        var extra = new SettingsData { AiProvider = "openai" };
        extra.ExtraProviders.Add(new AiProviderConfig { Name = "Local", Provider = "ollama", BaseUrl = "http://127.0.0.1:11500" });
        if (OllamaLibrary.BaseUrl(extra) != "http://127.0.0.1:11500" || !OllamaLibrary.Applies(extra) || OllamaLibrary.Applies(new SettingsData { AiProvider = "anthropic" })) return "another provider's Ollama";
        if (!OllamaLibrary.IsModelName("qwen2.5-coder:7b") || OllamaLibrary.IsModelName("a b") || OllamaLibrary.IsModelName("x;rm")) return "model names";

        if (StartMock("ollama_mock.py") is not { } started) return null;
        var (mock, port) = started;
        var url = $"http://127.0.0.1:{port}";
        var timeout = TimeSpan.FromSeconds(20);
        var before = Settings.Data.Clone();
        SettingsWindow? w = null;
        try
        {
            T Wait<T>(Task<T> task) => Pump(task, timeout) ? task.Result : throw new TimeoutException();
            var models = Wait(OllamaLibrary.ListAsync(url, CancellationToken.None));
            if (models.Count != 1 || models[0].Name != "llama3.2:latest" || !models[0].Details.StartsWith("3.2B · Q4_K_M · ", StringComparison.Ordinal) || !models[0].Details.EndsWith("GB", StringComparison.Ordinal)) return "list: " + string.Join(", ", models.Select(m => m.Name + " " + m.Details));
            var progress = new List<OllamaPull>();
            if (!Pump(OllamaLibrary.PullAsync(url, "tinyllama", p => { lock (progress) progress.Add(p); }, CancellationToken.None), timeout)) return "pull timed out";
            if (progress.Count < 6 || progress[^1].Status != "success" || !progress.Any(p => p.Total == 4000000 && p.Completed == 4000000 && p.Text.Contains("(100%)", StringComparison.Ordinal))) return "progress: " + string.Join(" / ", progress.Select(p => p.Text));
            if (Wait(OllamaLibrary.ListAsync(url, CancellationToken.None)).All(m => m.Name != "tinyllama:latest")) return "the pulled model isn't listed";
            var failed = OllamaLibrary.PullAsync(url, "no-such-model", _ => { }, CancellationToken.None);
            Pump(failed, timeout);
            if (failed.Exception?.InnerException?.Message.Contains("file does not exist", StringComparison.Ordinal) != true) return "a failed pull: " + failed.Exception?.InnerException?.Message;
            if (!Pump(OllamaLibrary.DeleteAsync(url, "tinyllama", CancellationToken.None), timeout) || Wait(OllamaLibrary.ListAsync(url, CancellationToken.None)).Count != 1) return "delete";
            var again = OllamaLibrary.DeleteAsync(url, "tinyllama", CancellationToken.None);
            Pump(again, timeout);
            if (again.Exception?.InnerException?.Message.Contains("not found", StringComparison.Ordinal) != true) return "deleting a missing model: " + again.Exception?.InnerException?.Message;

            // The Settings card, against the same mock: the list, a pull (its status), a delete.
            var next = Settings.Data.Clone();
            next.AiProvider = "ollama";
            next.AiBaseUrl = url;
            Settings.Update(next);
            w = new SettingsWindow(() => palette.IndexSummary, () => palette.CommandCatalog);
            w.BuildAiSections();
            if (!Pump(w.TestListOllama(url), timeout) || !w.TestOllamaRows.Any(r => r.StartsWith("llama3.2:latest", StringComparison.Ordinal))) return "card rows: " + string.Join(" / ", w.TestOllamaRows);
            if (!Pump(w.TestPullOllama(url, "phi4-mini"), timeout) || !w.TestOllamaStatus.StartsWith("✓ Pulled phi4-mini", StringComparison.Ordinal)) return "card pull: " + w.TestOllamaStatus;
            if (!Pump(w.TestListOllama(url), timeout) || !w.TestOllamaRows.Any(r => r.StartsWith("phi4-mini:latest", StringComparison.Ordinal))) return "after the pull: " + string.Join(" / ", w.TestOllamaRows);
            if (!Pump(w.TestDeleteOllama(url, "phi4-mini:latest"), timeout) || w.TestOllamaRows.Any(r => r.StartsWith("phi4-mini", StringComparison.Ordinal))) return "card delete: " + w.TestOllamaStatus;
            if (!Pump(w.TestPullOllama(url, "bad name!"), timeout) || !w.TestOllamaStatus.StartsWith("Type a model name", StringComparison.Ordinal)) return "a bad name: " + w.TestOllamaStatus;
            Notes["ollama"] = $"{progress.Count} progress lines; card: list, pull, delete";
            return null;
        }
        finally
        {
            w?.Close();
            Settings.Update(before);
            StopMock(mock);
        }
    }

    private static string? SystemTogglesCheck(PaletteWindow palette)
    {
        var catalog = palette.CommandCatalog.Select(h => h.Action).ToHashSet();
        bool hibernate = SystemToggles.CanHibernate();
        if (catalog.Contains("sys:hibernate") != hibernate) return $"Hibernate listed {catalog.Contains("sys:hibernate")}, available {hibernate}";
        if (!catalog.Contains("sys:bluetooth") || !catalog.Contains("sys:wifi") || !catalog.Contains("cmd:mixer")) return "a toggle isn't in root search";
        if (SystemToggles.All.Any(t => SystemCommands.Glyph("sys:" + t.Id) != t.Glyph)) return "glyphs";
        if (SystemCommands.All.Any(c => SystemToggles.All.Any(t => t.Id == c.Id))) return "a Windows-only id in the Mac's list";
        // The radios: whether this unpackaged app may switch them, and which there are. Nothing is switched.
        var probe = SystemToggles.Probe();
        if (!PumpUntil(() => probe.IsCompleted, TimeSpan.FromSeconds(15))) return "the radio API didn't answer";
        if (probe.IsFaulted) return "radios: " + probe.Exception?.InnerException?.Message;
        var (access, radios) = probe.Result;
        Notes["systemToggles"] = $"hibernate {(hibernate ? "available" : "off")}; radio access {access}; radios: {(radios.Count == 0 ? "none" : string.Join(", ", radios))}";
        return access is Windows.Devices.Radios.RadioAccessStatus.Allowed or Windows.Devices.Radios.RadioAccessStatus.DeniedByUser ? null : "radio access: " + access;
    }

    private static string? MixerCheck(PaletteWindow palette)
    {
        // This PC's sessions, read only.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var real = AudioSessions.Apps();
        var sessions = AudioSessions.Sessions();
        if (sessions.Any(s => s.Volume is < 0 or > 1 || s.Peak is < 0 or > 1)) return "a session's levels out of 0…1";
        Notes["mixer"] = $"{sessions.Count(s => s.Active)} of {sessions.Count} sessions active; {real.Count} apps ({string.Join(", ", real.Select(a => $"{a.Name} {a.Percent}%{(a.Muted ? " muted" : "")}"))}) in {sw.ElapsedMilliseconds} ms";
        var apps = new List<AudioApp>
        {
            new(4242, "Spotify", @"C:\Apps\Spotify.exe", 0.8f, false, false),
            new(4343, "Microsoft Teams", @"C:\Apps\ms-teams.exe", 0.5f, true, false),
            new(0, "System Sounds", "", 1f, false, true),
        };
        var changes = new List<string>();
        try
        {
            palette.UseMixerForTest(apps, (app, volume, mute) => { changes.Add($"{app.Name} {(volume is { } v ? MathF.Round(v * 100) + "%" : "-")} {(mute is { } m ? (m ? "mute" : "unmute") : "-")}"); return true; });
            palette.TestEnter(Mode.Mixer, "");
            var rows = palette.TestHits.Select(h => $"{h.Title} {h.Subtitle}").ToList();
            if (string.Join(" | ", rows) != "Spotify 80% | Microsoft Teams Muted | System Sounds 100%") return "rows: " + string.Join(" | ", rows);
            if (string.Join(", ", palette.TestMixerActions("Spotify").Take(3)) != "Mute [↵], Turn Up 10% [Ctrl+U], Turn Down 10% [Ctrl+D]") return "actions: " + string.Join(", ", palette.TestMixerActions("Spotify"));
            palette.TestRunMixerAction("Spotify", "Mute");
            if (palette.TestHits.FirstOrDefault()?.Subtitle != "Muted") return "the list didn't follow: " + palette.TestHits.FirstOrDefault()?.Subtitle;
            palette.TestRunMixerAction("Spotify", "Turn Up 10%"); // as the volume keys do: louder unmutes
            if (string.Join("; ", changes) != "Spotify - mute; Spotify 90% unmute") return "changes: " + string.Join("; ", changes);
            if (palette.TestHits.FirstOrDefault()?.Subtitle != "90%") return "after turning up: " + palette.TestHits.FirstOrDefault()?.Subtitle;
            palette.TestEnter(Mode.Mixer, "team");
            if (palette.TestHits.Count != 1 || palette.TestHits[0].Title != "Microsoft Teams") return "filter";
            // Unmuting a muted app first; a typed level lists every app and sets the selected one.
            if (palette.TestMixerActions("Microsoft Teams").First() != "Unmute [↵]") return "unmute: " + palette.TestMixerActions("Microsoft Teams").First();
            palette.TestEnter(Mode.Mixer, "40");
            if (palette.TestHits.Count != 3 || palette.TestMixerActions("Spotify").First() != "Set to 40% [↵]" || !palette.TestMixerFooter("Spotify").Contains("Spotify to 40%", StringComparison.Ordinal)) return "a typed level: " + palette.TestMixerFooter("Spotify");
            changes.Clear();
            palette.TestRunMixerAction("Spotify", "Set to 40%");
            if (string.Join("; ", changes) != "Spotify 40% -") return "set: " + string.Join("; ", changes);
            if (palette.CommandCatalog.FirstOrDefault(h => h.Action == "cmd:mixer")?.Title != "Volume Mixer") return "no Volume Mixer command";
            return null;
        }
        finally
        {
            palette.UseMixerForTest(null, null);
            palette.TestEnter(Mode.Root, "");
        }
    }

    private static string? GamesCheck(PaletteWindow palette)
    {
        string? fixtures = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && fixtures == null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "windows", "fixtures", "games"))) fixtures = Path.Combine(d.FullName, "windows", "fixtures", "games");
        if (fixtures == null) { Notes["games"] = "skipped: windows/fixtures/games not found"; return null; }
        var dir = Path.Combine(Path.GetTempPath(), "bp-games-" + Environment.ProcessId);
        try
        {
            // Steam: the fixture's two libraries, copied with their real paths written as Steam writes them ("C:\\…").
            foreach (var lib in new[] { "steam", "library2" })
            {
                foreach (var f in Directory.EnumerateFiles(Path.Combine(fixtures, lib), "*", SearchOption.AllDirectories))
                {
                    var to = Path.Combine(dir, lib, Path.GetRelativePath(Path.Combine(fixtures, lib), f));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(f, to);
                }
            }
            var vdf = Path.Combine(dir, "steam", "steamapps", "libraryfolders.vdf");
            File.WriteAllText(vdf, File.ReadAllText(vdf).Replace("%STEAM%", Path.Combine(dir, "steam").Replace(@"\", @"\\")).Replace("%LIBRARY2%", Path.Combine(dir, "library2").Replace(@"\", @"\\")));
            var steam = Games.ScanSteam(Path.Combine(dir, "steam"));
            var listed = string.Join(", ", steam.Select(g => $"{g.Name}:{g.Id}"));
            if (listed != "Dota 2:570, Portal 2:620") return "steam: " + listed; // Hades is still downloading; the redistributables aren't a game
            if (steam[1].LaunchUrl != "steam://rungameid/620" || steam[1].InstallDir != Path.Combine(dir, "library2", "steamapps", "common", "Portal 2") || steam[0].Store != Games.Steam) return "steam game: " + steam[1];
            var old = Games.LibraryFolders(Vdf.Parse(File.ReadAllText(Path.Combine(fixtures, "steam", "steamapps", "libraryfolders-old.vdf")))).ToList();
            if (string.Join("|", old) != @"D:\SteamLibrary|\\nas\games\Steam") return "old libraryfolders: " + string.Join("|", old);
            try { Vdf.Parse("\"AppState\" { \"appid\" \"1\""); return "an unclosed block parsed"; } catch (FormatException) { }
            if (Games.ScanSteam(Path.Combine(dir, "nowhere")).Count != 0 || Games.ScanSteam(null).Count != 0) return "no Steam";

            // Epic: the game, not its season pass, not the unfinished install.
            var epic = Games.ScanEpic(Path.Combine(fixtures, "epic", "Manifests"));
            if (epic.Count != 1 || epic[0].Name != "Rocket League®" || epic[0].Store != Games.Epic) return "epic: " + string.Join(", ", epic.Select(g => g.Name));
            if (epic[0].LaunchUrl != "com.epicgames.launcher://apps/9773aa1aa54f4f7b80e44bef04986cea%3A530145df28a24424923f5828cc9031a1%3ASugar?action=launch&silent=true") return "epic url: " + epic[0].LaunchUrl;
            if (Games.ScanEpic(Path.Combine(dir, "nowhere")).Count != 0) return "no Epic";

            // Root search: "portal" puts the game first; a word inside the name finds it after the results.
            palette.UseGamesForTest(steam.Concat(epic).ToList());
            palette.TestQuery("portal");
            // (On a PC with Portal 2 installed, its Start Menu shortcut is that first row instead, and no game row repeats it.)
            if (palette.TestHits.FirstOrDefault() is not { Title: "Portal 2" } top || top.Action.StartsWith(Game.Prefix, StringComparison.Ordinal) && (top.Action != "game:steam://rungameid/620" || top.Subtitle != Games.Steam)) return "portal: " + palette.TestHits.FirstOrDefault()?.Title;
            if (palette.TestHits.Count(h => h.Title == "Portal 2") != 1) return "Portal 2 twice";
            palette.TestQuery("rocket le");
            if (palette.TestHits.FirstOrDefault()?.Title.StartsWith("Rocket League", StringComparison.Ordinal) != true) return "rocket le: " + palette.TestHits.FirstOrDefault()?.Title;
            palette.TestQuery("league");
            if (!palette.TestHits.Any(h => h.Title.StartsWith("Rocket League", StringComparison.Ordinal))) return "a word inside the name";
            palette.TestQuery("zzqx");
            if (palette.TestHits.Any(h => h.Action.StartsWith(Game.Prefix, StringComparison.Ordinal))) return "a game for nothing like it";
            var actions = string.Join(", ", palette.TestGameActions("game:steam://rungameid/620"));
            if (actions != "Launch Game, Copy Launch Link") return "actions: " + actions; // its install folder doesn't exist here
            var before = Settings.Data.Clone();
            var off = Settings.Data.Clone();
            off.Games = false;
            Settings.Update(off);
            palette.TestQuery("portal");
            bool shownWhileOff = palette.TestHits.Any(h => h.Action.StartsWith(Game.Prefix, StringComparison.Ordinal));
            Settings.Update(before);
            if (shownWhileOff) return "games with the setting off";
            if (!palette.TestGamesReleased) return "the libraries were read without a window";

            // This PC's own libraries, read only: counted.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var mine = Games.Scan();
            Notes["games"] = $"{mine.Count(g => g.Store == Games.Steam)} Steam, {mine.Count(g => g.Store == Games.Epic)} Epic on this PC, read in {sw.ElapsedMilliseconds} ms";
            return null;
        }
        finally
        {
            palette.UseGamesForTest(null);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string? CorporateNetworkCheck()
    {
        // Windows' proxy strings.
        if (CorporateNetwork.ParseProxy("proxy.corp:8080") != ("http://proxy.corp:8080", "http://proxy.corp:8080")) return "one proxy";
        if (CorporateNetwork.ParseProxy("http=a.corp:80;https=b.corp:3128;socks=c:1080") != ("http://a.corp", "http://b.corp:3128")) return "per scheme: " + CorporateNetwork.ParseProxy("http=a.corp:80;https=b.corp:3128;socks=c:1080");
        if (CorporateNetwork.ParseProxy("socks=c:1080") != (null, null) || CorporateNetwork.ParseProxy("") != (null, null)) return "socks only";
        if (CorporateNetwork.ParseProxy("[::1]:3128").Http != "http://[::1]:3128") return "ipv6: " + CorporateNetwork.ParseProxy("[::1]:3128").Http;
        if (string.Join(",", CorporateNetwork.Bypass("<local>;*.corp.com;10.*;intranet; http://x.example ;192.168.1.0/24")) != "*.corp.com,intranet,x.example") return "bypass: " + string.Join(",", CorporateNetwork.Bypass("<local>;*.corp.com;10.*;intranet;http://x.example"));
        var config = new CorporateNetwork.ProxyConfig(false, null, "proxy.corp:8080", "<local>;*.corp.com");
        var env = CorporateNetwork.ProxyEnvironment(config, null);
        if (env.GetValueOrDefault("HTTPS_PROXY") != "http://proxy.corp:8080" || env.GetValueOrDefault("http_proxy") != "http://proxy.corp:8080" || env.GetValueOrDefault("NODE_USE_ENV_PROXY") != "1") return "static: " + CorporateNetwork.Describe(env);
        if (env["NO_PROXY"] != "localhost,127.0.0.1,::1,*.corp.com" || env["no_proxy"] != env["NO_PROXY"]) return "no proxy: " + env["NO_PROXY"];
        // A setup script: asked only off the quick path; DIRECT is no proxy at all.
        var pacConfig = new CorporateNetwork.ProxyConfig(false, "http://wpad.corp/proxy.pac", null, null);
        if (CorporateNetwork.ProxyEnvironment(pacConfig, null).Count != 0) return "the quick path asked the PAC";
        if (CorporateNetwork.ProxyEnvironment(pacConfig, _ => "http://pac.corp:3128").GetValueOrDefault("HTTP_PROXY") != "http://pac.corp:3128") return "pac";
        if (CorporateNetwork.ProxyEnvironment(pacConfig, _ => null).Count != 0 || CorporateNetwork.ProxyEnvironment(new(false, null, null, null), _ => "http://x:1").Count != 0) return "direct";

        // Certificates: CAs good for TLS, valid now; never a leaf, an expired CA or one only for code signing.
        X509Certificate2 Make(string name, bool ca, DateTimeOffset from, DateTimeOffset to, string? eku = null)
        {
            using var key = System.Security.Cryptography.ECDsa.Create();
            var request = new CertificateRequest("CN=" + name, key, System.Security.Cryptography.HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(ca, false, 0, true));
            if (eku != null) request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new System.Security.Cryptography.OidCollection { new System.Security.Cryptography.Oid(eku) }, false));
            return request.CreateSelfSigned(from, to);
        }
        var now = DateTimeOffset.Now;
        var root = Make("BP Test Corp Root", true, now.AddDays(-1), now.AddYears(1));
        var tls = Make("BP Test TLS CA", true, now.AddDays(-1), now.AddYears(1), "1.3.6.1.5.5.7.3.1");
        var leaf = Make("bp.test", false, now.AddDays(-1), now.AddYears(1));
        var old = Make("BP Old Root", true, now.AddYears(-3), now.AddYears(-1));
        var signing = Make("BP Signing", true, now.AddDays(-1), now.AddYears(1), "1.3.6.1.5.5.7.3.3");
        var verdicts = string.Join(",", new[] { root, tls, leaf, old, signing }.Select(c => CorporateNetwork.IsTlsRoot(c, DateTime.Now) ? "y" : "n"));
        if (verdicts != "y,y,n,n,n") return "which roots: " + verdicts;
        var dir = Path.Combine(Path.GetTempPath(), "bp-corpnet-" + Environment.ProcessId);
        var pem = Path.Combine(dir, "extra-ca-certs.pem");
        try
        {
            if (!CorporateNetwork.WritePem(new() { X509CertificateLoader.LoadCertificate(root.RawData), X509CertificateLoader.LoadCertificate(tls.RawData) }, pem)) return "no PEM written";
            var back = new X509Certificate2Collection();
            back.ImportFromPem(File.ReadAllText(pem));
            if (back.Count != 2 || back[0].Thumbprint != root.Thumbprint || back[1].Thumbprint != tls.Thumbprint) return "PEM: " + back.Count;
            File.SetLastWriteTimeUtc(pem, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            CorporateNetwork.WritePem(new() { X509CertificateLoader.LoadCertificate(root.RawData), X509CertificateLoader.LoadCertificate(tls.RawData) }, pem);
            if (File.GetLastWriteTimeUtc(pem).Year != 2020) return "an unchanged PEM was rewritten";
            if (CorporateNetwork.WritePem(new(), pem) || File.Exists(pem)) return "an empty list left a PEM";
        }
        finally
        {
            foreach (var c in new[] { root, tls, leaf, old, signing }) c.Dispose();
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // This PC's own stores and proxy, read only (nothing is written outside the test folder): counted, not judged.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var roots = CorporateNetwork.TrustedRoots();
        var proxy = CorporateNetwork.ReadProxy();
        Notes["corporateNetwork"] = $"{roots.Count} IT/user roots read in {sw.ElapsedMilliseconds} ms; proxy: {(proxy.Proxy ?? (proxy.AutoConfigUrl != null ? "setup script" : proxy.AutoDetect ? "auto-detect" : "none"))}";
        foreach (var c in roots) c.Dispose();
        // An extension's environment gets them (merged into the scrubbed one, NODE_OPTIONS kept).
        var child = Extensions.ExtensionHost.ChildEnvironment(false);
        Extensions.ExtensionHost.WithNetwork(child);
        if (!child["NODE_OPTIONS"].StartsWith("--preserve-symlinks", StringComparison.Ordinal)) return "NODE_OPTIONS lost";
        return null;
    }

    private static string? ProxyAgainstMock()
    {
        var (node, _, why) = Extensions.NodeRuntime.Resolve();
        if (node == null) { Notes["proxyMock"] = "skipped: " + why; return null; }
        if (StartMock("proxy_mock.py") is not { } started) return null;
        var (mock, port) = started;
        try
        {
            var env = Extensions.ExtensionHost.ChildEnvironment(false);
            foreach (var (k, v) in CorporateNetwork.ProxyEnvironment(new CorporateNetwork.ProxyConfig(false, null, $"127.0.0.1:{port}", "<local>"), null)) env[k] = v;
            env["NODE_OPTIONS"] += " --disable-warning=UNDICI-EHPA";
            // fetch (undici tunnels through CONNECT), the http module (absolute URLs), and localhost around the proxy.
            var script = "const get = u => fetch(u).then(r => r.text()).catch(e => 'ERR ' + (e.cause?.cause?.message ?? e.cause?.code ?? e.message));"
                + "const old = u => new Promise(ok => require('http').get(u, r => { let b = ''; r.on('data', d => b += d); r.on('end', () => ok(b)); }).on('error', e => ok('ERR ' + e.message)));"
                + $"Promise.all([get('http://bp-proxy-test.invalid/hello'), old('http://bp-proxy-test.invalid/old'), get('http://localhost:{port}/direct')]).then(a => console.log(a.join('|')));";
            var info = new System.Diagnostics.ProcessStartInfo(node) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            info.ArgumentList.Add("-e");
            info.ArgumentList.Add(script);
            info.Environment.Clear();
            foreach (var (k, v) in env) info.Environment[k] = v;
            using var p = System.Diagnostics.Process.Start(info)!;
            var output = p.StandardOutput.ReadToEndAsync();
            var errors = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(30_000)) { p.Kill(); return "node timed out"; }
            var text = output.Result.Trim();
            // Through the proxy for a public name; straight to the server for localhost (NO_PROXY).
            if (text != "proxied bp-proxy-test.invalid/hello|proxied bp-proxy-test.invalid/old|not a proxy request") return $"node said: {text} {errors.Result.Trim()}";
            if (errors.Result.Contains("UNDICI-EHPA", StringComparison.Ordinal) || errors.Result.Contains("ExperimentalWarning", StringComparison.Ordinal)) return "the proxy warning wasn't silenced: " + errors.Result.Trim();
            Notes["proxyMock"] = "Node " + node + ": proxied, and direct for localhost";
            return null;
        }
        finally { StopMock(mock); }
    }

    private static string? ManagedAiCheck()
    {
        const string key = "corp-KEY-0123456789abcdef";
        var work = """{"name": "Work", "provider": "openai", "baseURL": "https://llm.corp.example/v1", "models": ["corp-large", "corp-small"]}""";
        var values = new Dictionary<string, object>
        {
            ["AIMemory"] = 0, ["AIProvider"] = "openai", ["AIBaseURL"] = "https://gateway.corp.example/v1", ["AIAPIKey"] = key,
            ["AIProviders"] = new[] { work, """{"name": "Bad", "provider": "skynet"}""", """{"name": "Local", "provider": "ollama"}""" },
        };
        var policy = new ManagedPolicy(values, "test");
        if (policy.AiMemory != false || !policy.LocksAiMemory || policy.AiKey != key) return "values";
        if (string.Join(",", policy.OrgProviders.Select(p => $"{p.Name}:{p.Provider}:{p.Models.Count}")) != "Work:openai:2,Local:ollama:0") return "providers: " + string.Join(",", policy.OrgProviders.Select(p => p.Name));
        if (!policy.Ignored.Contains("AIProviders")) return "the bad entry wasn't reported";
        if (policy.Summary.Contains(key, StringComparison.Ordinal) || !policy.Summary.Contains("AI memory off", StringComparison.Ordinal) || !policy.Summary.Contains("2 AI providers supplied", StringComparison.Ordinal) || !policy.Summary.Contains("AI key supplied", StringComparison.Ordinal)) return "summary: " + policy.Summary;
        // The same ids every launch (a key saved for one stays with it), and the JSON form (BP_MANAGED_JSON) reads the same.
        if (new ManagedPolicy(values).OrgProviders[0].Id != policy.OrgProviders[0].Id) return "ids aren't stable";
        var dir = Path.Combine(Path.GetTempPath(), "bp-managed-ai-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            var json = Path.Combine(dir, "policy.json");
            File.WriteAllText(json, $$"""{"AIMemory": true, "AIAPIKey": "{{key}}", "AIProviders": [{{work}}]}""");
            var fromJson = new ManagedPolicy(ManagedPolicy.FromJson(json)!);
            if (fromJson.AiMemory != true || fromJson.OrgProviders.Count != 1 || fromJson.OrgProviders[0].Id != policy.OrgProviders[0].Id || fromJson.AiKey != key) return "from JSON";
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        // Laid over: memory off, the organization's providers first (the person's own "Work" set aside), and settings.json
        // gets the person's values back: their memory choice, their providers, never the organization's or the key.
        var overlay = new ManagedOverlay(policy);
        var mine = new SettingsData { AiMemory = true };
        var myWork = new AiProviderConfig { Name = "work", Provider = "anthropic", Models = new() { "mine" } };
        var other = new AiProviderConfig { Name = "Mine", Provider = "ollama", Models = new() { "llama" } };
        mine.ExtraProviders = new() { myWork, other };
        var effective = overlay.Begin(mine.Clone());
        if (effective.AiMemory) return "memory not forced off";
        if (string.Join(",", effective.ExtraProviders.Select(p => p.Name)) != "Work,Local,Mine" || !policy.IsManagedProvider(effective.ExtraProviders[0].Id)) return "effective providers: " + string.Join(",", effective.ExtraProviders.Select(p => p.Name));
        var tried = effective.Clone();
        tried.AiMemory = true;
        tried.ExtraProviders.RemoveAt(0);
        tried = overlay.Enforce(tried);
        if (tried.AiMemory || tried.ExtraProviders.Count(p => policy.IsManagedProvider(p.Id)) != 2) return "enforce";
        var file = JsonSerializer.Serialize(overlay.ForFile(effective), Settings.Json);
        var back = JsonSerializer.Deserialize<SettingsData>(file, Settings.Json)!;
        if (!back.AiMemory || string.Join(",", back.ExtraProviders.Select(p => p.Name).Order(StringComparer.Ordinal)) != "Mine,work") return "file: " + string.Join(",", back.ExtraProviders.Select(p => p.Name));
        if (file.Contains(key, StringComparison.Ordinal) || file.Contains("llm.corp.example", StringComparison.Ordinal)) return "the organization's provider or key in settings.json";

        // Requests: the organization's key for its providers and its forced provider, not for the person's own.
        var org = effective.ExtraProviders[0];
        if (policy.KeyFor(org) != key || policy.KeyFor(other) != null || policy.KeyFor(null) != key || new ManagedPolicy(new Dictionary<string, object> { ["AIAPIKey"] = key }).KeyFor(null) != null) return "keys";
        var oldOverlay = ManagedOverlay.Current;
        var before = Settings.Data.Clone();
        try
        {
            ManagedOverlay.Current = overlay;
            Settings.Update(overlay.Begin(before.Clone()));
            // Its models are offered while the provider and endpoint are locked; a request goes to its own address.
            var choices = AiModels.Choices(Settings.Data).Select(c => c.Reference).ToList();
            if (!choices.Contains("corp-small@Work") || choices.Any(c => c.EndsWith("@Mine", StringComparison.Ordinal))) return "choices: " + string.Join(",", choices);
            var (url, model) = AiChat.TestEndpoint("corp-small@Work");
            if (url != "https://llm.corp.example/v1" || model != "corp-small") return $"endpoint {url} {model}";
            if (AiChat.TestEndpoint("llama@Mine").BaseUrl != "https://gateway.corp.example/v1") return "a person's provider got past the locks";
            // Diagnostics never carries the key.
            if (Diagnostics.Redact($"auth {key} end", Diagnostics.SecretValues()).Contains(key, StringComparison.Ordinal)) return "the key in diagnostics";
            if (File.ReadAllText(Path.Combine(Settings.Directory, "settings.json")).Contains(key, StringComparison.Ordinal)) return "the key in the real settings.json";
            return null;
        }
        finally
        {
            ManagedOverlay.Current = oldOverlay;
            Settings.Update(before);
        }
    }

    private static string? ScheduledExportCheck()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bp-sched-" + Environment.ProcessId);
        var removeBefore = ScheduledExport.Remove;
        var before = Settings.Data.Clone();
        try
        {
            // When: now if there's none; a daily one is due an hour early (so it keeps its time of day); waits are an hour at most.
            var now = new DateTime(2026, 10, 11, 9, 30, 0);
            var daily = new ExportSchedule { Every = "daily" };
            var weekly = new ExportSchedule { Every = "weekly" };
            if (ScheduledExport.Wait(null, daily, now) != TimeSpan.Zero) return "none yet isn't due";
            if (ScheduledExport.Wait(now.AddHours(-2), daily, now) != TimeSpan.FromHours(1)) return "daily, 2 h ago: " + ScheduledExport.Wait(now.AddHours(-2), daily, now);
            if (ScheduledExport.Wait(now.AddHours(-23).AddMinutes(-10), daily, now) != TimeSpan.Zero) return "daily, 23 h ago isn't due";
            if (ScheduledExport.Wait(now.AddHours(-22).AddMinutes(-30), daily, now) != TimeSpan.FromMinutes(30)) return "daily, 22.5 h ago: " + ScheduledExport.Wait(now.AddHours(-22).AddMinutes(-30), daily, now);
            if (ScheduledExport.Wait(now.AddDays(-6), weekly, now) != TimeSpan.FromHours(1) || ScheduledExport.Wait(now.AddDays(-7), weekly, now) != TimeSpan.Zero) return "weekly";

            // The file, in a folder with 12 older ones and two files that aren't the schedule's; keep 10.
            Directory.CreateDirectory(dir);
            for (int i = 1; i <= 12; i++) File.WriteAllText(Path.Combine(dir, $"BetterPalette backup 2026-09-{i:00} 0930.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "BetterPalette settings 2026-09-01.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "BetterPalette backup notes.json"), "{}");
            if (ScheduledExport.Last(dir) != new DateTime(2026, 9, 12, 9, 30, 0)) return "last: " + ScheduledExport.Last(dir);
            var removed = new List<string>();
            ScheduledExport.Remove = p => { removed.Add(Path.GetFileName(p)); File.Delete(p); }; // not the real Recycle Bin
            var s = new SettingsData { DefaultCurrency = "EUR" };
            s.Quicklinks.Add(new Quicklink { Name = "Zz Sched", Url = "https://example.com/{argument}", Keyword = "zzs" });
            var snippets = new List<Snippet> { new() { Name = "Sig", Keyword = ";zzsig", Text = "Best, me" } };
            var schedule = new ExportSchedule { Every = "daily", Folder = dir, Keep = 10 };
            var path = ScheduledExport.Run(s, snippets, schedule, now);
            if (path == null || Path.GetFileName(path) != "BetterPalette backup 2026-10-11 0930.json") return "file: " + path + " " + ScheduledExport.LastError;
            var again = ScheduledExport.Run(s, snippets, schedule, now); // the same minute: a second name, never overwritten
            if (again == null || Path.GetFileName(again) != "BetterPalette backup 2026-10-11 0930 2.json") return "same minute: " + again;
            var files = ScheduledExport.Files(dir);
            if (files.Count != 10 || files.Any(f => Path.GetFileName(f.Path).StartsWith("BetterPalette backup 2026-09-0", StringComparison.Ordinal) && f.At.Day < 5)) return "kept: " + string.Join(",", files.Select(f => Path.GetFileName(f.Path)));
            if (removed.Count != 4 || !File.Exists(Path.Combine(dir, "BetterPalette settings 2026-09-01.json")) || !File.Exists(Path.Combine(dir, "BetterPalette backup notes.json"))) return "removed: " + string.Join(",", removed);
            if (ScheduledExport.Wait(ScheduledExport.Last(dir), schedule, now) != TimeSpan.FromHours(1)) return "due again right after";

            // It's a settings export with the snippets: no secrets, and Import a File… takes both.
            var text = File.ReadAllText(path);
            var root = JsonNode.Parse(text)!.AsObject();
            if ((string?)root["betterPalette"] != "settings" || root["settings"] is not JsonObject || root["snippets"] is not JsonArray { Count: 1 }) return "shape";
            var store = new SnippetStore(Path.Combine(dir, "snippets.json"));
            var result = Exchange.Import(text, new SettingsData(), store, Array.Empty<Hit>());
            if (result?.Settings is not { } back || back.DefaultCurrency != "EUR" || back.Quicklinks.All(q => q.Name != "Zz Sched") || store.All.All(x => x.Keyword != ";zzsig")) return "import: " + result?.Outcome.Detail;

            // A folder you chose that isn't there (an unplugged drive) isn't made: an error to show instead.
            if (ScheduledExport.Run(s, snippets, new ExportSchedule { Every = "daily", Folder = Path.Combine(dir, "gone", "deeper") }, now) != null || ScheduledExport.LastError == null) return "a missing folder";
            if (Directory.Exists(Path.Combine(dir, "gone"))) return "the missing folder was made";
            if (ScheduledExport.FolderOf(new ExportSchedule()) != ScheduledExport.DefaultFolder || ScheduledExport.FolderOf(new ExportSchedule { Folder = "relative" }) != ScheduledExport.DefaultFolder) return "default folder";

            // Off: no timer. On: one, armed a minute out at least (nothing is written during this check).
            var next = Settings.Data.Clone();
            next.ScheduledExport = new ExportSchedule { Every = "weekly", Folder = dir, Keep = 10 };
            Settings.Update(next);
            ScheduledExport.Configure(Settings.Data, System.Windows.Threading.Dispatcher.CurrentDispatcher);
            if (!PumpUntil(() => ScheduledExport.IsArmed, TimeSpan.FromSeconds(5))) return "no timer while on";
            next = Settings.Data.Clone();
            next.ScheduledExport.Every = "off";
            Settings.Update(next);
            ScheduledExport.Configure(Settings.Data, System.Windows.Threading.Dispatcher.CurrentDispatcher);
            if (ScheduledExport.IsArmed) return "a timer while off";
            if (ScheduledExport.Files(dir).Count != 10) return "the timer wrote a file";
            if (new SettingsData().ScheduledExport.IsOn) return "on by default";
            return null;
        }
        finally
        {
            ScheduledExport.Remove = removeBefore;
            Settings.Update(before);
            ScheduledExport.Configure(Settings.Data, System.Windows.Threading.Dispatcher.CurrentDispatcher);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string? DiagnosticsCheck()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bp-diag-" + Environment.ProcessId);
        const string blobSecret = "zz-env-value-Secret-0042", aiKey = "sk-ant-api03-ZZtestKEY1234567890", shortish = "pw-77xq-zz";
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "Logs"));
            SecretStore.Set("bp-diag-env", JsonSerializer.Serialize(new Dictionary<string, string> { ["API_TOKEN"] = blobSecret }));
            SecretStore.Set("bp-diag-key", aiKey);
            SecretStore.Set("bp-diag-short", shortish);
            var s = Settings.Data.Clone();
            s.AiBaseUrl = "https://alice:hunter2pass@llm.example.com/v1";
            var link = new Quicklink { Name = "Docs " + blobSecret, Url = "https://example.com/search?q={argument}&api_key=abcd1234efgh&lang=en", Keyword = "zzdocs" };
            s.Quicklinks.Add(link);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            File.WriteAllText(Path.Combine(dir, "Logs", "extensions.log"),
                $"2026-10-11T10:00:00.000 [x] Authorization: Bearer abcdefghijklmnop123456\n[x] token ghp_ABCDEFGHIJKLMNOPQRSTuvwxyz0123456789\n[x] env {blobSecret} in {home}\\Coding\n[x] pw {shortish}\n[x] hash 9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08\n");
            File.WriteAllText(Path.Combine(dir, "selftest.json"), """{"os": "Microsoft Windows NT 10.0.26200.0", "checks": {"a": "ok", "b": "FAIL: why", "c": "ok"}, "checkNotes": {"n": "x"}, "queries": {"notepad": []}}""");
            var entries = Diagnostics.Entries(s, Diagnostics.Live(s), Diagnostics.SecretValues(), Path.Combine(dir, "Logs"), Path.Combine(dir, "selftest.json"));
            var names = string.Join(",", entries.Select(e => e.Name));
            if (names != "about.txt,hotkeys.txt,settings.json,logs/extensions.log,selftest.json") return "entries: " + names;
            var all = string.Join("\n", entries.Select(e => e.Text));
            foreach (var leak in new[] { blobSecret, aiKey, "hunter2pass", "abcd1234efgh", "abcdefghijklmnop123456", "ghp_ABCDEFGHIJKLMNOPQRSTuvwxyz0123456789", shortish, "9f86d081884c7d659a2f" })
            {
                if (all.Contains(leak, StringComparison.Ordinal)) return "leaked: " + leak[..6] + "…";
            }
            var text = entries.ToDictionary(e => e.Name, e => e.Text);
            if (!text["settings.json"].Contains(link.Id.ToString().ToUpperInvariant(), StringComparison.Ordinal)) return "a quicklink's id (a UUID) was taken out";
            if (!text["settings.json"].Contains("lang=en", StringComparison.Ordinal) || !text["settings.json"].Contains("llm.example.com", StringComparison.Ordinal)) return "too much taken out of links";
            if (!text["logs/extensions.log"].Contains(@"%USERPROFILE%\Coding", StringComparison.Ordinal) || text["logs/extensions.log"].Contains(home, StringComparison.OrdinalIgnoreCase)) return "the profile folder in the log";
            if (!text["about.txt"].Contains("BetterPalette ", StringComparison.Ordinal) || !text["about.txt"].Contains("Windows", StringComparison.Ordinal)) return "about: " + text["about.txt"];
            if (!text["hotkeys.txt"].Contains("Keyboard hook", StringComparison.Ordinal) || !text["hotkeys.txt"].Contains("Hotkey problems", StringComparison.Ordinal)) return "hotkeys: " + text["hotkeys.txt"];
            var summary = JsonNode.Parse(text["selftest.json"])!;
            if (summary["checks"]?.GetValue<int>() != 3 || summary["passed"]?.GetValue<int>() != 2 || summary["failed"]?["b"] == null || summary["queries"] != null) return "self-test summary: " + text["selftest.json"];

            // The real thing: a zip with those files, written where asked.
            var zip = Path.Combine(dir, Diagnostics.DefaultFileName(new DateTime(2026, 10, 11, 9, 5, 0)));
            if (Path.GetFileName(zip) != "BetterPalette diagnostics 2026-10-11 0905.zip") return "file name: " + Path.GetFileName(zip);
            Diagnostics.Write(zip, s, "hooks");
            using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
            var inZip = archive.Entries.Select(e => e.FullName).ToList();
            if (!inZip.Contains("about.txt") || !inZip.Contains("settings.json") || !inZip.Contains("hotkeys.txt")) return "zip: " + string.Join(",", inZip);
            using (var r = new StreamReader(archive.GetEntry("settings.json")!.Open()))
            {
                var json = r.ReadToEnd();
                if (json.Contains(blobSecret, StringComparison.Ordinal) || json.Contains("hunter2pass", StringComparison.Ordinal) || JsonNode.Parse(json) is not JsonObject) return "the zip's settings.json";
            }
            Notes["diagnostics"] = $"{inZip.Count} files, {new FileInfo(zip).Length / 1024} KB";
            return null;
        }
        finally
        {
            SecretStore.Set("bp-diag-env", null);
            SecretStore.Set("bp-diag-key", null);
            SecretStore.Set("bp-diag-short", null);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
