// The hotkeys RegisterHotKey can't take (ROADMAP 5.10): double-taps ("Ctrl Ctrl"), lone taps of one side's modifier
// ("RightCtrl") and chords with a side ("RightAlt+Space"), in windowsHotkey, windowsClipboardHotkey and
// windowsCommandHotkeys, plus the Mac's doubleTap for the palette. They go to Native/KeyHook.cs's one low-level
// hook, installed only while at least one is set; plain hotkeys stay with RegisterHotKey (App.xaml.cs).

using BetterPalette.Native;

namespace BetterPalette;

public partial class App
{
    /// <summary>The hook's hotkeys in these settings, each with whose it is (HotkeyClashes' ids or a command's action).</summary>
    internal static List<(HookHotkey Keys, string Id)> HookHotkeys(SettingsData s)
    {
        var list = new List<(HookHotkey, string)>();
        if (HookHotkey.Parse(s.Hotkey) is { } main) list.Add((main, HotkeyClashes.MainId));
        if (HookHotkey.FromMacDoubleTap(s.DoubleTap) is { } tap) list.Add((tap, HotkeyClashes.DoubleTapId));
        if (s.ClipboardHistory && HookHotkey.Parse(s.ClipboardHotkey) is { } clip) list.Add((clip, HotkeyClashes.ClipboardId));
        foreach (var (action, text) in s.CommandHotkeys.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (HookHotkey.Parse(text) is { } keys) list.Add((keys, action));
        }
        return list;
    }

    private static bool IsHookHotkey(string? text) => HookHotkey.Parse(text) != null;

    /// <summary>On the welcome tour's last page, the hotkey ends the tour (which then opens the palette).</summary>
    private void MainHotkeyPressed()
    {
        if (onboarding?.HotkeyPressed() != true) palette?.PrimaryHotkey();
    }

    /// <summary>RegisterHotkeys' hook: the hook watches for these settings' hook hotkeys, paused while a remote
    /// desktop or VM is in front (then it swallows nothing either).</summary>
    private void ConfigureKeyHook()
    {
        var bindings = HookHotkeys(Settings.Data).Select(b => (b.Keys, Fire: Action(b.Id))).ToList();
        keyHook.Paused = inhibit?.IsActive == true;
        keyHook.Configure(bindings, Dispatcher);

        Action Action(string id) => id switch
        {
            HotkeyClashes.MainId or HotkeyClashes.DoubleTapId => () => { if (inhibit?.IsActive != true) MainHotkeyPressed(); },
            HotkeyClashes.ClipboardId => () => { if (inhibit?.IsActive != true) palette?.Toggle(Mode.Clipboard); },
            _ => () => { if (inhibit?.IsActive != true) palette?.RunCommand(id); },
        };
    }

    /// <summary>Zoom the screen with a modifier and the wheel (Native/ScreenZoom.cs): its mouse hook is in only while
    /// windowsScreenZoom names a modifier, and no zoom starts while a remote desktop or VM is in front.</summary>
    private void ConfigureScreenZoom()
    {
        screenZoom.Paused = inhibit?.IsActive == true;
        if (!screenZoom.Configure(Settings.Data.ScreenZoom, Dispatcher)) Hud.Show("Couldn't watch the mouse wheel for screen zoom (SetWindowsHookEx failed)");
    }

    /// <summary>Diagnostics' hotkeys.txt (Diagnostics.cs): what's registered and whether each hook is in.</summary>
    internal string HotkeyStatus()
    {
        var s = Settings.Data;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Palette hotkey: {s.Hotkey}{(Hotkey.Parse(s.Hotkey) is { } main ? (HotkeyClashes.IsRefused(main) ? " (refused by Windows)" : " (RegisterHotKey)") : IsHookHotkey(s.Hotkey) ? " (keyboard hook)" : " (none or invalid)")}");
        sb.AppendLine($"Clipboard hotkey: {(s.ClipboardHistory ? s.ClipboardHotkey ?? "none" : "off (clipboard history is off)")}");
        sb.AppendLine($"Double-tap (the Mac's doubleTap): {(s.DoubleTap.Length > 0 ? s.DoubleTap : "off")}");
        sb.AppendLine($"Command hotkeys: {s.CommandHotkeys.Count} set, {registeredCommandHotkeys} registered with RegisterHotKey");
        foreach (var (action, keys) in s.CommandHotkeys.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.AppendLine($"  {keys} → {action}");
        sb.AppendLine($"Keyboard hook (double-taps, left/right): {(keyHook.IsRunning ? $"installed, {keyHook.Count} hotkey{(keyHook.Count == 1 ? "" : "s")}{(keyHook.Paused ? ", paused" : "")}" : "not installed (none of its hotkeys is set)")}");
        sb.AppendLine($"Snippet expansion hook: {(s.SnippetExpansion ? (expander.IsRunning ? "installed" : "on in Settings but not installed (SetWindowsHookEx failed)") : "off")}");
        byte zoomMods = ZoomMath.Modifiers(s.ScreenZoom);
        sb.AppendLine($"Screen zoom hook: {(zoomMods == 0 ? (s.ScreenZoom.Length > 0 ? $"off (\"{s.ScreenZoom}\" isn't a modifier)" : "off") : !screenZoom.IsRunning ? "on in Settings but not installed (SetWindowsHookEx failed)" : $"installed, {ZoomMath.Label(zoomMods)} + scroll, at {screenZoom.Zoom:0.##}×{(screenZoom.Unavailable ? ", the magnifier refused to start" : "")}{(screenZoom.Paused ? ", paused" : "")}")}");
        sb.AppendLine($"Stepping aside for a remote desktop or VM in front: {(inhibit?.IsActive == true ? "yes, right now" : "no")}");
        return sb.ToString();
    }

    /// <summary>While a hotkey is being recorded (Settings, the welcome tour), none of ours goes off.</summary>
    private void SuspendAllHotkeys(bool on)
    {
        if (!on) { RegisterHotkeys(); return; }
        messages?.UnregisterAll();
        registeredCommandHotkeys = 0;
        keyHook.Paused = true;
    }
}
