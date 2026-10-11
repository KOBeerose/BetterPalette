// Configurable fallback commands (ROADMAP 5.17): the rows at the bottom of root search under "Use “q” with…".
// Which ones show and their order come from windowsFallbackCommands (Settings → General → Fallback commands):
// "files" (Search Files for “q”), "ai" (Ask AI “q”, while a provider is set), "web" (the search engine) and
// "quicklink:UUID" for any quicklink that takes an {argument}, and "script:<path>" for a script command whose first
// argument is text (2026-10-11). Unset: files, ai, web, as before.

using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>Hit.Detail on a quicklink row that is there as a fallback (so it's grouped with them).</summary>
    private const string FallbackDetail = "fallback";

    /// <summary>RefreshRoot's hook: takes the core's web-search row out and puts the chosen fallbacks last, in order.</summary>
    private static void ApplyFallbacks(List<Hit> found, string trimmed, SettingsData s)
    {
        int webAt = found.FindLastIndex(h => h.Kind == Kind.Web);
        Hit? web = webAt >= 0 ? found[webAt] : null;
        if (webAt >= 0) found.RemoveAt(webAt);
        bool words = trimmed.Length >= 2; // one letter only offers the web search, as before
        foreach (var id in s.Fallbacks())
        {
            switch (id)
            {
                case "web":
                    if (web != null) found.Add(web);
                    break;
                case "files":
                    if (words) found.Add(new Hit(Kind.Command, $"Search Files for “{trimmed}”", "Windows Search", "cmd:files:" + trimmed));
                    break;
                case "ai":
                    if (words && AiProviders.IsOn(s)) found.Add(new Hit(Kind.Command, $"Ask AI “{trimmed}”", AiProviders.Label(s.AiProvider), "cmd:ai:" + trimmed));
                    break;
                case var script when script.StartsWith("script:", StringComparison.OrdinalIgnoreCase):
                    // A script command whose first argument is text: the search fills it (ROADMAP 6.23, PaletteWindow.Scripts.cs).
                    if (words && ScriptCommands.Find(script) is { TakesText: true } sc)
                        found.Add(new Hit(Kind.Command, $"{sc.Title}: {trimmed}", "Script", $"{sc.Action}\u001f{trimmed}") { Detail = FallbackDetail });
                    break;
                default:
                    // Not when the search already is "keyword text" for that link (its row is first then).
                    if (words && QuicklinkFor(id) is { TakesArgument: true } link && !found.Exists(h => h.Action.StartsWith(link.Action + "\u001f", StringComparison.Ordinal)))
                    {
                        found.Add(new Hit(Kind.Quicklink, $"{link.Name}: {trimmed}", "Quicklink", $"{link.Action}\u001f{trimmed}") { Detail = FallbackDetail });
                    }
                    break;
            }
        }
    }
}

/// <summary>The fallback choices for Settings: the chosen ones in order, then the rest.</summary>
internal static class FallbackCatalog
{
    public sealed record Item(string Id, string Title, string Detail, bool On);

    public static List<Item> Items(SettingsData s)
    {
        var known = new List<(string Id, string Title, string Detail)>
        {
            ("files", "Search Files", "Search Files for what you typed (Windows Search)"),
            ("ai", "Ask AI", AiProviders.IsOn(s) ? $"Ask {AiProviders.Label(s.AiProvider)}" : "Shown once an AI provider is set"),
            ("web", "Web search", $"Search {s.SearchEngineLabel} (Settings → General → Search engine)"),
        };
        foreach (var q in s.Quicklinks.Where(q => q.TakesArgument && !string.IsNullOrWhiteSpace(q.Name)))
        {
            known.Add((q.Action, q.Name, $"Quicklink · {q.Place}"));
        }
        foreach (var sc in ScriptCommands.Current.Where(c => c.TakesText))
        {
            known.Add((sc.Action, sc.Title, $"Script · what you typed as its {sc.Arguments[0].Placeholder}"));
        }
        var chosen = s.Fallbacks();
        var output = new List<Item>();
        foreach (var id in chosen)
        {
            if (known.FirstOrDefault(k => k.Id == id) is { Id: not null } k && !output.Exists(o => o.Id == id)) output.Add(new(k.Id, k.Title, k.Detail, true));
        }
        foreach (var k in known)
        {
            if (!output.Exists(o => o.Id == k.Id)) output.Add(new(k.Id, k.Title, k.Detail, false));
        }
        return output;
    }

    /// <summary>The setting for a list as edited: the ids that are on, in order; null when that is the default.</summary>
    public static List<string>? ToSetting(IEnumerable<Item> items)
    {
        var on = items.Where(i => i.On).Select(i => i.Id).ToList();
        return on.SequenceEqual(SettingsData.DefaultFallbacks) ? null : on;
    }
}
