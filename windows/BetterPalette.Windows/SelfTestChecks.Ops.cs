// Self-test checks for the "ops" items: the Mac's shared settings keys read in place of Windows' first ones
// (Settings.Phase5.cs, SharedKeys). Pure logic over settings JSON written here; nothing touches the user's file.

using System.Text.Json;
using System.Text.Json.Nodes;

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
