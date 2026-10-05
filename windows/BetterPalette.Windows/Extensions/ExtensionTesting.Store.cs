// --ext-snapshot's Store pictures: the palette's Extension Store and the Store window's install question, against the
// Mac's local mock (scripts/fixtures/store_mock.py on 127.0.0.1). Skipped (and said so in store-snapshot.txt) without
// Python. Nothing is installed: the question is shot and the window closed.

using System.Diagnostics;

namespace BetterPalette.Extensions;

internal static partial class ExtensionTesting
{
    private static void SnapshotStore(PaletteWindow palette, string dir)
    {
        string? mockScript = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && mockScript == null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "scripts", "fixtures", "store_mock.py");
            if (File.Exists(f)) mockScript = f;
        }
        if (ExtensionStore.Python() is not { } python || mockScript == null) { File.WriteAllText(Path.Combine(dir, "store-snapshot.txt"), "skipped: no python or no store_mock.py"); return; }
        var info = new ProcessStartInfo(python.Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in python.Args) info.ArgumentList.Add(a);
        info.ArgumentList.Add("-u");
        info.ArgumentList.Add(mockScript);
        using var mock = Process.Start(info)!;
        mock.ErrorDataReceived += (_, _) => { };
        mock.BeginErrorReadLine();
        StoreWindow? window = null;
        try
        {
            var port = mock.StandardOutput.ReadLineAsync();
            if (!port.Wait(TimeSpan.FromSeconds(15))) return;
            Environment.SetEnvironmentVariable("BP_STORE_MOCK", "http://127.0.0.1:" + port.Result!.Trim());
            palette.TestForgetStore();
            palette.TestEnterStore();
            Pump(() => palette.TestStoreIdle && palette.TestRows.Count > 1, 10000);
            Pump(() => false, 300);
            Save(palette, Path.Combine(dir, "palette-store.png"));
            window = StoreWindow.Open("bp-store-fixture", select: "bp-store-fixture", install: true, show: false);
            Pump(() => window.PhaseOf("bp-store-fixture")?.Kind is StoreWindow.PhaseKind.Confirm or StoreWindow.PhaseKind.Failed, 20000);
            Pump(() => false, 500); // icons
            window.Snapshot(Path.Combine(dir, "store-window-confirm.png"));
        }
        finally
        {
            window?.Close();
            palette.TestLeaveExtension();
            palette.TestForgetStore();
            Environment.SetEnvironmentVariable("BP_STORE_MOCK", null);
            try { mock.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        }
    }
}
