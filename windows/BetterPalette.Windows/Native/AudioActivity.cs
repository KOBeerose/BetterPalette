// Who is playing sound, and is anyone using the microphone (Auto Quit's pause, AppControl.AutoQuit.cs). Read only:
//   - Playing: the processes with an active audio session (a stream running, not just open) on the default output
//     devices (multimedia and communications), through Core Audio's session manager: IMMDevice → IAudioSessionManager2 →
//     IAudioSessionEnumerator → IAudioSessionControl2.GetState / GetProcessId. Per process, any app (videos, music,
//     calls), and plain COM, so no WinRT projection is loaded for it (Windows' media session manager would load the
//     25 MB SDK projection, and only knows apps that publish a media session).
//   - Microphone: Windows' privacy "in use" bookkeeping, the capability consent store
//     (HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone): an app whose
//     LastUsedTimeStop is 0 after a LastUsedTimeStart is using it now (what lights the taskbar's microphone icon).
// Hand-declared [ComImport] interfaces in vtable order, as Audio.cs.

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BetterPalette.Native;

internal static class AudioActivity
{
    private const int CLSCTX_ALL = 0x17, AudioSessionStateActive = 1;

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
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(ref Guid group, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    /// <summary>The processes playing sound right now on the default output devices (empty when there's no device).</summary>
    public static HashSet<uint> PlayingProcesses()
    {
        var pids = new HashSet<uint>();
        var release = new List<object>();
        try
        {
            var enumerator = new MMDeviceEnumerator();
            release.Add(enumerator);
            foreach (int role in new[] { 1, 2 }) // multimedia, communications (a headset for calls)
            {
                if (((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(0, role, out var device) != 0 || device == null) continue;
                release.Add(device);
                var iid = typeof(IAudioSessionManager2).GUID;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var manager) != 0 || manager is not IAudioSessionManager2 m) continue;
                release.Add(manager);
                if (m.GetSessionEnumerator(out var sessions) != 0 || sessions == null) continue;
                release.Add(sessions);
                if (sessions.GetCount(out int count) != 0) continue;
                for (int i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var session) != 0 || session == null) continue;
                    release.Add(session);
                    if (session is IAudioSessionControl2 control && control.GetState(out int state) == 0 && state == AudioSessionStateActive
                        && control.GetProcessId(out uint pid) == 0 && pid != 0)
                        pids.Add(pid);
                }
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        finally
        {
            foreach (var o in release) if (Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }
        return pids;
    }

    private const string MicrophoneStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    /// <summary>The apps using the microphone now: exe paths for desktop apps, package family names for Store apps.</summary>
    public static List<string> MicrophoneUsers()
    {
        var users = new List<string>();
        try
        {
            using var store = Registry.CurrentUser.OpenSubKey(MicrophoneStore);
            if (store == null) return users;
            foreach (var name in store.GetSubKeyNames())
            {
                using var key = store.OpenSubKey(name);
                if (key == null) continue;
                if (name == "NonPackaged")
                {
                    foreach (var app in key.GetSubKeyNames())
                    {
                        using var appKey = key.OpenSubKey(app);
                        if (appKey != null && InUse(appKey)) users.Add(app.Replace('#', '\\'));
                    }
                }
                else if (InUse(key)) users.Add(name);
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return users;
    }

    private static bool InUse(RegistryKey key) =>
        key.GetValue("LastUsedTimeStart") is long start && start > 0 && key.GetValue("LastUsedTimeStop") is long stop && stop == 0;
}
