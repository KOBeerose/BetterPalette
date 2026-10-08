// "hello in french", "translate merci to english", "tr bonjour into spanish": a translation card in root search
// (port of macos/Sources/Translator.swift). Windows has no in-box translation API, so it's your AI provider's
// (Settings → AI), and the card shows only when one is set: nothing is sent until you've picked one. Results are
// cached per (text, language) for the run; the card fills in when the translation arrives.

using System.Globalization;
using BetterPalette.Core;

namespace BetterPalette;

internal static class Translator
{
    /// <summary>target: a language code ("fr"); source: the language it's in, "" to let the provider tell (the card always does).</summary>
    public sealed record Request(string Text, string Target, string Source = "");

    private static readonly Dictionary<Request, string> Cache = new();
    private static readonly HashSet<Request> Pending = new();
    private static volatile Dictionary<string, string>? languages;
    private static int warming;

    /// <summary>Language names in English, in your language and in their own → codes ("french", "français" → "fr").</summary>
    private static Dictionary<string, string> Languages
    {
        get
        {
            if (languages != null) return languages;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
            {
                var code = c.TwoLetterISOLanguageName;
                if (code.Length != 2 || c.Name != code) continue; // "fr", not "fr-CA", "zh-Hant" or the invariant culture
                foreach (var name in new[] { c.EnglishName, c.NativeName, c.DisplayName })
                {
                    var n = Plain(name);
                    if (n.Length > 0) map.TryAdd(n, code);
                }
            }
            map["chinese"] = "zh"; map["mandarin"] = "zh"; map["brazilian"] = "pt"; map["darija"] = "ar";
            return languages = map;
        }
    }

    /// <summary>"Chinese (Simplified)" → "chinese".</summary>
    private static string Plain(string name)
    {
        int paren = name.IndexOf('(');
        return (paren > 0 ? name[..paren] : name).Trim().ToLowerInvariant();
    }

    public static string? Code(string name) => Languages.GetValueOrDefault(name.Trim().ToLowerInvariant());

    /// <summary>"hello world in french" → ("hello world", "fr"): the last " in ", " to " or " into " followed by a language name.</summary>
    public static Request? Parse(string query)
    {
        var q = query.Trim();
        foreach (var prefix in new[] { "translate ", "tr " })
        {
            if (q.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) q = q[prefix.Length..];
        }
        var lower = q.ToLowerInvariant();
        foreach (var sep in new[] { " in ", " to ", " into " })
        {
            int at = lower.LastIndexOf(sep, StringComparison.Ordinal);
            if (at < 0) continue;
            var text = q[..at];
            if (Code(lower[(at + sep.Length)..]) is { } code && text.Trim().Length > 0) return new Request(text, code);
        }
        return null;
    }

    public static string LanguageName(string code)
    {
        try
        {
            var name = Plain(CultureInfo.GetCultureInfo(code).DisplayName);
            return name.Length == 0 ? code : CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name);
        }
        catch (CultureNotFoundException) { return code; }
    }

    /// <summary>The cached translation, or null after starting one (`done` runs on the UI thread when it lands).</summary>
    public static string? Translation(Request r, Action done)
    {
        if (Cache.TryGetValue(r, out var hit)) return hit;
        if (!Pending.Add(r)) return null;
        var ui = TaskScheduler.FromCurrentSynchronizationContext();
        Translate(r).ContinueWith(t =>
        {
            Cache[r] = t.Result;
            Pending.Remove(r);
            done();
        }, ui);
        return null;
    }

    /// <summary>For the self-test and snapshots: a translation as if it had come back.</summary>
    internal static void Seed(Request r, string text) => Cache[r] = text;

    // ---- The Translator view (PaletteWindow.Translate.cs) ----------------------------------------------------

    /// <summary>A failed translation ("⚠ …") isn't kept: asking again tries again.</summary>
    public static void Forget(Request r) => Cache.Remove(r);

    /// <summary>The translation if it's in already; never starts one.</summary>
    public static string? Cached(Request r) => Cache.GetValueOrDefault(r);

    /// <summary>Every language the picker lists: (code, name in your language), by name.</summary>
    public static List<(string Code, string Name)> AllLanguages()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new List<(string, string)>();
        foreach (var c in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            var code = c.TwoLetterISOLanguageName;
            if (code.Length != 2 || c.Name != code || !seen.Add(code)) continue;
            output.Add((code, LanguageName(code)));
        }
        return output.OrderBy(l => l.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The view's target languages, the current one first: yours from settings, or else your Windows
    /// language and a few common ones.</summary>
    public static List<string> Targets(SettingsData s)
    {
        var mine = s.TranslatorLanguages.Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0).Distinct().ToList();
        if (mine.Count > 0) return mine;
        var ui = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return new[] { ui, "en", "fr", "es", "de", "it" }.Where(c => c.Length == 2).Distinct().Take(5).ToList();
    }

    /// <summary>The prompt the provider gets (the Mac's, word for word).</summary>
    public static string Prompt(Request r) =>
        $"Translate {(r.Source.Length > 0 ? $"from {LanguageName(r.Source)} " : "")}into {LanguageName(r.Target)}. Reply with the translation only, no quotes or notes.\n\n{r.Text}";

    /// <summary>"12 words · 64 characters" (the Translator view, under each text, as Raycast's): words are runs of
    /// non-space with a letter or digit; characters are what you'd count on screen (text elements), spaces included.</summary>
    public static string Counts(string text)
    {
        int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));
        int characters = Placeholders.TextElements(text.ReplaceLineEndings("\n"));
        return $"{words:N0} word{(words == 1 ? "" : "s")} · {characters:N0} character{(characters == 1 ? "" : "s")}";
    }

    private static async Task<string> Translate(Request r)
    {
        if (!AiProviders.IsOn(Settings.Data)) return "⚠ Pick an AI provider in Settings → AI to translate";
        try { return await AiChat.Quick(Prompt(r), feature: AiFeatures.Translator).ConfigureAwait(false); }
        catch (InvalidOperationException e) { return "⚠ " + e.Message; } // off, or blocked by a managed policy: say which
        catch (Exception e) when (e is not OutOfMemoryException) { return "⚠ Translation failed"; }
    }

    /// <summary>The root-search row for a query, or null: "Translating…" until the answer is in (then `refresh`).
    /// Its card reads Original → language, as on the Mac.</summary>
    public static Hit? RootHit(string query, Action refresh)
    {
        if (!AiProviders.IsOn(Settings.Data)) return null;
        // The language table (every culture's names) is built off the UI thread, so no keystroke waits for it.
        if (languages == null)
        {
            if (Interlocked.Exchange(ref warming, 1) == 0) Task.Run(() => _ = Languages);
            return null;
        }
        if (Parse(query) is not { } r) return null;
        var text = Translation(r, refresh) ?? "Translating…";
        var language = LanguageName(r.Target);
        return new Hit(Kind.Glance, text, $"Translation · {language}", "copy:" + text)
        {
            Detail = Answers.WorldClock.Card(r.Text, "Original", text, language),
        };
    }
}
