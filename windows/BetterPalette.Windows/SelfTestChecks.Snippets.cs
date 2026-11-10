// Self-test for rich-text snippets, Search Snippets' primary action and the expansion sound (Snippets.Rich.cs). Nothing
// is pasted and the real clipboard isn't touched: the data object a paste would use is built and read back.

using System.Text;
using System.Text.Json.Nodes;
using System.Windows;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void SnippetRichChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        const string Rtf = @"{\rtf1\ansi{\b Hello} world}";
        var html = SnippetRich.Build("<html><head><style>b{color:red}</style></head><body>\r\n<!--StartFragment-->", "<b>Hello</b> world", "<!--EndFragment-->\r\n</body></html>");

        Check("snippets: rich formats in snippets.json", () =>
        {
            var rich = new Snippet { Name = "Rich", Text = "Hello world" }.WithRich(new RichClip(html, Rtf));
            var plain = new Snippet { Name = "Plain", Text = "x" };
            var json = JsonNode.Parse(SnippetStore.Encode(new[] { rich, plain }))!.AsArray();
            var r = json[0]!.AsObject();
            if (r["windowsHtml"]?.GetValue<string>() != html || r["windowsRtf"]?.GetValue<string>() != Rtf) return "rich keys";
            var p = json[1]!.AsObject();
            if (string.Join(",", p.Select(k => k.Key)) != "id,keyword,name,pinned,tags,text") return "plain keys " + string.Join(",", p.Select(k => k.Key));
            var back = SnippetStore.Decode(json.ToJsonString());
            if (back[0].Rich is not { Html: { } h, Rtf: Rtf } || h != html || back[1].Rich != null) return "round trip";
            return null;
        });

        Check("snippets: CF_HTML offsets", () =>
        {
            var (before, fragment, after) = SnippetRich.Split(html);
            if (fragment != "<b>Hello</b> world" || !before.Contains("<style>") || !after.StartsWith("<!--EndFragment-->", StringComparison.Ordinal)) return $"split: {fragment}";
            // The header's byte offsets point at the fragment, with a non-ASCII fragment too.
            var built = SnippetRich.FillHtml(html, f => f.Replace("Hello", "Héllo ✓"));
            int Offset(string name) => int.Parse(System.Text.RegularExpressions.Regex.Match(built, name + @":(\d+)").Groups[1].Value);
            var bytes = Encoding.UTF8.GetBytes(built);
            var frag = Encoding.UTF8.GetString(bytes, Offset("StartFragment"), Offset("EndFragment") - Offset("StartFragment"));
            if (frag != "<b>Héllo ✓</b> world") return "offsets: " + frag;
            if (Offset("EndHTML") != bytes.Length || !Encoding.UTF8.GetString(bytes, Offset("StartHTML"), 6).StartsWith("<html>", StringComparison.Ordinal)) return "html offsets";
            // A fragment found by the header's offsets alone (no markers), and HTML with no header at all.
            var bare = "Version:0.9\r\nStartHTML:0000000105\r\nEndHTML:0000000139\r\nStartFragment:0000000117\r\nEndFragment:0000000125\r\n<html><body><i>x</i></body></html>";
            if (SnippetRich.Split(bare).Fragment != "<i>x</i>") return "offsets only: " + SnippetRich.Split(bare).Fragment;
            if (SnippetRich.Split("<b>plain html</b>").Fragment != "<b>plain html</b>") return "no header";
            return null;
        });

        Check("snippets: rich placeholders filled once, escaped", () =>
        {
            var cf = SnippetRich.Build("<html><body><!--StartFragment-->", "<p><b>Hi {argument name=&quot;who&quot;}</b>, {uuid}</p><p>{clipboard}</p>", "<!--EndFragment--></body></html>");
            var s = new Snippet { Name = "Hi", Text = "Hi {argument name=\"who\"}, {uuid}\n{clipboard}" }.WithRich(new RichClip(cf, Rtf));
            int n = 0;
            var ctx = new Placeholders.Context { Uuid = () => $"UUID-{++n}", Clipboard = _ => "a & b\nc", Arguments = new Dictionary<string, string> { ["who"] = "<Tom>" } };
            var (plain, rich) = SnippetRich.Expand(s, ctx);
            if (plain.Text != "Hi <Tom>, UUID-1\na & b\nc") return "plain: " + plain.Text;
            if (rich == null || rich.Rtf != null) return "the RTF must be left out once placeholders are filled";
            var frag = SnippetRich.Split(rich.Html!).Fragment;
            if (frag != "<p><b>Hi &lt;Tom&gt;</b>, UUID-1</p><p>a &amp; b<br>c</p>") return "html: " + frag;
            // No placeholders: the formats as copied, RTF included.
            var still = new Snippet { Name = "Still", Text = "Hello world" }.WithRich(new RichClip(html, Rtf));
            if (SnippetRich.Expand(still, ctx).Rich != still.Rich) return "unchanged formats";
            // A kept delimiter after a typed keyword goes into the HTML too.
            var suffixed = SnippetRich.WithSuffix(still.Rich, " ");
            if (suffixed?.Rtf != null || SnippetRich.Split(suffixed!.Html!).Fragment != "<b>Hello</b> world ") return "suffix";
            return null;
        });

        Check("snippets: paste rich, plain, primary action", () =>
        {
            var saved = Settings.Data.Clone();
            try
            {
                var s = new Snippet { Name = "BP Rich", Text = "Hello world" }.WithRich(new RichClip(html, Rtf));
                var (r, rich) = palette.TestInsertRich(s);
                if (r.Text != "Hello world" || rich == null || rich.Rtf != Rtf) return "rich paste";
                var data = SnippetPaste.DataFor(r.Text, rich, transient: true);
                if (!data.GetDataPresent(DataFormats.Html) || !data.GetDataPresent(DataFormats.Rtf) || data.GetData(DataFormats.UnicodeText) as string != "Hello world") return "data object formats";
                if (!ExtrasChecks.Excluded(data)) return "an expansion's paste must stay out of clipboard histories";
                if (palette.TestInsertRich(s, plain: true).Rich != null) return "Paste as Plain Text kept formatting";
                var actions = palette.TestSnippetActions(s);
                if (string.Join(", ", actions.Take(3)) != "Paste Snippet [↵], Copy Snippet [Ctrl+↵], Paste as Plain Text [Shift+↵]") return "actions: " + string.Join(", ", actions);
                var next = Settings.Data.Clone();
                next.WindowsSnippetPrimaryAction = "copy";
                Settings.Update(next);
                actions = palette.TestSnippetActions(new Snippet { Name = "Plain", Text = "x" });
                if (string.Join(", ", actions.Take(2)) != "Copy Snippet [↵], Paste Snippet [Ctrl+↵]" || actions.Any(a => a.StartsWith("Paste as Plain", StringComparison.Ordinal))) return "copy first: " + string.Join(", ", actions);
                var o = System.Text.Json.JsonSerializer.SerializeToNode(Settings.Data, Settings.Json)!.AsObject();
                if (o["windowsSnippetPrimaryAction"]?.GetValue<string>() != "copy" || o["windowsSnippetSound"]?.GetValue<string>() != "") return "settings keys";
                var d = new SettingsData { WindowsSnippetPrimaryAction = "bogus", WindowsSnippetSound = "trumpet" };
                if (d.WindowsSnippetPrimaryAction != "paste" || d.WindowsSnippetSound != "") return "unknown values";
                int plays = SnippetSound.TestPlays;
                SnippetSound.Play("");
                SnippetSound.Play("asterisk");
                if (SnippetSound.TestPlays != plays + 1) return "sound: off must be silent";
                return null;
            }
            finally { Settings.Update(saved); }
        });
    }
}
