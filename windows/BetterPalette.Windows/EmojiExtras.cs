// Emoji extras (ROADMAP 5.19), the pure part: skin tones and code points. No WPF.
//
// emoji.tsv lists emoji without skin tones (as the macOS picker does). A tone is applied here, when an emoji is
// drawn, pasted or copied: the Fitzpatrick modifier (U+1F3FB…U+1F3FF) goes right after each code point that takes
// one (Unicode's Emoji_Modifier_Base), replacing a variation selector there. Sequences of several people follow
// the RGI set: couples and handshakes take the tone on each person, families take none.

using System.Text;

namespace BetterPalette;

internal static class EmojiTones
{
    /// <summary>The settings values, lightest first, with their modifier and label.</summary>
    public static readonly (string Id, int Modifier, string Label)[] All =
    {
        ("light", 0x1F3FB, "Light"), ("medium-light", 0x1F3FC, "Medium-Light"), ("medium", 0x1F3FD, "Medium"),
        ("medium-dark", 0x1F3FE, "Medium-Dark"), ("dark", 0x1F3FF, "Dark"),
    };

    /// <summary>Emoji_Modifier_Base (emoji-data.txt, Unicode 16), as inclusive ranges.</summary>
    private static readonly (int From, int To)[] Bases =
    {
        (0x261D, 0x261D), (0x26F9, 0x26F9), (0x270A, 0x270D), (0x1F385, 0x1F385), (0x1F3C2, 0x1F3C4), (0x1F3C7, 0x1F3C7),
        (0x1F3CA, 0x1F3CC), (0x1F442, 0x1F443), (0x1F446, 0x1F450), (0x1F466, 0x1F478), (0x1F47C, 0x1F47C), (0x1F481, 0x1F483),
        (0x1F485, 0x1F487), (0x1F48F, 0x1F48F), (0x1F491, 0x1F491), (0x1F4AA, 0x1F4AA), (0x1F574, 0x1F575), (0x1F57A, 0x1F57A),
        (0x1F590, 0x1F590), (0x1F595, 0x1F596), (0x1F645, 0x1F647), (0x1F64B, 0x1F64F), (0x1F6A3, 0x1F6A3), (0x1F6B4, 0x1F6B6),
        (0x1F6C0, 0x1F6C0), (0x1F6CC, 0x1F6CC), (0x1F90C, 0x1F90C), (0x1F90F, 0x1F90F), (0x1F918, 0x1F91F), (0x1F926, 0x1F926),
        (0x1F930, 0x1F939), (0x1F93C, 0x1F93E), (0x1F977, 0x1F977), (0x1F9B5, 0x1F9B6), (0x1F9B8, 0x1F9B9), (0x1F9BB, 0x1F9BB),
        (0x1F9CD, 0x1F9CF), (0x1F9D1, 0x1F9DD), (0x1FAC3, 0x1FAC5), (0x1FAF0, 0x1FAF8),
    };

    /// <summary>In the ranges above but with no toned form in the RGI set: family, people with bunny ears, wrestlers.</summary>
    private static bool NoTonedForm(int cp) => cp is 0x1F46A or 0x1F46F or 0x1F93C;

    private const int Zwj = 0x200D, Vs16 = 0xFE0F, Handshake = 0x1F91D, Heart = 0x2764;

    public static bool IsBase(int codePoint)
    {
        if (codePoint < 0x261D || NoTonedForm(codePoint)) return false;
        foreach (var (from, to) in Bases) if (codePoint >= from && codePoint <= to) return true;
        return false;
    }

    public static int? Modifier(string? tone)
    {
        foreach (var t in All) if (t.Id == tone) return t.Modifier;
        return null;
    }

    public static string Label(string? tone)
    {
        foreach (var t in All) if (t.Id == tone) return t.Label;
        return "None";
    }

    /// <summary>Whether a tone changes this emoji (so "Skin Tone…" is worth offering).</summary>
    public static bool Takes(string emoji) => Apply(emoji, "medium") != emoji;

    /// <summary>The emoji in that tone ("light" … "dark"); unchanged for "", "none", an unknown tone, or an emoji
    /// that takes none.</summary>
    public static string Apply(string emoji, string? tone)
    {
        if (Modifier(tone) is not { } modifier || emoji.Length == 0) return emoji;
        // The cheap way out for the nine in ten that can't take one: the first code point decides.
        int first = char.ConvertToUtf32(emoji, 0);
        if (!IsBase(first) && !emoji.Contains('‍')) return emoji;

        var points = new List<int>(8);
        for (int i = 0; i < emoji.Length; i += char.IsSurrogatePair(emoji, i) ? 2 : 1) points.Add(char.ConvertToUtf32(emoji, i));
        if (points.Exists(p => p is >= 0x1F3FB and <= 0x1F3FF)) return emoji; // already toned
        bool joined = points.Contains(Zwj);
        // Inside a sequence the handshake is the link between two people, not a hand to tone.
        int people = points.Count(p => IsBase(p) && !(joined && p == Handshake));
        if (people == 0) return emoji;
        if (people > 1 && !(points.Contains(Handshake) || points.Contains(Heart))) return emoji; // a family

        var sb = new StringBuilder(emoji.Length + 4 * people);
        for (int i = 0; i < points.Count; i++)
        {
            int p = points[i];
            sb.Append(char.ConvertFromUtf32(p));
            if (!IsBase(p) || (joined && p == Handshake)) continue;
            sb.Append(char.ConvertFromUtf32(modifier));
            if (i + 1 < points.Count && points[i + 1] == Vs16) i++; // the modifier replaces the variation selector
        }
        return sb.ToString();
    }

    /// <summary>Every emoji, then each one that takes a tone in its five tones: what the build packs as PNGs
    /// (--render-emoji-pack), so a toned emoji is one small decode like any other.</summary>
    public static IEnumerable<string> WithVariants(IEnumerable<string> emoji)
    {
        var list = emoji.ToList();
        foreach (var e in list) yield return e;
        foreach (var e in list)
        {
            foreach (var t in All)
            {
                var toned = Apply(e, t.Id);
                if (toned != e) yield return toned;
            }
        }
    }

    /// <summary>"U+1F44B U+1F3FD": the code points, for Copy Code Point.</summary>
    public static string CodePoints(string emoji)
    {
        var parts = new List<string>();
        for (int i = 0; i < emoji.Length; i += char.IsSurrogatePair(emoji, i) ? 2 : 1) parts.Add("U+" + char.ConvertToUtf32(emoji, i).ToString("X4"));
        return string.Join(" ", parts);
    }

    /// <summary>The emoji's own tone if it has one ("none" switches the default off for it), else the default.</summary>
    public static string For(SettingsData s, string emoji) =>
        s.EmojiSkinTone.Length == 0 && s.EmojiSkinTones.Count == 0 ? emoji
        : Apply(emoji, s.EmojiSkinTones.TryGetValue(emoji, out var own) ? own : s.EmojiSkinTone);

    /// <summary>Emoji whose custom keywords hold every word of the query (as word prefixes), in settings order.</summary>
    public static List<string> ByKeyword(IReadOnlyDictionary<string, string> keywords, string query)
    {
        var output = new List<string>();
        if (keywords.Count == 0) return output;
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return output;
        foreach (var (emoji, text) in keywords)
        {
            var own = text.ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.All(w => own.Any(o => o.StartsWith(w, StringComparison.Ordinal)))) output.Add(emoji);
        }
        return output;
    }
}
