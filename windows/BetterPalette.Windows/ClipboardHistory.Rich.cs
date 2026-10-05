// Rich clipboard (ROADMAP 5.8): the HTML Format and RTF a copied text came with are kept next to it, so pasting it
// back keeps its formatting; "Paste as Plain Text" and "Paste as Rich Text" choose; ↵ can copy instead of paste; an
// Emails filter; no age limit ("keep forever", under a managed cap); text in images read when idle, or never.
//
// At rest: clipboard-rich\<id>.bin, one AES-256-GCM sealed file per item (the same key as clipboard.db), written only
// for items that have rich data and at most 1 MB of it. Nothing rich is held in memory: an item only carries which
// formats it has (ClipItem.Rich), and the file is opened when the item is pasted or copied back.
//
// Privacy: rich formats are read only after the same checks as the text (ClipboardHistory.RecordChange), and again
// here on the data object itself: a copy marked ExcludeClipboardContentFromMonitorProcessing, "Clipboard Viewer
// Ignore" or CanIncludeInClipboardHistory = 0 (password managers) yields nothing.

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;

namespace BetterPalette;

/// <summary>The formatted versions of a copied text: CF_HTML ("HTML Format", with its header, as the app wrote it) and RTF.</summary>
internal sealed record RichClip(string? Html, string? Rtf)
{
    /// <summary>More rich data than this for one item isn't kept (the text still is).</summary>
    public const int MaxBytes = 1024 * 1024;
    public const int HasHtml = 1, HasRtf = 2;

    public int Flags => (Html != null ? HasHtml : 0) | (Rtf != null ? HasRtf : 0);

    public static string Label(int flags) => string.Join(", ", new[] { (flags & HasHtml) != 0 ? "HTML" : null, (flags & HasRtf) != 0 ? "RTF" : null }.Where(f => f != null));

    /// <summary>Whether this copy asks clipboard managers to leave it alone (what password managers set).</summary>
    public static bool IsExcluded(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) || data.GetDataPresent("Clipboard Viewer Ignore", false)) return true;
            if (!data.GetDataPresent("CanIncludeInClipboardHistory", false)) return false;
            // A DWORD: 0 means no. Anything that can't be read as a non-zero value counts as no.
            var bytes = data.GetData("CanIncludeInClipboardHistory", false) switch
            {
                MemoryStream stream => stream.ToArray(),
                byte[] raw => raw,
                _ => null,
            };
            return bytes == null || bytes.Length < 4 || BitConverter.ToUInt32(bytes, 0) == 0;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException or InvalidOperationException) { return true; }
    }

    /// <summary>The rich formats on `data`, or null: none, excluded, or too large. UI thread when `data` is the clipboard.</summary>
    public static RichClip? Read(IDataObject? data)
    {
        if (data == null || IsExcluded(data)) return null;
        string? html = Text(data, DataFormats.Html), rtf = Text(data, DataFormats.Rtf);
        static int Size(string? s) => s == null ? 0 : Encoding.UTF8.GetByteCount(s);
        if (Size(html) > MaxBytes) html = null;
        if (Size(rtf) > MaxBytes) rtf = null;
        if (Size(html) + Size(rtf) > MaxBytes) rtf = null; // HTML is what most apps paste; it alone fits
        return html == null && rtf == null ? null : new RichClip(html, rtf);
    }

    private static string? Text(IDataObject data, string format)
    {
        try
        {
            if (!data.GetDataPresent(format, false)) return null;
            var text = data.GetData(format, false) switch
            {
                string s => s,
                MemoryStream stream => Encoding.UTF8.GetString(stream.ToArray()).TrimEnd('\0'),
                _ => null,
            };
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException or InvalidOperationException or OutOfMemoryException) { return null; }
    }

    /// <summary>Puts the formats back next to the text already on `data`.</summary>
    public void AddTo(DataObject data)
    {
        if (Html != null) data.SetData(DataFormats.Html, Html);
        if (Rtf != null) data.SetData(DataFormats.Rtf, Rtf);
    }

    private sealed class Stored
    {
        public string? Html { get; set; }
        public string? Rtf { get; set; }
    }

    public byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(new Stored { Html = Html, Rtf = Rtf });

    public static RichClip? Decode(byte[] plain)
    {
        try
        {
            var s = JsonSerializer.Deserialize<Stored>(plain);
            return s == null || (s.Html == null && s.Rtf == null) ? null : new RichClip(s.Html, s.Rtf);
        }
        catch (JsonException) { return null; }
    }
}

internal sealed partial class ClipboardHistory
{
    private string RichDir => Path.Combine(dir, "clipboard-rich");
    private string RichPath(long id) => Path.Combine(RichDir, $"{id}.bin");

    /// <summary>Seals an item's rich data to its own file; returns the formats kept (0: none, or it couldn't be written).</summary>
    private int WriteRich(long id, RichClip? rich)
    {
        if (rich == null || rich.Flags == 0) return 0;
        try
        {
            Directory.CreateDirectory(RichDir); // made the first time something formatted is copied
            File.WriteAllBytes(RichPath(id), Seal(rich.Encode()));
            return rich.Flags;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>The same text copied again, formatted this time: the item takes the new formats (plain copies keep what's there).</summary>
    private void RefreshRich(long id, RichClip? rich)
    {
        if (rich == null || !items.TryGetValue(id, out var item)) return;
        int flags = WriteRich(id, rich);
        if (flags != 0 && flags != item.Rich) Append(new Record { Op = "rich", Id = id, Rich = flags });
    }

    /// <summary>An item's rich data, decrypted on demand (pasting, copying back); null when it has none.</summary>
    public RichClip? Rich(ClipItem item)
    {
        if (item.Rich == 0) return null;
        try
        {
            var path = RichPath(item.Id);
            return File.Exists(path) && Open(File.ReadAllBytes(path)) is { } plain ? RichClip.Decode(plain) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private void DeleteRich(long id) => TryDelete(RichPath(id));

    /// <summary>Rich files whose item is gone, or was edited (its formatting no longer matches the text).</summary>
    private void SweepRich()
    {
        try
        {
            if (!Directory.Exists(RichDir)) return;
            foreach (var file in Directory.EnumerateFiles(RichDir, "*.bin"))
            {
                if (long.TryParse(Path.GetFileNameWithoutExtension(file), out var id) && !(items.TryGetValue(id, out var item) && item.Rich != 0)) File.Delete(file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---- Filters ---------------------------------------------------------------------------------------------

    [GeneratedRegex(@"^(?:mailto:)?[^\s@<>,;:""]+@[^\s@<>,;:""]+\.[A-Za-z][A-Za-z0-9-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    /// <summary>One e-mail address and nothing else (the Emails filter).</summary>
    public static bool IsEmail(string text)
    {
        if (text.Length > 400) return false;
        var t = text.Trim();
        return t.Length is >= 6 and <= 320 && t.Contains('@') && EmailPattern().IsMatch(t);
    }

    /// <summary>The type filter: ClipKind.Email isn't stored, it's the text items that are an e-mail address.</summary>
    private static bool Matches(ClipItem item, ClipKind filter) =>
        filter == ClipKind.Email ? item.Kind == ClipKind.Text && IsEmail(item.Text) : item.Kind == filter;

    // ---- Retention and OCR settings ------------------------------------------------------------------------

    /// <summary>Unpinned items older than this go; DateTime.MinValue with "keep forever" (a managed cap still applies).</summary>
    internal static DateTime PruneCutoff(DateTime now, int? days) => days is { } d ? now.AddDays(-Math.Max(1, d)) : DateTime.MinValue;

    private static bool OcrOff => Settings.Data.ClipboardOcr == SettingsData.OcrOff;

    private DispatcherTimer? ocrIdle;

    /// <summary>Reads the text in new images once the PC has been idle for a moment (so a copy and its paste never wait
    /// behind it), and not at all when the setting is off.</summary>
    public void RecognizeWhenIdle()
    {
        if (OcrOff || dispatcher is not { } ui) return;
        ocrIdle ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.ApplicationIdle, (_, _) => { ocrIdle!.Stop(); RecognizePendingImages(); }, ui);
        ocrIdle.Stop();
        ocrIdle.Start();
    }
}

public partial class PaletteWindow
{
    /// <summary>The first actions of a clipboard item (Paste ↵, Copy Ctrl+↵, plain Shift+↵), as the settings want them:
    /// ↵ copies when clipboardPrimaryAction is "copy"; an item copied with formatting also gets "Paste as Rich Text".</summary>
    private void ArrangeClipActions(List<PaletteAction> list, ClipItem c)
    {
        if (list.Count < 3) return;
        if (c.Kind == ClipKind.Image && c.Ocr == null && Settings.Data.ClipboardOcr == SettingsData.OcrOff)
        {
            list[2] = list[2] with { Run = () => Hud.Show("Reading text in images is off: use Copy Text (OCR), or turn it on in Settings → Clipboard History") };
        }
        if (c.Rich != 0 && c.Kind is not (ClipKind.Image or ClipKind.File))
        {
            list.Insert(3, new("Paste as Rich Text", "Ctrl+Shift+V", () => PasteClip(c, plain: false)));
        }
        if (Settings.Data.ClipboardPrimaryAction == SettingsData.PrimaryCopy)
        {
            (list[0], list[1]) = (list[1] with { Shortcut = "↵" }, list[0] with { Shortcut = "Ctrl+↵" });
        }
    }
}
