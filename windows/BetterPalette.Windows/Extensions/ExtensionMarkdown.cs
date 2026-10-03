// Detail content for extensions (a port of macos/Sources/Extensions/ExtensionMarkdown.swift's approach): Raycast's
// markdown (Detail, List.Item.Detail) and its metadata panel, as one WPF FlowDocument in the palette's dark style.
//
// Blocks, line by line: headings, paragraphs, bullet and numbered lists, block quotes, fenced code, rules and tables
// (monospaced). Inline: **bold**, *italic*, `code`, ~~strike~~, [links](url) (opened through the host's open(), so
// the same rules apply) and ![images](src) from assets, absolute paths, data: URIs and http(s) URLs (fetched once and
// cached, as row icons are; never for private domains or in test runs), with Raycast's ?raycast-width= and
// ?raycast-height= hints and <img src width height>. Metadata: labels, links, tag lists and separators as a two-column
// table after the text.

using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace BetterPalette.Extensions;

internal static partial class ExtensionMarkdown
{
    private static readonly Brush Text = Frozen(Color.FromRgb(0xF2, 0xF2, 0xF2));
    private static readonly Brush Secondary = Frozen(Color.FromRgb(0x8E, 0x8E, 0x93));
    private static readonly Brush CodeBack = Frozen(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
    private static readonly Brush LinkBrush = Frozen(Color.FromRgb(0x6C, 0xA8, 0xFF));
    private static readonly Brush Rule = Frozen(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>The document for a Detail (or an item's detail). `open` opens a link; images load asynchronously.</summary>
    public static FlowDocument Render(string? markdown, IReadOnlyList<ExtMetaEntry> metadata, InstalledExtension ext, Dispatcher ui, Action<string> open)
    {
        var doc = new FlowDocument
        {
            Foreground = Text, FontFamily = Row.TextFont, FontSize = 13.5, LineHeight = 20, PagePadding = new Thickness(18, 12, 18, 16),
            Background = Brushes.Transparent, TextAlignment = TextAlignment.Left,
        };
        foreach (var block in Blocks(markdown ?? "", ext, ui, open)) doc.Blocks.Add(block);
        if (metadata.Count > 0) doc.Blocks.Add(MetadataTable(metadata, open));
        return doc;
    }

    /// <summary>Plain text of what Render shows (tests, and the side pane's fallback).</summary>
    public static string PlainText(FlowDocument doc) => new TextRange(doc.ContentStart, doc.ContentEnd).Text.Trim();

    private static IEnumerable<Block> Blocks(string markdown, InstalledExtension ext, Dispatcher ui, Action<string> open)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        int i = 0;
        var paragraph = new List<string>();
        Block? Flush()
        {
            if (paragraph.Count == 0) return null;
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
            AddInlines(p.Inlines, string.Join(" ", paragraph.Select(l => l.Trim())), ext, ui, open);
            paragraph.Clear();
            return p;
        }
        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                if (Flush() is { } b) yield return b;
                var fence = trimmed[..3];
                var code = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].Trim().StartsWith(fence, StringComparison.Ordinal)) code.Add(lines[i++]);
                i++;
                yield return new Paragraph(new Run(string.Join("\n", code)))
                {
                    FontFamily = Mono, FontSize = 12.5, Background = CodeBack, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 2, 0, 10), LineHeight = 18,
                };
                continue;
            }
            if (trimmed.Length == 0) { if (Flush() is { } b) yield return b; i++; continue; }
            if (HeadingLine().Match(trimmed) is { Success: true } h)
            {
                if (Flush() is { } b) yield return b;
                int level = h.Groups[1].Value.Length;
                var p = new Paragraph { FontSize = level switch { 1 => 22, 2 => 18, 3 => 15.5, _ => 14 }, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, level <= 2 ? 6 : 2, 0, 6) };
                AddInlines(p.Inlines, h.Groups[2].Value, ext, ui, open);
                yield return p;
                i++;
                continue;
            }
            if (RuleLine().IsMatch(trimmed))
            {
                if (Flush() is { } b) yield return b;
                yield return new BlockUIContainer(new Border { Height = 1, Background = Rule, Margin = new Thickness(0, 6, 0, 10) });
                i++;
                continue;
            }
            if (trimmed.StartsWith('>'))
            {
                if (Flush() is { } b) yield return b;
                var quote = new List<string>();
                while (i < lines.Length && lines[i].Trim().StartsWith('>')) quote.Add(lines[i++].Trim().TrimStart('>').Trim());
                var p = new Paragraph { Foreground = Secondary, BorderBrush = Rule, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 0, 0, 0), Margin = new Thickness(0, 0, 0, 8) };
                AddInlines(p.Inlines, string.Join(" ", quote), ext, ui, open);
                yield return p;
                continue;
            }
            if (ListLine().Match(line) is { Success: true })
            {
                if (Flush() is { } b) yield return b;
                bool ordered = char.IsDigit(trimmed[0]);
                var list = new List { MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(18, 0, 0, 0) };
                while (i < lines.Length && ListLine().Match(lines[i]) is { Success: true } m)
                {
                    var p = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
                    var itemText = m.Groups[3].Value;
                    if (itemText.StartsWith("[ ] ", StringComparison.Ordinal)) itemText = "☐ " + itemText[4..];
                    else if (itemText.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase)) itemText = "☑ " + itemText[4..];
                    AddInlines(p.Inlines, itemText, ext, ui, open);
                    list.ListItems.Add(new ListItem(p));
                    i++;
                }
                yield return list;
                continue;
            }
            if (trimmed.StartsWith('|') && i + 1 < lines.Length && TableRule().IsMatch(lines[i + 1].Trim()))
            {
                if (Flush() is { } b) yield return b;
                var rows = new List<string[]>();
                while (i < lines.Length && lines[i].Trim().StartsWith('|'))
                {
                    if (!TableRule().IsMatch(lines[i].Trim())) rows.Add(lines[i].Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray());
                    i++;
                }
                yield return Table(rows, ext, ui, open);
                continue;
            }
            paragraph.Add(line);
            i++;
        }
        if (Flush() is { } last) yield return last;
    }

    private static Table Table(List<string[]> rows, InstalledExtension ext, Dispatcher ui, Action<string> open)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 10), BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 0, 1) };
        int columns = rows.Max(r => r.Length);
        for (int c = 0; c < columns; c++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        for (int r = 0; r < rows.Count; r++)
        {
            var row = new TableRow();
            for (int c = 0; c < columns; c++)
            {
                var p = new Paragraph { Margin = new Thickness(0), FontWeight = r == 0 ? FontWeights.SemiBold : FontWeights.Normal };
                AddInlines(p.Inlines, c < rows[r].Length ? rows[r][c] : "", ext, ui, open);
                row.Cells.Add(new TableCell(p) { Padding = new Thickness(6, 4, 6, 4), BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0) });
            }
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }

    private static Table MetadataTable(IReadOnlyList<ExtMetaEntry> metadata, Action<string> open)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 10, 0, 0), FontSize = 12.5 };
        table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        table.Columns.Add(new TableColumn { Width = new GridLength(2, GridUnitType.Star) });
        var group = new TableRowGroup();
        foreach (var entry in metadata)
        {
            var row = new TableRow();
            Paragraph Cell(string text, Brush brush) => new(new Run(text)) { Margin = new Thickness(0), Foreground = brush };
            switch (entry)
            {
                case ExtMetaEntry.Label l:
                    row.Cells.Add(new TableCell(Cell(l.Title, Secondary)) { Padding = new Thickness(0, 4, 8, 4) });
                    row.Cells.Add(new TableCell(Cell(l.Text, Text)) { Padding = new Thickness(0, 4, 0, 4) });
                    break;
                case ExtMetaEntry.Link k:
                    var link = new Hyperlink(new Run(k.Text)) { Foreground = LinkBrush, Cursor = System.Windows.Input.Cursors.Hand };
                    var target = k.Target;
                    link.Click += (_, _) => open(target);
                    row.Cells.Add(new TableCell(Cell(k.Title, Secondary)) { Padding = new Thickness(0, 4, 8, 4) });
                    row.Cells.Add(new TableCell(new Paragraph(link) { Margin = new Thickness(0) }) { Padding = new Thickness(0, 4, 0, 4) });
                    break;
                case ExtMetaEntry.Tags t:
                    row.Cells.Add(new TableCell(Cell(t.Title, Secondary)) { Padding = new Thickness(0, 4, 8, 4) });
                    row.Cells.Add(new TableCell(Cell(string.Join("  ·  ", t.Items), Text)) { Padding = new Thickness(0, 4, 0, 4) });
                    break;
                case ExtMetaEntry.Separator:
                    row.Cells.Add(new TableCell(new BlockUIContainer(new Border { Height = 1, Background = Rule })) { ColumnSpan = 2, Padding = new Thickness(0, 4, 0, 4) });
                    break;
            }
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }

    /// <summary>Inline markdown: images, links, code, bold, italic, strike; HTML &lt;img&gt; tags.</summary>
    private static void AddInlines(InlineCollection into, string text, InstalledExtension ext, Dispatcher ui, Action<string> open)
    {
        int at = 0;
        foreach (Match m in InlineToken().Matches(text))
        {
            if (m.Index > at) into.Add(new Run(Unescape(text[at..m.Index])));
            at = m.Index + m.Length;
            if (m.Groups["img"].Success)
            {
                into.Add(Image(m.Groups["src"].Value, null, null, ext, ui));
            }
            else if (m.Groups["html"].Success)
            {
                var tag = m.Value;
                var src = HtmlAttr(tag, "src");
                if (src != null) into.Add(Image(src, Size(HtmlAttr(tag, "width")), Size(HtmlAttr(tag, "height")), ext, ui));
            }
            else if (m.Groups["link"].Success)
            {
                var link = new Hyperlink { Foreground = LinkBrush, Cursor = System.Windows.Input.Cursors.Hand };
                AddInlines(link.Inlines, m.Groups["label"].Value, ext, ui, open);
                var target = m.Groups["href"].Value;
                link.Click += (_, _) => open(target);
                into.Add(link);
            }
            else if (m.Groups["code"].Success)
            {
                into.Add(new Run(m.Groups["code"].Value) { FontFamily = Mono, FontSize = 12.5, Background = CodeBack });
            }
            else if (m.Groups["bold"].Success)
            {
                var bold = new Bold();
                AddInlines(bold.Inlines, m.Groups["bold"].Value, ext, ui, open);
                into.Add(bold);
            }
            else if (m.Groups["italic"].Success)
            {
                var italic = new Italic();
                AddInlines(italic.Inlines, m.Groups["italic"].Value, ext, ui, open);
                into.Add(italic);
            }
            else if (m.Groups["strike"].Success)
            {
                var span = new Span { TextDecorations = TextDecorations.Strikethrough };
                AddInlines(span.Inlines, m.Groups["strike"].Value, ext, ui, open);
                into.Add(span);
            }
        }
        if (at < text.Length) into.Add(new Run(Unescape(text[at..])));
    }

    private static string Unescape(string s) => s.Replace("\\*", "*").Replace("\\_", "_").Replace("\\`", "`").Replace("\\[", "[").Replace("\\]", "]").Replace("<br>", "\n").Replace("<br/>", "\n");

    private static double? Size(string? s) => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;

    private static string? HtmlAttr(string tag, string name) =>
        Regex.Match(tag, name + @"\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>An image inline, sized by Raycast's hints (?raycast-width=&amp;raycast-height=) or the tag's, else its own size
    /// (at most the pane's width); it fills in once loaded.</summary>
    private static Inline Image(string src, double? width, double? height, InstalledExtension ext, Dispatcher ui)
    {
        var w = width ?? Size(Regex.Match(src, @"raycast-width=(\d+)").Groups[1].Value);
        var h = height ?? Size(Regex.Match(src, @"raycast-height=(\d+)").Groups[1].Value);
        var image = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = w ?? 560, MaxHeight = h ?? 420 };
        if (w != null) image.Width = w.Value;
        if (h != null) image.Height = h.Value;
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var spec = System.Text.Json.Nodes.JsonValue.Create(src.Split('?')[0].StartsWith("http", StringComparison.OrdinalIgnoreCase) ? src : src.Split('?')[0]);
        var plan = ExtensionIcons.For(spec, ext, (int)(w ?? 560), ui);
        if (plan.Image != null) image.Source = plan.Image;
        else if (plan.Lazy != null)
        {
            var proxy = new Row();
            proxy.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Row.Icon)) image.Source = proxy.Icon; };
            plan.Lazy(proxy);
        }
        return new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Bottom };
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.*?)\s*#*$")]
    private static partial Regex HeadingLine();

    [GeneratedRegex(@"^(\*\s*\*\s*\*[\s*]*|-\s*-\s*-[\s-]*|_\s*_\s*_[\s_]*)$")]
    private static partial Regex RuleLine();

    [GeneratedRegex(@"^(\s*)([-*+]|\d+[.)])\s+(.*)$")]
    private static partial Regex ListLine();

    [GeneratedRegex(@"^\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?$")]
    private static partial Regex TableRule();

    [GeneratedRegex(@"(?<img>!\[(?<alt>[^\]]*)\]\((?<src>[^)\s]+)(\s+""[^""]*"")?\))|(?<html><img\s[^>]*>)|(?<link>\[(?<label>[^\]]+)\]\((?<href>[^)\s]+)(\s+""[^""]*"")?\))|`(?<code>[^`]+)`|\*\*(?<bold>.+?)\*\*|__(?<bold>.+?)__|~~(?<strike>.+?)~~|(?<![\w*])\*(?<italic>[^*\s][^*]*?)\*(?![\w*])|(?<![\w_])_(?<italic>[^_\s][^_]*?)_(?![\w_])", RegexOptions.IgnoreCase)]
    private static partial Regex InlineToken();
}
