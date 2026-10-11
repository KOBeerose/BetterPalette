// Script commands in the palette (the Mac's Palette.swift script parts): root rows (an inline script's last output
// line as its subtitle, refreshed when shown and stale), arguments asked in the field one at a time (a dropdown's
// choices as rows, a password masked), needsConfirmation, and the output: silent/compact → a HUD with the last line;
// inline → the row's subtitle and a HUD; fullOutput → the whole output in the palette (Mode.ScriptOutput), ↵ copies it.
// Same class as PaletteWindow.xaml.cs. Also the "Welcome Tour" command (Onboarding.cs).

using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BetterPalette.Core;

namespace BetterPalette;

public partial class PaletteWindow
{
    /// <summary>`inline` scripts: the last output line per script, and when it ran.</summary>
    private readonly Dictionary<string, (string Text, DateTime At)> inlineOutput = new();
    private readonly HashSet<string> inlineRunning = new();
    private string scriptOutputText = "";
    private bool scriptRunning;
    /// <summary>A password argument being typed: the real text (the field shows bullets).</summary>
    private StringBuilder? maskedInput;
    private const char Bullet = '•';

    /// <summary>The tray's and the command's "Welcome Tour".</summary>
    public event Action? WelcomeTourRequested;

    /// <summary>For the self-test: called instead of running a script (nothing runs).</summary>
    internal Action<ScriptCommand, List<string>>? TestScriptRunner { get; set; }

    private static bool IsScript(string action) => action.StartsWith("script:", StringComparison.Ordinal);

    // ---- Rows -----------------------------------------------------------------------------------------------

    private Row ScriptRow(Hit hit, string? section)
    {
        var script = ScriptCommands.Find(hit.Action);
        // @raycast.description in place of the package, by @raycast.author (ROADMAP 6.23); a fallback row keeps "Script".
        var subtitle = script is { Description.Length: > 0 } && hit.Detail != FallbackDetail ? script.Description : hit.Subtitle;
        if (script is { Mode: "inline" })
        {
            RefreshInline(script);
            subtitle = inlineOutput.TryGetValue(script.Action, out var last) ? last.Text : "…";
        }
        Action<Row>? lazy = null;
        if (script?.Icon is { } emoji) lazy = EmojiIcon(emoji);
        else if (script?.IconFile is { } file) lazy = r => LoadIconFile(file, r);
        else if (script?.IconUrl is { } url) lazy = r => ScriptIcons.Request(url, cached => Dispatcher.BeginInvoke(() => LoadIconFile(cached, r))); // ScriptIcons.cs
        return new Row
        {
            Title = hit.Title, Subtitle = subtitle, Accessory = script is { Author.Length: > 0 } ? $"Script · {script.Author}" : "Script", Section = section,
            Glyph = script?.Icon ?? GlyphCommand, GlyphIsEmoji = script?.Icon != null, LazyIcon = lazy,
        };
    }

    /// <summary>An @raycast.icon image file, decoded small off the UI thread.</summary>
    private void LoadIconFile(string file, Row row)
    {
        int px = Math.Max(32, IconPixels());
        Task.Run(() =>
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(file);
                image.DecodePixelWidth = px;
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                image.Freeze();
                Dispatcher.BeginInvoke(() => row.Icon = image);
            }
            catch (Exception e) when (e is IOException or NotSupportedException or ArgumentException or FormatException or InvalidOperationException) { }
        });
    }

    /// <summary>`inline` scripts run again when shown and older than their refreshTime (only if no argument is required).</summary>
    private void RefreshInline(ScriptCommand script)
    {
        if (inlineOutput.TryGetValue(script.Action, out var last) && (DateTime.UtcNow - last.At).TotalSeconds < script.RefreshSeconds) return;
        if (script.Arguments.Any(a => !a.Optional) || !inlineRunning.Add(script.Action)) return;
        ScriptCommands.Run(script, Array.Empty<string>(), (ok, output) => Dispatcher.BeginInvoke(() =>
        {
            inlineRunning.Remove(script.Action);
            var line = ScriptCommands.LastLine(output);
            inlineOutput[script.Action] = (ok ? line : "⚠ " + line, DateTime.UtcNow);
            if (shown && Mode == Mode.Root) Refresh(keepSelection: true);
        }), TimeSpan.FromSeconds(60));
    }

    // ---- Running ----------------------------------------------------------------------------------------------

    private void RunScriptHit(Hit hit)
    {
        if (ScriptCommands.Find(hit.Action) is not { } script) { Hud.Show("That script isn't in the scripts folder any more"); return; }
        // As a fallback command ("script:path␟what you searched"): the search is its first argument, the rest are asked.
        int cut = hit.Action.IndexOf('\u001f');
        var given = new List<string>();
        if (cut >= 0 && script.TakesText) given.Add(script.Arguments[0].PercentEncoded ? Uri.EscapeDataString(hit.Action[(cut + 1)..]) : hit.Action[(cut + 1)..]);
        RecordChoice(script.Action);
        // From a command's own hotkey the palette is hidden: it opens to ask (as a snippet's arguments do).
        if ((script.Arguments.Count > given.Count || script.NeedsConfirmation) && !shown && TestScriptRunner == null) ShowPalette(Mode.Root);
        CollectScriptArguments(script, given.Count, given, values =>
        {
            if (!script.NeedsConfirmation) { RunScript(script, values); return; }
            Ask($"Run “{script.Title}”?", "Run", new() { "Run", "Cancel" }, choice =>
            {
                if (choice == "Run") RunScript(script, values);
            });
        });
    }

    /// <summary>Each argument in the field, in order: a dropdown's choices as rows, a password masked, the placeholder as the prompt.</summary>
    private void CollectScriptArguments(ScriptCommand script, int index, List<string> values, Action<List<string>> done)
    {
        if (index >= script.Arguments.Count)
        {
            while (values.Count > 0 && values[^1].Length == 0) values.RemoveAt(values.Count - 1); // as the Mac: nothing typed, no argument
            done(values);
            return;
        }
        var a = script.Arguments[index];
        var title = Capitalized(a.Placeholder) + (a.Optional ? " (optional)" : "");
        void Got(string value)
        {
            if (a.IsDropdown) value = a.Choices.FirstOrDefault(c => c.Title == value) is { Title: not null } pick ? pick.Value : value;
            if (value.Length == 0 && !a.Optional)
            {
                Hud.Show($"{script.Title} needs {a.Placeholder}");
                CollectScriptArguments(script, index, values, done); // ask again
                return;
            }
            values.Add(a.PercentEncoded ? Uri.EscapeDataString(value) : value);
            CollectScriptArguments(script, index + 1, values, done);
        }
        if (a.IsDropdown) Ask(title, a.Choices[0].Title, a.Choices.Select(c => c.Title).ToList(), Got);
        else if (a.IsPassword) AskMasked(title, Got);
        else Ask(title, "", null, Got);
        ModeChipText.Text = script.Title + " · " + title;
    }

    /// <summary>silent/compact → a HUD with the last output line; inline → the row's subtitle (and a HUD); fullOutput → the output here.</summary>
    private void RunScript(ScriptCommand script, List<string> arguments)
    {
        if (TestScriptRunner is { } test) { test(script, arguments); if (script.Mode == "fullOutput") ShowScriptOutput(script, "Running…", running: true); return; }
        if (script.Mode == "fullOutput")
        {
            if (!shown) ShowPalette(Mode.Root);
            ShowScriptOutput(script, $"Running {script.Title}…", running: true);
        }
        else
        {
            HidePalette();
        }
        ScriptCommands.Run(script, arguments, (ok, output) => Dispatcher.BeginInvoke(() =>
        {
            var last = ScriptCommands.LastLine(output);
            if (script.Mode == "fullOutput")
            {
                scriptRunning = false;
                scriptOutputText = output + (ok ? "" : "\n\n⚠ exited with an error");
                if (Mode == Mode.ScriptOutput) RenderScriptOutput();
            }
            else if (script.Mode == "inline")
            {
                inlineOutput[script.Action] = (ok ? last : "⚠ " + last, DateTime.UtcNow);
                Hud.Show(ok ? (last.Length == 0 ? $"{script.Title} done" : last) : $"{script.Title} failed");
            }
            else if (!ok)
            {
                Hud.Show($"{script.Title} failed{(last.Length == 0 ? "" : ": " + last)}");
            }
            else if (last.Length > 0 || script.Mode != "silent")
            {
                Hud.Show(last.Length == 0 ? $"{script.Title} done" : last);
            }
        }));
    }

    private void ShowScriptOutput(ScriptCommand script, string text, bool running)
    {
        scriptOutputText = text;
        scriptRunning = running;
        Enter(Mode.ScriptOutput);
        ModeChipText.Text = script.Title;
    }

    /// <summary>The output, monospaced, in the conversation pane (the Mac's detail pane), from the top.</summary>
    private void RenderScriptOutput()
    {
        var inlines = ChatText.Inlines;
        inlines.Clear();
        var text = scriptOutputText.Length == 0 ? "(no output)" : scriptOutputText;
        if (text.Length > 200_000) text = "…" + text[^200_000..];
        inlines.Add(new Run(text) { FontFamily = CodeFont, FontSize = 12.5 });
        ChatScroll.ScrollToHome();
        UpdateFooter();
    }

    private string ScriptFooter() => scriptRunning ? "Running…" : "Script output";

    private List<PaletteAction> ScriptOutputActions()
    {
        var text = scriptOutputText;
        return new() { new("Copy Output", "↵", () => { if (!scriptRunning) Copy(text); }) };
    }

    private List<PaletteAction> ScriptActions(Hit hit)
    {
        var path = ScriptCommands.Find(hit.Action)?.Path ?? hit.Action["script:".Length..];
        var list = new List<PaletteAction>
        {
            new("Run Script", "↵", () => Open(hit)),
            new("Edit Script", "Ctrl+E", () => { HidePalette(); EditScript(path); }),
            new("Show in Explorer", "Ctrl+Shift+O", () => { HidePalette(); ShowInExplorer(path); }),
            new("Copy Path", "Ctrl+Shift+C", () => Copy(path)),
        };
        if (ScriptCommands.Find(hit.Action) is { AuthorUrl.Length: > 0 } script)
            list.Add(new(script.Author.Length > 0 ? $"Open {script.Author}'s Page" : "Open the Author's Page", "", () => { HidePalette(); ShellOpen(script.AuthorUrl); }));
        return list;
    }

    /// <summary>The "edit" verb (never "open": for .py, .cmd and .js that would run it), else Notepad.</summary>
    private static void EditScript(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true, Verb = "edit" })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception)
        {
            var start = new System.Diagnostics.ProcessStartInfo("notepad.exe") { UseShellExecute = false };
            start.ArgumentList.Add(path);
            System.Diagnostics.Process.Start(start)?.Dispose();
        }
    }

    // ---- The masked prompt (password arguments) ------------------------------------------------------------

    private void AskMasked(string title, Action<string> submit)
    {
        Ask(title, "", null, submit);
        maskedInput = new StringBuilder();
        Placeholder.Text = title + " (hidden)…";
    }

    /// <summary>Whatever reached the field (typing, paste, Backspace) goes into the hidden text; the field shows bullets.</summary>
    private void AbsorbMaskedText()
    {
        if (maskedInput == null) return;
        var text = Query;
        int bullets = text.Count(c => c == Bullet);
        if (bullets < maskedInput.Length) maskedInput.Length = bullets; // deleted from the end
        foreach (var c in text) if (c != Bullet && !char.IsControl(c)) maskedInput.Append(c);
        SetQuery(new string(Bullet, maskedInput.Length));
        Refresh();
    }

    /// <summary>Keys for script modes: scrolling the output; in a masked prompt, no copying the bullets out or moving the caret.</summary>
    private bool HandleScriptKey(Key key, ModifierKeys mods)
    {
        if (Mode == Mode.ScriptOutput)
        {
            switch (key)
            {
                case Key.Up when mods == ModifierKeys.None: ChatScroll.ScrollToVerticalOffset(ChatScroll.VerticalOffset - 48); return true;
                case Key.Down when mods == ModifierKeys.None: ChatScroll.ScrollToVerticalOffset(ChatScroll.VerticalOffset + 48); return true;
                case Key.PageUp: ChatScroll.PageUp(); return true;
                case Key.PageDown: ChatScroll.PageDown(); return true;
            }
            return false;
        }
        if (Mode == Mode.Prompt && maskedInput != null)
        {
            if (key is Key.Left or Key.Right or Key.Home or Key.End or Key.Delete) return true;
            if (mods == ModifierKeys.Control && key is Key.C or Key.X or Key.Z or Key.Y) return true;
        }
        return false;
    }

    // ---- Self-test ---------------------------------------------------------------------------------------------

    /// <summary>Scripts through the palette, with a fake runner (nothing runs): the row, the arguments asked in order (dropdown
    /// choices as rows, the password masked), the confirmation, and what reached the runner.</summary>
    internal Dictionary<string, string> TestScripts(ScriptCommand script)
    {
        var output = new Dictionary<string, string>();
        var ran = new List<string>();
        TestScriptRunner = (s, args) => ran.Add($"{s.Title}({string.Join("|", args)})");
        try
        {
            var hit = new Hit(Kind.Command, script.Title, "Script", script.Action);
            var row = RowFor(hit, null);
            output["row"] = $"{row.Title} [{row.Subtitle}] {row.Accessory} emoji:{row.GlyphIsEmoji}";
            output["actions"] = string.Join(", ", ScriptActions(hit).Select(a => a.Shortcut.Length == 0 ? a.Title : $"{a.Title} [{a.Shortcut}]"));
            Enter(Mode.Root);
            RunScriptHit(hit);
            var steps = new List<string>();
            // Dropdown: the choices are the rows; pick the second.
            steps.Add($"{Mode.Id()} {ModeChipText.Text}: {string.Join(",", hits.Select(h => h.Title))}");
            Select(1);
            RunAction(0);
            // Password: typed text becomes bullets.
            steps.Add($"{Mode.Id()} {ModeChipText.Text}");
            SearchBox.Text = "s3";
            SearchBox.Text = SearchBox.Text + "cret";
            steps.Add($"field “{Query}”");
            RunAction(0);
            // Text, optional: left empty.
            steps.Add($"{Mode.Id()} {ModeChipText.Text}");
            RunAction(0);
            // Confirmation.
            steps.Add($"{Mode.Id()} {ModeChipText.Text}: {string.Join(",", hits.Select(h => h.Title))}");
            RunAction(0);
            output["flow"] = string.Join(" | ", steps);
            output["ran"] = string.Join(", ", ran);
            output["after"] = $"{Mode.Id()} {ScriptFooter()} {string.Join(",", Actions().Select(a => a.Title))}";
            Enter(Mode.Root);
        }
        finally { TestScriptRunner = null; }
        return output;
    }
}
