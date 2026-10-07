// getContent's formats, rebuilt from the page's accessibility tree (ExtensionBrowser.UiNode): the Windows stand-in for
// the Mac's page script (markdownFunction in macos/Sources/Extensions/ExtensionBrowser.swift), which runs inside the page
// and reads the DOM. Here only what UI Automation exposes is known: each element's role (control type, localized type,
// ARIA role), its name (an element's text, a link's label, an image's alt), a link's address (its value) and a
// heading's level (AriaProperties "level=N"). Pure: the self-test feeds it made-up trees.
//
// - markdown: reader-style, as on the Mac: from the main landmark or article when there is one; navigation, footer
//   (contentinfo), aside (complementary), forms, search and controls are left out. Headings, paragraphs, links, lists
//   (nested by indentation), tables, quotes, rules, bold, italic and code. Images have no address here and are left out.
// - text: every block's text on its own line (the fallback when the browser has no TextPattern for the page).
// - html: a plain document with the same blocks as elements, escaped. Not the page's own source.

using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace BetterPalette.Extensions;

internal static partial class ExtensionBrowser
{
    private enum Style { Markdown, Text, Html }

    private static readonly HashSet<string> ControlTypes = new(StringComparer.Ordinal)
    {
        "Button", "Edit", "ComboBox", "CheckBox", "RadioButton", "Slider", "Spinner", "ScrollBar", "MenuBar", "Menu", "ToolBar", "ProgressBar", "SplitButton", "TitleBar",
    };
    private static readonly HashSet<string> LeftOutOfReader = new(StringComparer.Ordinal)
    {
        "navigation", "contentinfo", "content information", "complementary", "form", "search",
    };
    private static readonly HashSet<string> InlineKinds = new(StringComparer.Ordinal)
    {
        "text", "strong", "emphasis", "code", "mark", "time", "superscript", "subscript", "deletion", "insertion", "abbreviation", "link",
    };
    private static readonly HashSet<string> BlockKinds = new(StringComparer.Ordinal)
    {
        "paragraph", "heading", "list", "list item", "listitem", "table", "article", "section", "region", "main", "blockquote", "figure", "document", "group",
    };

    /// <summary>The page in a format: "markdown", "text" or "html".</summary>
    internal static string Render(UiNode document, string format)
    {
        var style = format switch { "text" => Style.Text, "html" => Style.Html, _ => Style.Markdown };
        var writer = new PageWriter(style);
        var root = style == Style.Markdown ? FirstOf(document, "main") ?? FirstOf(document, "article") ?? document : document;
        writer.Blocks(root, 0);
        var title = document.Name.Trim();
        switch (style)
        {
            case Style.Markdown:
                if (!writer.HasTopHeading && title.Length > 0) writer.Out.Insert(0, "# " + title);
                return string.Join("\n\n", writer.Out);
            case Style.Text:
                return string.Join("\n", writer.Out);
            default:
                return "<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>" + WebUtility.HtmlEncode(title) + "</title></head><body>\n"
                       + string.Join("\n", writer.Out) + "\n</body></html>";
        }
    }

    /// <summary>The first element (breadth-first) whose role is `role` ("main", "article").</summary>
    private static UiNode? FirstOf(UiNode root, string role)
    {
        var level = new List<UiNode> { root };
        while (level.Count > 0)
        {
            var next = new List<UiNode>();
            foreach (var n in level)
            {
                foreach (var c in n.Children)
                {
                    if (c.Role == role || c.Kind == role) return c;
                    next.Add(c);
                }
            }
            level = next;
        }
        return null;
    }

    private static bool IsHeading(UiNode n) => n.Role == "heading" || n.Kind.StartsWith("heading", StringComparison.Ordinal);
    private static bool IsList(UiNode n) => n.Type == "List" || n.Kind == "list" || n.Role == "list";
    private static bool IsListItem(UiNode n) => n.Type == "ListItem" || n.Kind is "list item" or "listitem" || n.Role == "listitem";
    private static bool IsTable(UiNode n) => n.Type is "Table" or "DataGrid" || n.Kind is "table" or "grid" || n.Role is "table" or "grid";
    private static bool IsRow(UiNode n) => n.Kind == "row" || n.Role == "row";

    private static bool IsInline(UiNode n) =>
        !IsHeading(n) && !BlockKinds.Contains(n.Kind) && !BlockKinds.Contains(n.Role)
        && (n.Type is "Text" or "Hyperlink" or "Image" || InlineKinds.Contains(n.Kind) || InlineKinds.Contains(n.Role));

    [GeneratedRegex(@"(?:^|;)\s*level=(\d)", RegexOptions.CultureInvariant)]
    private static partial Regex AriaLevel();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    private static int Level(UiNode n)
    {
        if (AriaLevel().Match(n.Aria) is { Success: true } m) return Math.Clamp(m.Groups[1].Value[0] - '0', 1, 6);
        var digit = n.Kind.FirstOrDefault(char.IsDigit);
        return digit != default ? Math.Clamp(digit - '0', 1, 6) : 2;
    }

    /// <summary>A link's address, when it's one an extension can use.</summary>
    private static string? Href(string value) =>
        Uri.TryCreate(value.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto" or "ftp" or "file" ? value.Trim() : null;

    private sealed class PageWriter(Style style)
    {
        public readonly List<string> Out = new();
        public bool HasTopHeading;
        private int budget = 400_000;

        private bool Skip(UiNode n)
        {
            if (budget-- <= 0) return true;
            if (n.Type is "ScrollBar" or "Edit" or "ComboBox" or "Slider" or "Spinner" or "ProgressBar") return true;
            return style == Style.Markdown && (ControlTypes.Contains(n.Type) || LeftOutOfReader.Contains(n.Kind) || LeftOutOfReader.Contains(n.Role));
        }

        private string Escape(string s) => style == Style.Html ? WebUtility.HtmlEncode(s) : s;

        /// <summary>Inline pieces joined: a space where the page's text has none between two words.</summary>
        private static string Join(IEnumerable<string> pieces)
        {
            var sb = new StringBuilder();
            foreach (var p in pieces)
            {
                if (p.Length == 0) continue;
                if (sb.Length > 0 && !char.IsWhiteSpace(sb[^1]) && !char.IsWhiteSpace(p[0]) && ".,;:!?)]}%'’\"".IndexOf(p[0]) < 0 && "([{".IndexOf(sb[^1]) < 0) sb.Append(' ');
                sb.Append(p);
            }
            return Spaces().Replace(sb.ToString(), " ");
        }

        /// <summary>An element's content as one line: text, links, emphasis.</summary>
        public string Inline(UiNode n)
        {
            if (Skip(n)) return "";
            if (n.Type == "Image") return "";
            if (n.Type == "Hyperlink" || n.Kind == "link" || n.Role == "link")
            {
                var label = (n.Children.Count > 0 ? Join(n.Children.Select(Inline)) : Escape(Spaces().Replace(n.Name, " "))).Trim();
                if (label.Length == 0) label = Escape(Spaces().Replace(n.Name, " ").Trim());
                if (Href(n.Value) is not { } href || label.Length == 0) return label;
                return style switch
                {
                    Style.Markdown => $"[{label}]({href})",
                    Style.Html => $"<a href=\"{WebUtility.HtmlEncode(href)}\">{label}</a>",
                    _ => label,
                };
            }
            var inner = n.Children.Count > 0 ? Join(n.Children.Select(Inline)) : Escape(Spaces().Replace(n.Name, " "));
            var kind = n.Kind.Length > 0 ? n.Kind : n.Role;
            if (inner.Trim().Length == 0 || style == Style.Text) return inner;
            var t = inner.Trim();
            return (kind, style) switch
            {
                ("strong", Style.Markdown) => $"**{t}**",
                ("emphasis", Style.Markdown) => $"_{t}_",
                ("code", Style.Markdown) => $"`{t}`",
                ("strong", Style.Html) => $"<b>{t}</b>",
                ("emphasis", Style.Html) => $"<i>{t}</i>",
                ("code", Style.Html) => $"<code>{t}</code>",
                _ => inner,
            };
        }

        private void Paragraph(string text, bool quote = false)
        {
            text = text.Trim();
            if (text.Length == 0) return;
            Out.Add(style switch
            {
                Style.Markdown => quote ? "> " + text.Replace("\n", "\n> ", StringComparison.Ordinal) : text,
                Style.Html => quote ? $"<blockquote>{text}</blockquote>" : $"<p>{text}</p>",
                _ => text,
            });
        }

        /// <summary>The blocks under `n`, in order: runs of inline content become paragraphs.</summary>
        public void Blocks(UiNode n, int depth)
        {
            var run = new List<string>();
            void Flush()
            {
                Paragraph(Join(run));
                run.Clear();
            }
            foreach (var c in n.Children)
            {
                if (Skip(c)) continue;
                if (IsHeading(c))
                {
                    Flush();
                    var text = Inline(c).Trim();
                    if (text.Length == 0) continue;
                    int level = Level(c);
                    if (level == 1) HasTopHeading = true;
                    Out.Add(style switch { Style.Markdown => new string('#', level) + " " + text, Style.Html => $"<h{level}>{text}</h{level}>", _ => text });
                }
                else if (IsList(c))
                {
                    Flush();
                    if (List(c, depth) is { Length: > 0 } list) Out.Add(list); else Blocks(c, depth);
                }
                else if (IsTable(c))
                {
                    Flush();
                    if (Table(c) is { Length: > 0 } table) Out.Add(table); else Blocks(c, depth);
                }
                else if (c.Type == "Separator")
                {
                    Flush();
                    if (style == Style.Markdown) Out.Add("---"); else if (style == Style.Html) Out.Add("<hr>");
                }
                else if (IsInline(c)) run.Add(Inline(c));
                else if (c.Children.Count == 0) continue; // an empty box, or a container's own label (aria-label): not page text
                else if (c.Children.All(x => IsInline(x) || Skip(x)))
                {
                    Flush();
                    Paragraph(Join(c.Children.Select(Inline)), quote: c.Kind == "blockquote" || c.Role == "blockquote");
                }
                else
                {
                    Flush();
                    Blocks(c, depth);
                }
            }
            Flush();
        }

        private string List(UiNode list, int depth)
        {
            var items = list.Children.Where(IsListItem).ToList();
            if (items.Count == 0) return "";
            var lines = new List<string>();
            foreach (var li in items)
            {
                var text = Join(li.Children.Where(x => !IsList(x) && !Skip(x)).Select(Inline)).Trim();
                if (text.Length == 0 && li.Children.Count == 0) text = Escape(Spaces().Replace(li.Name, " ").Trim());
                var nested = li.Children.Where(IsList).Select(x => List(x, depth + 1)).Where(x => x.Length > 0).ToList();
                switch (style)
                {
                    case Style.Markdown:
                        if (text.Length > 0) lines.Add(new string(' ', depth * 2) + "- " + text);
                        lines.AddRange(nested);
                        break;
                    case Style.Html:
                        lines.Add("<li>" + text + string.Concat(nested) + "</li>");
                        break;
                    default:
                        if (text.Length > 0) lines.Add(text);
                        lines.AddRange(nested);
                        break;
                }
            }
            return style == Style.Html ? "<ul>" + string.Concat(lines) + "</ul>" : string.Join("\n", lines);
        }

        private string Table(UiNode table)
        {
            var rows = new List<UiNode>();
            void Collect(UiNode n)
            {
                foreach (var c in n.Children)
                {
                    if (IsRow(c)) rows.Add(c);
                    else if (!IsTable(c)) Collect(c);
                }
            }
            Collect(table);
            if (rows.Count == 0) return "";
            var cells = rows.Select(r => r.Children.Where(c => !Skip(c)).Select(c => Inline(c).Trim()).ToList()).Where(r => r.Count > 0).ToList();
            if (cells.Count == 0) return "";
            switch (style)
            {
                case Style.Markdown:
                    var lines = cells.Select(r => "| " + string.Join(" | ", r.Select(x => x.Replace("|", "\\|", StringComparison.Ordinal))) + " |").ToList();
                    lines.Insert(1, "|" + string.Concat(Enumerable.Repeat(" --- |", cells[0].Count)));
                    return string.Join("\n", lines);
                case Style.Html:
                    return "<table>" + string.Concat(cells.Select(r => "<tr>" + string.Concat(r.Select(x => $"<td>{x}</td>")) + "</tr>")) + "</table>";
                default:
                    return string.Join("\n", cells.Select(r => string.Join("\t", r)));
            }
        }
    }
}
