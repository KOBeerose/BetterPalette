// The default speakers and microphone through Core Audio's IAudioEndpointVolume (the Mac's CoreAudio calls in
// macos/Sources/SystemCommands.swift). Hand-declared [ComImport] interfaces, no NuGet package; the same
// MMDeviceEnumerator → GetDefaultAudioEndpoint → Activate path as .examples/vicinae/src/server/src/services/audio-control/windows/wasapi-audio-control.cpp:12-24.
// Only the methods we call are declared, in vtable order (the ones before them as placeholders).

using System.Runtime.InteropServices;

namespace BetterPalette.Native;

internal static class Audio
{
    private enum DataFlow { Render = 0, Capture = 1 }
    private enum Role { Console = 0, Multimedia = 1, Communications = 2 }
    private const int CLSCTX_ALL = 0x17;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(DataFlow flow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(DataFlow flow, Role role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr eventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr eventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float db, IntPtr eventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, IntPtr eventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    /// <summary>Runs `body` on the default endpoint's volume control; default(T) when there's no such device.</summary>
    private static T? With<T>(bool input, Role role, Func<IAudioEndpointVolume, T?> body)
    {
        object? enumerator = null, device = null, volume = null;
        try
        {
            enumerator = new MMDeviceEnumerator();
            if (((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(input ? DataFlow.Capture : DataFlow.Render, role, out var d) != 0 || d == null) return default;
            device = d;
            var iid = typeof(IAudioEndpointVolume).GUID;
            if (d.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out volume) != 0 || volume is not IAudioEndpointVolume v) return default;
            return body(v);
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return default; }
        finally
        {
            foreach (var o in new[] { volume, device, enumerator }) if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }
    }

    /// <summary>0…1, the endpoint's master volume (the taskbar slider), or null without a device.</summary>
    public static float? Volume(bool input) => With<float?>(input, Role.Console, v => v.GetMasterVolumeLevelScalar(out var level) == 0 ? level : null);

    public static bool SetVolume(float level, bool input) => With(input, Role.Console, v => v.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 1), IntPtr.Zero) == 0);

    public static bool? Muted(bool input) => With<bool?>(input, Role.Console, v => v.GetMute(out var m) == 0 ? m : null);

    public static bool SetMuted(bool mute, bool input) => With(input, Role.Console, v => v.SetMute(mute, IntPtr.Zero) == 0);

    /// <summary>The Mac's volume keys move in sixteenths; the palette's Volume Up/Down do the same on both.</summary>
    public static float Step(float volume, bool up)
    {
        var steps = MathF.Round(volume * 16) + (up ? 1 : -1);
        return Math.Clamp(steps, 0, 16) / 16;
    }

    public static int Percent(float volume) => (int)MathF.Round(volume * 100, MidpointRounding.AwayFromZero);

    /// <summary>Mutes or unmutes the default microphone, and the default communications microphone with it when that's
    /// another device (calls use that one), so both end up in the same state.</summary>
    public static string ToggleMicrophone()
    {
        if (Muted(input: true) is not { } muted) return "No microphone found";
        bool ok = SetMuted(!muted, input: true);
        With(true, Role.Communications, v => v.SetMute(!muted, IntPtr.Zero) == 0);
        return !ok ? "This microphone can't be muted" : muted ? "Microphone on" : "Microphone muted";
    }
}
