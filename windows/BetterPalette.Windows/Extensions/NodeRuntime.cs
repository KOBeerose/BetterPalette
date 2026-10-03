// The pinned Node runtime extensions run on (the Mac's NodeRuntime.swift). The same version as the Mac and the same
// source of truth for the checksum: Vicinae's CMakeLists pins the win-x64 zip
// (.examples/vicinae/CMakeLists.txt:230,241-242). windows/install-extension.ps1 downloads and verifies it the first
// time it runs; the app itself never downloads anything and never uses the user's own node (PATH, nvm, fnm).
//
// Test runs only (--selftest, --ext-test): when the pinned runtime isn't installed yet, BP_TEST_NODE or an installed
// Node in Program Files may stand in, so the host can be tested before anyone approves the download. The report says
// which one ran.

namespace BetterPalette.Extensions;

internal static class NodeRuntime
{
    public const string Version = "v22.23.1";
    public const string ArchiveSha256 = "7df0bc9375723f4a86b3aa1b7cc73342423d9677a8df4538aca31a049e309c29";
    public const string ArchiveUrl = "https://nodejs.org/dist/v22.23.1/node-v22.23.1-win-x64.zip";

    /// <summary>%LOCALAPPDATA%\BetterPalette\runtime\node-v22.23.1: the real folder even in test runs (as on the Mac,
    /// tests find the downloaded runtime), or $BP_TOOLCHAIN.</summary>
    public static string Directory
    {
        get
        {
            var tools = Environment.GetEnvironmentVariable("BP_TOOLCHAIN");
            if (string.IsNullOrEmpty(tools)) tools = Environment.GetEnvironmentVariable("BP_HOME");
            if (string.IsNullOrEmpty(tools)) tools = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterPalette");
            return Path.Combine(tools, "runtime", "node-" + Version);
        }
    }

    public static string PinnedExecutable => Path.Combine(Directory, "node.exe");
    public static bool IsInstalled => File.Exists(PinnedExecutable);

    /// <summary>The node.exe to run, or null with the reason. `Pinned` is false for a test-only stand-in.</summary>
    public static (string? Path, bool Pinned, string Why) Resolve()
    {
        if (IsInstalled) return (PinnedExecutable, true, "");
        if (Settings.IsTestRun)
        {
            var stand = Environment.GetEnvironmentVariable("BP_TEST_NODE");
            if (string.IsNullOrEmpty(stand)) stand = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
            if (File.Exists(stand)) return (stand, false, "");
        }
        return (null, false, $"The pinned Node {Version} isn't installed yet. Run windows\\install-extension.ps1 once: it downloads it from nodejs.org and checks its sha256.");
    }

    /// <summary>The vendored Vicinae runtime and BetterPalette's overlay, next to the exe (copied by the build).</summary>
    public static string RuntimeDirectory => Path.Combine(AppContext.BaseDirectory, "vicinae-runtime");
    public static string ManagerScript => Path.Combine(RuntimeDirectory, "extension-manager.js");
    public static string OverlayScript => Path.Combine(RuntimeDirectory, "bp-overlay.js");
    /// <summary>Windows-only preload (Extensions/bp-overlay-win.js): child_process fails fast where it isn't allowed.</summary>
    public static string WindowsOverlayScript => Path.Combine(RuntimeDirectory, "bp-overlay-win.js");
}
