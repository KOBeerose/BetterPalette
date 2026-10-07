// Checks for the keyboard work of ROADMAP 5.10 and 5.22 on Windows, and the emoji ranking fix: per-command double-tap
// and left/right modifiers (parsing, the low-level hook's detector with synthetic timings, clash detection), the
// Quick Look preview on Ctrl+Y, and emoji ranked by name in the real emoji index. No hook is installed, no key is sent.

using System.Windows.Input;
using System.Windows.Media.Imaging;
using BetterPalette.Core;
using BetterPalette.Native;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    private static void KeysChecks(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        // ---- Emoji ranked by name (core name_tier) ---------------------------------------------------
        Check("emoji: \"heart\" finds the red heart first", () =>
        {
            var index = new CoreIndex();
            if (Providers.Emoji(index).Count == 0) return "no emoji.tsv";
            index.FinishLoading();
            string First(string q) => index.Query(q, 20).FirstOrDefault(h => h.Kind == Kind.Emoji) is { } h ? $"{h.Title} {h.Subtitle}" : "-";
            foreach (var (q, want) in new[] { ("heart", "❤️ red heart"), ("cat", "🐈 cat"), ("thumbs", "👍 thumbs up"), ("fire", "🔥 fire"), ("heart arrow", "💘 heart with arrow") })
            {
                if (First(q) != want) return $"“{q}” → {First(q)}";
            }
            return null;
        });

        // ---- 5.10 Double-taps and left/right hotkeys ---------------------------------------------------
        Check("hotkeys: double-tap and left/right forms parse", () =>
        {
            var cases = new (string Text, string Want)[]
            {
                ("Ctrl Ctrl", "DoubleTap Ctrl Ctrl"), ("ctrl  ctrl", "DoubleTap Ctrl Ctrl"), ("RightAlt RightAlt", "DoubleTap RightAlt RightAlt"),
                ("LeftCtrl RightCtrl", "DoubleTap Ctrl Ctrl"), ("RightCtrl", "Tap RightCtrl"), ("lshift", "Tap LeftShift"),
                ("rctrl+k", "Chord RightCtrl+K"), ("Shift+LeftCtrl+K", "Chord LeftCtrl+Shift+K"), ("RightAlt+Space", "Chord RightAlt+Space"),
                ("Ctrl", "-"), ("Ctrl+K", "-"), ("Ctrl Alt", "-"), ("RightAlt+RightAlt+K", "-"), ("RightAlt+K+J", "-"), ("RightAlt+Nope", "-"), ("", "-"),
            };
            foreach (var (text, want) in cases)
            {
                var got = HookHotkey.Parse(text) is { } h ? $"{h.Kind} {h.Label}" : "-";
                if (got != want) return $"“{text}” → {got}, wanted {want}";
            }
            // The plain parser leaves sided forms alone (it used to read "Ctrl+RightAlt+K" as Ctrl+K).
            foreach (var text in new[] { "RightAlt+K", "Ctrl+RightAlt+K", "Ctrl Ctrl", "RightCtrl" })
            {
                if (Hotkey.Parse(text) != null) return $"Hotkey.Parse took “{text}”";
            }
            return Hotkey.Parse("Ctrl+Alt+V")?.Label == "Ctrl+Alt+V" ? null : "plain hotkeys broke";
        });

        Check("hotkeys: the keyboard hook's matcher (synthetic keys, no hook)", () =>
        {
            var keys = new[] { "Ctrl Ctrl", "RightAlt RightAlt", "RightShift", "RightAlt+Space", "LeftCtrl+Shift+K" }.Select(t => HookHotkey.Parse(t)!.Value).ToArray();
            const uint LCtrl = 0xA2, RCtrl = 0xA3, LAlt = 0xA4, RAlt = 0xA5, LShift = 0xA0, RShift = 0xA1, Space = 0x20, K = 0x4B, A = 0x41;
            // Runs events (vk, down, ms; scan 0x21D marks AltGr's fake Ctrl): "fired indexes / swallowed count".
            string Run((uint Vk, bool Down, uint T, uint Scan)[] events, bool armed = true)
            {
                var m = new KeyHookMatcher();
                var fired = new List<int>();
                int swallowed = 0;
                foreach (var (vk, down, t, scan) in events)
                {
                    int f = m.Feed(keys, vk, scan, down, t, out bool swallow, armed);
                    if (f >= 0) fired.Add(f);
                    if (swallow) swallowed++;
                }
                return $"{string.Join(",", fired)}/{swallowed}";
            }
            (uint, bool, uint, uint)[] Taps(uint vk, params uint[] at) => at.SelectMany(t => new[] { (vk, true, t, 0u), (vk, false, t + 80, 0u) }).ToArray();
            var cases = new (string Name, string Got, string Want)[]
            {
                ("left Ctrl twice", Run(Taps(LCtrl, 1000, 1200)), "0/0"),
                ("left then right Ctrl", Run(Taps(LCtrl, 1000).Concat(Taps(RCtrl, 1200)).ToArray()), "0/0"),
                ("Ctrl taps too far apart", Run(Taps(LCtrl, 1000, 1700)), "/0"),
                ("Ctrl held too long", Run(new[] { (LCtrl, true, 1000u, 0u), (LCtrl, false, 1400u, 0u), (LCtrl, true, 1450u, 0u), (LCtrl, false, 1500u, 0u) }), "/0"),
                ("a key between the taps", Run(Taps(LCtrl, 1000).Append((A, true, 1100u, 0u)).Append((A, false, 1120u, 0u)).Concat(Taps(LCtrl, 1200)).ToArray()), "/0"),
                ("right Alt twice", Run(Taps(RAlt, 1000, 1200)), "1/0"),
                ("left Alt twice: not the right one's", Run(Taps(LAlt, 1000, 1200)), "/0"),
                ("AltGr twice (fake left Ctrl, then right Alt)", Run(new[] { (LCtrl, true, 1000u, 0x21Du), (RAlt, true, 1000u, 0u), (LCtrl, false, 1080u, 0x21Du), (RAlt, false, 1080u, 0u),
                    (LCtrl, true, 1200u, 0x21Du), (RAlt, true, 1200u, 0u), (LCtrl, false, 1280u, 0x21Du), (RAlt, false, 1280u, 0u) }), "1/0"),
                ("right Shift alone", Run(Taps(RShift, 1000)), "2/0"),
                ("left Shift alone", Run(Taps(LShift, 1000)), "/0"),
                ("right Alt+Space: fires, Space swallowed down and up", Run(new[] { (RAlt, true, 1000u, 0u), (Space, true, 1050u, 0u), (Space, false, 1100u, 0u), (RAlt, false, 1150u, 0u) }), "3/2"),
                ("left Alt+Space: the app's", Run(new[] { (LAlt, true, 1000u, 0u), (Space, true, 1050u, 0u), (Space, false, 1100u, 0u), (LAlt, false, 1150u, 0u) }), "/0"),
                ("right Alt+Shift+Space: not asked for", Run(new[] { (RAlt, true, 1000u, 0u), (LShift, true, 1010u, 0u), (Space, true, 1050u, 0u), (Space, false, 1100u, 0u) }), "/0"),
                ("left Ctrl+Shift+K", Run(new[] { (LCtrl, true, 1000u, 0u), (RShift, true, 1010u, 0u), (K, true, 1050u, 0u), (K, false, 1100u, 0u) }), "4/2"),
                ("right Ctrl+Shift+K: not the left one's", Run(new[] { (RCtrl, true, 1000u, 0u), (RShift, true, 1010u, 0u), (K, true, 1050u, 0u), (K, false, 1100u, 0u) }), "/0"),
                ("paused (recording, a VM in front)", Run(Taps(LCtrl, 1000, 1200).Concat(new[] { (RAlt, true, 2000u, 0u), (Space, true, 2050u, 0u), (Space, false, 2100u, 0u) }).ToArray(), armed: false), "/0"),
            };
            var bad = cases.FirstOrDefault(c => c.Got != c.Want);
            return bad.Name == null ? null : $"{bad.Name}: {bad.Got}, wanted {bad.Want}";
        });

        Check("hotkeys: clashes understand double-taps and sides", () =>
        {
            string? Title(string action) => palette.CommandCatalog.FirstOrDefault(h => h.Action == action)?.Title;
            var s = new SettingsData
            {
                Hotkey = "Alt+Space", ClipboardHotkey = "RightCtrl RightCtrl", DoubleTap = "shift",
                CommandHotkeys = new() { ["cmd:emoji"] = "RightAlt+E", ["sys:lock"] = "Ctrl+Alt+L" },
            };
            var cases = new (string Keys, string? Except, string? Want)[]
            {
                ("RightAlt+Space", null, "Open BetterPalette"),   // right Alt and Space set off Alt+Space too
                ("LeftAlt+Space", HotkeyClashes.MainId, null),     // itself
                ("Alt+E", null, "Search Emoji"),                  // either Alt includes the right one
                ("LeftAlt+E", null, null),                        // the other side: free
                ("Ctrl Ctrl", null, "Clipboard History"),          // either side includes the right taps
                ("LeftCtrl LeftCtrl", null, null),
                ("RightCtrl", null, "Clipboard History"),          // a lone tap is half the double-tap
                ("Shift Shift", null, "Open BetterPalette"),       // the Mac's doubleTap
                ("Shift Shift", HotkeyClashes.MainId, null),       // the same command
                ("Ctrl+Alt+L", null, "Lock Screen"),
            };
            foreach (var (keys, except, want) in cases)
            {
                var got = HotkeyClashes.Owner(s, keys, except, Title);
                if (got != want) return $"{keys} → {got ?? "free"}, wanted {want ?? "free"}";
            }
            if (HotkeyClashes.Problems(s, Title).Count != 0) return "problems: " + string.Join(" / ", HotkeyClashes.Problems(s, Title).Select(p => p.Message));
            s.CommandHotkeys["cmd:fonts"] = "RightCtrl";
            s.CommandHotkeys["cmd:files"] = "Alt+E";
            var problems = HotkeyClashes.Problems(s, Title).Select(p => p.Message).ToList();
            if (problems.Count != 2 || !problems.Any(p => p.Contains("RightCtrl RightCtrl (Clipboard History), RightCtrl (Search Fonts) overlap", StringComparison.Ordinal))
                || !problems.Any(p => p.Contains("overlap", StringComparison.Ordinal) && p.Contains("Search Emoji", StringComparison.Ordinal) && p.Contains("Search Files", StringComparison.Ordinal)))
                return "problems: " + string.Join(" / ", problems);
            // What the hook is given: the hook kinds only, each with whose it is.
            var hooked = string.Join(", ", App.HookHotkeys(s).Select(b => $"{b.Keys.Label}={b.Id}"));
            return hooked == "Shift Shift=hotkey:double-tap, RightCtrl RightCtrl=hotkey:clipboard, RightAlt+E=cmd:emoji, RightCtrl=cmd:fonts" ? null : "hook: " + hooked;
        });

        Check("hotkeys: the recorder (double-taps, sides, a lone right tap, AltGr)", () =>
        {
            string Feed(params (Key Key, bool Down, uint T)[] events)
            {
                var r = new HotkeyRecorder();
                string? last = null;
                foreach (var (key, down, t) in events)
                {
                    var text = down ? r.Down(key, t, 0) : r.Up(key, t);
                    last = text ?? last;
                }
                return last ?? (r.Expire(events[^1].T + 500) is { } lone ? "lone " + lone : "-");
            }
            (Key, bool, uint)[] Taps(Key key, params uint[] at) => at.SelectMany(t => new[] { (key, true, t), (key, false, t + 80) }).ToArray();
            var cases = new (string Name, string Got, string Want)[]
            {
                ("left Ctrl twice", Feed(Taps(Key.LeftCtrl, 1000, 1200)), "Ctrl Ctrl"),
                ("right Ctrl twice", Feed(Taps(Key.RightCtrl, 1000, 1200)), "RightCtrl RightCtrl"),
                ("right then left Alt", Feed(Taps(Key.RightAlt, 1000).Concat(Taps(Key.LeftAlt, 1200)).ToArray()), "Alt Alt"),
                ("right Ctrl once", Feed(Taps(Key.RightCtrl, 1000)), "lone RightCtrl"),
                ("left Ctrl once", Feed(Taps(Key.LeftCtrl, 1000)), "-"),
                ("too slow", Feed(Taps(Key.LeftShift, 1000, 1700)), "-"),
                ("Ctrl and Shift", Feed(Taps(Key.LeftCtrl, 1000).Concat(Taps(Key.LeftShift, 1200)).ToArray()), "-"),
                ("chord, left", HotkeyRecorder.Chord(Key.K, HookHotkey.LCtrl | HookHotkey.LShift) ?? "-", "Ctrl+Shift+K"),
                ("chord, right Alt", HotkeyRecorder.Chord(Key.Space, HookHotkey.RAlt) ?? "-", "RightAlt+Space"),
                ("chord, both Ctrls", HotkeyRecorder.Chord(Key.K, HookHotkey.Ctrl) ?? "-", "Ctrl+K"),
                ("chord, AltGr", HotkeyRecorder.Chord(Key.K, HookHotkey.LCtrl | HookHotkey.RAlt) ?? "-", "Ctrl+Alt+K"),
                ("no modifier", HotkeyRecorder.Chord(Key.K, 0) ?? "-", "-"),
            };
            foreach (var (name, got, want) in cases)
            {
                if (got != want) return $"{name}: {got}, wanted {want}";
            }
            // Every recorded form reads back as the same hotkey ("RightCtrl RightCtrl" included).
            foreach (var text in new[] { "Ctrl Ctrl", "RightCtrl RightCtrl", "RightCtrl", "RightAlt+Space" })
            {
                if (HotkeyClashes.Parse(text)?.Keys.Label != text) return "doesn't read back: " + text;
            }
            return null;
        });

        // ---- 5.22 Quick Look on Ctrl+Y ------------------------------------------------------------------
        Check("quick look: files, folders, clipboard; Ctrl+Y, Esc, arrows, redo", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "bp-quicklook-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            try
            {
                var text = Path.Combine(dir, "notes.txt");
                File.WriteAllText(text, "hello quick look\nline two\n");
                var picture = Path.Combine(dir, "picture.png");
                WriteTestPng(picture, 64, 48);
                var binary = Path.Combine(dir, "data.bin");
                File.WriteAllBytes(binary, new byte[] { 1, 0, 2, 0, 3 });
                var big = Path.Combine(dir, "big.log");
                File.WriteAllText(big, new string('x', QuickLook.MaxText + 10));

                // What it reads, off the UI.
                var t = QuickLook.FromPath(text, 512);
                if (t.Text?.StartsWith("hello quick look", StringComparison.Ordinal) != true || t.Image != null) return "text file: " + t;
                var p = QuickLook.FromPath(picture, 512);
                if (p.Image is not BitmapSource { PixelWidth: 64 } || !p.Info.Contains("64 × 48", StringComparison.Ordinal)) return "picture: " + p.Info;
                if (QuickLook.FromPath(binary, 512).Text != null) return "a binary file read as text";
                if (QuickLook.FromPath(big, 512).Text is not { } long_ || long_.Length != QuickLook.MaxText + 2 || !long_.EndsWith('…')) return "a long file isn't cut at 256 KB";
                var f = QuickLook.FromPath(dir, 512);
                if (f.Text?.Split('\n').FirstOrDefault() != "sub\\" || !f.Text.Contains("notes.txt", StringComparison.Ordinal) || !f.Info.StartsWith("Folder · 5 items", StringComparison.Ordinal)) return "folder: " + f.Info + " / " + f.Text;

                // In the palette: Files browsing the folder.
                palette.TestEnter(Mode.Files, dir + "\\");
                if (!palette.TestActionsOn(text).Contains("Quick Look [Ctrl+Y]")) return "no Quick Look in Ctrl+K: " + string.Join(", ", palette.TestActionsOn(text));
                if (!palette.TestKeyOn(text, Key.Y, ModifierKeys.Control) || palette.TestQuickLookState != "open|notes.txt|") return "Ctrl+Y: " + palette.TestQuickLookState;
                int at = palette.TestHits.ToList().FindIndex(h => h.Action == text);
                palette.TestKeyOn(text, at == 0 ? Key.Down : Key.Up, ModifierKeys.None);
                var moved = palette.TestQuickLookState;
                var next = palette.TestHits[at == 0 ? 1 : at - 1].Title;
                if (moved != $"open|{next}|") return $"it didn't follow the selection to {next}: {moved}";
                if (!palette.TestKeyOn(null, Key.Escape, ModifierKeys.None) || palette.TestQuickLookState != "closed" || !palette.TestState.StartsWith("files|", StringComparison.Ordinal)) return "Esc: " + palette.TestQuickLookState + " " + palette.TestState;
                palette.TestKeyOn(text, Key.Y, ModifierKeys.Control);
                if (!palette.TestKeyOn(null, Key.Y, ModifierKeys.Control) || palette.TestQuickLookState != "closed") return "Ctrl+Y again: " + palette.TestQuickLookState;
                palette.TestKeyOn(text, Key.Y, ModifierKeys.Control);
                palette.TestKeyOn(null, Key.Home, ModifierKeys.None);
                if (palette.TestQuickLookState != "closed") return "another key left it open";
                // Right after an undo, Ctrl+Y is left to the field's Redo.
                palette.TestRedoPending = true;
                try
                {
                    if (palette.TestKeyOn(text, Key.Y, ModifierKeys.Control) || palette.TestQuickLookState != "closed") return "Ctrl+Y took the redo";
                }
                finally { palette.TestRedoPending = false; }

                // A command has nothing to show; a clipboard item does.
                palette.TestEnter(Mode.Root, "calculator history");
                if (palette.TestKeyOn("cmd:calc-history", Key.Y, ModifierKeys.Control) || palette.TestQuickLookState != "closed") return "Ctrl+Y on a command";
                palette.TestSelectClip(new ClipItem { Id = -301, Kind = ClipKind.Text, Text = "a copied line\nand another", Created = DateTime.UtcNow, AppName = "Notepad" });
                if (!palette.TestKeyOn("clip:-301", Key.Y, ModifierKeys.Control) || palette.TestQuickLookState != "open|Text|text") return "clipboard: " + palette.TestQuickLookState;
                palette.TestEnter(Mode.Root, "");
                return palette.TestQuickLookState == "closed" ? null : "still open in another mode";
            }
            finally
            {
                palette.TestEnter(Mode.Root, "");
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        });
    }

    /// <summary>A small PNG (a gradient) for Quick Look's checks and snapshots.</summary>
    internal static void WriteTestPng(string path, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)(255 * y / height), (byte)(120 + 100 * x / width), (byte)(255 - 200 * x / width), 255);
            }
        }
        var image = BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
