// getSelectedFinderItems() on Windows: the files selected in the File Explorer window the palette was opened over.
// Read from Explorer itself (Shell.Application's windows → the one with that HWND → Document.SelectedItems), so no key
// is sent and the clipboard isn't touched (Selection.cs's Ctrl+C round trip is for text in any app). Like the Mac,
// it fails with a clear message when Explorer isn't the app in front. The COM calls cross into explorer.exe, so they
// run on their own STA thread with a time limit: a hung Explorer never stalls the palette.
// Test runs answer from BP_TEST_FINDER_SELECTION (newline-separated paths), as the Mac's do.
// Ask AI's screen awareness reads the same selection (and the folder shown) as a context chip (AiContext.cs).

using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette.Extensions;

internal static class ExplorerSelection
{
    public const string NotExplorer = "File Explorer isn't the frontmost application";

    /// <summary>Calls `done` on the UI thread with the selected paths (possibly none), or null and the reason.</summary>
    public static void Read(IntPtr window, Dispatcher ui, Action<List<string>?, string?> done) =>
        ReadWithFolder(window, ui, (paths, _, error) => done(paths, error));

    /// <summary>Read, plus the folder the window shows (AI screen awareness: with nothing selected, the folder is the
    /// context). Test runs take the folder from BP_TEST_FINDER_FOLDER.</summary>
    public static void ReadWithFolder(IntPtr window, Dispatcher ui, Action<List<string>?, string?, string?> done)
    {
        if (Settings.IsTestRun)
        {
            var stub = Environment.GetEnvironmentVariable("BP_TEST_FINDER_SELECTION");
            if (stub == null) done(null, null, NotExplorer);
            else done(stub.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(), Environment.GetEnvironmentVariable("BP_TEST_FINDER_FOLDER"), null);
            return;
        }
        if (window == IntPtr.Zero || !IsExplorer(window)) { done(null, null, NotExplorer); return; }
        List<string>? paths = null;
        string? folder = null;
        string? error = null;
        var thread = new Thread(() =>
        {
            try { paths = Selected(window, out folder); }
            catch (Exception e) when (e is COMException or TargetInvocationException or InvalidCastException or MissingMethodException or InvalidOperationException or ArgumentException)
            {
                error = "Couldn't read File Explorer's selection: " + (e.InnerException?.Message ?? e.Message);
            }
        }) { IsBackground = true, Name = "BetterPalette explorer selection" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Task.Run(() =>
        {
            bool finished = thread.Join(2500);
            ui.BeginInvoke(() =>
            {
                if (!finished) done(null, null, "File Explorer didn't answer");
                else if (paths != null) done(paths, folder, null);
                else done(null, null, error ?? NotExplorer);
            });
        });
    }

    /// <summary>An Explorer folder window (not the desktop, not another app's file dialog).</summary>
    public static bool IsExplorer(IntPtr window)
    {
        Win32.GetWindowThreadProcessId(window, out uint pid);
        var path = Processes.ImagePath(pid);
        return path != null && Path.GetFileName(path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The selection of the Explorer window `window` (with tabs: its active tab), or null if it isn't one.</summary>
    private static List<string>? Selected(IntPtr window, out string? folder)
    {
        folder = null;
        var type = Type.GetTypeFromProgID("Shell.Application") ?? throw new InvalidOperationException("Shell.Application isn't registered");
        object? shell = Activator.CreateInstance(type);
        if (shell == null) return null;
        try
        {
            object? windows = Call(shell, "Windows");
            if (windows == null) return null;
            int count = Convert.ToInt32(Get(windows, "Count"), System.Globalization.CultureInfo.InvariantCulture);
            List<string>? found = null;
            for (int i = 0; i < count; i++)
            {
                object? w = Call(windows, "Item", i);
                if (w == null) continue;
                try
                {
                    if (new IntPtr(Convert.ToInt64(Get(w, "HWND"), System.Globalization.CultureInfo.InvariantCulture)) != window) continue;
                    object? document = Get(w, "Document");
                    object? items = document == null ? null : Call(document, "SelectedItems");
                    if (items == null) continue;
                    int n = Convert.ToInt32(Get(items, "Count"), System.Globalization.CultureInfo.InvariantCulture);
                    var paths = new List<string>(n);
                    for (int k = 0; k < n; k++)
                    {
                        if (Call(items, "Item", k) is { } item && Get(item, "Path") is string path && path.Length > 0) paths.Add(path);
                    }
                    // Windows 11 tabs: every tab reports the frame's HWND; the tab with a selection wins, else the first.
                    if (found == null || paths.Count > 0 && found.Count == 0)
                    {
                        found = paths;
                        folder = FolderPath(document!);
                    }
                }
                finally { Marshal.ReleaseComObject(w); }
            }
            return found;
        }
        finally { Marshal.ReleaseComObject(shell); }
    }

    /// <summary>The file-system path of the folder a window's document shows (Folder.Self.Path); null for This PC,
    /// Home and other virtual folders, whose "paths" are shell ids.</summary>
    private static string? FolderPath(object document)
    {
        try
        {
            object? self = Get(document, "Folder") is { } f ? Get(f, "Self") : null;
            var path = self == null ? null : Get(self, "Path") as string;
            return path != null && (path.Length > 2 && path[1] == ':' || path.StartsWith(@"\\", StringComparison.Ordinal)) ? path : null;
        }
        catch (Exception e) when (e is COMException or TargetInvocationException or InvalidCastException or MissingMethodException) { return null; }
    }

    private static object? Get(object target, string name) => target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null, System.Globalization.CultureInfo.InvariantCulture);
    private static object? Call(object target, string name, params object[] args) => target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args, System.Globalization.CultureInfo.InvariantCulture);
}
