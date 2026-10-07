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

    /// <summary>While a hotkey is being recorded (Settings, the welcome tour), none of ours goes off.</summary>
    private void SuspendAllHotkeys(bool on)
    {
        if (!on) { RegisterHotkeys(); return; }
        messages?.UnregisterAll();
        registeredCommandHotkeys = 0;
        keyHook.Paused = true;
    }
}
