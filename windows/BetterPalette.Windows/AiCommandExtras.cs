// AI commands, more of Raycast's (ROADMAP 6.10; Windows first): per command, Quick Fix in place (the answer replaces
// the selection in the app you're in, without the palette: the selection is read and the clipboard put back as for
// {selection}, the answer pasted over it and the clipboard put back again), and its own creativity and reasoning
// effort (AI.Tuning.cs). And "what changed": a word diff of the answer against the selection in the answer view.
//
// Kept in `windowsAiCommandOptions` (by command id) rather than on the command, so the Mac rewriting `aiCommands`
// can't drop them. The diff is a plain LCS over words, spaces and punctuation, after the common start and end are
// set aside; a middle longer than 800 tokens a side isn't compared (said so), which bounds it to ~2.5 MB for a moment.

using System.Text.Json.Serialization;

namespace BetterPalette;

/// <summary>One AI command's extra options (Windows first).</summary>
public sealed class AiCommandOptions
{
    /// <summary>Quick Fix: replace the selection in place, without opening the palette.</summary>
    public bool InPlace { get; set; }
    /// <summary>"" (the provider's default) or one of AiTuning.Creativities / AiTuning.Efforts.</summary>
    public string Creativity { get; set; } = "";
    public string Reasoning { get; set; } = "";

    [JsonIgnore] public bool IsDefault => !InPlace && Creativity.Length == 0 && Reasoning.Length == 0;
}

public sealed partial class SettingsData
{
    /// <summary>Windows first: options per AI command (key: the command's id, upper-case). A missing one is all defaults.</summary>
    public Dictionary<string, AiCommandOptions> WindowsAiCommandOptions { get => aiCommandOptions; set => aiCommandOptions = value ?? new(); }
    private Dictionary<string, AiCommandOptions> aiCommandOptions = new();

    /// <summary>Windows first: an AI command's answer shows what it changed in the selection (Ctrl+Shift+H toggles).</summary>
    public bool WindowsAiShowChanges { get; set; } = true;
}

internal static class AiCommandSettings
{
    public static string Key(Guid id) => id.ToString().ToUpperInvariant();

    public static AiCommandOptions For(AiCommand command, SettingsData s)
    {
        var o = s.WindowsAiCommandOptions.GetValueOrDefault(Key(command.Id)) ?? new AiCommandOptions();
        return new AiCommandOptions { InPlace = o.InPlace, Creativity = AiTuning.Normalize(o.Creativity, AiTuning.Creativities), Reasoning = AiTuning.Normalize(o.Reasoning, AiTuning.Efforts) };
    }

    /// <summary>Changes one command's options in `s` (an edit of a settings copy); all-default options are removed.</summary>
    public static void Edit(SettingsData s, Guid id, Action<AiCommandOptions> edit)
    {
        var key = Key(id);
        var o = s.WindowsAiCommandOptions.GetValueOrDefault(key) ?? new AiCommandOptions();
        edit(o);
        if (o.IsDefault) s.WindowsAiCommandOptions.Remove(key); else s.WindowsAiCommandOptions[key] = o;
    }

    /// <summary>A Quick Fix answer as it's pasted: a reply that is one fenced code block loses the fence; the ends trimmed.</summary>
    public static string PasteText(string answer)
    {
        var text = answer.Trim();
        var segments = AiChat.Segments(text);
        if (segments.Count == 1 && segments[0].IsCode && text.StartsWith("```", StringComparison.Ordinal)) return segments[0].Text.Trim('\n');
        return text;
    }
}

/// <summary>A word diff: what stayed, what went, what came.</summary>
internal static class WordDiff
{
    public enum Op { Same, Removed, Added }

    public readonly record struct Part(Op Op, string Text);

    public const int MaxTokens = 800;

    /// <summary>Words, runs of spaces, and single other characters.</summary>
    public static List<string> Tokens(string text)
    {
        var output = new List<string>();
        int i = 0;
        while (i < text.Length)
        {
            int start = i;
            if (char.IsLetterOrDigit(text[i])) { while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '\'' or '’' && i + 1 < text.Length && char.IsLetter(text[i + 1]))) i++; }
            else if (char.IsWhiteSpace(text[i])) { while (i < text.Length && char.IsWhiteSpace(text[i])) i++; }
            else i++;
            output.Add(text[start..i]);
        }
        return output;
    }

    /// <summary>From `before` to `after`, in order, neighbours of the same kind merged. Null when the changed middle is
    /// too long to compare.</summary>
    public static List<Part>? Compare(string before, string after)
    {
        var a = Tokens(before.ReplaceLineEndings("\n"));
        var b = Tokens(after.ReplaceLineEndings("\n"));
        int head = 0;
        while (head < a.Count && head < b.Count && a[head] == b[head]) head++;
        int tail = 0;
        while (tail < a.Count - head && tail < b.Count - head && a[^(tail + 1)] == b[^(tail + 1)]) tail++;
        int n = a.Count - head - tail, m = b.Count - head - tail;
        if (n > MaxTokens || m > MaxTokens) return null;
        var parts = new List<Part>();
        void Add(Op op, string text)
        {
            if (text.Length == 0) return;
            if (parts.Count > 0 && parts[^1].Op == op) parts[^1] = new Part(op, parts[^1].Text + text);
            else parts.Add(new Part(op, text));
        }
        for (int i = 0; i < head; i++) Add(Op.Same, a[i]);
        // LCS lengths of the middle's suffixes, then one walk forward.
        var lcs = new int[(n + 1) * (m + 1)];
        int W = m + 1;
        for (int i = n - 1; i >= 0; i--)
            for (int j = m - 1; j >= 0; j--)
                lcs[i * W + j] = a[head + i] == b[head + j] ? lcs[(i + 1) * W + j + 1] + 1 : Math.Max(lcs[(i + 1) * W + j], lcs[i * W + j + 1]);
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (a[head + x] == b[head + y]) { Add(Op.Same, a[head + x]); x++; y++; }
            else if (lcs[(x + 1) * W + y] >= lcs[x * W + y + 1]) { Add(Op.Removed, a[head + x]); x++; }
            else { Add(Op.Added, b[head + y]); y++; }
        }
        for (; x < n; x++) Add(Op.Removed, a[head + x]);
        for (; y < m; y++) Add(Op.Added, b[head + y]);
        for (int i = a.Count - tail; i < a.Count; i++) Add(Op.Same, a[i]);
        return parts;
    }

    /// <summary>"3 words removed, 5 added" (spaces and punctuation alone aren't counted as words).</summary>
    public static string Summary(List<Part> parts)
    {
        static int Words(string s) => Tokens(s).Count(t => t.Any(char.IsLetterOrDigit));
        int removed = parts.Where(p => p.Op == Op.Removed).Sum(p => Words(p.Text)), added = parts.Where(p => p.Op == Op.Added).Sum(p => Words(p.Text));
        if (removed == 0 && added == 0) return parts.Any(p => p.Op != Op.Same) ? "Only spacing and punctuation changed" : "No changes";
        return $"{removed} word{(removed == 1 ? "" : "s")} removed, {added} added";
    }
}
