// Root search sensitivity (Raycast's Low / Medium / High; gap §1): how good a fuzzy match has to be to show at all.
// The core (core/src/matcher.rs) is shared with the Mac and keeps its one strictness: the first letter starts a word (or
// the query is one contiguous run), the rest in order anywhere. This filters its answer in the shell, per query word:
//   Low    everything the core finds (the default: as before);
//   Medium a word of the query is a run of letters anywhere in the name ("fari" → Safari), or runs that each start a
//          word, in order ("clhi" → CLipboard HIstory, "vsc" → Visual Studio Code); scattered letters go
//          ("chrm" → Chrome, "ntf" → Notification settings);
//   High   a word of the query starts a word of the name ("hist" → Clipboard History), or runs that start words next to
//          each other ("vscode" → Visual Studio Code, "wm" → Window Management); "fari" no longer finds Safari.
// The name is the title, or the keywords the item was indexed with (an app's exe name, a setting's other words). An
// alias typed exactly always shows its command. Spans and a stack buffer only: nothing is allocated per keystroke.
// Calibrated in spirit on .examples/openray/src-tauri/src/application/search.rs:62-80 (its Low default is today's
// behaviour, Medium drops scattered matches, High is stricter again), with word starts instead of score cut-offs.

using BetterPalette.Core;

namespace BetterPalette;

internal static class RootSensitivity
{
    public enum Level { Low, Medium, High }

    public static Level Parse(string? s) => s switch { "medium" => Level.Medium, "high" => Level.High, _ => Level.Low };

    /// <summary>Kinds the core matches fuzzily; answers, URLs, bangs and the web row are never filtered.</summary>
    public static bool Filtered(Kind k) => k is Kind.App or Kind.Setting or Kind.Command or Kind.System or Kind.Window or Kind.Quicklink or Kind.Snippet;

    /// <summary>Whether every word of `query` matches `text` well enough at this level.</summary>
    public static bool Passes(ReadOnlySpan<char> query, ReadOnlySpan<char> text, Level level)
    {
        if (level == Level.Low) return true;
        Span<int> buffer = stackalloc int[64];
        var starts = buffer[..WordStarts(text, buffer)];
        bool any = false;
        while (true)
        {
            query = query.TrimStart();
            if (query.Length == 0) return any;
            int end = query.IndexOfAny(' ', '\t');
            var word = end < 0 ? query : query[..end];
            query = end < 0 ? ReadOnlySpan<char>.Empty : query[end..];
            any = true;
            if (!WordPasses(word, text, starts, level)) return false;
        }
    }

    private static bool WordPasses(ReadOnlySpan<char> word, ReadOnlySpan<char> text, ReadOnlySpan<int> starts, Level level)
    {
        if (level == Level.Medium && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return Chunks(word, text, starts, 0, adjacentOnly: level == Level.High, previous: -1);
    }

    /// <summary>`word` as runs, each the start of a word of `text`, in order (next to each other when `adjacentOnly`).</summary>
    private static bool Chunks(ReadOnlySpan<char> word, ReadOnlySpan<char> text, ReadOnlySpan<int> starts, int from, bool adjacentOnly, int previous)
    {
        if (word.Length == 0) return true;
        for (int j = from; j < starts.Length; j++)
        {
            if (adjacentOnly && previous >= 0 && j != previous + 1) return false;
            int common = CommonPrefix(word, text[starts[j]..]);
            for (int len = common; len >= 1; len--)
            {
                if (Chunks(word[len..], text, starts, j + 1, adjacentOnly, j)) return true;
            }
        }
        return false;
    }

    private static int CommonPrefix(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int n = Math.Min(a.Length, b.Length), i = 0;
        while (i < n && char.ToLowerInvariant(a[i]) == char.ToLowerInvariant(b[i])) i++;
        return i;
    }

    /// <summary>Where words start, as the core sees them: the first letter, after a non-letter, a capital after a small
    /// letter, a digit after a letter.</summary>
    private static int WordStarts(ReadOnlySpan<char> text, Span<int> output)
    {
        int n = 0;
        for (int i = 0; i < text.Length && n < output.Length; i++)
        {
            char c = text[i];
            if (!char.IsLetterOrDigit(c)) continue;
            bool start = i == 0;
            if (!start)
            {
                char p = text[i - 1];
                start = !char.IsLetterOrDigit(p) || char.IsLower(p) && char.IsUpper(c) || char.IsLetter(p) && char.IsDigit(c);
            }
            if (start) output[n++] = i;
        }
        return n;
    }

    /// <summary>RefreshRoot's filter: drops the core's hits that don't pass, keeping an exactly typed alias's command.</summary>
    public static void Apply(List<Hit> found, string query, SettingsData s, CoreIndex index)
    {
        var level = Parse(s.SearchSensitivity);
        if (level == Level.Low || query.Length == 0) return;
        string? aliased = null;
        foreach (var (action, alias) in s.Aliases)
        {
            if (string.Equals(alias, query, StringComparison.OrdinalIgnoreCase)) { aliased = action; break; }
        }
        found.RemoveAll(h => Filtered(h.Kind) && h.Action != aliased
            && !Passes(query, h.Title, level) && !Passes(query, index.KeywordsOf(h.Action), level));
    }
}
