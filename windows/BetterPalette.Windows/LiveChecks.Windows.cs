// --verify-live, the checks that need another app's window: menus read and run for real (a helper window of our own
// with a classic menu, one with a WPF menu, 7-Zip's File Manager read-only, and a Notepad this run starts), that
// Notepad's selection through UI Automation, and a PrintWindow capture of it. Nothing here sends keys or clicks:
// menus are read from the menu handle or through UI Automation patterns, the selection is made with TextPattern's
// Select, and the only items run are the helper's own Ping and Notepad's View › Status bar (twice, so it ends as
// it was). Only processes this run started are closed.

using System.Diagnostics;
using System.Windows.Automation;
using BetterPalette.Native;

namespace BetterPalette;

internal sealed partial class LiveChecks
{
    private static uint PidOf(IntPtr hwnd) { Win32.GetWindowThreadProcessId(hwnd, out uint pid); return pid; }

    private static List<IntPtr> VisibleWindows(Func<IntPtr, bool> match)
    {
        var list = new List<IntPtr>();
        Win32.EnumWindows((h, _) => { if (Win32.IsWindowVisible(h) && match(h)) list.Add(h); return true; }, IntPtr.Zero);
        return list;
    }

    private static string Describe(IntPtr hwnd) => hwnd == IntPtr.Zero ? "nothing" : MenuItems.AppOf(hwnd).Name;

    private static string Paths(IEnumerable<MenuCommand> commands) => string.Join(";", commands.Select(c => c.Path + (c.Shortcut.Length > 0 ? "=" + c.Shortcut : "")));

    /// <summary>Menus of the window's menu bar that are open right now (UI Automation), and its process's extra visible windows (popups).</summary>
    private static (int Expanded, int Popups) OpenMenus(IntPtr hwnd)
    {
        int expanded = 0;
        try
        {
            if (MenuItems.MenuBar(hwnd) is { } bar)
            {
                foreach (AutomationElement item in bar.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem)))
                {
                    if (item.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var p) && p is ExpandCollapsePattern e && e.Current.ExpandCollapseState is ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded) expanded++;
                }
            }
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        uint pid = PidOf(hwnd);
        var cls = new char[64];
        int popups = VisibleWindows(h => h != hwnd && PidOf(h) == pid && new string(cls, 0, Win32.GetClassName(h, cls, cls.Length)) is var c
                                         && (c == "#32768" || c.Contains("Popup", StringComparison.OrdinalIgnoreCase) || c.Contains("Flyout", StringComparison.OrdinalIgnoreCase))).Count;
        return (expanded, popups);
    }

    private static string ReadShared(string file)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException) when (i < 5) { Thread.Sleep(30); }
        }
    }

    private (Process Process, IntPtr Window, string Marker) StartHelper(string kind)
    {
        var marker = Path.Combine(work, $"helper-{kind}.txt");
        File.WriteAllText(marker, "");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var a in new[] { "--live-helper", kind, marker }) start.ArgumentList.Add(a);
        var p = Process.Start(start)!;
        owned.Add(p.Id);
        for (int i = 0; i < 150; i++)
        {
            Thread.Sleep(100);
            var line = ReadShared(marker).Split('\n').FirstOrDefault(l => l.StartsWith("hwnd=", StringComparison.Ordinal));
            if (line != null && long.TryParse(line[5..].Trim(), out long handle)) { Thread.Sleep(300); return (p, (IntPtr)handle, marker); }
            if (p.HasExited) break;
        }
        throw new InvalidOperationException($"the {kind} helper window didn't come up");
    }

    private void End(Process p)
    {
        try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        p.Dispose();
    }

    private void MenuChecks()
    {
        foreach (var kind in new[] { "classic", "wpf" })
        {
            var label = kind == "classic" ? "menu items: a classic menu bar, read and run (own helper window)" : "menu items: UI Automation, read and run (own WPF helper window)";
            Check(label, 60, saw =>
            {
                var (process, hwnd, marker) = StartHelper(kind);
                try
                {
                    var front = Win32.GetForegroundWindow();
                    var sw = Stopwatch.StartNew();
                    var set = MenuItems.Load(hwnd).GetAwaiter().GetResult();
                    long ms = sw.ElapsedMilliseconds;
                    var after = Win32.GetForegroundWindow();
                    bool automation = set.Commands.Count > 0 && set.Commands.All(c => c.ViaAutomation);
                    saw.Add($"{set.Commands.Count} commands in {ms} ms through {(automation ? "UI Automation" : "the menu handle")}");
                    saw.Add(after == front ? "the foreground window didn't change" : $"foreground went from {Describe(front)} to {Describe(after)}");
                    if (set.Problem != null) return set.Problem;
                    // WPF doesn't hand its InputGestureText to UI Automation clients: its items come without shortcuts.
                    var expected = kind == "wpf" ? string.Join(";", LiveHelper.ExpectedPaths.Split(';').Select(p => p.Split('=')[0])) : LiveHelper.ExpectedPaths;
                    if (Paths(set.Commands) != expected) return "read " + Paths(set.Commands);
                    if (automation != (kind == "wpf")) return "read through the wrong path";
                    if (after != front && PidOf(after) == process.Id)
                    {
                        // Known for WPF: opening a menu puts the app in menu mode, which activates it. The palette waits it out and takes the focus back.
                        if (kind != "wpf") return "reading the menus brought the app to the front";
                        saw.Add("(a WPF app activates itself while its menus are read; the palette stays up and takes the focus back)");
                    }
                    Thread.Sleep(300);
                    var open = OpenMenus(hwnd);
                    if (kind == "wpf") saw.Add(open.Expanded == 0 ? "no menu left open after reading" : $"{open.Expanded} menu(s) left open after reading");
                    if (open.Expanded > 0) return "a menu was left open";

                    var ping = set.Commands.First(c => c.Title == "Ping");
                    sw.Restart();
                    if (MenuItems.Run(hwnd, ping) is { } problem) return "Run: " + problem;
                    bool ran = false;
                    for (int i = 0; i < 40 && !ran; i++) { Thread.Sleep(75); ran = ReadShared(marker).Contains("ping", StringComparison.Ordinal); }
                    saw.Add(ran ? $"Edit › Ping ran in the app ({sw.ElapsedMilliseconds} ms)" : "Edit › Ping never ran");
                    if (!ran) return "the item didn't run";
                    Thread.Sleep(300);
                    open = OpenMenus(hwnd);
                    if (kind == "wpf") saw.Add(open.Expanded == 0 ? "no menu left open after running" : $"{open.Expanded} menu(s) left open after running");
                    int pings = ReadShared(marker).Split('\n').Count(l => l.Trim() == "ping");
                    if (pings != 1) return $"the item ran {pings} times";
                    return open.Expanded == 0 ? null : "a menu was left open after running the item";
                }
                finally { End(process); }
            });
        }

        Check("menu items: 7-Zip File Manager's real menu bar (read-only)", 40, saw =>
        {
            var exe = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                .Select(f => Path.Combine(Environment.GetFolderPath(f), "7-Zip", "7zFM.exe")).FirstOrDefault(File.Exists);
            if (exe == null) throw new SkipException("7-Zip isn't installed (no other unelevated classic-menu app to start)");
            var process = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })!;
            owned.Add(process.Id);
            try
            {
                IntPtr hwnd = IntPtr.Zero;
                for (int i = 0; i < 80 && hwnd == IntPtr.Zero; i++)
                {
                    Thread.Sleep(100);
                    hwnd = VisibleWindows(h => PidOf(h) == process.Id && DesktopNative.GetMenu(h) != IntPtr.Zero).FirstOrDefault();
                }
                if (hwnd == IntPtr.Zero) return "its window (with a menu bar) didn't come up in 8 s";
                Thread.Sleep(500);
                var front = Win32.GetForegroundWindow();
                var sw = Stopwatch.StartNew();
                var nodes = MenuItems.ReadWin32(hwnd);
                double readMs = sw.Elapsed.TotalMilliseconds;
                var set = MenuItems.Load(hwnd).GetAwaiter().GetResult();
                var after = Win32.GetForegroundWindow();
                saw.Add($"{set.AppName} ({set.AppKey}): {set.Commands.Count} commands, read from the handle in {readMs:0.0} ms");
                saw.Add("menus " + string.Join(", ", nodes.Select(n => $"{n.Title} {MenuItems.Flatten(new[] { n }).Count}")));
                saw.Add(after == front ? "the foreground window didn't change" : $"foreground went from {Describe(front)} to {Describe(after)}");
                var withShortcut = set.Commands.Where(c => c.Shortcut.Length > 0).Take(3).Select(c => $"{c.Path} [{c.Shortcut}]").ToList();
                if (withShortcut.Count > 0) saw.Add("e.g. " + string.Join(", ", withShortcut));
                if (set.Problem != null) return set.Problem;
                if (set.Commands.Any(c => c.ViaAutomation)) return "a window with a menu handle was read through UI Automation";
                if (set.Commands.Any(c => c.Title.Length == 0 || c.Title.Contains('\t') || c.Title.Contains('&') && !c.Title.Contains(" & ", StringComparison.Ordinal))) return "a title kept its accelerator or mnemonic: " + set.Commands.First(c => c.Title.Contains('\t') || c.Title.Contains('&')).Title;
                if (set.Commands.Any(c => c.CommandId == 0)) return "a command without an id (it couldn't be run): " + set.Commands.First(c => c.CommandId == 0).Path;
                if (set.Commands.GroupBy(c => c.Path).Any(g => g.Count() > 1)) saw.Add("some paths appear twice: " + string.Join(", ", set.Commands.GroupBy(c => c.Path).Where(g => g.Count() > 1).Take(3).Select(g => g.Key)));
                return set.Commands.Count >= 20 ? null : $"only {set.Commands.Count} commands";
            }
            finally { End(process); }
        });
    }

    // ---- A Notepad of our own ---------------------------------------------------------------------------

    private const string NotepadText = "BetterPalette live check\r\nThe quick brown fox jumps over the lazy dog.\r\nLine three: 12345 67890.";
    private IntPtr notepad;
    private string notepadFile = "", notepadSkip = "";
    private bool notepadTried;

    /// <summary>Starts Notepad on a file of ours and finds its window; throws SkipException when that can't be done safely.</summary>
    private IntPtr OurNotepad()
    {
        if (notepadTried) return notepad != IntPtr.Zero && Win32.IsWindow(notepad) ? notepad : throw new SkipException(notepadSkip.Length > 0 ? notepadSkip : "our Notepad window is gone");
        notepadTried = true;
        if (Process.GetProcessesByName("Notepad").Length > 0)
        {
            notepadSkip = "Notepad is already running: a new document would open in your window, which isn't ours to drive or close";
            throw new SkipException(notepadSkip);
        }
        var stem = "bp-live-" + Guid.NewGuid().ToString("N")[..8];
        notepadFile = Path.Combine(work, stem + ".txt");
        File.WriteAllText(notepadFile, NotepadText, new System.Text.UTF8Encoding(false));
        var started = DateTime.Now;
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe")) { UseShellExecute = false };
        start.ArgumentList.Add(notepadFile);
        using (var launcher = Process.Start(start)!) owned.Add(launcher.Id);
        IntPtr found = IntPtr.Zero;
        for (int i = 0; i < 120 && found == IntPtr.Zero; i++)
        {
            Thread.Sleep(100);
            found = VisibleWindows(h => (Processes.WindowTitle(h) ?? "").Contains(stem, StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
        }
        if (found == IntPtr.Zero) { notepadSkip = "Notepad's window didn't come up in 12 s"; throw new SkipException(notepadSkip); }
        int pid = (int)PidOf(found);
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.StartTime < started.AddSeconds(-2)) { notepadSkip = "the document opened in a Notepad that was already running"; throw new SkipException(notepadSkip); }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { notepadSkip = "couldn't tell whose Notepad that is"; throw new SkipException(notepadSkip); }
        if (!owned.Contains(pid)) owned.Add(pid);
        Thread.Sleep(1200); // its XAML content and menu bar load after the window shows
        notepad = found;
        return notepad;
    }

    private static AutomationElement? TextElement(IntPtr hwnd)
    {
        var root = AutomationElement.FromHandle(hwnd);
        var candidates = root.FindAll(TreeScope.Descendants, new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)));
        return candidates.Cast<AutomationElement>().FirstOrDefault(e => e.TryGetCurrentPattern(TextPattern.Pattern, out _));
    }

    /// <summary>The pieces of Notepad's status bar on screen (its "Ln 1, Col 1", encoding… texts; none when it's hidden).</summary>
    private static int StatusBars(IntPtr hwnd) =>
        AutomationElement.FromHandle(hwnd).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ContentTextBlock")).Count;

    private void NotepadChecks()
    {
        MenuSet? menus = null;
        Check("menu items: Notepad's menus through the real reader", 60, saw =>
        {
            var hwnd = OurNotepad();
            var cls = new char[64];
            saw.Add($"window class {new string(cls, 0, Win32.GetClassName(hwnd, cls, cls.Length))}, {(DesktopNative.GetMenu(hwnd) != IntPtr.Zero ? "a classic menu handle" : "no menu handle (it draws its own menu bar)")}");
            var front = Win32.GetForegroundWindow();
            var sw = Stopwatch.StartNew();
            var set = MenuItems.Load(hwnd).GetAwaiter().GetResult(); // the palette's own 4 s limit
            long ms = sw.ElapsedMilliseconds;
            if (set.Problem != null && set.Commands.Count == 0 && ms >= 3900)
            {
                // How long it really needs, so the report can say by how much the limit is missed.
                Thread.Sleep(4000);
                sw.Restart();
                var slow = MenuItems.Load(hwnd, 30000).GetAwaiter().GetResult();
                saw.Add($"with a 30 s limit: {slow.Commands.Count} commands in {sw.ElapsedMilliseconds} ms");
                return $"not read within the palette's 4 s limit (“{set.Problem}”)";
            }
            var after = Win32.GetForegroundWindow();
            bool automation = set.Commands.Count > 0 && set.Commands.All(c => c.ViaAutomation);
            saw.Add($"{set.Commands.Count} commands in {ms} ms through {(automation ? "UI Automation" : "the menu handle")}");
            saw.Add("menus " + string.Join(", ", set.Commands.GroupBy(c => c.Path.Split(MenuItems.Separator)[0]).Select(g => $"{g.Key} {g.Count()}")));
            saw.Add($"{set.Commands.Count(c => c.Shortcut.Length > 0)} with a shortcut, e.g. " + string.Join(", ", set.Commands.Where(c => c.Shortcut.Length > 0).Take(3).Select(c => $"{c.Path} [{c.Shortcut}]")));
            saw.Add(after == front ? "the foreground window didn't change" : $"foreground went from {Describe(front)} to {Describe(after)}");
            if (set.Problem != null) return set.Problem;
            Thread.Sleep(400);
            var open = OpenMenus(hwnd);
            saw.Add(open is (0, 0) ? "no menu left open" : $"left open: {open.Expanded} menu(s), {open.Popups} popup window(s)");
            if (open is not (0, 0)) return "a menu was left open after reading";
            if (set.Commands.Count < 15) return $"only {set.Commands.Count} commands (Notepad has about forty)";
            if (set.Commands.Any(c => c.Title.Trim().Length == 0)) return "an item without a title";
            menus = set;
            return null;
        });
        Check("menu items: run View › Status bar in Notepad, twice", 40, saw =>
        {
            var hwnd = OurNotepad();
            if (menus == null) throw new SkipException("its menus weren't read");
            var item = menus.Commands.FirstOrDefault(c => c.Title.Equals("Status bar", StringComparison.OrdinalIgnoreCase));
            if (item == null) throw new SkipException("this Notepad has no “Status bar” item (another language?): " + string.Join(", ", menus.Commands.Where(c => c.Path.StartsWith("View", StringComparison.Ordinal)).Select(c => c.Title)));
            int before = StatusBars(hwnd);
            var sw = Stopwatch.StartNew();
            if (MenuItems.Run(hwnd, item) is { } first) return "first run: " + first;
            long ms = sw.ElapsedMilliseconds;
            Thread.Sleep(700);
            int toggled = StatusBars(hwnd);
            var openAfterRun = OpenMenus(hwnd);
            if (MenuItems.Run(hwnd, item) is { } second) return "second run (left toggled!): " + second;
            Thread.Sleep(700);
            int restored = StatusBars(hwnd);
            saw.Add($"{item.Path}: status bar texts {before} → {toggled} → {restored}, {ms} ms to run, menus open afterwards: {openAfterRun.Expanded + openAfterRun.Popups}");
            if (toggled == before) return "the item ran without effect";
            if (restored != before) return "the status bar didn't come back to how it was";
            return OpenMenus(hwnd) is (0, 0) ? null : "a menu was left open after running the item";
        });
        Check("selection: read from Notepad through UI Automation (no Ctrl+C)", 30, saw =>
        {
            var hwnd = OurNotepad();
            var element = TextElement(hwnd);
            if (element == null) return "no element with a TextPattern in the window";
            var text = (TextPattern)element.GetCurrentPattern(TextPattern.Pattern);
            static string Norm(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
            saw.Add($"{element.Current.ControlType.ProgrammaticName.Replace("ControlType.", "")} “{element.Current.ClassName}” with a TextPattern");
            var none = SelectionReader.Automation(element);
            text.DocumentRange.Select();
            Thread.Sleep(150);
            var sw = Stopwatch.StartNew();
            var all = SelectionReader.Automation(element);
            double ms = sw.Elapsed.TotalMilliseconds;
            saw.Add($"nothing selected → {(none.Text == null ? "no pattern" : $"{none.Text.Length} characters")}; everything selected → {all.Text?.Length ?? -1} characters in {ms:0.0} ms");
            if (all.Password) return "taken for a password field";
            if (all.Text == null || Norm(all.Text) != Norm(NotepadText)) return $"read {all.Text?.Length ?? -1} characters, the document has {NotepadText.Length}";
            if (!string.IsNullOrEmpty(none.Text)) return "text read while nothing was selected";
            // One line only: the second.
            var line = text.DocumentRange.FindText("quick brown fox", false, false);
            if (line != null)
            {
                line.Select();
                Thread.Sleep(150);
                var part = SelectionReader.Automation(element);
                saw.Add($"a phrase selected → “{part.Text}”");
                if (part.Text != "quick brown fox") return "a partial selection read as " + part.Text;
            }
            // The palette's own entry point reads the focused element: only meaningful while our Notepad is in front.
            if (PidOf(Win32.GetForegroundWindow()) == PidOf(hwnd))
            {
                var focused = SelectionReader.Automation();
                saw.Add($"through the focused element (Notepad is in front): {(focused.Text == (line != null ? "quick brown fox" : all.Text) ? "the same text" : $"“{focused.Text}”")}");
                if (string.IsNullOrEmpty(focused.Text)) return "the focused-element path read nothing though Notepad is in front";
            }
            else saw.Add($"the focused-element path wasn't tried ({Describe(Win32.GetForegroundWindow())} is in front)");
            if (SelectionReader.IsTerminal(hwnd)) return "Notepad counted as a terminal";
            return null;
        });
        Check("screen capture: PrintWindow of our Notepad", 30, saw =>
        {
            var hwnd = OurNotepad();
            var sw = Stopwatch.StartNew();
            if (ScreenCapture.Window(hwnd) is not { } shot) return "no capture";
            long ms = sw.ElapsedMilliseconds;
            var png = ScreenCapture.Png(shot.Width, shot.Height, shot.Pixels);
            var (w, h, mean, colours) = Picture(png);
            var file = Path.ChangeExtension(outputPath, ".notepad.png");
            File.WriteAllBytes(file, png);
            Win32.GetWindowRect(hwnd, out var outer);
            saw.Add($"{shot.Width}×{shot.Height} from a {outer.Width}×{outer.Height} window in {ms} ms; PNG {w}×{h}, {Mb(png.Length)}, {colours} colours, mean brightness {mean:0}; saved as {Path.GetFileName(file)}");
            if (Math.Max(w, h) > 1568) return "larger than 1568 px";
            if (shot.Width > outer.Width || shot.Height > outer.Height || shot.Width < outer.Width - 40) return "the visible frame doesn't fit the window";
            if (colours < 20) return $"nearly blank: {colours} colours";
            // The monitor it's on: only its size and that it isn't blank (the picture is dropped at once).
            if (ScreenCapture.Monitor(hwnd) is not { } screen) return "no monitor capture";
            int sample = 0;
            var seen = new HashSet<int>();
            for (int i = 0; i < screen.Pixels.Length; i += 4 * 1009) { seen.Add(screen.Pixels[i] | screen.Pixels[i + 1] << 8 | screen.Pixels[i + 2] << 16); sample++; }
            saw.Add($"its monitor: {screen.Width}×{screen.Height}, {seen.Count} colours in {sample} samples (not kept)");
            return seen.Count > 1 ? null : "the monitor capture is one flat colour";
        });
        Check("selection: Explorer's selected files", 5, _ => throw new SkipException("needs an Explorer window with files selected by hand, and the Ctrl+C round trip"));
        Check("notepad: closed again without a prompt", 30, saw =>
        {
            if (!notepadTried || notepad == IntPtr.Zero) throw new SkipException(notepadSkip.Length > 0 ? notepadSkip : "Notepad wasn't started");
            int pid = (int)PidOf(notepad);
            // Its tab first, so the next Notepad doesn't reopen our file; then the window; the process only as a last resort.
            string how = "";
            try
            {
                var root = AutomationElement.FromHandle(notepad);
                var tabs = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem)).Cast<AutomationElement>().ToList();
                var tab = tabs.FirstOrDefault(t => t.Current.Name.Contains(Path.GetFileNameWithoutExtension(notepadFile), StringComparison.OrdinalIgnoreCase));
                var close = tab?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                if (close != null && close.TryGetCurrentPattern(InvokePattern.Pattern, out var p) && p is InvokePattern invoke) { invoke.Invoke(); how = $"its tab's close button (of {tabs.Count} tab(s))"; }
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException) { }
            for (int i = 0; i < 20 && Win32.IsWindow(notepad) && how.Length > 0; i++) Thread.Sleep(100);
            if (Win32.IsWindow(notepad))
            {
                Win32.PostMessage(notepad, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                how += (how.Length > 0 ? ", then " : "") + "WM_CLOSE";
                for (int i = 0; i < 40 && Alive(pid); i++) Thread.Sleep(100);
            }
            for (int i = 0; i < 20 && Alive(pid); i++) Thread.Sleep(100);
            bool killed = false;
            if (Alive(pid) && owned.Contains(pid))
            {
                try { using var p = Process.GetProcessById(pid); p.Kill(); p.WaitForExit(3000); killed = true; }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
            saw.Add($"closed with {how}{(killed ? ", then ended by process id (it was still up: a prompt?)" : "")}");
            try { File.Delete(notepadFile); } catch (IOException) { }
            if (Alive(pid)) return "Notepad is still running";
            return killed ? "Notepad didn't close by itself (it may have asked something)" : null;
        });
    }
}
