// betterpalette:// links, as on the Mac (macos/Sources/DeepLinks.swift), so scripts, AutoHotkey, Stream Deck
// and browsers can drive the palette:
//   betterpalette://open                     show the palette
//   betterpalette://search?q=100%20usd       show it with a query
//   betterpalette://mode/clipboard           open a mode (clipboard, emoji, logos, files, ai, fonts, shortcuts…)
//   betterpalette://run?action=sys:lock      run any command by its action id (Settings → Keywords & Aliases)
//   betterpalette://settings[/page]          open Settings (general, palette, clipboard, quicklinks, keywords, ai, about,
//                                            extensions, or extensions/<name> for an installed extension's own page)
// The scheme is registered for this user (HKCU\Software\Classes\betterpalette) at launch, pointing at this exe.
// A link starts a second copy, which hands it to the running one (WM_COPYDATA) and quits.

using Microsoft.Win32;

namespace BetterPalette;

internal static class DeepLinks
{
    public const string Scheme = "betterpalette";

    /// <summary>Points the scheme at this exe (only writes when it isn't already). Not for test runs.</summary>
    public static void Register()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        var command = $"\"{exe}\" \"%1\"";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + Scheme);
            using var cmd = key.CreateSubKey(@"shell\open\command");
            if (cmd.GetValue(null) as string == command) return;
            key.SetValue(null, "URL:BetterPalette");
            key.SetValue("URL Protocol", "");
            using (var icon = key.CreateSubKey("DefaultIcon")) icon.SetValue(null, $"\"{exe}\",0");
            cmd.SetValue(null, command);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
    }

    /// <summary>The link among the command-line arguments, if any.</summary>
    public static string? FromArgs(IEnumerable<string> args) =>
        args.FirstOrDefault(a => a.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase));

    /// <summary>What a link asks for: (verb, argument). Verbs: open, search, mode, run, settings; null if unknown.</summary>
    public static (string Verb, string Argument)? Parse(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase)) return null;
        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath.Trim('/');
        string Query(string name)
        {
            foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                if (kv[0] == name) return Uri.UnescapeDataString((kv.Length > 1 ? kv[1] : "").Replace('+', ' '));
            }
            return "";
        }
        // betterpalette://oauth?code=…&state=… never reaches here: App.OpenLink hands it to McpOAuth (oauth/mcp) or
        // ExtensionOAuth first.
        return host switch
        {
            "open" => ("open", ""),
            "search" => ("search", Query("q")),
            "mode" when path.Length > 0 => ("mode", path.ToLowerInvariant()),
            "run" when Query("action").Length > 0 => ("run", Query("action")),
            "settings" => ("settings", path.ToLowerInvariant()),
            _ => null,
        };
    }
}
