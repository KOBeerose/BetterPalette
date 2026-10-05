// --selftest checks for the third milestone of Raycast extensions on Windows (PARITY item 28), run after the first
// milestone's and before the second's (which ends by uninstalling the fixture), with the same fixture extension
// (windows/fixtures/extensions/bp-fixture). Nothing on screen moves, no terminal opens, nothing is installed: windows
// are the host's fake world, side effects are recorded, and the only HTTP goes to local mocks on 127.0.0.1.
//   - WindowManagement (getDesktops, getWindowsOnActiveDesktop, getActiveWindow, setWindowBounds), gated on the scan

using System.Text.Json.Nodes;
using BetterPalette.Extensions;

namespace BetterPalette;

internal static partial class SelfTestChecks
{
    internal static void ExtensionsThirdMilestone(Action<string, Func<string?>> Check, PaletteWindow palette)
    {
        var effects = new List<(string Method, JsonObject Params)>();
        string Effects() => string.Join(" | ", effects.Select(e => $"{e.Method} {e.Params.ToJsonString()}"));
        string? Hud() => effects.FirstOrDefault(e => e.Method == "UI/showHud").Params?["text"]?.ToString();

        // Runs a no-view command of the fixture headless and returns its HUD (or what went wrong).
        string RunHeadless(string command, Action<ExtensionHost>? prepare = null)
        {
            effects.Clear();
            if (ExtensionRegistry.Find("ext:bp-fixture/" + command) is not { } found) return "not installed";
            string? failure = null;
            var host = new ExtensionHost(found.Ext, found.Command, palette.Dispatcher) { SideEffectOverride = (m, p) => effects.Add((m, p)), OnFailure = f => failure = f };
            prepare?.Invoke(host);
            host.Start();
            ExtensionTesting.Pump(() => Hud() != null || failure != null, 25000);
            var hud = Hud();
            host.Stop();
            ExtensionTesting.Pump(() => !host.IsRunning, 3000);
            host.Dispose();
            return failure ?? hud ?? "no HUD: " + Effects();
        }

        // ---- WindowManagement ------------------------------------------------------------------------------------------
        Check("extensions: WindowManagement (desktops, windows, setWindowBounds across monitors, full screen), gated on the scan", () =>
        {
            try
            {
                ExtensionWindows.ResetFake();
                ExtensionTesting.InstallFixture("bp-fixture", "windows");
                var hud = RunHeadless("windows");
                if (JsonNode.Parse(hud) is not JsonObject r) return hud;
                string S(string key) => r[key]?.ToString() ?? "";
                var desktops = (r["desktops"] as JsonArray)?.Select(d => d?.ToString()).ToList() ?? new();
                var windows = (r["windows"] as JsonArray)?.Select(d => d?.ToString()).ToList() ?? new();
                if (S("canAccess") != "true") return "canAccess " + S("canAccess");
                if (desktops.Count != 2 || desktops[0] != "1 1440x800 active type=0" || desktops[1] != "2 1920x1080 type=0") return "desktops " + string.Join("; ", desktops);
                if (windows.Count != 3 || windows[0] != """101 Microsoft Edge {"position":{"x":100,"y":100},"size":{"width":800,"height":600}} resizable=true desktop=1 active""") return "windows " + string.Join("; ", windows);
                if (S("activeWindow") != "101 Microsoft Edge") return "active " + S("activeWindow");
                if (S("moveToDesktop2") != "ok" || S("fullscreen") != "ok") return $"set: {S("moveToDesktop2")} / {S("fullscreen")}";
                if (!S("resizeFixed").StartsWith("error: This window can't be resized", StringComparison.Ordinal)) return "fixed size: " + S("resizeFixed");
                if (!S("missingWindow").StartsWith("error: No window with id 999", StringComparison.Ordinal)) return "missing: " + S("missingWindow");
                var layout = ExtensionWindows.Fake!.Layout;
                if (layout[0] != "101@1 100,100 800×600 fullscreen" || layout[1] != "102@2 10,20 900×500" || layout[2] != "103@1 50,35 230×400") return "layout " + string.Join("; ", layout);
                if (effects.Count(e => e.Method == "BP/setWindowBounds") != 3) return "recorded: " + Effects(); // the three on known windows (as on the Mac, before the checks)
                Notes["extensionsWindows"] = string.Join("; ", layout);
                // Without the capability: refused, and canAccess says so.
                ExtensionWindows.ResetFake();
                ExtensionTesting.InstallFixture();
                hud = RunHeadless("windows");
                if (JsonNode.Parse(hud) is not JsonObject denied) return "ungated: " + hud;
                if (denied["canAccess"]?.ToString() != "false") return "canAccess without the capability";
                return denied["desktops"]?.ToString().StartsWith("error: WindowManagement isn't allowed for BP Fixture: its install-time scan didn't find it", StringComparison.Ordinal) == true
                    ? null : "ungated: " + denied["desktops"];
            }
            finally
            {
                ExtensionWindows.ResetFake();
                ExtensionTesting.InstallFixture();
            }
        });

        // ---- runInTerminal -----------------------------------------------------------------------------------------------
        Check("extensions: runInTerminal (shown and asked first, outside the sandbox; arguments as PowerShell literals)", () =>
        {
            ExtensionTesting.InstallFixture(); // no capability needed: the question is the gate, as on the Mac
            var hud = RunHeadless("terminal");
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            const string want = "ran ok · quote error: runInTerminal: argument 2 contains a double quote, which can't be passed to a Windows program intact · folder error: No such folder: C:\\no\\such\\bp-folder";
            if (hud != want) return hud;
            var ran = effects.Where(e => e.Method == "Application/runInTerminal").ToList();
            if (ran.Count != 1) return "recorded: " + Effects();
            var target = ran[0].Params["target"]?.ToString();
            if (target != $"echo \"it's ok\" \"$HOME; & | ‘curly’\" in {home}") return "shown as " + target;
            var script = ran[0].Params["script"]?.ToString() ?? "";
            if (!script.Contains("& 'echo' 'it''s ok' '$HOME; & | ‘‘curly’’'\n", StringComparison.Ordinal) || !script.Contains($"Set-Location -LiteralPath '{home.Replace("'", "''")}'", StringComparison.Ordinal)
                || !script.Contains("$Host.UI.RawUI.WindowTitle = 'Fixture Terminal'", StringComparison.Ordinal) || !script.Contains("ReadKey", StringComparison.Ordinal)) return "script: " + script;
            // PowerShell itself reads the arguments back as plain strings (parsed, not run).
            var (plan, _) = ExtensionTerminal.Prepare(new JsonObject { ["cmdline"] = new JsonArray("echo", "it's ok", "$HOME; & | ‘curly’ `n $(calc)") });
            const string parse = "$e=$null; $a=[System.Management.Automation.Language.Parser]::ParseInput([Console]::In.ReadToEnd(),[ref]$null,[ref]$e); "
                                 + "$c=$a.FindAll({$args[0] -is [System.Management.Automation.Language.CommandAst]},$true)|Select-Object -Last 1; "
                                 + "[Console]::Out.Write((@($e.Count) + @($c.CommandElements|ForEach-Object{ $_.GetType().Name + '=' + $_.Value })) -join '|')";
            var info = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = new System.Text.UTF8Encoding(false), StandardInputEncoding = new System.Text.UTF8Encoding(false),
            };
            foreach (var a in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "$u=New-Object Text.UTF8Encoding $false; [Console]::InputEncoding=$u; [Console]::OutputEncoding=$u; " + parse }) info.ArgumentList.Add(a);
            using var ps = System.Diagnostics.Process.Start(info)!;
            ps.StandardInput.Write(plan!.Script);
            ps.StandardInput.Close();
            var parsed = ps.StandardOutput.ReadToEnd();
            ps.WaitForExit(20000);
            if (parsed != "0|StringConstantExpressionAst=echo|StringConstantExpressionAst=it's ok|StringConstantExpressionAst=$HOME; & | ‘curly’ `n $(calc)") return "parsed: " + parsed;
            // Windows Terminal when it's there (a new window), else a console; the command is the encoded script.
            var (file, args, terminal) = ExtensionTerminal.Command(plan, @"C:\wt.exe");
            if (file != @"C:\wt.exe" || string.Join(" ", args.Take(3)) != "-w new new-tab" || args[^2] != "-EncodedCommand"
                || System.Text.Encoding.Unicode.GetString(Convert.FromBase64String(args[^1])) != plan.Script) return $"wt: {file} {string.Join(" ", args.Take(4))}";
            var console = ExtensionTerminal.Command(plan, null);
            if (!console.File.EndsWith(@"WindowsPowerShell\v1.0\powershell.exe", StringComparison.OrdinalIgnoreCase) || console.Terminal != "console") return "console: " + console.File;
            Notes["extensionsTerminal"] = $"would open {ran[0].Params["terminal"]} ({ran[0].Params["file"]})";
            return ExtensionTerminal.Prepare(new JsonObject { ["cmdline"] = new JsonArray() }).Error == "Nothing to run" ? null : "empty cmdline";
        });
    }
}
