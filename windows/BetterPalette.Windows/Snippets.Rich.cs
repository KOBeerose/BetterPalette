// Rich-text snippets, what ↵ does in Search Snippets, and a sound after a keyword expands (raycast-manual-gap §8;
// Windows first).
//
// A snippet can keep the formatting it was copied with: the clipboard's "HTML Format" (CF_HTML, header and all) and
// RTF, as Clipboard History keeps them (ClipboardHistory.Rich.cs, RichClip). They're stored in snippets.json next to
// the text as `windowsHtml` / `windowsRtf` (absent for plain snippets; the Mac ignores them, and drops them if it
// rewrites the file). The text stays the snippet: it's what's searched, edited, previewed and pasted where formatting
// isn't wanted. A paste puts the text and the formats on the clipboard together, so the app picks what it takes:
// Word, Outlook, OneNote or a browser's editor the formatting, Notepad or a terminal the text.
//
// Placeholders in a rich snippet are filled in the HTML too, with the same values as the text (one UUID, one read of
// the browser tab), HTML-escaped. RTF can't be filled in safely (braces are its syntax), so a snippet whose text has
// placeholders pastes its HTML and its text, not its RTF. Editing the text in Settings drops the formatting (it would
// no longer match); "Paste as Plain Text" (Shift+↵) leaves it out.

using System.Globalization;
using System.Media;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace BetterPalette;

public sealed partial class SettingsData
{
    public const string SnippetPrimaryPaste = "paste", SnippetPrimaryCopy = "copy";
    private string windowsSnippetPrimaryAction = SnippetPrimaryPaste;
    private string windowsSnippetSound = "";

    /// <summary>What ↵ does on a snippet in Search Snippets: "paste" (the Mac's only choice) or "copy"; Ctrl+↵ does the other.</summary>
    public string WindowsSnippetPrimaryAction
    {
        get => windowsSnippetPrimaryAction;
        set => windowsSnippetPrimaryAction = value == SnippetPrimaryCopy ? SnippetPrimaryCopy : SnippetPrimaryPaste;
    }

    /// <summary>A Windows sound after a typed keyword expands: "" (off, the default), "asterisk", "beep", "exclamation" or "question".</summary>
    public string WindowsSnippetSound
    {
        get => windowsSnippetSound;
        set => windowsSnippetSound = SnippetSound.Names.Contains(value) ? value : "";
    }
}

internal static partial class SnippetRich
{
    /// <summary>The snippet's text and, for a rich one, its formats, with the placeholders filled in once for both.</summary>
    public static (Placeholders.Result Plain, RichClip? Rich) Expand(Snippet s, Placeholders.Context ctx)
    {
        if (s.Rich is not { } rich) return (s.Expanded(ctx), null);
        if (Placeholders.Tokens(s.Text).Count == 0 && !HasPlaceholders(rich.Html)) return (s.Expanded(ctx), rich);
        // The same values in both: UUIDs remembered in order, the browser tab read once per format.
        var uuids = new List<string>();
        int next = 0;
        var tabs = new Dictionary<string, string>();
        string Tab(string format) => tabs.TryGetValue(format, out var t) ? t : tabs[format] = ctx.BrowserTab(format);
        var plainCtx = ctx with { Uuid = () => { var u = ctx.Uuid(); uuids.Add(u); return u; }, BrowserTab = Tab };
        var plain = Placeholders.Expand(s.Text, plainCtx, s.Name);
        string? html = null;
        if (rich.Html != null)
        {
            var htmlCtx = ctx with { Uuid = () => next < uuids.Count ? uuids[next++] : ctx.Uuid(), BrowserTab = Tab, Encode = HtmlText };
            html = FillHtml(rich.Html, fragment => Placeholders.Expand(DecodeInsidePlaceholders(fragment), htmlCtx, s.Name).Text);
        }
        return (plain, html == null ? null : new RichClip(html, null)); // RTF can't be filled in: the HTML and the text go
    }

    /// <summary>A kept delimiter after a typed keyword goes in the HTML too (the RTF is left out then).</summary>
    public static RichClip? WithSuffix(RichClip? rich, string suffix)
    {
        if (rich == null || suffix.Length == 0) return rich;
        return rich.Html == null ? null : new RichClip(FillHtml(rich.Html, f => f + HtmlText(suffix)), null);
    }

    private static bool HasPlaceholders(string? html) => html != null && Placeholders.Tokens(DecodeInsidePlaceholders(html)).Count > 0;

    /// <summary>A value as HTML text: escaped, line breaks as &lt;br&gt;.</summary>
    internal static string HtmlText(string value) => WebUtility.HtmlEncode(value).Replace("\r\n", "\n").Replace("\n", "<br>");

    [GeneratedRegex(@"\{[a-z][a-z-]*(?:[ |][^{}<>\r\n]*)?\}")]
    private static partial Regex BraceGroup();

    /// <summary>An editor writes {argument name="who"} as {argument name=&amp;quot;who&amp;quot;}: entities inside brace groups are decoded.</summary>
    internal static string DecodeInsidePlaceholders(string html) =>
        html.Contains('&') ? BraceGroup().Replace(html, m => m.Value.Contains('&') ? WebUtility.HtmlDecode(m.Value) : m.Value) : html;

    // ---- CF_HTML ----------------------------------------------------------------------------------------------

    private const string StartMarker = "<!--StartFragment-->", EndMarker = "<!--EndFragment-->";

    /// <summary>The fragment of a CF_HTML string (between the markers, else the header's offsets, else all of it).</summary>
    internal static (string Before, string Fragment, string After) Split(string cfHtml)
    {
        var body = cfHtml;
        int lt = cfHtml.IndexOf('<');
        if (cfHtml.StartsWith("Version:", StringComparison.Ordinal) && lt > 0) body = cfHtml[lt..]; // the header goes; it's rebuilt
        int start = body.IndexOf(StartMarker, StringComparison.OrdinalIgnoreCase), end = body.IndexOf(EndMarker, StringComparison.OrdinalIgnoreCase);
        if (start >= 0 && end > start) return (body[..(start + StartMarker.Length)], body[(start + StartMarker.Length)..end], body[end..]);
        if (Offset(cfHtml, "StartFragment") is int sf && Offset(cfHtml, "EndFragment") is int ef && sf < ef)
        {
            var bytes = Encoding.UTF8.GetBytes(cfHtml);
            if (ef <= bytes.Length && lt >= 0)
            {
                int headerBytes = Encoding.UTF8.GetByteCount(cfHtml[..lt]);
                if (sf >= headerBytes)
                {
                    var before = Encoding.UTF8.GetString(bytes, headerBytes, sf - headerBytes);
                    return (before + StartMarker, Encoding.UTF8.GetString(bytes, sf, ef - sf), EndMarker + Encoding.UTF8.GetString(bytes, ef, bytes.Length - ef));
                }
            }
        }
        return ("<html><body>" + StartMarker, body, EndMarker + "</body></html>");
    }

    private static int? Offset(string cfHtml, string name)
    {
        var m = Regex.Match(cfHtml, "^" + name + @":(-?\d+)\s*$", RegexOptions.Multiline);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : null;
    }

    /// <summary>A CF_HTML string with a header whose byte offsets match (what Word and browsers check).</summary>
    internal static string Build(string before, string fragment, string after)
    {
        const string Template = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        int header = Encoding.UTF8.GetByteCount(string.Format(CultureInfo.InvariantCulture, Template, 0, 0, 0, 0));
        int startFragment = header + Encoding.UTF8.GetByteCount(before);
        int endFragment = startFragment + Encoding.UTF8.GetByteCount(fragment);
        int endHtml = endFragment + Encoding.UTF8.GetByteCount(after);
        return string.Format(CultureInfo.InvariantCulture, Template, header, endHtml, startFragment, endFragment) + before + fragment + after;
    }

    /// <summary>`cfHtml` with its fragment changed by `fill`, the header rebuilt.</summary>
    internal static string FillHtml(string cfHtml, Func<string, string> fill)
    {
        var (before, fragment, after) = Split(cfHtml);
        return Build(before, fill(fragment), after);
    }
}

/// <summary>The sound after a typed keyword expands (Settings → Snippets), Windows' own system sounds.</summary>
internal static class SnippetSound
{
    public static readonly string[] Names = { "", "asterisk", "beep", "exclamation", "question" };
    public static readonly (string Name, string Label)[] Choices = { ("", "Off"), ("asterisk", "Asterisk"), ("beep", "Default beep"), ("exclamation", "Exclamation"), ("question", "Question") };

    /// <summary>Test runs count the plays instead of making a noise.</summary>
    internal static int TestPlays;

    public static void Play(string name)
    {
        if (name.Length == 0) return;
        if (Settings.IsTestRun) { TestPlays++; return; }
        (name switch
        {
            "asterisk" => SystemSounds.Asterisk,
            "exclamation" => SystemSounds.Exclamation,
            "question" => SystemSounds.Question,
            _ => SystemSounds.Beep,
        }).Play();
    }
}
