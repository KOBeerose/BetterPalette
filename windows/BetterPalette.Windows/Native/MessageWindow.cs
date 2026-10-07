// One hidden top-level window for everything the OS tells us by message: global hotkeys
// (RegisterHotKey), clipboard changes (AddClipboardFormatListener), the tray icon
// (Shell_NotifyIcon) and "show yourself" from a second launch. Top-level rather than
// HWND_MESSAGE so it also receives the TaskbarCreated broadcast after Explorer restarts.

using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace BetterPalette.Native;

internal sealed class MessageWindow : IDisposable
{
    public const int TrayCallback = Win32.WM_APP + 1;
    public static readonly uint ShowMessage = Win32.RegisterWindowMessage("BetterPalette.Show");
    private static readonly uint TaskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");

    private readonly HwndSource source;
    private readonly Dictionary<int, Action> hotkeys = new();

    public IntPtr Handle => source.Handle;
    public event Action? ClipboardChanged;
    public event Action<int>? TrayEvent;
    public event Action? TaskbarRestarted;
    public event Action? ShowRequested;
    /// <summary>A betterpalette:// link handed over by a second launch (WM_COPYDATA).</summary>
    public event Action<string>? LinkReceived;

    private const int WM_COPYDATA = 0x004A;
    private const string WindowName = "BetterPalette.MessageWindow";

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? className, string windowName);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, ref COPYDATASTRUCT data);

    /// <summary>Hands a link to the running copy; false if there isn't one.</summary>
    public static bool SendLink(string url)
    {
        var target = FindWindow(null, WindowName);
        if (target == IntPtr.Zero) return false;
        var text = Marshal.StringToHGlobalUni(url);
        try
        {
            var data = new COPYDATASTRUCT { dwData = (IntPtr)0x4250, cbData = (url.Length + 1) * 2, lpData = text }; // "BP"
            SendMessage(target, WM_COPYDATA, IntPtr.Zero, ref data);
            return true;
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    public MessageWindow()
    {
        var p = new HwndSourceParameters(WindowName)
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, never shown
            ExtendedWindowStyle = (int)Win32.WS_EX_TOOLWINDOW,
        };
        source = new HwndSource(p);
        source.AddHook(WndProc);
    }

    /// <summary>Registers (or replaces) hotkey `id`. Returns false when another app owns the combination.</summary>
    public bool RegisterHotkey(int id, Hotkey? hotkey, Action action)
    {
        UnregisterHotkey(id);
        if (hotkey is null) return true;
        bool ok = Win32.RegisterHotKey(Handle, id, hotkey.Value.Modifiers | Win32.MOD_NOREPEAT, hotkey.Value.VirtualKey);
        HotkeyClashes.Report(hotkey.Value, ok); // Settings → General lists the ones another app holds
        if (!ok) return false;
        hotkeys[id] = action;
        return true;
    }

    public void UnregisterHotkey(int id)
    {
        if (hotkeys.Remove(id)) Win32.UnregisterHotKey(Handle, id);
    }

    public void UnregisterAll()
    {
        foreach (var id in hotkeys.Keys.ToList()) UnregisterHotkey(id);
    }

    public bool ListenToClipboard(bool on) =>
        on ? Win32.AddClipboardFormatListener(Handle) : Win32.RemoveClipboardFormatListener(Handle);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Win32.WM_HOTKEY:
                if (hotkeys.TryGetValue(wParam.ToInt32(), out var action)) { action(); handled = true; }
                break;
            case Win32.WM_CLIPBOARDUPDATE:
                ClipboardChanged?.Invoke();
                handled = true;
                break;
            case WM_COPYDATA:
                var data = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
                if (data.dwData == (IntPtr)0x4250 && data.cbData is > 2 and < 8192 && data.lpData != IntPtr.Zero)
                {
                    var url = Marshal.PtrToStringUni(data.lpData, data.cbData / 2 - 1);
                    Dispatch(() => LinkReceived?.Invoke(url)); // after SendMessage returns: the sender isn't kept waiting
                    handled = true;
                    return (IntPtr)1;
                }
                break;
            case TrayCallback:
                TrayEvent?.Invoke(lParam.ToInt32() & 0xFFFF);
                handled = true;
                break;
            default:
                if ((uint)msg == TaskbarCreated && TaskbarCreated != 0) TaskbarRestarted?.Invoke();
                else if ((uint)msg == ShowMessage && ShowMessage != 0) { ShowRequested?.Invoke(); handled = true; }
                break;
        }
        return IntPtr.Zero;
    }

    private void Dispatch(Action action) => source.Dispatcher.BeginInvoke(action);

    public void Dispose()
    {
        UnregisterAll();
        ListenToClipboard(false);
        source.Dispose();
    }
}

/// <summary>A global shortcut, written in settings.json as "Ctrl+Space", "Ctrl+Alt+V", "Ctrl+Shift+F12".</summary>
internal readonly record struct Hotkey(uint Modifiers, uint VirtualKey, string Label)
{
    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        uint mods = 0;
        Key key = Key.None;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= Win32.MOD_CONTROL; break;
                case "alt": mods |= Win32.MOD_ALT; break;
                case "shift": mods |= Win32.MOD_SHIFT; break;
                case "win" or "windows" or "meta": mods |= Win32.MOD_WIN; break;
                case "space": key = Key.Space; break;
                default:
                    if (raw.Length == 1 && char.IsDigit(raw[0])) key = Key.D0 + (raw[0] - '0');
                    else if (!Enum.TryParse(raw, true, out key)) return null;
                    // "RightAlt+K" has a side: the keyboard hook's (HookHotkey), never RegisterHotKey's Alt+K.
                    if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return null;
                    break;
            }
        }
        if (key == Key.None || mods == 0) return null;
        return new Hotkey(mods, (uint)KeyInterop.VirtualKeyFromKey(key), Format(mods, key));
    }

    public static string Format(uint mods, Key key)
    {
        var parts = new List<string>();
        if ((mods & Win32.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & Win32.MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & Win32.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & Win32.MOD_WIN) != 0) parts.Add("Win");
        parts.Add(key switch
        {
            >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
            Key.Oem3 => "`",
            _ => key.ToString(),
        });
        return string.Join("+", parts);
    }

    public override string ToString() => Label;
}

/// <summary>One tray menu line: "-" is a separator, no action greys it out, Checked draws a checkmark.</summary>
internal sealed record TrayItem(string Title, Action? Run, bool Checked = false, IReadOnlyList<TrayItem>? Children = null);

/// <summary>The notification-area icon: left click opens the palette, right click shows a menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_SHOWTIP = 0x80;
    private const uint NOTIFYICON_VERSION_4 = 4;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

    private readonly MessageWindow window;
    private readonly IntPtr icon;
    private bool added;

    public Func<IReadOnlyList<TrayItem>>? MenuBuilder { get; set; }
    public Action? OnClick { get; set; }

    public TrayIcon(MessageWindow window, string icoPath)
    {
        this.window = window;
        int size = Win32.GetSystemMetrics(Win32.SM_CXSMICON);
        icon = Win32.LoadImage(IntPtr.Zero, icoPath, Win32.IMAGE_ICON, size, size, Win32.LR_LOADFROMFILE);
        window.TrayEvent += OnTrayEvent;
        window.TaskbarRestarted += () => { if (added) { added = false; Show(Tooltip); } };
    }

    public string Tooltip { get; private set; } = "BetterPalette";

    private NOTIFYICONDATA Data(string tip) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = window.Handle,
        uID = 1,
        uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP,
        uCallbackMessage = MessageWindow.TrayCallback,
        hIcon = icon,
        szTip = tip.Length > 127 ? tip[..127] : tip,
        szInfo = "",
        szInfoTitle = "",
    };

    public void Show(string tooltip)
    {
        Tooltip = tooltip;
        var data = Data(tooltip);
        if (added) { Shell_NotifyIcon(NIM_MODIFY, ref data); return; }
        added = Shell_NotifyIcon(NIM_ADD, ref data);
        data.uVersion = NOTIFYICON_VERSION_4;
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
    }

    public void Hide()
    {
        if (!added) return;
        var data = Data(Tooltip);
        Shell_NotifyIcon(NIM_DELETE, ref data);
        added = false;
    }

    private void OnTrayEvent(int ev)
    {
        // NOTIFYICON_VERSION_4 sends WM_CONTEXTMENU for right clicks and the keyboard menu key.
        // Left click: NIN_SELECT (0x400) and/or WM_LBUTTONUP depending on the shell; showing twice is harmless.
        if (ev == Win32.WM_LBUTTONUP || ev == 0x400 || ev == 0x401) OnClick?.Invoke();
        else if (ev == Win32.WM_CONTEXTMENU || ev == Win32.WM_RBUTTONUP) ShowMenu();
    }

    private void ShowMenu()
    {
        var top = MenuBuilder?.Invoke() ?? Array.Empty<TrayItem>();
        // Every item gets a command id (1…n, submenu items included); a submenu is its own popup.
        var items = new List<TrayItem>();
        IntPtr menu = Win32.CreatePopupMenu();
        var submenus = new List<IntPtr>();
        void Fill(IntPtr target, IReadOnlyList<TrayItem> list)
        {
            foreach (var item in list)
            {
                if (item.Title == "-") { Win32.AppendMenu(target, Win32.MF_SEPARATOR, UIntPtr.Zero, null); continue; }
                if (item.Children is { Count: > 0 } children)
                {
                    IntPtr sub = Win32.CreatePopupMenu();
                    submenus.Add(sub);
                    Fill(sub, children);
                    Win32.AppendMenu(target, Win32.MF_POPUP, (UIntPtr)(ulong)sub, item.Title);
                    continue;
                }
                items.Add(item);
                uint flags = (item.Run is null ? Win32.MF_GRAYED : Win32.MF_STRING) | (item.Checked ? Win32.MF_CHECKED : 0);
                Win32.AppendMenu(target, flags, (UIntPtr)(uint)items.Count, item.Title);
            }
        }
        try
        {
            Fill(menu, top);
            Win32.GetCursorPos(out var pt);
            // The owner must be foreground, or the menu never closes when clicking elsewhere.
            Win32.SetForegroundWindow(window.Handle);
            uint chosen = Win32.TrackPopupMenuEx(menu, Win32.TPM_RIGHTBUTTON | Win32.TPM_RETURNCMD | Win32.TPM_BOTTOMALIGN, pt.X, pt.Y, window.Handle, IntPtr.Zero);
            Win32.PostMessage(window.Handle, Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero);
            if (chosen > 0 && chosen <= items.Count) items[(int)chosen - 1].Run?.Invoke();
        }
        finally { Win32.DestroyMenu(menu); }
    }

    public void Dispose()
    {
        Hide();
        if (icon != IntPtr.Zero) Win32.DestroyIcon(icon);
    }
}
