// Clipboard history (mirrors macos/Sources/ClipboardHistory.swift): an event-driven monitor
// (AddClipboardFormatListener → WM_CLIPBOARDUPDATE) and a small encrypted store.
//
// Privacy: copies marked ExcludeClipboardContentFromMonitorProcessing, CanIncludeInClipboardHistory=0
// or "Clipboard Viewer Ignore" (password managers set these), and copies made while an ignored app
// owns the clipboard, are never read. Snippet expansions and the {selection} round trip (Snippets.cs) carry the same
// markers or pause recording, and put the previous clipboard back.
//
// At rest (%LOCALAPPDATA%\BetterPalette): clipboard.db is an append-only log of AES-256-GCM sealed
// records; images are sealed files in clipboard-images\. The AES key lives in clipboard.key,
// wrapped with DPAPI for the current Windows user, so the files alone are unreadable on another
// account or machine. The dedupe hash is an HMAC under the same key. No SQLite: no NuGet package.

using System.Buffers.Binary;
using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BetterPalette.Native;

namespace BetterPalette;

public enum ClipKind { Text, Link, Image, File, Color }

public sealed class ClipItem
{
    public long Id { get; init; }
    public ClipKind Kind { get; init; }
    /// <summary>The text; for files, one path per line; for images, "Image W×H".</summary>
    public string Text { get; init; } = "";
    public string AppName { get; set; } = "";
    public DateTime Created { get; set; }
    public bool Pinned { get; set; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string Hash { get; init; } = "";
}

internal sealed partial class ClipboardHistory
{
    public static readonly ClipboardHistory Shared = new();

    private const int MaxItems = 1000;
    private const int MaxImageBytes = 8 * 1024 * 1024;
    private const int MaxTextChars = 2 * 1024 * 1024;
    private static readonly byte[] Magic = "BPCLIP1\n"u8.ToArray();

    private readonly string dir = Settings.LocalDirectory;
    private string LogPath => Path.Combine(dir, "clipboard.db");
    private string KeyPath => Path.Combine(dir, "clipboard.key");
    private string ImageDir => Path.Combine(dir, "clipboard-images");

    private byte[]? key;
    private readonly Dictionary<long, ClipItem> items = new();
    private readonly Dictionary<string, long> byHash = new();
    private List<ClipItem> sorted = new(); // pinned first, newest first
    private long nextId = 1;
    private int records;
    private uint ownSequence;
    private bool running;
    private Dispatcher? dispatcher;
    private DispatcherTimer? pruneTimer;
    public event Action? Changed;

    private static readonly uint FormatExclude = Win32.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint FormatCanInclude = Win32.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint FormatViewerIgnore = Win32.RegisterClipboardFormat("Clipboard Viewer Ignore");

    public bool IsRunning => running;
    public int Count => items.Count;

    // ---- Lifecycle --------------------------------------------------------------------------

    public void Start(MessageWindow window, Dispatcher ui)
    {
        dispatcher = ui;
        EnsureLoaded();
        if (running) return;
        running = window.ListenToClipboard(true);
        window.ClipboardChanged -= OnClipboardChanged;
        window.ClipboardChanged += OnClipboardChanged;
        ownSequence = Win32.GetClipboardSequenceNumber(); // whatever is on the clipboard now isn't new
        Prune();
        pruneTimer ??= new DispatcherTimer(TimeSpan.FromHours(6), DispatcherPriority.Background, (_, _) => Prune(), ui);
        pruneTimer.Start();
    }

    public void Stop(MessageWindow window)
    {
        if (!running) return;
        window.ListenToClipboard(false);
        window.ClipboardChanged -= OnClipboardChanged;
        pruneTimer?.Stop();
        running = false;
    }

    private void EnsureLoaded()
    {
        if (key != null) return;
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(ImageDir);
        key = LoadOrCreateKey();
        Load();
    }

    private byte[] LoadOrCreateKey()
    {
        if (File.Exists(KeyPath))
        {
            try
            {
                var k = Dpapi.Unprotect(File.ReadAllBytes(KeyPath));
                if (k.Length == 32) return k;
            }
            catch (System.ComponentModel.Win32Exception) { }
            // A key this user can't unwrap (copied from another account or PC): start a fresh history.
            File.Move(KeyPath, KeyPath + ".unreadable", overwrite: true);
            if (File.Exists(LogPath)) File.Move(LogPath, LogPath + ".unreadable", overwrite: true);
        }
        var fresh = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(KeyPath, Dpapi.Protect(fresh));
        return fresh;
    }

    // ---- Encryption --------------------------------------------------------------------------

    private byte[] Seal(byte[] plain)
    {
        var output = new byte[12 + 16 + plain.Length];
        var nonce = output.AsSpan(0, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key!, 16);
        aes.Encrypt(nonce, plain, output.AsSpan(28), output.AsSpan(12, 16));
        return output;
    }

    private byte[]? Open(ReadOnlySpan<byte> sealedData)
    {
        if (sealedData.Length < 28) return null;
        var plain = new byte[sealedData.Length - 28];
        try
        {
            using var aes = new AesGcm(key!, 16);
            aes.Decrypt(sealedData[..12], sealedData[28..], sealedData.Slice(12, 16), plain);
            return plain;
        }
        catch (CryptographicException) { return null; }
    }

    private string HashOf(ClipKind kind, string text, byte[]? image)
    {
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key!);
        mac.AppendData(Encoding.UTF8.GetBytes(kind.ToString()));
        mac.AppendData(Encoding.UTF8.GetBytes(text));
        if (image != null) mac.AppendData(image);
        return Convert.ToHexString(mac.GetHashAndReset());
    }

    // ---- Log ---------------------------------------------------------------------------------

    private sealed class Record
    {
        public string Op { get; set; } = ""; // add | pin | del | touch
        public long Id { get; set; }
        public ClipKind Kind { get; set; }
        public string? Text { get; set; }
        public string? App { get; set; }
        public long Created { get; set; }
        public bool Pinned { get; set; }
        public int W { get; set; }
        public int H { get; set; }
        public string? Hash { get; set; }
    }

    private static readonly JsonSerializerOptions RecordJson = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private void Load()
    {
        items.Clear();
        byHash.Clear();
        records = 0;
        if (File.Exists(LogPath))
        {
            var bytes = File.ReadAllBytes(LogPath);
            if (bytes.AsSpan().StartsWith(Magic))
            {
                int at = Magic.Length;
                while (at + 4 <= bytes.Length)
                {
                    int len = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));
                    if (len <= 0 || at + 4 + len > bytes.Length) break; // a torn last write: ignore the tail
                    var plain = Open(bytes.AsSpan(at + 4, len));
                    at += 4 + len;
                    if (plain == null) continue;
                    try
                    {
                        if (JsonSerializer.Deserialize<Record>(plain, RecordJson) is { } r) Apply(r);
                    }
                    catch (JsonException) { }
                    records++;
                }
            }
        }
        Resort();
        if (records > items.Count * 2 + 50) Compact();
    }

    private void Apply(Record r)
    {
        switch (r.Op)
        {
            case "add":
                var item = new ClipItem
                {
                    Id = r.Id, Kind = r.Kind, Text = r.Text ?? "", AppName = r.App ?? "",
                    Created = DateTimeOffset.FromUnixTimeMilliseconds(r.Created).UtcDateTime,
                    Pinned = r.Pinned, Width = r.W, Height = r.H, Hash = r.Hash ?? "",
                };
                items[item.Id] = item;
                if (item.Hash.Length > 0) byHash[item.Hash] = item.Id;
                nextId = Math.Max(nextId, item.Id + 1);
                break;
            case "pin":
                if (items.TryGetValue(r.Id, out var p)) p.Pinned = r.Pinned;
                break;
            case "touch":
                if (items.TryGetValue(r.Id, out var t))
                {
                    t.Created = DateTimeOffset.FromUnixTimeMilliseconds(r.Created).UtcDateTime;
                    if (r.App != null) t.AppName = r.App;
                }
                break;
            case "del":
                if (items.Remove(r.Id, out var d)) byHash.Remove(d.Hash);
                break;
        }
    }

    private void Append(Record r)
    {
        Apply(r);
        var frame = Frame(r);
        try
        {
            bool fresh = !File.Exists(LogPath);
            using var f = new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.Read);
            if (fresh) f.Write(Magic);
            f.Write(frame);
            f.Flush(flushToDisk: true);
            records++;
        }
        catch (IOException) { }
        Resort();
        Changed?.Invoke();
    }

    private byte[] Frame(Record r)
    {
        var sealedData = Seal(JsonSerializer.SerializeToUtf8Bytes(r, RecordJson));
        var frame = new byte[4 + sealedData.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, sealedData.Length);
        sealedData.CopyTo(frame, 4);
        return frame;
    }

    private static Record AddRecord(ClipItem i) => new()
    {
        Op = "add", Id = i.Id, Kind = i.Kind, Text = i.Text, App = i.AppName, Pinned = i.Pinned, W = i.Width, H = i.Height, Hash = i.Hash,
        Created = new DateTimeOffset(i.Created, TimeSpan.Zero).ToUnixTimeMilliseconds(),
    };

    /// <summary>Rewrites the log with one record per live item (so deleted text is really gone).</summary>
    private void Compact()
    {
        var tmp = LogPath + ".tmp";
        try
        {
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                f.Write(Magic);
                foreach (var item in items.Values.OrderBy(i => i.Id)) f.Write(Frame(AddRecord(item)));
                f.Flush(flushToDisk: true);
            }
            File.Move(tmp, LogPath, overwrite: true);
            records = items.Count;
        }
        catch (IOException) { }
        // Images whose item is gone.
        try
        {
            foreach (var file in Directory.EnumerateFiles(ImageDir, "*.bin"))
            {
                if (long.TryParse(Path.GetFileNameWithoutExtension(file), out var id) && !items.ContainsKey(id)) File.Delete(file);
            }
        }
        catch (IOException) { }
    }

    private void Resort() => sorted = items.Values.OrderByDescending(i => i.Pinned).ThenByDescending(i => i.Created).ToList();

    // ---- Monitoring --------------------------------------------------------------------------

    /// <summary>While above zero, nothing is recorded: the Ctrl+C that reads {selection} and the clipboard's restore after it.</summary>
    private int quiet;

    public void Ignore(bool on) => quiet = Math.Max(0, quiet + (on ? 1 : -1));

    private void OnClipboardChanged()
    {
        uint seq = Win32.GetClipboardSequenceNumber();
        if (quiet > 0) { ownSequence = seq; return; }
        if (seq == ownSequence) return;
        if (Win32.IsClipboardFormatAvailable(FormatExclude) || Win32.IsClipboardFormatAvailable(FormatViewerIgnore)) return;
        if (Win32.IsClipboardFormatAvailable(FormatCanInclude) && ReadDword(FormatCanInclude) == 0) return;
        var app = SourceApp();
        if (Settings.Data.IgnoresClipboardFrom(app)) return;
        // Read after the owner has finished (some apps write formats in several steps).
        dispatcher?.BeginInvoke(DispatcherPriority.Background, () => Capture(app, seq, attempt: 0));
    }

    private void Capture(string app, uint seq, int attempt)
    {
        if (Win32.GetClipboardSequenceNumber() != seq) return; // replaced meanwhile; that change has its own event
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().ToList();
                if (files.Count > 0) Insert(ClipKind.File, string.Join("\n", files), null, app);
            }
            else if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
            {
                // Text wins over a bitmap: Excel, Word and browsers put a picture of copied text next to it.
                var text = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (!string.IsNullOrWhiteSpace(text) && text.Length <= MaxTextChars) Insert(Classify(text), text, null, app);
            }
            else if (Clipboard.ContainsImage() || Clipboard.ContainsData("PNG"))
            {
                var png = ReadPng(out int w, out int h);
                if (png != null && png.Length <= MaxImageBytes) Insert(ClipKind.Image, $"Image {w}×{h}", png, app, w, h);
            }
        }
        catch (Exception e) when (e is COMException or ExternalException or InvalidOperationException)
        {
            // CLIPBRD_E_CANT_OPEN: someone else has it open. Try again shortly.
            if (attempt < 4)
            {
                var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher!) { Interval = TimeSpan.FromMilliseconds(60 * (attempt + 1)) };
                timer.Tick += (_, _) => { timer.Stop(); Capture(app, seq, attempt + 1); };
                timer.Start();
            }
        }
    }

    /// <summary>The image on the clipboard now, as PNG bytes, or null ("Copy Text from Clipboard Image"). UI thread (the clipboard is STA).</summary>
    public static byte[]? ReadClipboardImage()
    {
        try { return ReadPng(out _, out _); }
        catch (Exception e) when (e is COMException or ExternalException or InvalidOperationException or NotSupportedException or FileFormatException or ArgumentException) { return null; }
    }

    private static byte[]? ReadPng(out int width, out int height)
    {
        width = height = 0;
        // Browsers and Office put a "PNG" format with real alpha; prefer it over the DIB.
        if (Clipboard.GetData("PNG") is MemoryStream ms)
        {
            var bytes = ms.ToArray();
            try
            {
                var frame = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                width = frame.PixelWidth;
                height = frame.PixelHeight;
                return bytes;
            }
            catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException) { }
        }
        var image = Clipboard.GetImage();
        if (image == null) return null;
        width = image.PixelWidth;
        height = image.PixelHeight;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static uint? ReadDword(uint format)
    {
        for (int i = 0; i < 3; i++)
        {
            if (!Win32.OpenClipboard(IntPtr.Zero)) { Thread.Sleep(10); continue; }
            try
            {
                var h = Win32.GetClipboardData(format);
                if (h == IntPtr.Zero) return null;
                var p = Win32.GlobalLock(h);
                if (p == IntPtr.Zero) return null;
                try { return Win32.GlobalSize(h).ToUInt64() >= 4 ? (uint)Marshal.ReadInt32(p) : null; }
                finally { Win32.GlobalUnlock(h); }
            }
            finally { Win32.CloseClipboard(); }
        }
        return null;
    }

    /// <summary>The process that owns the clipboard (the copier), or the foreground app.</summary>
    private static string SourceApp()
    {
        var hwnd = Win32.GetClipboardOwner();
        if (hwnd == IntPtr.Zero) hwnd = Win32.GetForegroundWindow();
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return "";
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; }
    }

    [GeneratedRegex("^#(?:[0-9a-fA-F]{3}){1,2}$")]
    private static partial Regex ColorPattern();

    public static ClipKind Classify(string s)
    {
        var t = s.Trim();
        if (ColorPattern().IsMatch(t)) return ClipKind.Color;
        if (!t.Any(char.IsWhiteSpace) && Uri.TryCreate(t, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https") && uri.Host.Length > 0) return ClipKind.Link;
        return ClipKind.Text;
    }

    // ---- Store -------------------------------------------------------------------------------

    private void Insert(ClipKind kind, string text, byte[]? image, string app, int w = 0, int h = 0)
    {
        EnsureLoaded();
        var hash = HashOf(kind, text, image);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // Copying something again moves it to the top instead of duplicating it.
        if (byHash.TryGetValue(hash, out var existing))
        {
            Append(new Record { Op = "touch", Id = existing, Created = now, App = app });
            return;
        }
        long id = nextId++;
        if (image != null)
        {
            try { File.WriteAllBytes(Path.Combine(ImageDir, $"{id}.bin"), Seal(image)); }
            catch (IOException) { return; }
        }
        Append(new Record { Op = "add", Id = id, Kind = kind, Text = text, App = app, Created = now, W = w, H = h, Hash = hash });
        if (items.Count > MaxItems + 50) Prune();
    }

    /// <summary>Newest first, pinned on top. `query` matches text and source app, case-insensitively.</summary>
    public List<ClipItem> Items(string query = "", ClipKind? kind = null, int limit = 300)
    {
        EnsureLoaded();
        IEnumerable<ClipItem> output = sorted;
        if (kind != null) output = output.Where(i => i.Kind == kind);
        if (query.Length > 0) output = output.Where(i => i.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase) || i.AppName.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        return output.Take(limit).ToList();
    }

    public ClipItem? Get(long id) => items.GetValueOrDefault(id);

    /// <summary>Decrypts one image on demand (PNG bytes).</summary>
    public byte[]? Image(long id)
    {
        var path = Path.Combine(ImageDir, $"{id}.bin");
        try { return File.Exists(path) ? Open(File.ReadAllBytes(path)) : null; }
        catch (IOException) { return null; }
    }

    public void SetPinned(long id, bool pinned) => Append(new Record { Op = "pin", Id = id, Pinned = pinned });

    public void Delete(long id)
    {
        Append(new Record { Op = "del", Id = id });
        TryDelete(Path.Combine(ImageDir, $"{id}.bin"));
        Compact();
    }

    public void ClearUnpinned()
    {
        foreach (var id in items.Values.Where(i => !i.Pinned).Select(i => i.Id).ToList())
        {
            items.Remove(id, out var gone);
            if (gone != null) byHash.Remove(gone.Hash);
        }
        Compact();
        Resort();
        Changed?.Invoke();
    }

    public void Prune()
    {
        EnsureLoaded();
        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, Settings.Data.ClipboardRetentionDays));
        var keep = sorted.Where(i => i.Pinned || i.Created >= cutoff).Take(MaxItems).Select(i => i.Id).ToHashSet();
        foreach (var i in sorted.Where(i => !i.Pinned && !keep.Contains(i.Id)).ToList())
        {
            items.Remove(i.Id);
            byHash.Remove(i.Hash);
        }
        if (items.Count != sorted.Count) { Resort(); Compact(); Changed?.Invoke(); }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- Copy back -----------------------------------------------------------------------------

    /// <summary>Puts an item back on the clipboard without recording it again.</summary>
    public void Copy(ClipItem item, bool plainText = false)
    {
        var data = new DataObject();
        switch (item.Kind)
        {
            case ClipKind.Image when !plainText:
                var png = Image(item.Id);
                if (png == null) return;
                var frame = BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                data.SetImage(frame);
                data.SetData("PNG", new MemoryStream(png));
                break;
            case ClipKind.File when !plainText:
                var files = new StringCollection();
                files.AddRange(item.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
                data.SetFileDropList(files);
                break;
            default:
                data.SetText(item.Text, TextDataFormat.UnicodeText);
                break;
        }
        SetClipboard(data);
    }

    /// <summary>Text from the palette (calculator results, emoji). Recorded like any other copy.</summary>
    public static void CopyText(string text) => SetClipboard(new DataObject(DataFormats.UnicodeText, text), own: false);

    /// <summary>A snippet expansion on its way into an app: not recorded here, and marked so that Windows' clipboard
    /// history (Win+V), cloud clipboard and other clipboard managers skip it too (the Mac's TransientType).</summary>
    public static void CopyTransient(string text)
    {
        var data = new DataObject(DataFormats.UnicodeText, text);
        MarkTransient(data);
        SetClipboard(data);
    }

    /// <summary>The formats password managers set: ExcludeClipboardContentFromMonitorProcessing, and
    /// CanIncludeInClipboardHistory / CanUploadToCloudClipboard as a DWORD 0.</summary>
    public static void MarkTransient(DataObject data)
    {
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));
    }

    /// <summary>The clipboard's text, or "" ({clipboard}). UI thread (the clipboard is STA).</summary>
    public static string ReadText()
    {
        for (int i = 0; i < 3; i++)
        {
            try { return Clipboard.ContainsText(TextDataFormat.UnicodeText) ? Clipboard.GetText(TextDataFormat.UnicodeText) : ""; }
            catch (Exception e) when (e is COMException or ExternalException) { Thread.Sleep(20); }
        }
        return "";
    }

    /// <summary>Puts `data` on the clipboard; `own`: this change isn't recorded.</summary>
    internal static void SetClipboard(DataObject data, bool own = true)
    {
        for (int i = 0; i < 5; i++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                if (own) Shared.ownSequence = Win32.GetClipboardSequenceNumber();
                return;
            }
            catch (COMException) { Thread.Sleep(30); }
        }
    }

    /// <summary>Empties the clipboard without recording anything.</summary>
    internal static void ClearOwn()
    {
        try
        {
            Clipboard.Clear();
            Shared.ownSequence = Win32.GetClipboardSequenceNumber();
        }
        catch (COMException) { }
    }
}

/// <summary>The clipboard as it was, put back after a snippet expansion or a {selection} read. Kept: text, rich text,
/// HTML, files, and an image when there's nothing else (what people paste; Excel's dozen delay-rendered formats
/// would make the snapshot slow). The restore is marked transient, so no clipboard history records it twice.</summary>
internal sealed class ClipboardSnapshot
{
    private readonly DataObject? data;
    private readonly bool readable;

    private ClipboardSnapshot(DataObject? data, bool readable)
    {
        this.data = data;
        this.readable = readable;
    }

    public static ClipboardSnapshot Take()
    {
        try
        {
            if (Clipboard.GetDataObject() is not { } source) return new(null, true);
            var formats = source.GetFormats(autoConvert: false);
            bool textOrFiles = formats.Contains(DataFormats.UnicodeText) || formats.Contains(DataFormats.FileDrop);
            var copy = new DataObject();
            bool any = false;
            foreach (var f in formats)
            {
                bool wanted = f == DataFormats.UnicodeText || f == DataFormats.Rtf || f == DataFormats.Html || f == DataFormats.FileDrop || f == "Preferred DropEffect"
                              || (!textOrFiles && (f == "PNG" || f == DataFormats.Bitmap));
                if (!wanted) continue;
                try
                {
                    if (source.GetData(f, autoConvert: false) is { } value) { copy.SetData(f, value, autoConvert: false); any = true; }
                }
                catch (Exception e) when (e is COMException or ExternalException or OutOfMemoryException or InvalidOperationException) { }
            }
            return new(any ? copy : null, true);
        }
        catch (Exception e) when (e is COMException or ExternalException)
        {
            return new(null, false); // couldn't read it: leave whatever is there afterwards rather than wipe it
        }
    }

    public void Restore()
    {
        if (!readable) return;
        if (data == null) { ClipboardHistory.ClearOwn(); return; }
        ClipboardHistory.MarkTransient(data);
        ClipboardHistory.SetClipboard(data);
    }
}
