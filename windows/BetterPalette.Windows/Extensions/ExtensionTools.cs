// Extensions as AI tools (ROADMAP 6.15, Raycast's AI Extensions; Windows first): an installed Raycast extension whose
// manifest declares `tools` offers them to the AI, in a chat that @-mentions it ("@svgl get the Raycast logo"), once
// you've allowed it in Settings → AI → Extensions as AI tools (`windowsExtensionAiTools`, off for every extension by
// default). Nothing is offered without both: an allowed extension's tools are never offered to a chat that doesn't
// mention it, nor to an extension's own AI.ask.
//
// - Install (windows\install-extension.ps1): src\tools\<name>.* → tools\<name>.js, bundled like a command, and each
//   tool's TypeScript `Input` type → tools.json (windows\scripts\extension-tools.py), the input schema the AI sees.
// - A call goes through the same tool loop and approval prompt as an MCP tool ("🔧 svgl · get-svg-logo"). It runs in
//   the extension's own sandboxed Node process (ExtensionHost: its AppContainer, its capabilities, its preferences),
//   as a no-view command whose entry point is a small wrapper written next to its bundles (__bptool-<name>.js): it
//   calls the tool's default export with the AI's input and sends back what it returns (BP/toolResult). One process
//   per call, ended when the answer arrives or after 60 s. The answer goes to your AI provider, 20,000 characters at most.
// - A managed policy that turns extensions off or doesn't allow this one: nothing is offered (and the host refuses
//   anyway). Required preferences not set: the call fails, saying so.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace BetterPalette.Extensions;

internal static class ExtensionTools
{
    private const int MaxResultChars = 20_000;
    internal static TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <summary>One declared tool whose bundle is installed.</summary>
    internal sealed record Tool(InstalledExtension Ext, string Name, string Title, string Description, JsonObject Input, JsonObject Manifest);

    /// <summary>An extension's tools: declared in its manifest, built into tools\&lt;name&gt;.js; input schemas from tools.json.</summary>
    public static List<Tool> Of(InstalledExtension ext)
    {
        if (ext.Manifest["tools"] is not JsonArray declared) return new();
        JsonObject? schemas = null;
        try { schemas = JsonNode.Parse(File.ReadAllText(Path.Combine(ext.Dir, "tools.json"))) as JsonObject; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        var output = new List<Tool>();
        foreach (var t in declared.OfType<JsonObject>())
        {
            if (t["name"]?.ToString() is not { Length: > 0 } name || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) continue;
            if (!File.Exists(Path.Combine(ext.Dir, "tools", name + ".js"))) continue;
            var input = schemas?[name]?["input"] as JsonObject ?? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() };
            output.Add(new Tool(ext, name, t["title"]?.ToString() ?? name, t["description"]?.ToString() ?? "", (JsonObject)input.DeepClone(), t));
        }
        return output;
    }

    /// <summary>Installed extensions that declare tools (Settings lists them).</summary>
    public static IEnumerable<InstalledExtension> WithTools() => ExtensionRegistry.Installed.Where(e => Of(e).Count > 0);

    /// <summary>A stable id per extension (MCP tools are told apart by their server's id).</summary>
    internal static Guid IdOf(string extension) => new(MD5.HashData(Encoding.UTF8.GetBytes("bp-extension-tools:" + extension)));

    private static readonly Dictionary<Guid, Tool> byServer = new();

    public static bool Owns(McpTool tool) => byServer.ContainsKey(Key(tool));

    private static Guid Key(McpTool tool) => IdOf(tool.Server + "/" + tool.Name);

    /// <summary>Whether an extension's tools may be offered: allowed in Settings and by the managed policy.</summary>
    public static bool Allowed(InstalledExtension ext, SettingsData s) =>
        s.ExtensionAiTools.Contains(ext.Name, StringComparer.OrdinalIgnoreCase) && ManagedPolicy.Current.ExtensionBlockReason(ext.Name) == null;

    /// <summary>The tools for a request: those of allowed extensions that the chat's questions @-mention.</summary>
    public static List<McpTool> For(IEnumerable<ChatMessage> history, SettingsData s)
    {
        if (s.ExtensionAiTools.Count == 0) return new();
        var asked = string.Join("\n", history.Where(m => m.Role == "user").Select(m => m.Content));
        if (!asked.Contains('@')) return new();
        var output = new List<McpTool>();
        foreach (var ext in ExtensionRegistry.Installed)
        {
            if (!Allowed(ext, s) || !Mentions(asked, ext.Name)) continue;
            foreach (var t in Of(ext))
            {
                var description = (t.Description.Length > 0 ? t.Description : t.Title) + $" (from the {ext.Title} extension)";
                var tool = new McpTool(IdOf(ext.Name), ext.Name, t.Name, description, t.Input);
                byServer[Key(tool)] = t;
                output.Add(tool);
            }
        }
        return output;
    }

    /// <summary>"@svgl" as a word of its own (not "@svgl-extra" or "me@svgl.app").</summary>
    internal static bool Mentions(string text, string name)
    {
        for (int i = text.IndexOf("@" + name, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf("@" + name, i + 1, StringComparison.OrdinalIgnoreCase))
        {
            int end = i + 1 + name.Length;
            bool before = i == 0 || !char.IsLetterOrDigit(text[i - 1]);
            bool after = end >= text.Length || !(char.IsLetterOrDigit(text[end]) || text[end] is '-' or '_');
            if (before && after) return true;
        }
        return false;
    }

    /// <summary>For the self-test: records the extension's side effects (clipboard, HUD…) instead of doing them.</summary>
    internal static Action<string, JsonObject>? TestSideEffects { get; set; }

    /// <summary>Runs one tool call in the extension's sandboxed host (UI thread; awaited).</summary>
    public static Task<(string Text, bool IsError)> CallAsync(McpTool tool, JsonObject arguments)
    {
        if (!byServer.TryGetValue(Key(tool), out var t)) return Task.FromResult(($"The {tool.Server} extension's tool {tool.Name} isn't installed any more.", true));
        if (!Allowed(t.Ext, Settings.Data)) return Task.FromResult(($"The {t.Ext.Title} extension isn't allowed to be used as an AI tool.", true));
        var done = new TaskCompletionSource<(string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        string entry;
        try { entry = WriteWrapper(t); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Task.FromResult(($"Couldn't prepare the tool: {e.Message}", true)); }
        var command = new ExtensionCommand { Name = entry, Title = t.Title, Subtitle = t.Ext.Title, Mode = "no-view", Manifest = t.Manifest };
        var ui = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher; // the host's callbacks come here
        var host = new ExtensionHost(t.Ext, command, ui) { LaunchOptions = new ExtLaunchOptions { Arguments = (JsonObject)arguments.DeepClone() } };
        DispatcherTimer? timer = null;
        void Finish(string text, bool error)
        {
            if (!done.TrySetResult((text.Length > MaxResultChars ? text[..MaxResultChars] + "…" : text, error))) return;
            timer?.Stop();
            host.Stop(); // the process ends a moment later
        }
        host.OnToolResult = r =>
        {
            if (r["error"]?.ToString() is { } error) Finish(error, true);
            else Finish(r["result"] switch { null => "Done (no result).", JsonValue v when v.TryGetValue<string>(out var s) => s, var other => other.ToJsonString() }, false);
        };
        host.OnFailure = message => Finish(message, true);
        host.OnNeedsPreferences = missing => Finish($"{t.Ext.Title} needs its preferences set first ({string.Join(", ", missing)}): Settings → Extensions → {t.Ext.Title}.", true);
        host.SideEffectOverride = TestSideEffects;
        timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = Limit };
        timer.Tick += (_, _) => Finish($"{t.Ext.Title} didn't answer within {Limit.TotalSeconds:0} s.", true);
        timer.Start();
        ExtensionHost.Log($"[{t.Ext.Name}] AI tool {t.Name}");
        host.Start();
        return done.Task;
    }

    /// <summary>The no-view entry point that runs tools\&lt;name&gt;.js with the AI's input (rewritten when it differs).</summary>
    private static string WriteWrapper(Tool t)
    {
        var name = "__bptool-" + t.Name;
        var path = Path.Combine(t.Ext.Dir, name + ".js");
        var js = $$"""
            "use strict";
            // Written by BetterPalette (Extensions/ExtensionTools.cs): runs the AI tool "{{t.Name}}" with the AI's input.
            const loaded = require("./tools/{{t.Name}}.js");
            const send = (params) => globalThis.vicinae.client.transport.request("BP/toolResult", params);
            module.exports = {
            	default: async (props) => {
            		const tool = typeof loaded === "function" ? loaded : loaded && loaded.default;
            		try {
            			if (typeof tool !== "function") throw new Error("tools/{{t.Name}}.js has no default export");
            			const out = await tool((props && props.arguments) || {});
            			await send({ result: out === undefined ? null : out });
            		} catch (error) {
            			await send({ error: String((error && error.message) || error) });
            		}
            	},
            };

            """;
        if (!File.Exists(path) || File.ReadAllText(path) != js) File.WriteAllText(path, js);
        return name;
    }
}
