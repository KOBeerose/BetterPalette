// C# side of the Rust core's C ABI (core/include/bp_core.h), mirroring macos/Sources/Core.swift.

using System.Runtime.InteropServices;

namespace BetterPalette.Core;

/// <summary>Result kinds. 0-6 come from the core; 100+ are shell-side and stored in the core as their byte.</summary>
public enum Kind : byte
{
    App = 0, Setting = 1, Bang = 2, Url = 3, Calc = 4, Web = 5, Convert = 6,
    Command = 100, Emoji = 101, Logo = 102, Clipboard = 103, Glance = 104, Quicklink = 105, Window = 106, File = 107, Snippet = 108, System = 109,
}

public sealed record Hit(Kind Kind, string Title, string Subtitle, string Action)
{
    /// <summary>Section header (root previews, glance) or extra data.</summary>
    public string? Detail { get; init; }
}

internal static class NativeMethods
{
    private const string Dll = "bp_core";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern IntPtr lc_new();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_add_item(IntPtr core, byte kind,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string title, [MarshalAs(UnmanagedType.LPUTF8Str)] string subtitle,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string action, [MarshalAs(UnmanagedType.LPUTF8Str)] string keywords);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_add_bang(IntPtr core, [MarshalAs(UnmanagedType.LPUTF8Str)] string triggers,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string url, uint rank);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_finish_loading(IntPtr core);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_record_launch(IntPtr core, [MarshalAs(UnmanagedType.LPUTF8Str)] string action);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_set_alias(IntPtr core, [MarshalAs(UnmanagedType.LPUTF8Str)] string alias, [MarshalAs(UnmanagedType.LPUTF8Str)] string action);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_clear_aliases(IntPtr core);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_record_choice(IntPtr core, [MarshalAs(UnmanagedType.LPUTF8Str)] string query, [MarshalAs(UnmanagedType.LPUTF8Str)] string action);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern IntPtr lc_export_frecency(IntPtr core);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_import_frecency(IntPtr core, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern IntPtr lc_query(IntPtr core, [MarshalAs(UnmanagedType.LPUTF8Str)] string query, uint limit);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_free_string(IntPtr ptr);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_set_rates(IntPtr core, [MarshalAs(UnmanagedType.LPUTF8Str)] string @base,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string date, [MarshalAs(UnmanagedType.LPUTF8Str)] string rates);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_set_default_currency(IntPtr core, [MarshalAs(UnmanagedType.LPUTF8Str)] string code);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static extern void lc_set_decimal_comma(IntPtr core, byte on);
}

/// <summary>One ranked index. Each palette mode (root, emoji) owns its own instance. Not thread-safe:
/// build it on one thread, then hand it to the UI thread and only query it there.</summary>
/// <remarks>The C ABI has no lc_free, so a replaced index is leaked (as on macOS); reloads are rare.</remarks>
public sealed class CoreIndex
{
    private readonly IntPtr core = NativeMethods.lc_new();

    /// <summary>Calculator rows read and write a decimal comma when the region format uses one ("1,5 + 2" = "3,5" in
    /// fr-FR): the core's opt-in lc_set_decimal_comma, which the Mac never sets. Test runs keep the point unless a check
    /// asks (TestDecimalComma), so their expected answers don't depend on the PC's region.</summary>
    public static bool DecimalComma => TestDecimalComma ?? (!BetterPalette.Settings.IsTestRun && UsesDecimalComma(System.Globalization.CultureInfo.CurrentCulture));
    internal static bool? TestDecimalComma { get; set; }

    public static bool UsesDecimalComma(System.Globalization.CultureInfo culture) => culture.NumberFormat.NumberDecimalSeparator == ",";

    public CoreIndex()
    {
        if (DecimalComma) NativeMethods.lc_set_decimal_comma(core, 1);
    }
    private readonly List<Hit> catalog = new();
    private static readonly HashSet<Kind> CatalogKinds = new() { Kind.App, Kind.Setting, Kind.Command, Kind.System, Kind.Window, Kind.Quicklink, Kind.Snippet };

    /// <summary>Every command-like item added (not bangs or emoji), for Settings → Keywords (aliases).</summary>
    public IReadOnlyList<Hit> Catalog => catalog;

    private readonly Dictionary<string, Hit> byAction = new(StringComparer.Ordinal);

    public void Add(Kind kind, string title, string subtitle, string action, string keywords = "")
    {
        NativeMethods.lc_add_item(core, (byte)kind, Clean(title), Clean(subtitle), Clean(action), Clean(keywords));
        if (CatalogKinds.Contains(kind))
        {
            var hit = new Hit(kind, title, subtitle, action);
            catalog.Add(hit);
            byAction.TryAdd(action, hit);
            if (!string.IsNullOrEmpty(keywords)) keywordsByAction.TryAdd(action, keywords);
        }
    }

    private readonly Dictionary<string, string> keywordsByAction = new(StringComparer.Ordinal);

    /// <summary>The words an item was indexed with besides its title (root search sensitivity looks at them too).</summary>
    public string KeywordsOf(string action) => keywordsByAction.GetValueOrDefault(action, "");

    /// <summary>The catalog entry for an action (query pins, Reset Ranking): a dictionary lookup, cheap per keystroke.</summary>
    public Hit? Find(string action) => byAction.GetValueOrDefault(action);

    public void AddBang(IEnumerable<string> triggers, string name, string url, uint rank) =>
        NativeMethods.lc_add_bang(core, Clean(string.Join(' ', triggers)), Clean(name), Clean(url), rank);

    public void SetAliases(IReadOnlyDictionary<string, string> aliases)
    {
        NativeMethods.lc_clear_aliases(core);
        foreach (var (action, alias) in aliases)
        {
            if (!string.IsNullOrWhiteSpace(alias)) NativeMethods.lc_set_alias(core, Clean(alias), Clean(action));
        }
    }

    public void FinishLoading() => NativeMethods.lc_finish_loading(core);
    public void RecordLaunch(string action) => NativeMethods.lc_record_launch(core, Clean(action));

    /// <summary>Launch + learned abbreviation: after two picks, `query` ranks `action` first.</summary>
    public void RecordChoice(string query, string action) => NativeMethods.lc_record_choice(core, Clean(query), Clean(action));

    public string Frecency
    {
        get => TakeString(NativeMethods.lc_export_frecency(core));
        set => NativeMethods.lc_import_frecency(core, Clean(value));
    }

    public void SetRates(string @base, string date, IReadOnlyDictionary<string, double> rates)
    {
        var packed = string.Join(";", rates.Select(r => $"{r.Key}={r.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        NativeMethods.lc_set_rates(core, Clean(@base), Clean(date), packed);
    }

    public void SetDefaultCurrency(string code) => NativeMethods.lc_set_default_currency(core, Clean(code));

    public List<Hit> Query(string text, uint limit = 60)
    {
        var packed = TakeString(NativeMethods.lc_query(core, Clean(text), limit));
        var hits = new List<Hit>();
        if (packed.Length == 0) return hits;
        foreach (var record in packed.Split('\u001e'))
        {
            var f = record.Split('\u001f');
            if (f.Length != 4 || !byte.TryParse(f[0], out var k)) continue;
            hits.Add(new Hit((Kind)k, f[1], f[2], f[3]));
        }
        return hits;
    }

    private static string TakeString(IntPtr raw)
    {
        if (raw == IntPtr.Zero) return "";
        try { return Marshal.PtrToStringUTF8(raw) ?? ""; }
        finally { NativeMethods.lc_free_string(raw); }
    }

    /// <summary>The core reads NUL-terminated strings: drop embedded NULs rather than truncate.</summary>
    private static string Clean(string? s) => string.IsNullOrEmpty(s) ? "" : s.Contains('\0') ? s.Replace("\0", "") : s;
}
