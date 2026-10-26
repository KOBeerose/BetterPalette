// BetterPalette.exe --live-helper <classic|wpf> <marker file>: a small window of our own with a menu bar, for
// --verify-live (LiveChecks.cs) to read and run menu items in for real, in another process, without touching anyone
// else's app. "classic" puts a Win32 menu (CreateMenu/SetMenu) on the window: the path MenuItems reads from the menu
// handle and runs with WM_COMMAND. "wpf" is a WPF Menu: the UI Automation path. Edit › Ping appends "ping" to the
// marker file, which is how the check knows the item really ran. "window" is a plain app window with no menu, for the
// app layouts' self-test (SelfTestChecks.Layouts.cs) to launch and place. The window never takes the focus, and the
// process ends by itself after two minutes if nobody closes it.

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

internal static class LiveHelper
{
    public const int PingId = 4242;
    /// <summary>What both menus flatten to (disabled Save and the separator left out).</summary>
    public const string ExpectedPaths = "File › New=Ctrl+N;File › Open…=Ctrl+O;File › Export › As PDF…;Edit › Ping=Ctrl+P";

    public static bool TryRun(string[] args, Application app)
    {
        int at = Array.IndexOf(args, "--live-helper");
        if (at < 0) return false;
        if (at + 2 >= args.Length) { app.Shutdown(2); return true; }
        string kind = args[at + 1], marker = args[at + 2];
        void Note(string line) { try { File.AppendAllText(marker, line + "\n"); } catch (IOException) { } }

        // "window": a plain app window (in the taskbar and Alt+Tab, resizable) for the layouts' self-test to launch and place.
        bool plain = kind == "window";
        var window = new Window
        {
            Title = plain ? "BetterPalette layout check" : $"BetterPalette live check ({kind} menu)", Width = 420, Height = 180, ShowActivated = false, ShowInTaskbar = plain,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 60, Top = 60, ResizeMode = plain ? ResizeMode.CanResize : ResizeMode.NoResize,
        };
        var text = new TextBlock { Text = "A window BetterPalette --verify-live reads menus from. It closes by itself.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
        if (kind == "wpf")
        {
            var ping = new MenuItem { Header = "_Ping", InputGestureText = "Ctrl+P" };
            ping.Click += (_, _) => Note("ping");
            var export = new MenuItem { Header = "_Export" };
            export.Items.Add(new MenuItem { Header = "As _PDF…" });
            var file = new MenuItem { Header = "_File" };
            file.Items.Add(new MenuItem { Header = "_New", InputGestureText = "Ctrl+N" });
            file.Items.Add(new MenuItem { Header = "_Open…", InputGestureText = "Ctrl+O" });
            file.Items.Add(new Separator());
            file.Items.Add(new MenuItem { Header = "_Save", InputGestureText = "Ctrl+S", IsEnabled = false });
            file.Items.Add(export);
            var edit = new MenuItem { Header = "_Edit" };
            edit.Items.Add(ping);
            var menu = new Menu();
            menu.Items.Add(file);
            menu.Items.Add(edit);
            var dock = new DockPanel();
            DockPanel.SetDock(menu, Dock.Top);
            dock.Children.Add(menu);
            dock.Children.Add(text);
            window.Content = dock;
        }
        else if (plain)
        {
            window.Content = text;
        }
        else
        {
            window.Content = text;
            window.SourceInitialized += (_, _) =>
            {
                var handle = new WindowInteropHelper(window).Handle;
                IntPtr bar = CreateMenu(), file = Win32.CreatePopupMenu(), export = Win32.CreatePopupMenu(), edit = Win32.CreatePopupMenu();
                static UIntPtr Id(long value) => (UIntPtr)(ulong)value;
                Win32.AppendMenu(file, Win32.MF_STRING, Id(1), "&New\tCtrl+N");
                Win32.AppendMenu(file, Win32.MF_STRING, Id(2), "&Open...\tCtrl+O");
                Win32.AppendMenu(file, Win32.MF_SEPARATOR, Id(0), null);
                Win32.AppendMenu(file, Win32.MF_STRING | Win32.MF_GRAYED, Id(3), "&Save\tCtrl+S");
                Win32.AppendMenu(export, Win32.MF_STRING, Id(5), "As &PDF...");
                Win32.AppendMenu(file, Win32.MF_POPUP, Id(export.ToInt64()), "&Export");
                Win32.AppendMenu(edit, Win32.MF_STRING, Id(PingId), "&Ping\tCtrl+P");
                Win32.AppendMenu(bar, Win32.MF_POPUP, Id(file.ToInt64()), "&File");
                Win32.AppendMenu(bar, Win32.MF_POPUP, Id(edit.ToInt64()), "&Edit");
                SetMenu(handle, bar);
                HwndSource.FromHwnd(handle)?.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr _, ref bool handled) =>
                {
                    if (msg == Win32.WM_COMMAND && (wParam.ToInt64() & 0xFFFF) == PingId) { Note("ping"); handled = true; }
                    return IntPtr.Zero;
                });
            };
        }
        window.ContentRendered += (_, _) => Note("hwnd=" + new WindowInteropHelper(window).Handle.ToInt64());
        window.Closed += (_, _) => app.Shutdown();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        timer.Tick += (_, _) => app.Shutdown();
        timer.Start();
        window.Show();
        return true;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr CreateMenu();

    [DllImport("user32.dll")]
    private static extern bool SetMenu(IntPtr hwnd, IntPtr menu);
}
