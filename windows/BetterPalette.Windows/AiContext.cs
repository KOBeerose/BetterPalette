// Context for Ask AI (Windows first, Raycast's attachments and screen awareness): what goes with the next question,
// each piece shown as a chip you can remove before sending. Nothing is read until you ask for it, nothing is sent
// without its chip on screen, and only the chips' names are saved with a chat (never their text or pictures).
//
// Sources:
//   - a clipboard item ("Send to AI Chat", Ctrl+Shift+A): its text, or its picture;
//   - files (root search's Files, Search Files, Search Screenshots): a text file's text (at most 256 KB read, 60,000
//     characters kept, and said so), a picture as an image part; folders and other kinds are refused with why;
//   - Ask AI About Front Window / Screen: besides the screenshot, the front window's text through UI Automation (the
//     focused element's TextPattern or value, else the window's document or edit, capped at 20,000 characters; never
//     a password field, a password manager or BetterPalette itself) and, when the front window is a browser, the
//     active tab's address and page text through the BrowserExtension reader (Extensions/ExtensionBrowser.cs:
//     read-only UI Automation, private windows never read); when it's File Explorer, the files selected in it (or
//     the folder it shows) through getSelectedFinderItems' reader (Extensions/ExplorerSelection.cs): their paths,
//     kinds and sizes, never their contents (Send to AI Chat on a file sends that).
// On the wire, text goes before the question as <context source="…" name="…">…</context> blocks; pictures go as the
// provider's image parts with their own media type.

using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Automation;
using BetterPalette.Extensions;
using BetterPalette.Native;

namespace BetterPalette;

/// <summary>One piece of context waiting for (or sent with) a question: text, or a picture.</summary>
internal sealed record AiContextChip(string Kind, string Label, string? Text = null, byte[]? Image = null)
{
    public const int MaxText = 60_000, MaxWindowText = 20_000, MaxPageText = 40_000, MaxFileRead = 256 * 1024;
    public const long MaxFileSize = 20L * 1024 * 1024;

    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>The chip's emoji in the palette.</summary>
    public string Glyph => Kind switch
    {
        "clipboard" => "📋",
        "file" => "📄",
        "image" => "🖼",
        "window" => "🪟",
        "page" => "🌐",
        "url" => "🔗",
        "screenshot" => "📷",
        "original" => "📝", // Continue in AI Chat from the translator (PaletteWindow.Translate.cs)
        "translation" => "🔤",
        "explorer" => "📁",
        _ => "📎",
    };

    public string Display => $"{Glyph} {Label}";

    /// <summary>The text a provider gets for a question: each text chip as a context block, then the question.</summary>
    public static string WireText(IReadOnlyList<AiContextChip> chips, string content)
    {
        var text = chips.Where(c => c.Text is { Length: > 0 }).ToList();
        if (text.Count == 0) return content;
        var sb = new StringBuilder();
        foreach (var c in text)
            sb.Append("<context source=\"").Append(c.Kind).Append("\" name=\"").Append(c.Label.Replace("\"", "'")).Append("\">\n").Append(c.Text).Append("\n</context>\n\n");
        sb.Append(content);
        return sb.ToString();
    }

    /// <summary>A picture's media type from its first bytes (PNG, JPEG, GIF, WebP); PNG otherwise.</summary>
    public static string MediaType(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return "image/gif";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "image/webp";
        return "image/png";
    }

    private static string Count(int n, string what) => $"{n:N0} {what}{(n == 1 ? "" : "s")}";

    private static string Cut(string text, int max, out bool cut)
    {
        cut = text.Length > max;
        return cut ? text[..max] : text;
    }

    // ---- Clipboard -----------------------------------------------------------------------------------------

    /// <summary>A clipboard item as context: its text, its picture, or (copied files) the files themselves.</summary>
    public static (List<AiContextChip> Chips, string? Problem) FromClip(ClipItem item, Func<long, byte[]?> image)
    {
        if (item.Kind == ClipKind.File)
        {
            var chips = new List<AiContextChip>();
            string? problem = null;
            foreach (var path in item.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(10))
            {
                var (chip, why) = FromFile(path);
                if (chip != null) chips.Add(chip); else problem ??= why;
            }
            return (chips, chips.Count == 0 ? problem ?? "No files in that item" : null);
        }
        if (item.Kind == ClipKind.Image)
        {
            var png = image(item.Id) is { } raw ? ScreenCapture.Fit(raw) : null;
            if (png == null) return (new(), "Couldn't read that picture");
            var (w, h) = ScreenCapture.PngSize(png);
            return (new() { new AiContextChip("clipboard", $"Clipboard image · {w}×{h}", Image: png) }, null);
        }
        var text = Cut(item.Text, MaxText, out bool cut);
        if (text.Trim().Length == 0) return (new(), "That item is empty");
        var name = item.Title.Trim().Length > 0 ? item.Title.Trim() : "Clipboard";
        return (new() { new AiContextChip("clipboard", $"{name} · {Count(text.Length, "character")}{(cut ? " (cut)" : "")}", text) }, null);
    }

    // ---- Files ---------------------------------------------------------------------------------------------

    private static readonly HashSet<string> PictureTypes = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico" };

    private static readonly HashSet<string> TextTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".jsonc", ".xml", ".yaml", ".yml", ".toml", ".ini", ".cfg", ".conf", ".log", ".html", ".htm", ".css",
        ".js", ".mjs", ".cjs", ".ts", ".tsx", ".jsx", ".py", ".rb", ".go", ".rs", ".c", ".h", ".cpp", ".hpp", ".cc", ".cs", ".java", ".kt", ".swift", ".m",
        ".php", ".sh", ".bash", ".zsh", ".ps1", ".psm1", ".bat", ".cmd", ".sql", ".lua", ".r", ".tex", ".rst", ".srt", ".vtt", ".env.example", ".gitignore",
        ".csproj", ".sln", ".props", ".xaml", ".vue", ".svelte", ".dart", ".scala", ".pl", ".ex", ".exs", ".zig", ".nix", ".dockerfile", ".editorconfig",
    };

    /// <summary>A file as context: a text file's text (capped), a picture as an image part. Null with the reason otherwise.</summary>
    public static (AiContextChip? Chip, string Problem) FromFile(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\'));
        try
        {
            if (Directory.Exists(path)) return (null, $"{name} is a folder: send files from it instead");
            var info = new FileInfo(path);
            if (!info.Exists) return (null, $"{name} isn't there any more");
            if (info.Length > MaxFileSize) return (null, $"{name} is too big to send ({info.Length / (1024 * 1024):N0} MB)");
            if (PictureTypes.Contains(info.Extension))
            {
                var bytes = File.ReadAllBytes(path);
                var picture = MediaType(bytes) == "image/png" && info.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase) || MediaType(bytes) is "image/jpeg" or "image/gif" or "image/webp"
                    ? ScreenCapture.Fit(bytes) : Reencode(bytes);
                if (picture == null) return (null, $"Couldn't read the picture in {name}");
                var (w, h) = ScreenCapture.PngSize(picture);
                return (new AiContextChip("image", $"{name} · {w}×{h}", Image: picture), "");
            }
            using var stream = File.OpenRead(path);
            var buffer = new byte[(int)Math.Min(info.Length, MaxFileRead)];
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            var head = buffer.AsSpan(0, read);
            bool known = TextTypes.Contains(info.Extension) || info.Extension.Length == 0;
            if (head[..Math.Min(head.Length, 8192)].IndexOf((byte)0) >= 0 && !HasUnicodeBom(head)) return (null, $"{name} isn't a text file or a picture");
            if (!known && !LooksLikeText(head)) return (null, $"{name} isn't a text file or a picture");
            var text = Decode(head);
            bool partial = info.Length > read;
            text = Cut(text, MaxText, out bool cut);
            var label = $"{name} · {Count(text.Length, "character")}{(partial || cut ? " (the start)" : "")}";
            return (new AiContextChip("file", label, $"File: {path}\n" + text), "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException)
        {
            return (null, $"Couldn't read {name}: {e.Message}");
        }
    }

    private static byte[]? Reencode(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(ms, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
            var bgra = new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgr32, null, 0);
            var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
            bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
            return ScreenCapture.Png(bgra.PixelWidth, bgra.PixelHeight, pixels);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or IOException) { return null; }
    }

    private static bool HasUnicodeBom(ReadOnlySpan<byte> b) => b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF));

    /// <summary>Mostly printable: a file with an unknown extension is sent as text only then.</summary>
    private static bool LooksLikeText(ReadOnlySpan<byte> b)
    {
        int n = Math.Min(b.Length, 4096), bad = 0;
        for (int i = 0; i < n; i++) if (b[i] < 0x09 || (b[i] > 0x0D && b[i] < 0x20)) bad++;
        return n == 0 || bad * 100 / n < 2;
    }

    private static string Decode(ReadOnlySpan<byte> b)
    {
        if (HasUnicodeBom(b)) return (b[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(b[2..]);
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) b = b[3..];
        return Encoding.UTF8.GetString(b);
    }

    // ---- The front window's text (UI Automation) -------------------------------------------------------------

    /// <summary>For the self-test: what the window reader gets instead of UI Automation.</summary>
    internal static Func<IntPtr, (string Title, string Text)?>? TestWindowText { get; set; }

    /// <summary>The front window's own text: the focused element's text (TextPattern, else its value) when it's in that
    /// window, else the window's first document or edit with a TextPattern; capped. Null for nothing, a password
    /// field, a password manager or BetterPalette. Worker thread; bounded by `timeout`.</summary>
    public static AiContextChip? WindowText(IntPtr hwnd, TimeSpan timeout)
    {
        if (TestWindowText is { } stub)
        {
            if (stub(hwnd) is not { } fake || fake.Text.Trim().Length == 0) return null;
            var t = Cut(fake.Text, MaxWindowText, out bool c);
            return new AiContextChip("window", $"{fake.Title} · {Count(t.Length, "character")}{(c ? " (cut)" : "")}", $"Window: {fake.Title}\n{t}");
        }
        if (hwnd == IntPtr.Zero) return null;
        var read = Task.Run(() => ReadWindow(hwnd));
        if (!read.Wait(timeout) || read.Result is not { } got || got.Text.Trim().Length == 0) return null;
        var text = Cut(got.Text, MaxWindowText, out bool cut);
        return new AiContextChip("window", $"{got.Title} · {Count(text.Length, "character")}{(cut ? " (cut)" : "")}", $"Window: {got.Title}\n{text}");
    }

    private static (string Title, string Text)? ReadWindow(IntPtr hwnd)
    {
        try
        {
            Win32.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == Environment.ProcessId) return null;
            var process = ProcessName(pid);
            if (process != null && (Settings.Data.IgnoresClipboardFrom(process) || ManagedPolicy.Current.IgnoresClipboard(process))) return null; // password managers
            var window = AutomationElement.FromHandle(hwnd);
            var title = window.Current.Name;
            string? text = null;
            try
            {
                var focused = AutomationElement.FocusedElement;
                if (focused != null && focused.Current.ProcessId == pid)
                {
                    if (focused.Current.IsPassword) return null;
                    text = ElementText(focused);
                }
            }
            catch (Exception e) when (IsAutomationFailure(e)) { }
            if (string.IsNullOrWhiteSpace(text))
            {
                var condition = new OrCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                var found = window.FindAll(TreeScope.Descendants, condition);
                foreach (AutomationElement e in found)
                {
                    if (e.Current.IsPassword) continue;
                    text = ElementText(e);
                    if (!string.IsNullOrWhiteSpace(text)) break;
                }
            }
            return (title.Length > 0 ? title : process ?? "Window", text ?? "");
        }
        catch (Exception e) when (IsAutomationFailure(e)) { return null; }
    }

    private static string? ElementText(AutomationElement e)
    {
        if (e.TryGetCurrentPattern(TextPattern.Pattern, out var p) && p is TextPattern text) return text.DocumentRange.GetText(MaxWindowText + 1);
        if (e.TryGetCurrentPattern(ValuePattern.Pattern, out var v) && v is ValuePattern value) return value.Current.Value;
        return null;
    }

    private static string? ProcessName(uint pid) => Processes.ImagePath(pid) is { } path ? Path.GetFileNameWithoutExtension(path) : null;

    private static bool IsAutomationFailure(Exception e) =>
        e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException or TimeoutException or UnauthorizedAccessException;

    // ---- File Explorer's selection (ExplorerSelection.cs) -----------------------------------------------------

    public const int MaxSelection = 200;

    /// <summary>For the self-test: which made-up window counts as File Explorer.</summary>
    internal static Func<IntPtr, bool>? TestIsExplorer { get; set; }

    public static bool IsExplorer(IntPtr hwnd) => TestIsExplorer is { } stub ? stub(hwnd) : hwnd != IntPtr.Zero && ExplorerSelection.IsExplorer(hwnd);

    /// <summary>What's selected in File Explorer as one chip: each item's path, folder or size (never its contents),
    /// at most 200; with nothing selected, the folder the window shows. Null for neither. Touches the disk: worker thread.</summary>
    public static AiContextChip? FromExplorer(IReadOnlyList<string> paths, string? folder)
    {
        if (paths.Count == 0)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            var name = Path.GetFileName(folder.TrimEnd('\\'));
            return new AiContextChip("explorer", $"{(name.Length > 0 ? name : folder)} · open in Explorer", $"The folder open in File Explorer (nothing selected): {folder}");
        }
        var sb = new StringBuilder("Selected in File Explorer:\n");
        foreach (var p in paths.Take(MaxSelection))
        {
            sb.Append("- ").Append(p);
            try
            {
                if (Directory.Exists(p)) sb.Append(" (folder)");
                else if (new FileInfo(p) is { Exists: true } f) sb.Append(" (").Append(Size(f.Length)).Append(", modified ").Append(f.LastWriteTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)).Append(')');
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            sb.Append('\n');
        }
        if (paths.Count > MaxSelection) sb.Append($"…and {paths.Count - MaxSelection:N0} more\n");
        if (!string.IsNullOrEmpty(folder)) sb.Append("In the folder: ").Append(folder).Append('\n');
        var label = paths.Count == 1 ? $"{Path.GetFileName(paths[0].TrimEnd('\\'))} · selected in Explorer" : $"{Count(paths.Count, "item")} selected in Explorer";
        return new AiContextChip("explorer", label, sb.ToString().TrimEnd());
    }

    private static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };

    // ---- The browser's tab (BrowserExtension reader) ---------------------------------------------------------

    /// <summary>Whether the window is one of the browsers the reader knows (in a test run: one of the fake world's).</summary>
    public static bool IsBrowser(IntPtr hwnd)
    {
        if (ExtensionBrowser.Fake is { } fake) return fake.Windows().Any(w => w.Handle == hwnd);
        if (hwnd == IntPtr.Zero) return false;
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        return ProcessName(pid) is { } name && ExtensionBrowser.Supported.ContainsKey(name);
    }

    /// <summary>The browser window's active tab: its address and its page text, as chips. A private window gives
    /// nothing (the reader refuses it, and its tabs are skipped). Calls `done` once, on a worker thread.</summary>
    public static void BrowserTab(IntPtr hwnd, Action<List<AiContextChip>, string?> done)
    {
        ExtensionBrowser.Handle("BP/browserContent", new JsonObject { ["format"] = "text" }, hwnd, (content, error) =>
        {
            if (error != null || content is not JsonValue v || !v.TryGetValue<string>(out var page)) { done(new(), error ?? "The page returned nothing"); return; }
            ExtensionBrowser.Handle("BP/browserTabs", new JsonObject(), hwnd, (tabs, _) =>
            {
                // The window read first is the one asked about: its active tab is the first active one listed.
                var active = (tabs as JsonArray)?.OfType<JsonObject>().FirstOrDefault(t => t["active"] is JsonValue a && a.TryGetValue<bool>(out var on) && on);
                var url = active?["url"] is JsonValue u && u.TryGetValue<string>(out var s) ? s : "";
                var title = active?["title"] is JsonValue tv && tv.TryGetValue<string>(out var ts) ? ts : "Page";
                var chips = new List<AiContextChip>();
                if (url.Length > 0) chips.Add(new AiContextChip("url", url.Length > 80 ? url[..79] + "…" : url, $"The address of the page in the browser: {url}"));
                var text = Cut(page, MaxPageText, out bool cut);
                chips.Add(new AiContextChip("page", $"{title} · {Count(text.Length, "character")}{(cut ? " (cut)" : "")}", $"Page: {title}{(url.Length > 0 ? " (" + url + ")" : "")}\n{text}"));
                done(chips, null);
            });
        });
    }
}

internal sealed partial class AiChat
{
    /// <summary>Context chips waiting to go with the next question (shown before sending, removable).</summary>
    public List<AiContextChip> Chips { get; } = new();

    /// <summary>A question's screenshots and chips, back as waiting for the next send (Regenerate, Edit).</summary>
    internal void RestoreContext(ChatMessage question)
    {
        Attachments.Clear();
        Attachments.AddRange(question.Images.Where(i => !question.Chips.Any(c => ReferenceEquals(c.Image, i))));
        Chips.Clear();
        Chips.AddRange(question.Chips);
    }

    /// <summary>Edit a question and run the chat again from it: it and everything after it are dropped (Raycast's
    /// behaviour; Branch keeps the old conversation as its own chat instead).</summary>
    public Task EditAndResend(int index, string text, Action update)
    {
        if (IsStreaming || index < 0 || index >= Messages.Count || Messages[index].Role != "user" || text.Trim().Length == 0) return Task.CompletedTask;
        var question = Messages[index];
        Messages.RemoveRange(index, Messages.Count - index);
        RestoreContext(question);
        return Send(text.Trim(), update);
    }

    /// <summary>Stops the answer being written, keeping what arrived.</summary>
    public void Stop()
    {
        AnswerApproval(false);
        cts?.Cancel();
        cts = null;
    }
}
