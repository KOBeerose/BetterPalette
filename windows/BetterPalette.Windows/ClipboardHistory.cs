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
//
// Records are JSON objects {op, id, …}: add, pin, touch, del, and since 2026-10-03 title (Rename…), edit (Edit…)
// and ocr (text recognised in an image, so screenshots are searchable, as on the Mac). Older builds skip ops
// they don't know and ignore unknown fields, so a newer clipboard.db still opens in them; they just lose the
// titles, edits and OCR text the next time they compact the log.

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

/// <summary>Email is a filter only (text items that are one e-mail address, ClipboardHistory.Rich.cs): never stored.</summary>
public enum ClipKind { Text, Link, Image, File, Color, Email }

public sealed class ClipItem
{
    public long Id { get; init; }
    public ClipKind Kind { get; init; }
    /// <summary>The text; for files, one path per line; for images, "Image W×H". Edit… changes it.</summary>
    public string Text { get; set; } = "";
    public string AppName { get; set; } = "";
    public DateTime Created { get; set; }
    public bool Pinned { get; set; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string Hash { get; set; } = "";
    /// <summary>A name you gave it (Rename…), shown instead of the content and searched; "" for none.</summary>
    public string Title { get; set; } = "";
    /// <summary>Text recognised in an image (Windows.Media.Ocr, on this PC): "" when there's none, null until it has run.</summary>
    public string? Ocr { get; set; }
    /// <summary>Which rich formats were copied with the text (RichClip.HasHtml | HasRtf); the data itself stays on disk until pasted.</summary>
    public int Rich { get; set; }
}

internal sealed partial class ClipboardHistory
{
    public static readonly ClipboardHistory Shared = new(Settings.LocalDirectory);

    private const int MaxItems = 1000;
    private const int MaxImageBytes = 8 * 1024 * 1024;
    private const int MaxTextChars = 2 * 1024 * 1024;
    private static readonly byte[] Magic = "BPCLIP1\n"u8.ToArray();

    private readonly string dir;

    /// <summary>The store in `directory` (the self-test opens one in its temp folder, never the user's).</summary>
    internal ClipboardHistory(string directory) => dir = directory;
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
    private MessageWindow? listening; // the window whose WM_CLIPBOARDUPDATE we get (history on, or a screen clip awaited)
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
        running = Listen(window, true);
        ownSequence = Win32.GetClipboardSequenceNumber(); // whatever is on the clipboard now isn't new
        Prune();
        pruneTimer ??= new DispatcherTimer(TimeSpan.FromHours(6), DispatcherPriority.Background, (_, _) => Prune(), ui);
        pruneTimer.Start();
        // Images from before (or copied while OCR was unavailable) get their text a little after startup, as on the Mac.
        var ocrSoon = new DispatcherTimer(DispatcherPriority.ApplicationIdle, ui) { Interval = TimeSpan.FromSeconds(5) };
        ocrSoon.Tick += (_, _) => { ocrSoon.Stop(); RecognizePendingImages(); };
        ocrSoon.Start();
    }

    public void Stop(MessageWindow window)
    {
        if (!running) return;
        running = false;
        pruneTimer?.Stop();
        if (imageWaiter == null) Listen(window, false); // else CancelImageWait lets go of the listener
    }

    /// <summary>Turns WM_CLIPBOARDUPDATE on or off once (registering a window twice isn't allowed).</summary>
    private bool Listen(MessageWindow window, bool on)
    {
        if (on == (listening != null)) return true;
        if (on)
        {
            if (!window.ListenToClipboard(true)) return false;
            window.ClipboardChanged += OnClipboardChanged;
            listening = window;
        }
        else
        {
            listening!.ListenToClipboard(false);
            listening.ClipboardChanged -= OnClipboardChanged;
            listening = null;
        }
        return true;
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

    internal sealed class Record
    {
        public string Op { get; set; } = ""; // add | pin | del | touch | title | edit | ocr (anything else is skipped)
        public long Id { get; set; }
        public ClipKind Kind { get; set; }
        public string? Text { get; set; }
        public string? App { get; set; }
        public long Created { get; set; }
        public bool Pinned { get; set; }
        public int W { get; set; }
        public int H { get; set; }
        public string? Hash { get; set; }
        public string? Title { get; set; }
        public string? Ocr { get; set; }
        public int? Rich { get; set; } // formats kept in clipboard-rich\<id>.bin (add, and the "rich" op)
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
                    Pinned = r.Pinned, Width = r.W, Height = r.H, Hash = r.Hash ?? "", Title = r.Title ?? "", Ocr = r.Ocr, Rich = r.Rich ?? 0,
                };
                items[item.Id] = item;
                if (item.Hash.Length > 0) byHash[item.Hash] = item.Id;
                nextId = Math.Max(nextId, item.Id + 1);
                break;
            case "pin":
                if (items.TryGetValue(r.Id, out var p)) p.Pinned = r.Pinned;
                break;
            case "title":
                if (items.TryGetValue(r.Id, out var named)) named.Title = r.Title ?? "";
                break;
            case "ocr":
                if (items.TryGetValue(r.Id, out var read)) read.Ocr = r.Ocr ?? "";
                break;
            case "rich":
                if (items.TryGetValue(r.Id, out var formatted)) formatted.Rich = r.Rich ?? 0;
                break;
            case "edit":
                if (items.TryGetValue(r.Id, out var edited) && r.Text != null && r.Hash is { Length: > 0 } newHash)
                {
                    // The same text already stored as another item: that one goes (the Mac's UPDATE OR REPLACE).
                    if (byHash.TryGetValue(newHash, out var twin) && twin != r.Id) items.Remove(twin);
                    byHash.Remove(edited.Hash);
                    edited.Text = r.Text;
                    edited.Hash = newHash;
                    edited.Rich = 0; // the formatting was the old text's
                    byHash[newHash] = r.Id;
                }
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

    internal void Append(Record r) => Append(new[] { r });

    /// <summary>Applies and writes several records with one flush and one Changed (background OCR results).</summary>
    private void Append(IReadOnlyList<Record> batch)
    {
        if (batch.Count == 0) return;
        foreach (var r in batch) Apply(r);
        try
        {
            bool fresh = !File.Exists(LogPath);
            using var f = new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.Read);
            if (fresh) f.Write(Magic);
            foreach (var r in batch) f.Write(Frame(r));
            f.Flush(flushToDisk: true);
            records += batch.Count;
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
        Title = i.Title.Length > 0 ? i.Title : null, Ocr = i.Ocr, Rich = i.Rich != 0 ? i.Rich : null,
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
        SweepRich();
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
        if (imageWaiter != null)
        {
            dispatcher?.BeginInvoke(DispatcherPriority.Background, () => TakeAwaitedImage(seq, attempt: 0));
            return;
        }
        RecordChange(seq);
    }

    private void RecordChange(uint seq)
    {
        if (!running) return;
        if (Win32.IsClipboardFormatAvailable(FormatExclude) || Win32.IsClipboardFormatAvailable(FormatViewerIgnore)) return;
        if (Win32.IsClipboardFormatAvailable(FormatCanInclude) && ReadDword(FormatCanInclude) == 0) return;
        var app = SourceApp();
        if (Settings.Data.IgnoresClipboardFrom(app) || ManagedPolicy.Current.IgnoresClipboard(app)) return;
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
                if (!string.IsNullOrWhiteSpace(text) && text.Length <= MaxTextChars) Insert(Classify(text), text, null, app, rich: RichClip.Read(Clipboard.GetDataObject()));
            }
            else if ((Clipboard.ContainsImage() || Clipboard.ContainsData("PNG")) && DateTime.UtcNow >= skipImagesUntil)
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

    internal void Insert(ClipKind kind, string text, byte[]? image, string app, int w = 0, int h = 0, RichClip? rich = null)
    {
        EnsureLoaded();
        long tick = Clock();
        // Several copies at the same moment from one app are one entry (ClipboardHistory.Extras.cs): files add up, else the last wins.
        var burst = BurstPartner(app, tick);
        if (burst is { Kind: ClipKind.File } && kind == ClipKind.File)
            text = string.Join("\n", burst.Text.Split('\n').Concat(text.Split('\n')).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
        var hash = HashOf(kind, text, image);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // Copying something again moves it to the top instead of duplicating it.
        if (byHash.TryGetValue(hash, out var existing))
        {
            Append(new Record { Op = "touch", Id = existing, Created = now, App = app });
            RefreshRich(existing, rich);
            if (burst != null && burst.Id != existing) Delete(burst.Id);
            lastCopy = (existing, tick, app, burst != null && burst.Id == existing);
            return;
        }
        long id = nextId++;
        if (image != null)
        {
            try { File.WriteAllBytes(Path.Combine(ImageDir, $"{id}.bin"), Seal(image)); }
            catch (IOException) { return; }
        }
        int formats = WriteRich(id, rich);
        Append(new Record { Op = "add", Id = id, Kind = kind, Text = text, App = app, Created = now, W = w, H = h, Hash = hash, Rich = formats != 0 ? formats : null });
        if (burst != null) Delete(burst.Id);
        lastCopy = (id, tick, app, true);
        if (items.Count > MaxItems + 50) Prune();
        if (image != null) RecognizeWhenIdle();
    }

    /// <summary>Newest first, pinned on top. `query` matches the text, the name you gave it, the text in an
    /// image and the source app, case-insensitively.</summary>
    public List<ClipItem> Items(string query = "", ClipKind? kind = null, int limit = 300)
    {
        EnsureLoaded();
        IEnumerable<ClipItem> output = sorted;
        if (kind is { } filter) output = output.Where(i => Matches(i, filter));
        if (query.Length > 0)
        {
            const StringComparison ci = StringComparison.CurrentCultureIgnoreCase;
            output = output.Where(i => i.Text.Contains(query, ci) || i.Title.Contains(query, ci) || (i.Ocr?.Contains(query, ci) ?? false) || i.AppName.Contains(query, ci));
        }
        return output.Take(limit).ToList();
    }

    /// <summary>Names an item (Rename…); empty clears the name. Sealed in the log like its content.</summary>
    public void Rename(long id, string title)
    {
        if (!items.ContainsKey(id)) return;
        Append(new Record { Op = "title", Id = id, Title = title.Trim() });
    }

    /// <summary>Replaces a text, link or colour item's content (Edit…). The log is compacted so the old text is gone
    /// from disk, as with Delete; an identical older item is replaced.</summary>
    public void UpdateText(long id, string text)
    {
        if (!items.TryGetValue(id, out var item) || item.Kind is ClipKind.Image or ClipKind.File || text == item.Text) return;
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextChars) return;
        Append(new Record { Op = "edit", Id = id, Text = text, Hash = HashOf(item.Kind, text, null) });
        Compact(); // also drops the old text's rich formats
    }

    // ---- Text in images (background OCR) -----------------------------------------------------------

    private bool ocrRunning;

    /// <summary>Images that haven't been read yet, newest first.</summary>
    internal List<long> PendingOcr(int limit) =>
        sorted.Where(i => i.Kind == ClipKind.Image && i.Ocr == null).OrderByDescending(i => i.Created).Take(limit).Select(i => i.Id).ToList();

    /// <summary>Recognises the text in images that don't have it yet (a few at a time) on a lowest-priority thread, and
    /// stores it sealed in the log, so screenshots are searchable (macos ClipboardHistory.recognizeTextInPendingImages).
    /// Windows.Media.Ocr runs on this PC; nothing leaves it.</summary>
    public void RecognizePendingImages(int limit = 25)
    {
        if (ocrRunning || OcrOff || dispatcher is not { } ui) return;
        var pending = PendingOcr(limit);
        if (pending.Count == 0) return;
        ocrRunning = true;
        var sources = pending.Select(id => (id, (Func<byte[]?>)(() => Image(id)))).ToList();
        var thread = new Thread(() =>
        {
            var results = RecognizeBatch(sources, out bool unavailable);
            ui.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                ApplyOcr(results);
                ocrRunning = false;
                if (!unavailable && results.Count > 0) RecognizePendingImages(limit); // images copied meanwhile
            });
        })
        // Not ThreadPriority.Lowest: on a busy PC such a thread never gets to run, and while it's stalled mid-work the
        // runtime can't pause it for a collection, so the UI thread waits with it (--verify-live measured 6-11 s).
        { IsBackground = true, Name = "BetterPalette OCR" };
        thread.Start();
    }

    /// <summary>Runs OCR on each image, off the UI thread. An image that fails gets "" (so it's tried once); when no
    /// OCR language is installed it stops and leaves the rest for later (`unavailable`).</summary>
    internal static List<(long Id, string Text)> RecognizeBatch(IReadOnlyList<(long Id, Func<byte[]?> Png)> images, out bool unavailable)
    {
        unavailable = false;
        var output = new List<(long, string)>();
        foreach (var (id, png) in images)
        {
            string text = "";
            try
            {
                if (png() is { } bytes) text = BetterPalette.Ocr.RecognizeAsync(bytes).GetAwaiter().GetResult();
            }
            catch (BetterPalette.Ocr.UnavailableException) { unavailable = true; break; }
            catch (Exception e) when (e is not OutOfMemoryException) { text = ""; }
            output.Add((id, text));
        }
        return output;
    }

    /// <summary>Stores OCR results for items still waiting for them (one write, one Changed).</summary>
    internal void ApplyOcr(IEnumerable<(long Id, string Text)> results) =>
        Append(results.Where(r => items.TryGetValue(r.Id, out var i) && i.Ocr == null).Select(r => new Record { Op = "ocr", Id = r.Id, Ocr = r.Text }).ToList());

    public ClipItem? Get(long id)
    {
        EnsureLoaded();
        return items.GetValueOrDefault(id);
    }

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
        DeleteRich(id);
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
        SweepPngFiles(TimeSpan.FromMinutes(10)); // Paste as PNG's files (ClipboardHistory.Extras.cs)
        var cutoff = PruneCutoff(DateTime.UtcNow, ManagedPolicy.Current.ClipboardRetention(Settings.Data.ClipboardRetentionDays, Settings.Data.ClipboardKeepForever));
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
        if (Compose(item, plainText) is { } data) SetClipboard(data);
    }

    /// <summary>What Copy puts on the clipboard for an item: its image, its files, or its text with the formats it was copied with.</summary>
    internal DataObject? Compose(ClipItem item, bool plainText)
    {
        var data = new DataObject();
        switch (item.Kind)
        {
            case ClipKind.Image when !plainText:
                var png = Image(item.Id);
                if (png == null) return null;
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
                if (!plainText) Rich(item)?.AddTo(data); // the HTML and RTF it was copied with, read from disk now
                break;
        }
        return data;
    }

    /// <summary>Text from the palette (calculator results, emoji). Recorded like any other copy.</summary>
    public static void CopyText(string text) => SetClipboard(new DataObject(DataFormats.UnicodeText, text), own: false);

    /// <summary>A picture from the palette (Brand Icons → Copy PNG), as PNG and as a bitmap. Recorded like any other copy.</summary>
    public static void CopyPng(byte[] png)
    {
        var data = new DataObject();
        var frame = BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        data.SetImage(frame);
        data.SetData("PNG", new MemoryStream(png));
        SetClipboard(data, own: false);
    }

    /// <summary>Files from the palette (Files → Copy File), to paste in Explorer. Recorded like any other copy.</summary>
    public static void CopyFiles(IEnumerable<string> paths)
    {
        var data = new DataObject();
        var files = new StringCollection();
        files.AddRange(paths.ToArray());
        data.SetFileDropList(files);
        SetClipboard(data, own: false);
    }

    /// <summary>Text put on the clipboard only to paste it (the paste stack, an image's text): not recorded, as the
    /// Mac's ignoreUntil does.</summary>
    public static void CopyUnrecorded(string text) => SetClipboard(new DataObject(DataFormats.UnicodeText, text), own: true);

    // ---- Screen clips (Copy Text from Screen) ------------------------------------------------------

    private Action<byte[]>? imageWaiter;
    private DispatcherTimer? waiterTimer;
    /// <summary>After a screen clip is taken, its app may still add formats (more clipboard updates): those aren't recorded either.</summary>
    private DateTime skipImagesUntil = DateTime.MinValue;

    /// <summary>Hands the next image copied to the clipboard (the Snipping Tool's area capture) to `got` instead of
    /// recording it: the Mac's screen capture goes to a temp file and never reaches its history either. `timedOut`
    /// runs when none comes (Esc in the Snipping Tool). Listens for WM_CLIPBOARDUPDATE for the wait even when the
    /// history is off. UI thread.</summary>
    public void AwaitNextImage(MessageWindow window, Dispatcher ui, TimeSpan timeout, Action<byte[]> got, Action timedOut)
    {
        CancelImageWait();
        dispatcher ??= ui;
        if (!Listen(window, true)) { timedOut(); return; }
        imageWaiter = got;
        waiterTimer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = timeout };
        waiterTimer.Tick += (_, _) => { CancelImageWait(); timedOut(); };
        waiterTimer.Start();
    }

    /// <summary>Stops waiting (the Snipping Tool didn't start); lets go of the listener if the history is off.</summary>
    public void CancelImageWait()
    {
        waiterTimer?.Stop();
        waiterTimer = null;
        imageWaiter = null;
        if (!running && listening != null) Listen(listening, false);
    }

    private void TakeAwaitedImage(uint seq, int attempt)
    {
        if (imageWaiter is not { } got || Win32.GetClipboardSequenceNumber() != seq) return;
        if (Win32.IsClipboardFormatAvailable(FormatExclude) || Win32.IsClipboardFormatAvailable(FormatViewerIgnore)) return; // never read those
        try
        {
            if (!Clipboard.ContainsImage() && !Clipboard.ContainsData("PNG"))
            {
                // Something else was copied meanwhile: record it as usual (same privacy checks), and keep waiting.
                RecordChange(seq);
                return;
            }
            var png = ReadPng(out _, out _);
            if (png == null) return;
            CancelImageWait();
            skipImagesUntil = DateTime.UtcNow.AddSeconds(2);
            got(png);
        }
        catch (Exception e) when (e is COMException or ExternalException or InvalidOperationException)
        {
            if (attempt >= 4) return;
            var retry = new DispatcherTimer(DispatcherPriority.Background, dispatcher!) { Interval = TimeSpan.FromMilliseconds(60 * (attempt + 1)) };
            retry.Tick += (_, _) => { retry.Stop(); TakeAwaitedImage(seq, attempt + 1); };
            retry.Start();
        }
    }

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
