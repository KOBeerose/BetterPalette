// Windows-only system toggles (ROADMAP 6.31), beside the Mac's set in SystemCommands.cs (whose ids must stay the Mac's):
//   Hibernate     SetSuspendState(hibernate), listed only when the PC can (GetPwrCapabilities: S4 and a hiberfil);
//   Bluetooth     Windows.Devices.Radios (works unpackaged: RequestAccessAsync answers Allowed for a desktop app),
//   Wi-Fi         the same API: the radio's on/off switch, as the quick settings tile;
//   Volume Mixer  a mode with each app's volume (Native/AudioSessions.cs, PaletteWindow.Mixer.cs).
// Not done, for want of a supported API: Night Light (only an undocumented registry blob), airplane mode (Windows
// doesn't expose its switch; turning every radio off isn't the same thing), Do Not Disturb (no public API on
// Windows 11), dismissing notifications (needs package identity).

using System.Runtime.InteropServices;
using System.Windows;
using BetterPalette.Core;
using BetterPalette.Native;
using Windows.Devices.Radios;

namespace BetterPalette;

internal static class SystemToggles
{
    public static readonly SystemCommands.Command[] All =
    {
        new("hibernate", "Hibernate", "hibernate suspend to disk power off save session", ""),
        new("bluetooth", "Toggle Bluetooth", "bluetooth on off radio wireless headphones", ""),
        new("wifi", "Toggle Wi-Fi", "wifi wi-fi wireless network on off radio wlan", ""),
    };

    /// <summary>Providers.Commands' hook (with the system commands): Hibernate only where it works.</summary>
    public static void Add(CoreIndex index, SettingsData s)
    {
        index.Add(Kind.Command, "Volume Mixer", "BetterPalette · each app's volume", "cmd:mixer", "volume mixer app sound per app mute audio levels");
        if (!s.SystemCommands) return;
        foreach (var c in All)
        {
            if (c.Id == "hibernate" && !CanHibernate()) continue;
            index.Add(Kind.System, c.Title, "System", "sys:" + c.Id, c.Keywords);
        }
    }

    /// <summary>SystemCommands.Run's fallback: a message for the HUD, or null when done (or done later).</summary>
    public static bool TryRun(string id, out string? message)
    {
        message = null;
        switch (id)
        {
            case "hibernate":
                message = !CanHibernate() ? "Hibernate isn't turned on for this PC (powercfg /hibernate on)" : Win32.SetSuspendState(true, false, false) ? null : "Couldn't hibernate";
                return true;
            case "bluetooth":
            case "wifi":
                var kind = id == "bluetooth" ? RadioKind.Bluetooth : RadioKind.WiFi;
                _ = ToggleRadio(kind).ContinueWith(t => Application.Current?.Dispatcher.BeginInvoke(() => Hud.Show(t.IsCompletedSuccessfully ? t.Result : "Couldn't switch it")), TaskScheduler.Default);
                return true;
            default:
                return false;
        }
    }

    // ---- Hibernate ----------------------------------------------------------------------------------------------

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetPwrCapabilities(byte[] capabilities);

    /// <summary>SYSTEM_POWER_CAPABILITIES: SystemS4 (byte 6) and HiberFilePresent (byte 8); hibernation off removes the file.</summary>
    public static bool CanHibernate()
    {
        var caps = new byte[128]; // the struct is 76 bytes
        return GetPwrCapabilities(caps) && caps[6] != 0 && caps[8] != 0;
    }

    // ---- Radios -------------------------------------------------------------------------------------------------

    /// <summary>Flips the first radio of `kind`; what happened, for the HUD.</summary>
    public static async Task<string> ToggleRadio(RadioKind kind)
    {
        var label = kind == RadioKind.Bluetooth ? "Bluetooth" : "Wi-Fi";
        if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return $"Windows doesn't let apps switch {label}: Settings → Privacy & security → Radios";
        var radio = (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == kind);
        if (radio == null) return $"No {label} on this PC";
        if (radio.State == RadioState.Disabled) return $"{label} is turned off in Device Manager or the firmware";
        var to = radio.State == RadioState.On ? RadioState.Off : RadioState.On;
        var result = await radio.SetStateAsync(to);
        return result == RadioAccessStatus.Allowed ? $"{label} {(to == RadioState.On ? "on" : "off")}" : $"Couldn't switch {label} ({result})";
    }

    /// <summary>For the self-test (read-only): whether Windows lets this unpackaged app switch radios, and which it has.</summary>
    public static async Task<(RadioAccessStatus Access, List<string> Radios)> Probe()
    {
        var access = await Radio.RequestAccessAsync();
        var radios = (await Radio.GetRadiosAsync()).Select(r => $"{r.Kind} {r.State}").ToList();
        return (access, radios);
    }
}
