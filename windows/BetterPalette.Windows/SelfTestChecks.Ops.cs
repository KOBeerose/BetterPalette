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
    }
}
