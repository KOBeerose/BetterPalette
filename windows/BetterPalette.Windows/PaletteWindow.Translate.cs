// The Translator view (ROADMAP 5.18; Windows first: the Mac only has the "hello in french" card). "Translate" in
// root search: type or paste the text, the translation appears below once you pause (Translator.cs: your AI
// provider's, so nothing is sent unless one is set up, and a managed policy still decides). ↵ copies it, Ctrl+↵
// pastes it into the app you were in, Tab goes through your languages, Ctrl+L lists every language, and ↵ on an
// empty field (or Ctrl+Shift+V) translates the clipboard. "Translate Selection" opens it on the selected text.
// A view inside Mode.Ai (PaletteWindow.Chats.cs): the result uses the conversation pane, the languages are rows.
// 2026-10-07: word and character counts under both texts; a source language (Ctrl+P: "Detect" by default, else the
// provider is told), and Swap Languages (Ctrl+S, Raycast's ⌘S): the translation becomes the text and the languages
// trade places. Ctrl+S is Save as Quicklink only on URL rows in root search, never in this view.
// 2026-10-11: Continue in AI Chat (Ctrl+Shift+A, like Send to AI Chat): a new chat with the original and the
// translation waiting as two context chips, for a follow-up ("more formal?", "why this word?").

using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    private string translateTarget = "en";
    /// <summary>The language the text is in, "" to let the provider detect it.</summary>
    private string translateFrom = "";
    /// <summary>The language list is picking the source (Ctrl+P) rather than the target (Ctrl+L).</summary>
    private bool pickingSource;
    /// <summary>The text the translation on screen is of ("" before the first one).</summary>
    private string translateSource = "";
    /// <summary>Text that came from the clipboard or the selection rather than the field; typing replaces it.</summary>
    private string? translatePasted;
    private DispatcherTimer? translateTimer;

    private const int TranslateLimit = 20_000;

    private string TranslateText
    {
        get
        {
            var text = Query.Trim().Length > 0 ? Query.Trim() : translatePasted?.Trim() ?? "";
            return text.Length > TranslateLimit ? text[..TranslateLimit] : text;
        }
    }

    private string TranslatePlaceholder() => translateFrom.Length > 0
        ? $"{Translator.LanguageName(translateFrom)} text to translate into {Translator.LanguageName(translateTarget)}…"
        : $"Text to translate into {Translator.LanguageName(translateTarget)}…";

    private void OpenTranslator(string text = "")
    {
        if (NeedsProvider()) return;
        translateTarget = Translator.Targets(Settings.Data)[0];
        translateFrom = "";
        translatePasted = text.Trim().Length > 0 ? text : null;
        translateSource = "";
        ShowAiView(AiView.Translate);
        if (translatePasted != null) TranslateNow();
    }

    /// <summary>The selection in the app you were in, translated (the palette comes back with it).</summary>
    private void TranslateSelection()
    {
        if (NeedsProvider()) return;
        var target = previousForeground;
        var app = PreviousAppName() ?? "an app";
        HidePalette();
        SelectionReader.Read(target, Dispatcher, text =>
        {
            if (text.Trim().Length == 0) { Hud.Show($"Select some text in {app} first"); return; }
            ShowPalette(Mode.Ai);
            OpenTranslator(text);
        });
    }

    /// <summary>On each keystroke: nothing is sent until you've paused for a moment.</summary>
    private void TranslateTyped()
    {
        if (Query.Trim().Length > 0) translatePasted = null;
        translateTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, (_, _) =>
        {
            translateTimer!.Stop();
            if (Mode == Mode.Ai && aiView == AiView.Translate) TranslateNow();
        }, Dispatcher);
        translateTimer.Stop();
        if (TranslateText.Length > 0 && TranslateText != translateSource && !Settings.IsTestRun) translateTimer.Start();
    }

    private Translator.Request? TranslateRequest => translateSource.Length == 0 ? null : new Translator.Request(translateSource, translateTarget, translateFrom);

    /// <summary>The translation on screen, when it's in and it is of what the field says now.</summary>
    private string? TranslationShown => TranslateRequest is { } r && translateSource == TranslateText ? Translator.Cached(r) : null;

    private void TranslateNow()
    {
        translateTimer?.Stop();
        translateSource = TranslateText;
        if (TranslateRequest is { } r)
        {
            Translator.Translation(r, () =>
            {
                if (Mode == Mode.Ai && aiView == AiView.Translate) RenderTranslator();
            });
        }
        if (Mode == Mode.Ai && aiView == AiView.Translate) RenderTranslator();
    }

    private void RenderTranslator()
    {
        var inlines = ChatText.Inlines;
        inlines.Clear();
        var secondary = (Brush)FindResource("Secondary");
        var language = Translator.LanguageName(translateTarget);
        if (TranslateRequest is not { } r)
        {
            inlines.Add(new Run($"Type or paste text to translate into {language}; it's translated when you pause.\n\n↵ copies the translation · Ctrl+↵ pastes it · Tab changes the language · Ctrl+L lists every language.\n↵ on an empty field translates the clipboard.\n\nThe text goes to {AiProviders.Label(Settings.Data.AiProvider)}, the provider in Settings → AI.") { Foreground = secondary });
        }
        else
        {
            var result = Translator.Cached(r);
            inlines.Add(new Run(language) { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = secondary });
            inlines.Add(new LineBreak());
            inlines.Add(result == null ? new Run("Translating…") { FontSize = 16, Foreground = secondary } : new Run(result) { FontSize = 16 });
            if (result != null && !result.StartsWith('⚠'))
            {
                inlines.Add(new LineBreak());
                inlines.Add(new Run(Translator.Counts(result)) { FontSize = 11, Foreground = secondary });
            }
            inlines.Add(new LineBreak());
            inlines.Add(new LineBreak());
            inlines.Add(new Run(translateFrom.Length > 0 ? $"Original · {Translator.LanguageName(translateFrom)}" : "Original") { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = secondary });
            inlines.Add(new LineBreak());
            inlines.Add(new Run(r.Text.Length > 4000 ? r.Text[..4000] + "…" : r.Text) { Foreground = secondary });
            inlines.Add(new LineBreak());
            inlines.Add(new Run(Translator.Counts(r.Text)) { FontSize = 11, Foreground = secondary });
        }
        ChatScroll.ScrollToHome();
        UpdateFooter();
    }

    private string TranslateFooter()
    {
        var language = (translateFrom.Length > 0 ? Translator.LanguageName(translateFrom) + " → " : "") + Translator.LanguageName(translateTarget);
        return TranslateRequest is { } r && Translator.Cached(r) == null ? $"Translate · {language} · translating…" : $"Translate · {language}";
    }

    private List<PaletteAction> TranslateActions()
    {
        var list = new List<PaletteAction>();
        var text = TranslateText;
        var result = TranslationShown;
        bool failed = result?.StartsWith('⚠') == true;
        if (result != null && !failed)
        {
            var app = PreviousAppName();
            list.Add(new("Copy Translation", "↵", () => Copy(result)));
            list.Add(new(app != null ? $"Paste to {app}" : "Paste Translation", "Ctrl+↵", () => PasteText(result)));
            list.Add(new("Copy Original and Translation", "Ctrl+Shift+C", () => Copy($"{translateSource}\n\n{result}")));
            list.Add(new("Continue in AI Chat", "Ctrl+Shift+A", () => ContinueInAi(result)));
        }
        else if (text.Length > 0)
        {
            list.Add(new(failed ? "Try Again" : "Translate", "↵", () =>
            {
                if (TranslateRequest is { } r && failed) Translator.Forget(r);
                TranslateNow();
            }));
        }
        else
        {
            list.Add(new("Translate Clipboard", "↵", TranslateClipboard));
        }
        list.Add(new($"Change Language… ({Translator.LanguageName(translateTarget)})", "Ctrl+L", () => { pickingSource = false; ShowAiView(AiView.Languages, AiView.Translate); }));
        list.Add(new("Next Language", "Tab", () => CycleLanguage(1)));
        list.Add(new($"Source Language… ({(translateFrom.Length > 0 ? Translator.LanguageName(translateFrom) : "Detect")})", "Ctrl+P", () => { pickingSource = true; ShowAiView(AiView.Languages, AiView.Translate); }));
        list.Add(new("Swap Languages", "Ctrl+S", SwapLanguages));
        if (text.Length > 0) list.Add(new("Translate Clipboard", "Ctrl+Shift+V", TranslateClipboard));
        return list;
    }

    /// <summary>A new chat (the model and settings picked stay, as with Ctrl+N) with the original and the translation as
    /// chips: nothing is sent until you ask, and only the chips' names are saved with the chat.</summary>
    private void ContinueInAi(string result)
    {
        var from = translateFrom.Length > 0 ? Translator.LanguageName(translateFrom) : "";
        var into = Translator.LanguageName(translateTarget);
        var source = translateSource;
        var chips = new List<AiContextChip>
        {
            new("original", $"Original{(from.Length > 0 ? " · " + from : "")} · {Translator.Counts(source)}", $"The text that was translated{(from.Length > 0 ? " (" + from + ")" : "")}:\n{source}"),
            new("translation", $"Translation · {into} · {Translator.Counts(result)}", $"Its translation into {into}:\n{result}"),
        };
        LeaveAgent();
        NewChat();
        AddChipsAndOpenChat(chips); // PaletteWindow.AiContext.cs
        Placeholder.Text = "Ask about the translation…";
    }

    private void TranslateClipboard()
    {
        var text = ClipboardHistory.ReadText();
        if (text.Trim().Length == 0) { Hud.Show("No text on the clipboard"); return; }
        SetQuery("");
        translatePasted = text;
        TranslateNow();
    }

    /// <summary>Tab: the next of your languages (Settings keeps the order; Ctrl+L puts one first).</summary>
    private void CycleLanguage(int step)
    {
        var targets = Translator.Targets(Settings.Data);
        int i = Math.Max(0, targets.IndexOf(translateTarget));
        SetTranslateTarget(targets[(i + step + targets.Count) % targets.Count], remember: false);
    }

    /// <summary>Ctrl+S: the translation (when there is one) becomes the text, and the languages trade places. With the
    /// source on Detect, the new target is the first of your languages that isn't the current one.</summary>
    private void SwapLanguages()
    {
        var result = TranslationShown;
        var oldTarget = translateTarget;
        translateTarget = translateFrom.Length > 0 ? translateFrom : Translator.Targets(Settings.Data).FirstOrDefault(c => c != oldTarget) ?? (oldTarget == "en" ? "fr" : "en");
        translateFrom = oldTarget;
        if (result != null && !result.StartsWith('⚠'))
        {
            if (result.Contains('\n') || result.Length > 300) { SetQuery(""); translatePasted = result; }
            else { translatePasted = null; SetQuery(result); }
        }
        if (aiView != AiView.Translate) return;
        Placeholder.Text = TranslatePlaceholder();
        if (TranslateText.Length > 0) TranslateNow(); else RenderTranslator();
    }

    private void SetTranslateTarget(string code, bool remember)
    {
        translateTarget = code;
        if (remember)
        {
            var next = Settings.Data.Clone();
            var list = Translator.Targets(next);
            list.Remove(code);
            list.Insert(0, code);
            next.TranslatorLanguages = list.Take(6).ToList();
            Settings.Update(next);
        }
        if (aiView != AiView.Translate) return;
        Placeholder.Text = TranslatePlaceholder();
        if (TranslateText.Length > 0) TranslateNow(); else RenderTranslator();
    }

    // ---- The language list -------------------------------------------------------------------------------

    private void RefreshLanguages()
    {
        var q = Query.Trim();
        var all = Translator.AllLanguages();
        var names = all.ToDictionary(l => l.Code, l => l.Name);
        void Add(string code, string name, string? section)
        {
            hits.Add(new Hit(Kind.Command, name, code, "lang:" + code));
            rows.Add(new Row { Title = name, Subtitle = code, Accessory = code == (pickingSource ? translateFrom : translateTarget) ? "Current" : "", Glyph = "", Section = section });
        }
        // Picking the source (Ctrl+P): "Detect language" first.
        if (pickingSource && q.Length == 0) Add("", "Detect language", "Source");
        if (q.Length == 0)
        {
            var recent = Translator.Targets(Settings.Data);
            for (int i = 0; i < recent.Count; i++) Add(recent[i], names.GetValueOrDefault(recent[i]) ?? Translator.LanguageName(recent[i]), i == 0 ? "Your languages" : null);
            bool first = true;
            foreach (var (code, name) in all.Where(l => !recent.Contains(l.Code)))
            {
                Add(code, name, first ? "All languages" : null);
                first = false;
            }
            return;
        }
        // The name in your language, its code, or any name Translator knows it by ("français", "mandarin").
        var byName = Translator.Code(q);
        foreach (var (code, name) in all.Where(l => l.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || l.Code.Equals(q, StringComparison.OrdinalIgnoreCase) || l.Code == byName)
                     .OrderByDescending(l => l.Code == byName || l.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)))
        {
            Add(code, name, null);
        }
        if (rows.Count == 0) rows.Add(new Row { Title = $"No language named like “{q}”", Glyph = "" });
    }

    private List<PaletteAction> LanguageActions() =>
        SelectedHit is { } hit && hit.Action.StartsWith("lang:", StringComparison.Ordinal)
            ? pickingSource
                ? new() { new(hit.Action == "lang:" ? "Detect the Language" : $"Translate from {hit.Title}", "↵", () => SetTranslateSource(hit.Action[5..])) }
                : new() { new($"Translate into {hit.Title}", "↵", () => { translateTarget = hit.Action[5..]; SetTranslateTarget(translateTarget, remember: true); LeaveAiList(); }) }
            : new();

    private void SetTranslateSource(string code)
    {
        translateFrom = code;
        pickingSource = false;
        LeaveAiList();
        if (aiView != AiView.Translate) return;
        Placeholder.Text = TranslatePlaceholder();
        if (TranslateText.Length > 0) TranslateNow(); else RenderTranslator();
    }

    // ---- Self-test ---------------------------------------------------------------------------------------

    internal string TestTranslateTarget => translateTarget;
    internal string TestTranslateFrom => translateFrom;

    /// <summary>Translates what's in the field now (the app waits for a pause in typing first).</summary>
    internal void TestTranslateNow() => TranslateNow();

    internal void TestOpenTranslator(string text) => OpenTranslator(text);
}
