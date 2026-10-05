// Settings added with ROADMAP 5.8, 5.9 and 5.21 on Windows first. The Mac is to port them (windows/PARITY.md), so the
// keys are the shared, unprefixed ones it will use; until then it ignores them.
//   clipboardKeepForever   bool    never delete by age. A separate key, not clipboardRetentionDays = 0: the Mac reads 0 days
//                                  as "delete everything now" (macos/Sources/ClipboardHistory.swift pruneCutoff).
//   clipboardPrimaryAction string  "paste" (default) | "copy": what ↵ does on a clipboard item.
//   clipboardOcr           string  "idle" (default) | "off": read the text in copied images in the background.
//   scriptsDirectories     [path]  more script-command folders, on top of scriptsDirectory.
//   quicklinks[].icon      string  "" (the site's or the file's own icon) | an emoji | an image file.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterPalette;

public sealed partial class SettingsData
{
    public const string PrimaryPaste = "paste", PrimaryCopy = "copy";
    public const string OcrIdle = "idle", OcrOff = "off";

    /// <summary>Unpinned items are never deleted for their age (the 1,000-item cap and a managed ClipboardMaxDays still apply).</summary>
    public bool ClipboardKeepForever { get; set; }

    /// <summary>What ↵ does on a clipboard item: paste into the app you were in, or copy it (Ctrl+↵ does the other).</summary>
    public string ClipboardPrimaryAction { get => clipboardPrimaryAction; set => clipboardPrimaryAction = value == PrimaryCopy ? PrimaryCopy : PrimaryPaste; }
    private string clipboardPrimaryAction = PrimaryPaste;

    /// <summary>Text in copied images: read in the background while the PC is idle, or never (Copy Text (OCR) still reads one on demand).</summary>
    public string ClipboardOcr { get => clipboardOcr; set => clipboardOcr = value == OcrOff ? OcrOff : OcrIdle; }
    private string clipboardOcr = OcrIdle;

    /// <summary>More folders of script commands, scanned after ScriptsDirectory ("~" and %VARS% expand).</summary>
    public List<string> ScriptsDirectories { get => scriptsDirectories; set => scriptsDirectories = value ?? new(); }
    private List<string> scriptsDirectories = new();

    /// <summary>How long unpinned clipboard items are kept, in days, or null for no age limit. A managed cap always wins.</summary>
    [JsonIgnore]
    public int? ClipboardRetentionLimit => ClipboardRetentionFor(ClipboardKeepForever, ClipboardRetentionDays, ManagedPolicy.Current.ClipboardMaxDays);

    /// <summary>The rule on its own (the self-test): the policy's cap wins over "forever" and over a longer choice.</summary>
    internal static int? ClipboardRetentionFor(bool forever, int days, int? cap)
    {
        int? mine = forever ? null : Math.Max(1, days);
        if (cap is not { } max) return mine;
        return Math.Max(1, mine is { } d ? Math.Min(d, max) : max);
    }
}

public sealed partial class Quicklink
{
    /// <summary>"" = automatic (a web link's own favicon, a file's icon, the "Open with" program's); else an emoji, or the
    /// path of an image file (png, ico, jpg, bmp, gif).</summary>
    public string Icon { get => icon; set => icon = value ?? ""; }
    private string icon = "";

    /// <summary>Keys this build doesn't know, written back unchanged.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public static readonly string[] IconImageExtensions = { ".png", ".ico", ".jpg", ".jpeg", ".bmp", ".gif" };

    /// <summary>The icon when it's an emoji (not a path, not a word).</summary>
    [JsonIgnore]
    public string? IconEmoji
    {
        get
        {
            var s = Icon.Trim();
            if (s.Length == 0 || s.Length > 16 || s.Contains('\\') || s.Contains('/') || s.Contains('.')) return null;
            var rune = s.EnumerateRunes().First();
            bool symbol = rune.Value >= 0x1F000 || (rune.Value >= 0x2190 && System.Text.Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.OtherSymbol or System.Globalization.UnicodeCategory.MathSymbol);
            // Keycaps (1️⃣) and © ® start with an ASCII or Latin-1 character followed by the emoji variation selector.
            return symbol || s.Contains('️') ? s : null;
        }
    }

    /// <summary>The icon when it's a local image file ("~" and %VARS% expand); never a URL (no network for an icon).</summary>
    [JsonIgnore]
    public string? IconFile
    {
        get
        {
            var s = Icon.Trim().Trim('"');
            if (s.Length == 0 || IconEmoji != null || s.Contains("://", StringComparison.Ordinal)) return null;
            if (!IconImageExtensions.Contains(Path.GetExtension(s).ToLowerInvariant())) return null;
            if (s.StartsWith('~')) s = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + s[1..].Replace('/', '\\');
            s = Environment.ExpandEnvironmentVariables(s);
            return Path.IsPathRooted(s) ? s : null;
        }
    }

    /// <summary>The {argument}s the link asks for, in order (several, with defaults and options: Placeholders.cs).</summary>
    internal List<Placeholders.Argument> Arguments() => Url.Contains("{argument", StringComparison.Ordinal) ? Placeholders.Arguments(Url) : new();

    public Quicklink Clone() => new()
    {
        Id = Id, Name = Name, Keyword = Keyword, Url = Url, OpenWith = OpenWith, Tags = Tags.ToList(), Icon = Icon,
        Extra = Extra == null ? null : new Dictionary<string, JsonElement>(Extra),
    };
}
