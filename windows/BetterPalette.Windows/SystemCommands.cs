// System commands (Raycast's "System" set), the Windows side of macos/Sources/SystemCommands.swift.
// Restart, shut down and sign out ask first, as loginwindow does on the Mac. Ids match the Mac's, so
// aliases, hotkeys and favourites carry across; only "eject" has no Windows version. No "Empty Recycle
// Bin": nothing is ever deleted outright (ROADMAP 5.20); "Open Recycle Bin" instead.
//
// Media keys are the keyboard's own VK_MEDIA_* keys (SendInput), so they drive whatever is playing; volume
// and the microphone go through Core Audio (Native/Audio.cs). Dark mode and hidden files are the same
// registry values Windows' Settings and Explorer's View menu write, followed by the broadcast they send.

using System.Diagnostics;
using System.Windows;
using BetterPalette.Native;
using Microsoft.Win32;

namespace BetterPalette;

internal static class SystemCommands
{
    public sealed record Command(string Id, string Title, string Keywords, string Glyph);

    /// <summary>In the Mac's order (SystemCommands.swift), minus Eject All Disks.</summary>
    public static readonly Command[] All =
    {
        new("lock", "Lock Screen", "lock away computer", ""),
        new("sleep", "Sleep", "suspend standby", ""),
        new("displaysleep", "Turn Off Displays", "sleep displays screen off monitor", ""),
        new("screensaver", "Start Screen Saver", "screensaver", ""),
        new("darkmode", "Toggle Dark Mode", "appearance light theme colour color mode", ""),
        new("hiddenfiles", "Toggle Hidden Files in Explorer", "dotfiles show hide hidden items", ""),
        new("opentrash", "Open Recycle Bin", "trash bin recycle", ""),
        new("quitall", "Quit All Applications", "close all apps exit", ""),
        new("quitothers", "Quit All Except Frontmost", "close other apps exit", ""),
        new("hideothers", "Minimize All Apps Except Frontmost", "hide others focus declutter minimise", ""),
        new("unhideall", "Restore Minimized Apps", "unhide all show apps restore minimised", ""),
        new("showdesktop", "Show Desktop", "desktop clear windows away peek", ""),
        new("playpause", "Play / Pause", "media music pause resume track song", ""),
        new("nexttrack", "Next Track", "media music skip forward song", ""),
        new("previoustrack", "Previous Track", "media music back song", ""),
        new("volumeup", "Volume Up", "sound louder audio", ""),
        new("volumedown", "Volume Down", "sound quieter audio", ""),
        new("mute", "Toggle Mute", "sound volume silence audio unmute", ""),
        new("volume:0", "Set Volume to 0%", "sound audio silent", ""),
        new("volume:25", "Set Volume to 25%", "sound audio quiet", ""),
        new("volume:50", "Set Volume to 50%", "sound audio half", ""),
        new("volume:75", "Set Volume to 75%", "sound audio", ""),
        new("volume:100", "Set Volume to 100%", "sound audio max loud", ""),
        new("micmute", "Toggle Microphone Mute", "mic input audio mute unmute call meeting", ""),
        new("logout", "Sign Out", "log out logoff logout sign out", ""),
        new("restart", "Restart", "reboot", ""),
        new("shutdown", "Shut Down", "power off turn off", ""),
    };

    /// <summary>A window of ours for WM_SYSCOMMAND (display power): the app's message window. Set at startup.</summary>
    public static IntPtr Owner { get; set; }

    /// <summary>Glyph for a `sys:` action, including "sys:volume:N" from the inline volume answer.</summary>
    public static string Glyph(string action) =>
        All.Concat(SystemToggles.All).FirstOrDefault(c => "sys:" + c.Id == action)?.Glyph ?? (action.StartsWith("sys:volume:", StringComparison.Ordinal) ? "" : "");

    /// <summary>"volume 40", "vol 40%", "set volume to 40" → a "Set Volume to 40%" result (the Mac's volumeHit).</summary>
    public static Core.Hit? VolumeHit(string query) =>
        VolumeLevel(query) is { } n ? new Core.Hit(Core.Kind.System, $"Set Volume to {n}%", "System", $"sys:volume:{n}") : null;

    public static int? VolumeLevel(string query)
    {
        var q = query.ToLowerInvariant().Trim(' ', '\t');
        var prefix = new[] { "set volume to ", "set volume ", "volume to ", "volume ", "vol " }.FirstOrDefault(p => q.StartsWith(p, StringComparison.Ordinal));
        if (prefix == null) return null;
        var rest = q[prefix.Length..].Trim(' ', '\t');
        if (rest.EndsWith('%')) rest = rest[..^1].Trim(' ', '\t');
        return rest.Length is > 0 and <= 3 && rest.All(char.IsAsciiDigit) && int.Parse(rest, System.Globalization.CultureInfo.InvariantCulture) is var n and <= 100 ? n : null;
    }

    /// <summary>Runs `id`; returns a message for the HUD when something went wrong (or, for some, what it did).
    /// `front` is the window the palette was opened over ("… Except Frontmost" keeps its app).</summary>
    public static string? Run(string id, IntPtr front = default)
    {
        switch (id)
        {
            case "quitall":
            case "quitothers":
                // Graceful, as on the Mac: WM_CLOSE to each app's windows, so they still ask about unsaved work.
                return AppWindows.QuitAll(exceptFront: id == "quitothers", front, Settings.Data.QuitExcludedApps);
            case "hideothers":
                return AppWindows.MinimizeOthers(front);
            case "unhideall":
                AppWindows.RestoreMinimized();
                return null;
            case "showdesktop":
                return ToggleDesktop();
            case "lock":
                return Win32.LockWorkStation() ? null : "Couldn't lock the screen";
            case "sleep":
                return Win32.SetSuspendState(false, false, false) ? null : "Sleep isn't available on this PC";
            case "displaysleep":
                // A moment first, so letting go of ↵ doesn't wake the displays straight back up.
                if (Owner == IntPtr.Zero) return "Can't turn off the displays";
                var owner = Owner;
                Task.Delay(500).ContinueWith(_ => Win32.PostMessage(owner, Win32.WM_SYSCOMMAND, (IntPtr)Win32.SC_MONITORPOWER, (IntPtr)2), TaskScheduler.Default);
                return null;
            case "screensaver":
                return StartScreenSaver();
            case "darkmode":
                return ToggleDarkMode();
            case "hiddenfiles":
                return ToggleHiddenFiles();
            case "opentrash":
                Process.Start(new ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder") { UseShellExecute = true })?.Dispose();
                return null;
            case "playpause": return MediaKey(Win32.VK_MEDIA_PLAY_PAUSE);
            case "nexttrack": return MediaKey(Win32.VK_MEDIA_NEXT_TRACK);
            case "previoustrack": return MediaKey(Win32.VK_MEDIA_PREV_TRACK);
            case "volumeup":
            case "volumedown":
                if (Audio.Volume(input: false) is not { } v) return "This output can't change its volume";
                var next = Audio.Step(v, up: id == "volumeup");
                if (Audio.Muted(input: false) == true) Audio.SetMuted(false, input: false); // as the volume keys do
                return Audio.SetVolume(next, input: false) ? $"Volume {Audio.Percent(next)}%" : "This output can't change its volume";
            case "mute":
                if (Audio.Muted(input: false) is not { } muted) return "This output can't be muted";
                return Audio.SetMuted(!muted, input: false) ? (muted ? "Sound on" : "Muted") : "This output can't be muted";
            case var level when level.StartsWith("volume:", StringComparison.Ordinal):
                if (!int.TryParse(level.AsSpan(7), out var n)) return "Unknown volume";
                float to = Math.Clamp(n, 0, 100) / 100f;
                if (to > 0 && Audio.Muted(input: false) == true) Audio.SetMuted(false, input: false);
                return Audio.SetVolume(to, input: false) ? $"Volume {Audio.Percent(to)}%" : "This output can't change its volume";
            case "micmute":
                return Audio.ToggleMicrophone();
            case "logout":
                if (!Confirm("Sign out of Windows now?")) return null;
                return Win32.ExitWindowsEx(Win32.EWX_LOGOFF, 0) ? null : "Couldn't sign out";
            case "restart":
                if (!Confirm("Restart the PC now?")) return null;
                return Shutdown("/r /t 0");
            case "shutdown":
                if (!Confirm("Shut down the PC now?")) return null;
                return Shutdown("/s /t 0");
            default:
                return SystemToggles.TryRun(id, out var message) ? message : "Unknown system command"; // Hibernate, Bluetooth, Wi-Fi (SystemToggles.cs)
        }
    }

    private static bool Confirm(string question) =>
        MessageBox.Show(question, "BetterPalette", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    private static string? Shutdown(string args)
    {
        try
        {
            var shutdown = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
            Process.Start(new ProcessStartInfo(shutdown, args) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
            return null;
        }
        catch (System.ComponentModel.Win32Exception e) { return e.Message; }
    }

    /// <summary>A media key press and release, as the keyboard sends them (extended keys).</summary>
    private static string? MediaKey(ushort vk)
    {
        var inputs = new[] { Win32.Key(vk, up: false, extended: true), Win32.Key(vk, up: true, extended: true) };
        return Win32.SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<Win32.INPUT>()) == inputs.Length ? null : "Couldn't send the media key";
    }

    /// <summary>The taskbar's own Show Desktop (Win+D): Shell.Application's ToggleDesktop over IDispatch. Run it
    /// again to bring the windows back. Called on the UI thread, which is STA as the shell object wants.</summary>
    private static string? ToggleDesktop()
    {
        object? shell = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return "Show Desktop isn't available";
            shell = Activator.CreateInstance(type);
            type.InvokeMember("ToggleDesktop", System.Reflection.BindingFlags.InvokeMethod, null, shell, null, System.Globalization.CultureInfo.InvariantCulture);
            return null;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or System.Reflection.TargetInvocationException or MissingMethodException)
        {
            return "Show Desktop isn't available";
        }
        finally
        {
            if (shell != null && System.Runtime.InteropServices.Marshal.IsComObject(shell)) System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        }
    }

    /// <summary>Runs the screen saver chosen in Settings (Control Panel\Desktop\SCRNSAVE.EXE) in its "/s" mode.</summary>
    private static string? StartScreenSaver()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        var path = key?.GetValue("SCRNSAVE.EXE") as string;
        if (string.IsNullOrWhiteSpace(path)) return "No screen saver is set: pick one in Settings → Personalization → Lock screen → Screen saver";
        path = Environment.ExpandEnvironmentVariables(path);
        if (!File.Exists(path)) return "The screen saver file is missing: pick another in Settings → Personalization";
        try
        {
            Process.Start(new ProcessStartInfo(path, "/s") { UseShellExecute = false })?.Dispose();
            return null;
        }
        catch (System.ComponentModel.Win32Exception e) { return e.Message; }
    }

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>The value both AppsUseLightTheme and SystemUsesLightTheme get next: dark (0) unless apps are dark now.
    /// Apps decide, as in Settings → Colors → "Choose your mode" (Custom keeps them apart; this sets both).</summary>
    public static int NextLightTheme(object? appsUseLightTheme) => appsUseLightTheme is int light && light == 0 ? 1 : 0;

    private static string? ToggleDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(PersonalizeKey);
            int next = NextLightTheme(key.GetValue("AppsUseLightTheme"));
            key.SetValue("AppsUseLightTheme", next, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", next, RegistryValueKind.DWord);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return "Couldn't change the theme"; }
        // What Settings broadcasts: apps, the taskbar and Explorer re-read the theme.
        Win32.SendMessageTimeout(Win32.HWND_BROADCAST, Win32.WM_SETTINGCHANGE, IntPtr.Zero, "ImmersiveColorSet", Win32.SMTO_ABORTIFHUNG, 200, out _);
        return null;
    }

    private const string ExplorerAdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    /// <summary>Explorer's "Hidden" value: 1 shows hidden items, 2 doesn't. Returns the next value.</summary>
    public static int NextHidden(object? hidden) => hidden is int h && h == 1 ? 2 : 1;

    private static string? ToggleHiddenFiles()
    {
        int next;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(ExplorerAdvancedKey);
            next = NextHidden(key.GetValue("Hidden"));
            key.SetValue("Hidden", next, RegistryValueKind.DWord);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return "Couldn't change Explorer's setting"; }
        // Open Explorer windows and the desktop re-read it on a refresh: tell the shell, then press F5 in each view.
        Win32.SHChangeNotify(Win32.SHCNE_ASSOCCHANGED, Win32.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        RefreshExplorerViews();
        return next == 1 ? "Hidden files shown" : "Hidden files hidden";
    }

    /// <summary>Posts "Refresh" (command 28931, the view's own F5) to every SHELLDLL_DefView: Explorer windows and the desktop.</summary>
    private static void RefreshExplorerViews()
    {
        var name = new char[32];
        Win32.EnumWindows((top, _) =>
        {
            int n = Win32.GetClassName(top, name, name.Length);
            var cls = new string(name, 0, Math.Max(0, n));
            if (cls is not ("CabinetWClass" or "Progman" or "WorkerW")) return true;
            Win32.EnumChildWindows(top, (child, _) =>
            {
                int m = Win32.GetClassName(child, name, name.Length);
                if (new string(name, 0, Math.Max(0, m)) == "SHELLDLL_DefView") Win32.PostMessage(child, Win32.WM_COMMAND, (IntPtr)28931, IntPtr.Zero);
                return true;
            }, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
    }
}
