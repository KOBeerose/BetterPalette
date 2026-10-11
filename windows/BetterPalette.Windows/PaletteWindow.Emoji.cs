// Emoji extras in the palette (ROADMAP 5.19): skin tones (a default in Settings, one emoji's own from Ctrl+K),
// pinned emoji (a "Pinned" section at the top of the grid), your own keywords, Paste and Keep Open, Copy Code Point.
// The pure part (which emoji take a tone, the sequences) is EmojiExtras.cs. Recents, pins, keywords and per-emoji
// tones are all keyed by the emoji without a tone; the tone is applied when it's drawn, pasted or copied.

using System.Windows.Threading;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>RefreshEmoji's hook, once `hits` holds the grid or the search results.</summary>
    private void AddEmojiExtras(bool searching)
    {
        var s = Settings.Data;
        if (!searching)
        {
            if (s.EmojiPins.Count == 0) return;
            hits.InsertRange(0, s.EmojiPins.Select(e => new Hit(Kind.Emoji, e, emojiNames.GetValueOrDefault(e, ""), "emoji:" + e) { Detail = "Pinned" }));
            return;
        }
        // Emoji whose own keywords match come first, ahead of what the names found.
        var mine = EmojiTones.ByKeyword(s.EmojiKeywords, Query);
        if (mine.Count == 0) return;
        hits.RemoveAll(h => mine.Contains(h.Title));
        hits.InsertRange(0, mine.Select(e => new Hit(Kind.Emoji, e, emojiNames.GetValueOrDefault(e, s.EmojiKeywords[e]), "emoji:" + e)));
    }

    /// <summary>BaseActions' emoji branch (the grid, and emoji rows in root search).</summary>
    internal int TestGridColumns => Results.Columns;

    private List<PaletteAction> EmojiActions(Hit hit)
    {
        var s = Settings.Data;
        var raw = hit.Title;
        var emoji = EmojiTones.For(s, raw);
        var list = new List<PaletteAction>
        {
            new($"Paste {emoji}", "↵", () => { RememberEmoji(raw); PasteText(emoji); }),
            new($"Copy {emoji}", "Ctrl+↵", () => { RememberEmoji(raw); Copy(emoji); }),
            new("Paste and Keep Open", "Shift+↵", () => PasteEmojiKeepOpen(raw, emoji)),
        };
        if (s.EmojiPrimaryAction == SettingsData.PrimaryCopy) // windowsEmojiPrimaryAction: ↵ copies, Ctrl+↵ pastes
            (list[0], list[1]) = (list[1] with { Shortcut = "↵" }, list[0] with { Shortcut = "Ctrl+↵" });
        if (EmojiTones.Takes(raw)) list.Add(new("Skin Tone…", "Ctrl+T", () => AskSkinTone(raw)));
        bool pinned = s.EmojiPins.Contains(raw);
        list.Add(new(pinned ? "Unpin Emoji" : "Pin Emoji", "Ctrl+Shift+P", () =>
        {
            var next = Settings.Data.Clone();
            if (pinned) next.EmojiPins.Remove(raw); else next.EmojiPins.Add(raw);
            Settings.Update(next);
            Hud.Show(pinned ? $"Unpinned {emoji}" : $"Pinned {emoji} to the top of the grid");
            Refresh(keepSelection: true);
        }));
        var keywords = s.EmojiKeywords.GetValueOrDefault(raw, "");
        list.Add(new(keywords.Length == 0 ? "Add Keywords…" : $"Edit Keywords ({keywords})…", "", () => AskEmojiKeywords(raw, keywords)));
        var points = EmojiTones.CodePoints(emoji);
        list.Add(new("Copy Code Point", "Ctrl+Shift+C", () => Copy(points, $"Copied {points}")));
        return list;
    }

    /// <summary>Pastes into the app you were in, then brings the palette back where it was (the same search, the same
    /// tile), to paste another.</summary>
    private void PasteEmojiKeepOpen(string raw, string emoji)
    {
        var (mode, query, index) = (Mode, Query, Results.SelectedIndex);
        RememberEmoji(raw);
        ClipboardHistory.CopyText(emoji);
        HidePalette();
        Paste.Into(previousForeground, Dispatcher, () =>
        {
            // Let the app take the Ctrl+V before the palette is in front again.
            var back = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(150) };
            back.Tick += (_, _) =>
            {
                back.Stop();
                ShowPalette(mode == Mode.Emoji ? Mode.Emoji : Mode.Root);
                ReturnToEmoji(mode, query, raw, index);
            };
            back.Start();
        });
    }

    /// <summary>Back in `mode` with `query` typed and the emoji selected again (its tile nearest to where it was: using
    /// it may have added it to Recently Used, one row up).</summary>
    private void ReturnToEmoji(Mode mode, string query, string raw, int index)
    {
        mode = mode == Mode.Emoji ? Mode.Emoji : Mode.Root;
        if (Mode != mode) Enter(mode);
        if (Query != query) { SetQuery(query); Refresh(); }
        SearchBox.Select(Query.Length, 0);
        var action = "emoji:" + raw;
        int at = -1;
        for (int i = Math.Max(0, index - 1); i <= index + 1 && i < hits.Count; i++) if (hits[i].Action == action) { at = i; break; }
        if (at < 0) at = hits.FindLastIndex(h => h.Action == action);
        if (at >= 0) { Select(at); SelectionChanged(); }
    }

    /// <summary>The tone for this one emoji, picked from a list in the field (each option drawn in its tone).</summary>
    private void AskSkinTone(string raw)
    {
        var (mode, query, index) = (Mode, Query, Results.SelectedIndex);
        var s = Settings.Data;
        string usual = s.EmojiSkinTone.Length == 0 ? "none" : EmojiTones.Label(s.EmojiSkinTone).ToLowerInvariant();
        var options = new List<(string Text, string? Tone)> { ($"Default ({usual}, from Settings)", null), ($"None  {raw}", "none") };
        options.AddRange(EmojiTones.All.Select(t => ($"{t.Label}  {EmojiTones.Apply(raw, t.Id)}", (string?)t.Id)));
        var current = s.EmojiSkinTones.GetValueOrDefault(raw);
        var initial = options.FirstOrDefault(o => o.Tone == current).Text ?? options[0].Text;
        Ask($"Skin tone for {raw}", initial, options.Select(o => o.Text).ToList(), text =>
        {
            var picked = options.FirstOrDefault(o => o.Text == text);
            if (picked.Text != null)
            {
                var next = Settings.Data.Clone();
                if (picked.Tone == null) next.EmojiSkinTones.Remove(raw); else next.EmojiSkinTones[raw] = picked.Tone;
                Settings.Update(next);
            }
            ReturnToEmoji(mode, query, raw, index);
        });
    }

    /// <summary>Your own search words for one emoji, typed in the field; empty removes them.</summary>
    private void AskEmojiKeywords(string raw, string current)
    {
        var (mode, query, index) = (Mode, Query, Results.SelectedIndex);
        Ask($"Keywords for {raw}", current, null, text =>
        {
            var words = string.Join(' ', text.ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Distinct());
            var next = Settings.Data.Clone();
            if (words.Length == 0) next.EmojiKeywords.Remove(raw); else next.EmojiKeywords[raw] = words;
            Settings.Update(next);
            Hud.Show(words.Length == 0 ? $"Keywords removed from {raw}" : $"“{words.Split(' ')[0]}” now finds {raw}");
            ReturnToEmoji(mode, query, raw, index);
        });
    }

    // ---- Self-test --------------------------------------------------------------------------------------

    /// <summary>The list as drawn: "§Section" headers, then "😀 title" (emoji tiles) or "title [accessory]" rows.</summary>
    internal List<string> TestRowList(int max = 60)
    {
        var output = new List<string>();
        for (int i = 0; i < rows.Count && i < max; i++)
        {
            var r = rows[i];
            if (r.Section is { } s) output.Add("§" + s);
            output.Add(r.GlyphIsEmoji ? $"{r.Glyph} {r.Title}" : r.Accessory.Length == 0 ? r.Title : $"{r.Title} [{r.Accessory}]");
        }
        return output;
    }

    /// <summary>Answers the prompt that is open (skin tone, keywords, Rename, Create AI Command, an {argument}): picks
    /// the option starting with `text`, or types it. False when no prompt is open or no option matches.</summary>
    internal bool TestAnswerPrompt(string text)
    {
        if (Mode != Mode.Prompt) return false;
        if (hits.FirstOrDefault(h => h.Action.StartsWith("prompt:option:" + text, StringComparison.Ordinal)) is { } option) { SubmitPrompt(option); return true; }
        if (hits.Count > 0 && hits[0].Action.StartsWith("prompt:option:", StringComparison.Ordinal)) return false;
        SetQuery(text);
        Refresh();
        if (hits.Count == 0) return false;
        SubmitPrompt(hits[0]);
        return true;
    }
}
