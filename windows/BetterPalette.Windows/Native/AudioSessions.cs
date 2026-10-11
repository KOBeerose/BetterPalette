// Per-app volume (the Volume Mixer mode, PaletteWindow.Mixer.cs): Core Audio's sessions on the default speakers, the
// same ones Windows' own volume mixer lists. IMMDevice → IAudioSessionManager2 → IAudioSessionEnumerator →
// IAudioSessionControl2 (whose process, its name) and ISimpleAudioVolume (its volume and mute). Hand-declared
// [ComImport] interfaces in vtable order, as Native/Audio.cs; documented API only. Sessions() is the general read
// (process, active or not, peak, volume, mute) for any feature; PlayingProcesses() is Auto Quit's (AppControl.AutoQuit.cs); Apps() and Set() are the mixer's. Every call is a few microseconds,
// and nothing is kept: each read or change opens the enumerator again and releases it.

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BetterPalette.Native;

/// <summary>One audio session on the default speakers, as Core Audio reports it: whose it is, whether it's playing
/// (Active: a stream is open; Peak: the level now, 0 when silent), its volume (0…1) and mute. For any feature that asks
/// "is something playing, and what" (the mixer, Auto Quit's media check).</summary>
internal sealed record AudioSession(uint ProcessId, bool IsSystemSounds, string DisplayName, bool Active, float Peak, float Volume, bool Muted);

/// <summary>One app in the mixer: its sessions (a browser has several) merged, by process.</summary>
internal sealed record AudioApp(uint ProcessId, string Name, string ExePath, float Volume, bool Muted, bool IsSystemSounds)
{
    public int Percent => (int)MathF.Round(Volume * 100, MidpointRounding.AwayFromZero);
}

internal static class AudioSessions
{
    private const int CLSCTX_ALL = 0x17;
    private const int AudioSessionStateActive = 1, AudioSessionStateExpired = 2;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(IntPtr group, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier(IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6F0B5E0D1BFB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    /// <summary>Every live session on the default speakers (expired ones left out), read now. Any thread.</summary>
    public static List<AudioSession> Sessions()
    {
        var output = new List<AudioSession>();
        ForEachSession((pid, system, display, active, session, volume) =>
        {
            volume.GetMasterVolume(out float level);
            volume.GetMute(out bool muted);
            float peak = 0;
            if (session is IAudioMeterInformation meter && meter.GetPeakValue(out var p) == 0) peak = p;
            output.Add(new AudioSession(pid, system, display, active, peak, level, muted));
        });
        return output;
    }

    /// <summary>The processes playing sound right now (an active session: a stream running, not just open) on the default
    /// output for media and the one for calls (a headset), Auto Quit's pause. Empty when there's no device.</summary>
    public static HashSet<uint> PlayingProcesses()
    {
        var pids = new HashSet<uint>();
        foreach (int role in new[] { 1, 2 }) // multimedia, communications
            ForEachSession((pid, _, _, active, _, _) => { if (active && pid != 0) pids.Add(pid); }, role);
        return pids;
    }

    /// <summary>Calls `each` for every live session on a default output device (role 1: multimedia, 2: communications):
    /// pid, system sounds, display name, active, the session object, its volume.</summary>
    private static void ForEachSession(Action<uint, bool, string, bool, object, ISimpleAudioVolume> each, int role = 1)
    {
        var release = new List<object>();
        try
        {
            var enumerator = new MMDeviceEnumerator();
            release.Add(enumerator);
            if (((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(0, role, out var device) != 0 || device == null) return; // render
            release.Add(device);
            var iid = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var managerObject) != 0 || managerObject is not IAudioSessionManager2 manager) return;
            release.Add(managerObject);
            if (manager.GetSessionEnumerator(out var sessions) != 0 || sessions == null) return;
            release.Add(sessions);
            sessions.GetCount(out int count);
            for (int i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0 || session == null) continue;
                release.Add(session);
                if (session.GetState(out int state) != 0 || state == AudioSessionStateExpired) continue;
                session.GetProcessId(out uint pid);
                bool system = session.IsSystemSoundsSession() == 0; // S_OK: yes, S_FALSE: no
                session.GetDisplayName(out var name);
                if (session is ISimpleAudioVolume volume) each(pid, system, name ?? "", state == AudioSessionStateActive, session, volume);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        finally
        {
            for (int i = release.Count - 1; i >= 0; i--) if (Marshal.IsComObject(release[i])) Marshal.ReleaseComObject(release[i]);
        }
    }

    /// <summary>The apps playing (or able to play) sound now, System Sounds last, merged by process.</summary>
    public static List<AudioApp> Apps()
    {
        var byPid = new Dictionary<(uint, bool), AudioApp>();
        foreach (var s in Sessions())
        {
            if (byPid.ContainsKey((s.ProcessId, s.IsSystemSounds))) continue;
            var (name, exe) = s.IsSystemSounds ? ("System Sounds", "") : Describe(s.ProcessId, s.DisplayName);
            byPid[(s.ProcessId, s.IsSystemSounds)] = new AudioApp(s.ProcessId, name, exe, s.Volume, s.Muted, s.IsSystemSounds);
        }
        return byPid.Values.OrderBy(a => a.IsSystemSounds).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Sets the volume (0…1) and/or mute of every session of `app`; false when none answered.</summary>
    public static bool Set(AudioApp app, float? volume = null, bool? mute = null)
    {
        bool any = false;
        var context = Guid.Empty;
        ForEachSession((pid, system, _, _, _, v) =>
        {
            if (pid != app.ProcessId || system != app.IsSystemSounds) return;
            if (volume is { } level) any |= v.SetMasterVolume(Math.Clamp(level, 0, 1), ref context) == 0;
            if (mute is { } m) any |= v.SetMute(m, ref context) == 0;
        });
        return any;
    }

    /// <summary>A session's name as the mixer shows it: the app's own display name, else its file description, else its process name.</summary>
    private static (string Name, string Exe) Describe(uint pid, string display)
    {
        string exe = "", name = "";
        try
        {
            using var p = Process.GetProcessById((int)pid);
            name = p.ProcessName;
            exe = Processes.ImagePath(pid) ?? "";
            if (exe.Length > 0 && FileVersionInfo.GetVersionInfo(exe).FileDescription is { Length: > 0 } description) name = description;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or FileNotFoundException) { }
        if (display.Length > 0 && !display.StartsWith('@')) name = display; // "@%SystemRoot%\…,-123": a resource reference
        return (name.Length > 0 ? name : $"Process {pid}", exe);
    }
}
