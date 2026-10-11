// Is anyone using the microphone (Auto Quit's pause, AppControl.AutoQuit.cs; who's playing sound is
// AudioSessions.PlayingProcesses). Read only: Windows' privacy "in use" bookkeeping, the capability consent store
// (HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone): an app whose
// LastUsedTimeStop is 0 after a LastUsedTimeStart is using it now (what lights the taskbar's microphone icon).

using Microsoft.Win32;

namespace BetterPalette.Native;

internal static class AudioActivity
{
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
