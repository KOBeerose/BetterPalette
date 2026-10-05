// The text selected in the app you were in (port of macos/Sources/Selection.swift), for Search Selection, AI
// commands and the {selection} placeholder. The palette takes the focus on Windows (the Mac's panel never
// activates), so the caller hides it first and the app gets the focus back before anything is read.
// 1. UI Automation: the focused element's TextPattern.GetSelection (or its nearest ancestor's: a browser page's
//    document). Instant, no side effects; on a worker thread with a time limit, since a hung app can stall UIA.
// 2. Otherwise a Ctrl+C round trip: the previous clipboard is put back afterwards and nothing is recorded.
//    Never in terminals (Ctrl+C there interrupts the running program) or password fields. Copied files (Explorer)
//    come back as paths.
// UIAutomationClient ships with WPF (System.Windows.Automation), so no package.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

internal static class SelectionReader
{
    private static readonly HashSet<string> Terminals = new(StringComparer.OrdinalIgnoreCase)
    {
        "WindowsTerminal", "OpenConsole", "conhost", "cmd", "powershell", "pwsh", "wt", "mintty", "alacritty", "wezterm-gui",
        "kitty", "Hyper", "Tabby", "putty", "MobaXterm", "ConEmu", "ConEmu64", "FluentTerminal.App", "WarpTerminal", "Warp",
    };

    /// <summary>For the self-test: answers instead of the app in front (text, files), so no window is touched.</summary>
    internal static Func<(string Text, List<string> Files)>? TestStub { get; set; }

    public static bool IsTerminal(IntPtr hwnd)
    {
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        var path = Processes.ImagePath(pid);
        return path != null && Terminals.Contains(Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>What UI Automation saw: the selected text (null: no TextPattern there), and whether it's a password field.</summary>
    internal readonly record struct Seen(string? Text, bool Password);

    /// <summary>The order, apart from the I/O: UI Automation's text when it has some; nothing from a password field or
    /// a terminal; else the Ctrl+C round trip (`copy`).</summary>
    internal static void Choose(Seen seen, bool terminal, Action<Action<string, List<string>>> copy, Action<string, List<string>> done)
    {
        if (!string.IsNullOrEmpty(seen.Text)) { done(seen.Text, new()); return; }
        if (seen.Password || terminal) { done("", new()); return; }
        copy(done);
    }

    /// <summary>Calls `done` with the selected text in `target`, or "" (UI thread; the palette is hidden first).</summary>
    public static void Read(IntPtr target, Dispatcher ui, Action<string> done) => Capture(target, ui, (text, _) => done(text));

    /// <summary>The selected text, or the selected files (copied by Explorer on Ctrl+C), in `target`. UI thread.</summary>
    public static void Capture(IntPtr target, Dispatcher ui, Action<string, List<string>> done)
    {
        if (TestStub is { } stub) { var (t, f) = stub(); done(t, f); return; }
        if (target == IntPtr.Zero || !Win32.IsWindow(target)) { done("", new()); return; }
        bool terminal = IsTerminal(target);
        Native.Paste.Focus(target);
        // A moment for the app to take the focus back, so its focused element is the one UIA reports.
        SnippetPaste.After(ui, 60, () =>
        {
            var read = Task.Run(Automation);
            Task.WhenAny(read, Task.Delay(500)).ContinueWith(_ => ui.BeginInvoke(() =>
            {
                var seen = read.IsCompletedSuccessfully ? read.Result : new Seen(null, false);
                Choose(seen, terminal, back => CopyRoundTrip(ui, back), done);
            }), TaskScheduler.Default);
        });
    }

    /// <summary>The focused element's selection, from the element or its nearest ancestor with a TextPattern. Worker thread.</summary>
    internal static Seen Automation()
    {
        try { return Automation(AutomationElement.FocusedElement); }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException) { return new(null, false); }
    }

    /// <summary>The same, from a given element (--verify-live reads its own Notepad without needing the focus).</summary>
    internal static Seen Automation(AutomationElement? element)
    {
        try
        {
            if (element == null || element.Current.ProcessId == Environment.ProcessId) return new(null, false);
            if (element.Current.IsPassword) return new(null, true);
            var walker = TreeWalker.ControlViewWalker;
            for (int depth = 0; element != null && depth < 8; depth++)
            {
                if (element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) && pattern is TextPattern text)
                {
                    var parts = text.GetSelection().Select(r => r.GetText(100_000)).Where(s => s.Length > 0);
                    return new(string.Join("\n", parts), false);
                }
                element = walker.GetParent(element);
                if (element == AutomationElement.RootElement) break;
            }
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException) { }
        return new(null, false);
    }

    /// <summary>Ctrl+C into the app in front, then the clipboard put back; `done` gets the text or the copied files.</summary>
    private static void CopyRoundTrip(Dispatcher ui, Action<string, List<string>> done)
    {
        var previous = ClipboardSnapshot.Take();
        ClipboardHistory.Shared.Ignore(true);
        uint before = Win32.GetClipboardSequenceNumber();
        Native.Paste.SendCtrlC();
        var started = DateTime.UtcNow;
        var poll = new DispatcherTimer(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(25) };
        poll.Tick += (_, _) =>
        {
            bool copied = Win32.GetClipboardSequenceNumber() != before;
            if (!copied && (DateTime.UtcNow - started).TotalMilliseconds < 400) return;
            poll.Stop();
            // A moment for the app to finish writing its formats.
            SnippetPaste.After(ui, copied ? 30 : 1, () =>
            {
                string text = "";
                var files = new List<string>();
                try
                {
                    if (copied)
                    {
                        try
                        {
                            if (Clipboard.ContainsFileDropList()) files = Clipboard.GetFileDropList().Cast<string>().ToList();
                        }
                        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException) { }
                        if (files.Count == 0) text = ClipboardHistory.ReadText();
                        previous.Restore();
                    }
                }
                finally { ClipboardHistory.Shared.Ignore(false); }
                done(text, files);
            });
        };
        poll.Start();
    }
}
