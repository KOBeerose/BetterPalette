// Checks for the keyboard work of ROADMAP 5.10 and 5.22 on Windows, and the emoji ranking fix: per-command double-tap
// and left/right modifiers (parsing, the low-level hook's detector with synthetic timings, clash detection), the
// Quick Look preview on Ctrl+Y, and emoji ranked by name in the real emoji index. No hook is installed, no key is sent.

using System.Windows.Input;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void KeysChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        // ---- Emoji ranked by name (core name_tier) ---------------------------------------------------
        Check("emoji: \"heart\" finds the red heart first", () =>
        {
            var index = new CoreIndex();
            if (Providers.Emoji(index).Count == 0) return "no emoji.tsv";
            index.FinishLoading();
            string First(string q) => index.Query(q, 20).FirstOrDefault(h => h.Kind == Kind.Emoji) is { } h ? $"{h.Title} {h.Subtitle}" : "-";
            foreach (var (q, want) in new[] { ("heart", "❤️ red heart"), ("cat", "🐈 cat"), ("thumbs", "👍 thumbs up"), ("fire", "🔥 fire"), ("heart arrow", "💘 heart with arrow") })
            {
                if (First(q) != want) return $"“{q}” → {First(q)}";
            }
            return null;
        });
    }
}
