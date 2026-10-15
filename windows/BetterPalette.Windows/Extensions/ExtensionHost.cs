// Runs one Raycast extension command: a port of macos/Sources/Extensions/ExtensionHost.swift. Spawns the pinned Node
// with Vicinae's unmodified extension-manager.js (vendor/vicinae-runtime) and the Mac's bp-overlay.js preloaded, in the
// command's own sandbox (ExtensionSandbox.cs), speaks its stdio protocol and implements the host side of the API.
//
// Wire format (RpcFraming.cs): 4-byte big-endian length + UTF-8 JSON-RPC 2.0, both directions.
// Host → manager (figura/manager.fig): Manager/load {opts} → {session_id}, Manager/ready, Manager/unload,
//   Manager/messageExtension {session_id, payload}; the payload is itself JSON-RPC for the extension: a reply
//   {id, result} to one of its requests, or an event {method, params} with no id.
// Manager → host: Manager/extensionMessage {session_id, payload} (the extension's requests, figura/tsapi.fig) and
//   Manager/extensionCrash {session_id, reason}.
// Events we send: EventCore/handlerActivated {id, args} runs a callback the reconciler serialized as "handler-…";
//   UI/viewPoped pops the extension's navigation stack; BP/toastAction {id} runs a toast's action (bp-overlay.js).
//
// Threads: one reader thread per process (frames, JSON, render trees and the view model are built there), one writer
// thread (the UI thread never blocks on the pipe), one stderr thread (the log). Callbacks run on the UI thread.
//
// Second milestone: AI (ExtensionAI.cs), OAuth (ExtensionOAuth.cs), Explorer selection (ExplorerSelection.cs), menu-bar
// commands (ExtensionMenuBar.cs). Third milestone: WindowManagement (ExtensionWindows.cs, gated on the scan's "windows"),
// runInTerminal (ExtensionTerminal.cs: shown and asked first, then run outside the sandbox, as on the Mac), the Store
// (ExtensionStore.cs, StoreWindow.cs, PaletteWindow.Store.cs) and Form.FilePicker (ExtensionSession.ChooseFiles,
// Native/FileOpenDialog.cs). BrowserExtension (BP/browserTabs, BP/browserContent: ExtensionBrowser.cs, read-only UI
// Automation of a running Edge, Chrome, Brave, Vivaldi, Arc or Firefox on a worker thread with a time limit; private
// windows skipped; gated on the scan's "browser"). Not on Windows yet (answered with a clear error, never a hang):
// native swift:/rust: modules (BP/native, BP/pickColor), FileSearch.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;

namespace BetterPalette.Extensions;

/// <summary>How a command is launched: Raycast's LaunchProps (arguments, launchContext, launchType).</summary>
internal sealed class ExtLaunchOptions
{
    public JsonObject Arguments { get; set; } = new();
    public JsonObject Context { get; set; } = new();
    /// <summary>"User" | "Background".</summary>
    public string Type { get; set; } = "User";
}

/// <summary>A toast's primaryAction / secondaryAction (sent by bp-overlay.js; Vicinae's runtime drops them).</summary>
internal sealed record ExtToastAction(string ToastId, string Id, string Title, ExtShortcut? Shortcut);

internal sealed class ExtensionHost : IDisposable
{
    public InstalledExtension Ext { get; }
    public ExtensionCommand Command { get; }
    private readonly Dispatcher ui;

    // Callbacks, always on the UI thread.
    public Action<IReadOnlyList<ExtNode?>> OnRender { get; set; } = _ => { };
    public Action<string> OnFailure { get; set; } = Hud.Show;
    public Action<string> OnStatus { get; set; } = Hud.Show;
    public Action OnCloseMainWindow { get; set; } = () => { };
    public Action OnPopToRoot { get; set; } = () => { };
    public Action OnPopView { get; set; } = () => { };
    public Action<string> OnSetSearchText { get; set; } = _ => { };
    public Action<string, string> OnToast { get; set; } = (text, _) => Hud.Show(text);
    /// <summary>Clipboard.paste: the text is on the clipboard; paste it into the app the palette was opened over.</summary>
    public Action OnPaste { get; set; } = () => { };
    /// <summary>Required preferences have no value: show the preferences form (titles of the missing ones).</summary>
    public Action<List<string>> OnNeedsPreferences { get; set; } = _ => { };
    public Action OnOpenPreferences { get; set; } = () => { };
    /// <summary>launchCommand(): "ext:&lt;extension&gt;/&lt;command&gt;" and its launch options.</summary>
    public Action<string, ExtLaunchOptions> OnLaunchCommand { get; set; } = (_, _) => { };
    public Action OnToastActionsChanged { get; set; } = () => { };
    /// <summary>getSelectedText(): the selection in the app the palette was opened over, or null.</summary>
    public Action<Action<string?>> SelectedText { get; set; } = done => done(null);
    /// <summary>getApplications() and getFrontmostApplication(): from the palette's own app index.</summary>
    public Func<List<JsonObject>> Applications { get; set; } = () => new();
    public Func<JsonObject?> FrontmostApplication { get; set; } = () => null;
    /// <summary>Tests: record clipboard writes, opens, HUDs, alerts and notifications instead of doing them (and never
    /// read the real clipboard).</summary>
    public Action<string, JsonObject>? SideEffectOverride { get; set; }

    public ExtLaunchOptions LaunchOptions { get; set; } = new();
    /// <summary>An AI tool run (ExtensionTools.cs): its {result} or {error}, on the UI thread.</summary>
    public Action<JsonObject>? OnToolResult { get; set; }
    public List<ExtToastAction> ToastActions { get; } = new();

    // Stats (UI thread).
    public DateTime StartedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? FirstRenderAt { get; private set; }
    public int RenderCount { get; private set; }
    public Dictionary<string, int> RequestCounts { get; } = new();
    public Dictionary<string, int> Unimplemented { get; } = new();
    public bool IsRunning { get; private set; }
    public string Isolation => process?.Isolation ?? "";
    public string? IsolationNote { get; private set; }
    public string NodePath { get; private set; } = "";
    public bool NodePinned { get; private set; }
    public int? Pid => process?.Id;
    internal SandboxedProcess? Process => process;

    private SandboxedProcess? process;
    private BlockingCollection<byte[]>? outbox;
    private string? sessionId;
    private bool stopping;
    private bool crashed;
    private int nextId = 1;
    private readonly object gate = new();
    private readonly Dictionary<int, Action<JsonNode?>> pending = new();
    private int generation; // bumped per launch: output from a previous process is dropped
    private List<ExtNode?> views = new(); // reader thread only
    private JsonObject? storage; // reader thread only
    private HashSet<string> capabilities = new(); // the install-time scan, read at launch
    private readonly Dictionary<string, ExtensionAI.Request> aiRequests = new(); // UI thread

    /// <summary>The window the palette was opened over (getSelectedFinderItems, WindowManagement), or zero.</summary>
    public Func<IntPtr> SourceWindow { get; set; } = () => IntPtr.Zero;

    public ExtensionHost(InstalledExtension ext, ExtensionCommand command, Dispatcher ui)
    {
        Ext = ext;
        Command = command;
        this.ui = ui;
    }

    // ---- Lifecycle ------------------------------------------------------------------------------------------

    /// <summary>Starts the command in a new Node process (asks for missing preferences instead).</summary>
    public void Start()
    {
        StartedAt = DateTime.UtcNow;
        // Managed settings (Managed.cs): extensions off, or this one not on the allow-list. Every way of running a
        // command comes through here (the palette, background launches, the tray).
        if (ManagedPolicy.Current.ExtensionBlockReason(Ext.Name) is { } blocked) { Log($"[{Label}] blocked by policy"); OnFailure(blocked); return; }
        var (node, pinned, why) = NodeRuntime.Resolve();
        if (node == null) { OnFailure(why); return; }
        if (!File.Exists(NodeRuntime.ManagerScript)) { OnFailure("extension-manager.js is missing next to BetterPalette.exe: rebuild with windows\\build.ps1"); return; }
        var prefs = ExtensionRegistry.Preferences(Ext, Command);
        if (prefs.Missing.Count > 0)
        {
            Log($"[{Label}] missing required preferences: {string.Join(", ", prefs.Missing)}");
            OnNeedsPreferences(prefs.Missing);
            return;
        }
        NodePath = node;
        NodePinned = pinned;
        try { Launch(node); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            OnFailure($"Couldn't start the extension runtime: {e.Message}");
        }
    }

    private string Label => $"{Ext.Name}/{Command.Name}";

    /// <summary>The Node process's environment: scrubbed (no tokens, no user PATH, no NODE_OPTIONS), as on the Mac.</summary>
    internal static Dictionary<string, string> ChildEnvironment(bool childProcesses)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var systemRoot = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
        // LOCALAPPDATA, APPDATA, TEMP and TMP must be there: Windows rewrites them to the AppContainer's own folders when it
        // starts one, and CreateProcess fails with ERROR_ENVVAR_NOT_FOUND (203) without them.
        foreach (var key in new[] { "SystemRoot", "SystemDrive", "windir", "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "USERNAME", "COMPUTERNAME",
                                    "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "OS", "PATHEXT", "LANG", "LOCALAPPDATA", "APPDATA" })
        {
            if (Environment.GetEnvironmentVariable(key) is { Length: > 0 } v) env[key] = v;
        }
        env["PATH"] = $@"{systemRoot}\system32;{systemRoot}";
        env["TEMP"] = env["TMP"] = Path.GetTempPath().TrimEnd('\\');
        if (childProcesses && Environment.GetEnvironmentVariable("ComSpec") is { } comspec) env["ComSpec"] = comspec;
        if (!childProcesses) env["BP_CHILD_PROCESS"] = "deny"; // bp-overlay-win.js
        // The manager starts each worker with env: {...process.env}, and a worker given an env takes its options from that
        // env's NODE_OPTIONS instead of the parent's flags: without this, a worker realpaths its script from C:\ (EPERM).
        env["NODE_OPTIONS"] = "--preserve-symlinks --preserve-symlinks-main";
        return env;
    }

    /// <summary>Adds CorporateNetwork's variables to a Node environment; true when there's a PEM the sandbox must read.</summary>
    internal static bool WithNetwork(Dictionary<string, string> environment)
    {
        var network = CorporateNetwork.NodeEnvironment();
        foreach (var (k, v) in network) environment[k] = v;
        // Node 22 warns that EnvHttpProxyAgent is experimental on every request it makes through the proxy.
        if (network.ContainsKey("NODE_USE_ENV_PROXY")) environment["NODE_OPTIONS"] = (environment.GetValueOrDefault("NODE_OPTIONS") + " --disable-warning=UNDICI-EHPA").Trim();
        return network.ContainsKey("NODE_EXTRA_CA_CERTS");
    }

    private void Launch(string node)
    {
        var caps = capabilities = ExtensionRegistry.Capabilities(Ext.Name);
        bool childProcesses = caps.Contains("child_process") || caps.Contains("applescript");
        var environment = ChildEnvironment(childProcesses);
        // environment.canAccess(…) and environment.commandMode (bp-overlay-win.js, bp-overlay.js).
        environment["BP_CAN_AI"] = ExtensionAI.CanAccess(caps) ? "1" : "0";
        environment["BP_CAN_WINDOWS"] = caps.Contains("windows") ? "1" : "0";
        environment["BP_CAN_BROWSER"] = caps.Contains("browser") ? "1" : "0";
        if (Command.IsMenuBar) environment["BP_COMMAND_MODE"] = "menu-bar";
        var network = WithNetwork(environment); // the system proxy and IT's root certificates (CorporateNetwork.cs)
        var support = ExtensionRegistry.SupportDirectory(Ext.Name);
        Directory.CreateDirectory(Path.Combine(support, ".vicinae"));
        Directory.CreateDirectory(Ext.Assets);
        // No realpath walk from the drive root, which an AppContainer can't read (see bp-overlay-win.js).
        var args = new List<string> { "--preserve-symlinks", "--preserve-symlinks-main" };
        // Lives next to extension-manager.js, so the sandbox already lets it be read.
        if (File.Exists(NodeRuntime.OverlayScript)) args.AddRange(new[] { "-r", NodeRuntime.OverlayScript });
        else Log($"[{Ext.Name}] bp-overlay.js missing next to the exe: toast actions and Raycast's newer exports are off");
        if (File.Exists(NodeRuntime.WindowsOverlayScript)) args.AddRange(new[] { "-r", NodeRuntime.WindowsOverlayScript });
        args.Add(NodeRuntime.ManagerScript);
        var policy = new SandboxPolicy
        {
            ContainerName = SandboxPolicy.ContainerFor(Ext.Name),
            // Programs can't be started from an AppContainer (libuv's spawn needs global named pipes), so an extension whose
            // scan found child_process runs at low integrity in its Job instead: it may write only its own folders, but it
            // can read what you can. Settings says such an extension is fully trusted, as the Mac does.
            AppContainer = Settings.Data.SandboxExtensions && !childProcesses,
            LowIntegrity = Settings.Data.SandboxExtensions,
            Network = caps.Contains("network"),
            ChildProcesses = childProcesses,
            SharedReadDirs = network ? new[] { Path.GetDirectoryName(node)!, NodeRuntime.RuntimeDirectory, CorporateNetwork.Folder } : new[] { Path.GetDirectoryName(node)!, NodeRuntime.RuntimeDirectory },
            ReadDirs = new[] { Ext.Dir },
            WriteDirs = new[] { support, Ext.Assets },
        };
        var started = ExtensionSandbox.Start(node, args, Ext.Dir, environment, policy, out var note);
        IsolationNote = note;
        if (note != null) Log($"[{Label}] sandbox: {note}");
        if (!Settings.Data.SandboxExtensions) Log($"[{Label}] running WITHOUT the AppContainer (sandboxExtensions is off)");
        int gen;
        lock (gate)
        {
            gen = ++generation;
            sessionId = null;
            pending.Clear();
        }
        views = new();
        process = started;
        IsRunning = true;
        stopping = false;
        crashed = false;
        var box = new BlockingCollection<byte[]>();
        outbox = box;
        var input = started.Input;
        new Thread(() =>
        {
            try { foreach (var frame in box.GetConsumingEnumerable()) { input.Write(frame); input.Flush(); } }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        }) { IsBackground = true, Name = $"ext {Label} writer" }.Start();
        new Thread(() => ReadLoop(started, gen)) { IsBackground = true, Name = $"ext {Label} reader" }.Start();
        new Thread(() => ErrorLoop(started, gen)) { IsBackground = true, Name = $"ext {Label} stderr" }.Start();
        Log($"[{Label}] started node pid {started.Id} ({started.Isolation}{(NodePinned ? "" : ", test stand-in node")})");
        LoadSession();
    }

    private JsonObject LoadOptions() => new()
    {
        ["mode"] = Command.IsView || Command.IsMenuBar ? "View" : "NoView",
        ["env"] = "Production",
        // → assets at extensions\<name>\assets, support at support\<name> (environment.assetsPath / supportPath).
        ["vicinae_path"] = ExtensionRegistry.Root,
        ["entrypoint"] = Ext.Bundle(Command),
        ["is_raycast"] = true,
        ["command_name"] = Command.Name,
        ["extension_id"] = Ext.Name,
        ["extension_name"] = Ext.Name,
        ["owner_or_author_name"] = Ext.Author,
        ["arguments"] = LaunchOptions.Arguments.DeepClone(),
        ["preferences"] = ExtensionRegistry.Preferences(Ext, Command).Values,
        ["launch_context"] = LaunchOptions.Context.DeepClone(),
        ["launch_type"] = LaunchOptions.Type,
        ["capabilities"] = new JsonObject { ["browserExtension"] = capabilities.Contains("browser"), ["windowManagement"] = capabilities.Contains("windows"), ["wallpaper"] = false, ["fileSearch"] = false },
    };

    private void LoadSession()
    {
        Request("Manager/load", new JsonObject { ["opts"] = LoadOptions() }, result =>
        {
            if (result?["session_id"]?.ToString() is not { } sid)
            {
                Ui(() => OnFailure($"The extension manager refused to load {Label}"));
                return;
            }
            lock (gate) sessionId = sid;
            Request("Manager/ready", new JsonObject { ["session_id"] = sid }, _ => { });
            if (!Command.IsView)
            {
                // Safety net if a no-view command never finishes.
                Ui(() =>
                {
                    var timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(60) };
                    timer.Tick += (_, _) => { timer.Stop(); Stop(); };
                    timer.Start();
                });
            }
        });
    }

    /// <summary>Ends the running process (if any) and starts the command again, e.g. with new preferences.</summary>
    public void Relaunch()
    {
        var old = process;
        if (IsRunning) Stop();
        var timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(old == null ? 1 : 600) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            old?.Dispose();
            process = null;
            stopping = false;
            crashed = false;
            RenderCount = 0;
            FirstRenderAt = null;
            Start();
        };
        timer.Start();
    }

    /// <summary>Unloads the command and ends its Node process (after a moment for React's cleanup).</summary>
    public void Stop()
    {
        if (stopping) return;
        // A sign-in is waiting for its redirect (the browser took the focus, so the palette let this command go): the
        // process stays until the code arrives and the tokens are saved; ExtensionOAuth stops it then.
        if (ExtensionOAuth.IsWaiting(this)) { StopDeferred = true; return; }
        stopping = true;
        foreach (var request in aiRequests.Values) request.Cancel();
        aiRequests.Clear();
        string? sid;
        lock (gate) sid = sessionId;
        if (sid != null) Request("Manager/unload", new JsonObject { ["session_id"] = sid }, null);
        var p = process;
        IsRunning = false;
        if (p == null) return;
        Task.Delay(500).ContinueWith(_ =>
        {
            outbox?.CompleteAdding();
            p.Dispose();
        }, TaskScheduler.Default);
    }

    /// <summary>Stop() was asked for while a sign-in was waiting.</summary>
    public bool StopDeferred { get; private set; }

    public void Dispose()
    {
        stopping = true;
        ExtensionOAuth.Forget(this);
        IsRunning = false;
        outbox?.CompleteAdding();
        process?.Dispose();
    }

    // ---- Events to the extension ---------------------------------------------------------------------------

    /// <summary>Runs a serialized callback ("handler-…") with the given arguments.</summary>
    public void Activate(string handler, params JsonNode?[] args) =>
        Event("EventCore/handlerActivated", new JsonObject { ["id"] = handler, ["args"] = new JsonArray(args.Select(a => a?.DeepClone()).ToArray()) });

    /// <summary>Tells the extension its top view was popped (Esc / Backspace in a pushed view, or after UI/popView).</summary>
    public void ViewPopped() => Event("UI/viewPoped", new JsonObject());

    public void RunToastAction(ExtToastAction action) => Event("BP/toastAction", new JsonObject { ["id"] = action.Id });

    private void Event(string method, JsonObject parameters) => MessageExtension(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters });

    /// <summary>A null result goes out without a `result` member, so the extension's await gets `undefined`
    /// (LocalStorage.getItem of a missing key, void APIs), not `null`.</summary>
    private void Reply(JsonNode? id, JsonNode? result)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone() };
        if (result != null) message["result"] = result;
        MessageExtension(message);
    }

    private void ReplyError(JsonNode? id, string message) =>
        MessageExtension(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = message } });

    private void MessageExtension(JsonObject inner)
    {
        string? sid;
        lock (gate) sid = sessionId;
        if (sid == null) return;
        Request("Manager/messageExtension", new JsonObject { ["session_id"] = sid, ["payload"] = inner.ToJsonString() }, null);
    }

    private void Request(string method, JsonObject parameters, Action<JsonNode?>? done)
    {
        int id;
        lock (gate)
        {
            id = nextId++;
            if (done != null) pending[id] = done;
        }
        var frame = RpcFraming.Encode(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters });
        try { outbox?.Add(frame); } catch (InvalidOperationException) { } // stopped
    }

    // ---- Reading ----------------------------------------------------------------------------------------------

    private void ReadLoop(SandboxedProcess p, int gen)
    {
        var reader = new RpcFraming.Reader();
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                int n = p.Output.Read(buffer, 0, buffer.Length);
                if (n <= 0) break;
                if (Volatile.Read(ref generation) != gen) continue;
                reader.Append(buffer.AsSpan(0, n));
                while (reader.Next() is { } body)
                {
                    JsonObject? message;
                    try { message = JsonNode.Parse(body) as JsonObject; }
                    catch (JsonException) { continue; }
                    if (message != null) HandleManager(message);
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidDataException)
        {
            Log($"[{Label}] reader: {e.Message}");
        }
        p.WaitForExit(2000);
        int code = p.ExitCode;
        Ui(() =>
        {
            if (generation != gen) return;
            IsRunning = false;
            if (!stopping && !crashed) OnFailure($"The extension runtime exited (status {code}). See {LogFile}");
        });
    }

    private void ErrorLoop(SandboxedProcess p, int gen)
    {
        try
        {
            using var reader = new StreamReader(p.Error, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                Log($"[{Label}] {line}");
                // No-view commands unload themselves (worker.tsx:31-35); the manager only says so on stderr.
                if (line.Contains("Unloaded extension", StringComparison.Ordinal) && !Command.IsView && generation == gen) Ui(Stop);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    private void HandleManager(JsonObject message)
    {
        if (message["method"] == null && message["id"] is JsonValue idValue && idValue.TryGetValue<int>(out var id))
        {
            Action<JsonNode?>? done;
            lock (gate) pending.Remove(id, out done);
            done?.Invoke(message["result"]);
            return;
        }
        if (message["method"]?.ToString() is not { } method || message["params"] is not JsonObject parameters) return;
        switch (method)
        {
            case "Manager/extensionMessage":
                // Only the current session.
                string? sid;
                lock (gate) sid = sessionId;
                if (parameters["session_id"]?.ToString() is { } from && from != sid) return;
                if (parameters["payload"]?.ToString() is not { } payload) return;
                JsonObject? inner;
                try { inner = JsonNode.Parse(payload) as JsonObject; }
                catch (JsonException) { return; }
                if (inner != null) HandleExtension(inner);
                break;
            case "Manager/extensionCrash":
                var reason = parameters["reason"]?.ToString() ?? "unknown";
                Log($"[{Label}] crash: {reason}");
                Ui(() =>
                {
                    if (stopping) return;
                    // An uncaught error comes first with its message; the worker's exit follows. Keep the message.
                    if (crashed && reason.StartsWith("Extension exited prematurely", StringComparison.Ordinal)) return;
                    crashed = true;
                    var line = reason.Split('\n')[0];
                    OnFailure(line.StartsWith("Error: ", StringComparison.Ordinal) ? $"{Ext.Title}: {line[7..]}" : $"{Ext.Title} crashed: {line}");
                });
                break;
        }
    }

    // ---- Host services (figura/tsapi.fig) ---------------------------------------------------------------------

    private void HandleExtension(JsonObject msg)
    {
        if (msg["method"]?.ToString() is not { } method) return; // replies to us: we never send requests
        var p = msg["params"] as JsonObject ?? new JsonObject();
        var id = msg["id"];
        if (id == null) return; // the extension sends no notifications today
        Ui(() => RequestCounts[method] = RequestCounts.GetValueOrDefault(method) + 1);

        switch (method)
        {
            case "UI/render":
                Render(p);
                Reply(id, null);
                break;

            case "Storage/get" or "Storage/set" or "Storage/remove" or "Storage/clear" or "Storage/list":
                Reply(id, StorageCall(method, p));
                break;

            case "Clipboard/copy" or "Clipboard/paste":
                var content = p["content"] as JsonObject ?? new JsonObject();
                bool concealed = p["options"]?["concealed"] is JsonValue c && c.TryGetValue<bool>(out var cc) && cc;
                OnUi(id, () =>
                {
                    if (SideEffectOverride is { } capture) { capture(method, new JsonObject { ["content"] = content.DeepClone(), ["concealed"] = concealed }); return null; }
                    WriteClipboard(content, concealed);
                    if (method == "Clipboard/paste") { OnCloseMainWindow(); OnPaste(); }
                    return null;
                });
                break;
            case "Clipboard/clear":
                OnUi(id, () => { if (SideEffectOverride == null) ClipboardHistory.SetClipboard(new DataObject(), own: true); return null; });
                break;
            case "Clipboard/readContent":
                OnUi(id, () =>
                {
                    if (SideEffectOverride != null) return new JsonObject(); // tests never read the real clipboard
                    var text = ClipboardHistory.ReadText();
                    return text.Length > 0 ? new JsonObject { ["text"] = text } : new JsonObject();
                });
                break;

            case "UI/showToast":
                var title = p["title"]?.ToString() ?? "";
                var message = p["message"]?.ToString() ?? "";
                var style = p["style"]?.ToString() ?? "Success";
                var toast = p["id"]?.ToString() ?? "";
                OnUi(id, () =>
                {
                    // One toast at a time: a new one takes the place (and the actions) of the last.
                    if (ToastActions.FirstOrDefault()?.ToastId is { } shown && shown != toast) SetToastActions(new(), shown);
                    var text = message.Length == 0 ? title : $"{title}: {message}";
                    if (SideEffectOverride is { } capture) capture(method, new JsonObject { ["text"] = text, ["style"] = style });
                    OnToast(text, style);
                    return null;
                });
                break;
            case "UI/updateToast":
                Reply(id, null);
                break;
            case "UI/hideToast":
                var hidden = p["id"]?.ToString() ?? "";
                OnUi(id, () => { SetToastActions(new(), hidden); return null; });
                break;
            case "BP/toastActions":
                var toastId = p["toastId"]?.ToString() ?? "";
                var actions = (p["actions"] as JsonArray ?? new()).OfType<JsonObject>()
                    .Where(a => a["id"] != null)
                    .Select(a => new ExtToastAction(toastId, a["id"]!.ToString(), a["title"]?.ToString() ?? "Action", ExtShortcut.Parse(a["shortcut"])))
                    .ToList();
                OnUi(id, () => { SetToastActions(actions, toastId); return null; });
                break;
            case "UI/showHud":
                var hud = p["text"]?.ToString() ?? "";
                OnUi(id, () =>
                {
                    OnCloseMainWindow();
                    if (SideEffectOverride is { } capture) capture(method, new JsonObject { ["text"] = hud }); else Hud.Show(hud);
                    return null;
                });
                break;
            case "UI/closeMainWindow":
                OnUi(id, () => { OnCloseMainWindow(); return null; });
                break;
            case "UI/popToRoot":
                OnUi(id, () => { OnPopToRoot(); return null; });
                break;
            case "UI/pushView":
                Reply(id, null); // the next render carries the extra view
                break;
            case "UI/popView":
                OnUi(id, () => { OnPopView(); return null; });
                break;
            case "UI/setSearchText":
                var search = p["text"]?.ToString() ?? "";
                OnUi(id, () => { OnSetSearchText(search); return null; });
                break;
            case "UI/getSelectedText":
                Ui(() =>
                {
                    void Done(string? text)
                    {
                        if (!string.IsNullOrEmpty(text)) Reply(id, text); else ReplyError(id, "Unable to get selected text from frontmost application");
                    }
                    if (Settings.IsTestRun) Done(Environment.GetEnvironmentVariable("BP_TEST_SELECTION"));
                    else SelectedText(Done);
                });
                break;
            case "UI/sendDesktopNotification":
                var note = p["data"]?["title"]?.ToString() ?? "";
                OnUi(id, () => { if (SideEffectOverride is { } capture) capture(method, new JsonObject { ["text"] = note }); else Hud.Show(note); return null; });
                break;
            case "UI/confirmAlert":
                var alert = p["payload"] as JsonObject ?? new JsonObject();
                OnUi(id, () =>
                {
                    if (SideEffectOverride is { } capture) { capture(method, alert.DeepClone().AsObject()); return true; }
                    var answer = MessageBox.Show(alert["description"]?.ToString() ?? "", alert["title"]?.ToString() ?? "Are you sure?", MessageBoxButton.OKCancel,
                        MessageBoxImage.Question, MessageBoxResult.Cancel, MessageBoxOptions.DefaultDesktopOnly);
                    return answer == MessageBoxResult.OK;
                });
                break;

            case "Application/open":
                var target = p["target"]?.ToString() ?? "";
                var appId = p["appId"]?.ToString();
                OnUi(id, () =>
                {
                    if (SideEffectOverride is { } capture) { capture(method, new JsonObject { ["target"] = target, ["appId"] = appId }); return null; }
                    if (Open(target, appId) is { } problem) replyLater = problem;
                    return null;
                });
                break;
            case "Application/showInFileBrowser":
                var path = FilePath(p["target"]?.ToString() ?? "");
                OnUi(id, () =>
                {
                    if (!File.Exists(path) && !Directory.Exists(path)) { replyLater = $"No such file: {path}"; return null; }
                    if (SideEffectOverride is { } capture) { capture(method, new JsonObject { ["target"] = path }); return null; }
                    try { System.Diagnostics.Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose(); }
                    catch (System.ComponentModel.Win32Exception e) { replyLater = e.Message; }
                    return null;
                });
                break;
            case "Application/list":
                OnUi(id, () => new JsonArray(Applications().Select(a => (JsonNode)a).ToArray()));
                break;
            case "WindowManagement/getActiveWindow":
                // getFrontmostApplication() reads the active window's app: the one the palette was opened over.
                OnUi(id, () => FrontmostApplication() is { } app
                    ? new JsonObject
                    {
                        ["id"] = "0", ["title"] = "", ["workspaceId"] = "", ["active"] = true, ["fullscreen"] = false,
                        ["bounds"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["width"] = 0, ["height"] = 0 }, ["app"] = app,
                    }
                    : null);
                break;
            case "Application/getDefault":
                Reply(id, null);
                break;

            case "Command/updateCommandMetadata":
                Reply(id, null);
                break;
            case "Command/launchCommand":
                var options = p["options"] as JsonObject ?? p;
                var name = options["name"]?.ToString() ?? "";
                var extName = options["extensionName"]?.ToString() ?? Ext.Name;
                var launch = new ExtLaunchOptions
                {
                    Arguments = options["arguments"]?.DeepClone() as JsonObject ?? new(),
                    Context = options["context"]?.DeepClone() as JsonObject ?? new(),
                    Type = options["type"]?.ToString() ?? "User",
                };
                OnUi(id, () =>
                {
                    var action = $"ext:{extName}/{name}";
                    if (ExtensionRegistry.Find(action) is not { } found) { replyLater = $"Command {name} of {extName} isn't installed"; return null; }
                    Log($"[{Label}] launchCommand {action} ({launch.Type})");
                    if (launch.Type == "Background")
                    {
                        if (found.Command.IsView) { replyLater = "A view command can't be launched in the background"; return null; }
                        if (SideEffectOverride is { } capture) { capture(method, new JsonObject { ["target"] = action, ["type"] = "Background" }); return null; }
                        var background = new ExtensionHost(found.Ext, found.Command, ui) { LaunchOptions = launch, OnFailure = Hud.Show };
                        background.Start();
                    }
                    else
                    {
                        OnLaunchCommand(action, launch);
                    }
                    return null;
                });
                break;
            case "Command/openExtensionPreferences" or "Command/openCommandPreferences":
                OnUi(id, () => { OnOpenPreferences(); return null; });
                break;

            case "OAuth/authorize":
                if (!Allowed(id, "oauth", "OAuth sign-in")) break;
                var authorization = p["payload"] as JsonObject ?? p;
                Ui(() => ExtensionOAuth.Authorize(this, authorization, (code, error) =>
                {
                    if (code != null) Reply(id, new JsonObject { ["code"] = code }); else ReplyError(id, error ?? "Sign-in failed");
                }));
                break;
            case "OAuth/getTokens":
                Reply(id, new JsonObject { ["set"] = ExtensionOAuth.Tokens(Ext, p["id"]?.ToString()) });
                break;
            case "OAuth/setTokens":
                var tokens = p["payload"] as JsonObject ?? p;
                OnUi(id, () =>
                {
                    if (!ExtensionOAuth.SetTokens(Ext, tokens)) replyLater = "Couldn't save the tokens";
                    ExtensionOAuth.TokensSaved(this);
                    return null;
                });
                break;
            case "OAuth/removeTokens":
                ExtensionOAuth.RemoveTokens(Ext, p["id"]?.ToString());
                Reply(id, null);
                break;
            case "BP/trash":
                var paths = (p["paths"] as JsonArray ?? new()).Select(x => FilePath(x?.ToString() ?? "")).ToList();
                OnUi(id, () => { replyLater = Trash(paths); return null; });
                break;
            case "BP/aiAsk":
                if (!Allowed(id, "ai", "AI")) break;
                var aiKey = p["id"]?.ToString() ?? Guid.NewGuid().ToString();
                var prompt = p["prompt"]?.ToString() ?? "";
                Ui(() =>
                {
                    if (stopping) return;
                    aiRequests[aiKey] = ExtensionAI.Ask(prompt, ui,
                        text => Event("BP/aiChunk", new JsonObject { ["id"] = aiKey, ["text"] = text }),
                        (answer, error) =>
                        {
                            aiRequests.Remove(aiKey);
                            if (error != null) ReplyError(id, error); else Reply(id, answer ?? "");
                        });
                });
                break;
            case "BP/aiCancel":
                var cancelled = p["id"]?.ToString() ?? "";
                OnUi(id, () => { if (aiRequests.Remove(cancelled, out var asked)) asked.Cancel(); return null; });
                break;
            case "BP/getSelectedFinderItems":
                if (!Allowed(id, "selection", "getSelectedFinderItems")) break;
                Ui(() => ExplorerSelection.Read(SourceWindow(), ui, (files, error) =>
                {
                    if (files != null) Reply(id, new JsonArray(files.Select(f => (JsonNode?)JsonValue.Create(f)).ToArray())); else ReplyError(id, error ?? "No selection");
                }));
                break;
            case "BP/getActiveWindow" or "BP/getWindowsOnActiveDesktop" or "BP/getDesktops" or "BP/setWindowBounds":
                if (!Allowed(id, "windows", "WindowManagement")) break;
                var windowParams = p;
                Ui(() => ExtensionWindows.Handle(method, windowParams, SourceWindow(), SideEffectOverride, (result, error) =>
                {
                    if (error != null) ReplyError(id, error); else Reply(id, result);
                }));
                break;
            case "Application/runInTerminal":
                var terminalOptions = p["opts"] as JsonObject ?? p;
                OnUi(id, () => { replyLater = RunInTerminal(terminalOptions); return replyLater == null ? JsonValue.Create(true) : null; });
                break;
            case "BP/browserTabs" or "BP/browserContent":
                if (!Allowed(id, "browser", "BrowserExtension")) break;
                var browserParams = p;
                Ui(() => ExtensionBrowser.Handle(method, browserParams, SourceWindow(), (result, error) =>
                {
                    if (error != null) ReplyError(id, error); else Reply(id, result);
                }));
                break;
            case "BP/toolResult":
                // An AI tool's answer, from the wrapper ExtensionTools.cs writes ({result} or {error}).
                var toolResult = p.DeepClone();
                OnUi(id, () => { OnToolResult?.Invoke((JsonObject)toolResult); return null; });
                break;
            case "BP/native" or "BP/pickColor":
                ReplyError(id, $"{method.Replace("BP/", "")} isn't available to extensions on Windows yet.");
                NoteUnimplemented(method);
                break;
            case "FileSearch/search" or "BrowserExtension/getTabs":
                NoteUnimplemented(method);
                Reply(id, new JsonArray());
                break;
            default:
                // Unimplemented: answer so the extension's await resolves instead of hanging.
                NoteUnimplemented(method);
                Reply(id, null);
                break;
        }
    }

    /// <summary>APIs that act outside the sandbox on the extension's behalf (your AI provider, a sign-in in your browser,
    /// Explorer's selection, other apps' windows) are only for extensions whose install-time scan found them: a
    /// capability no scan saw is never granted. Answers with the reason and returns false otherwise.</summary>
    private bool Allowed(JsonNode? id, string capability, string api)
    {
        if (capabilities.Contains(capability)) return true;
        Log($"[{Label}] refused {api}: no {capability} capability in extensions.lock.json");
        ReplyError(id, $"{api} isn't allowed for {Ext.Title}: its install-time scan didn't find it. Reinstall it with windows\\install-extension.ps1 {Ext.Name}");
        return false;
    }

    /// <summary>Set by a UI-thread handler to answer with an error instead of its result.</summary>
    private string? replyLater;

    /// <summary>Runs `work` on the UI thread and replies with its result (or replyLater's error).</summary>
    private void OnUi(JsonNode? id, Func<JsonNode?> work)
    {
        Ui(() =>
        {
            JsonNode? result;
            try { result = work(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            {
                replyLater = e.Message;
                result = null;
            }
            if (replyLater is { } error) { replyLater = null; ReplyError(id, error); }
            else Reply(id, result);
        });
    }

    private void Ui(Action work)
    {
        if (ui.CheckAccess()) work(); else ui.BeginInvoke(work);
    }

    private void NoteUnimplemented(string method)
    {
        Log($"[{Label}] unimplemented request {method}");
        Ui(() => Unimplemented[method] = Unimplemented.GetValueOrDefault(method) + 1);
    }

    private void SetToastActions(List<ExtToastAction> actions, string toast)
    {
        var before = ToastActions.Select(a => a.Id).ToList();
        ToastActions.RemoveAll(a => a.ToastId == toast);
        ToastActions.AddRange(actions);
        if (!before.SequenceEqual(ToastActions.Select(a => a.Id))) OnToastActionsChanged();
    }

    // ---- Rendering (reader thread) ------------------------------------------------------------------------------

    private void Render(JsonObject p)
    {
        if (p["json"]?.ToString() is not { } json) return;
        JsonObject? root;
        try { root = JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return; }
        if (root?["views"] is not JsonArray list) return;
        // Only dirty views carry a root; the others keep their last tree (reconciler.ts:354-360).
        var next = new List<ExtNode?>();
        for (int i = 0; i < list.Count; i++)
        {
            var v = list[i] as JsonObject;
            bool dirty = v?["dirty"] is JsonValue d && d.TryGetValue<bool>(out var isDirty) && isDirty;
            if (dirty && v!["root"] is JsonObject r)
            {
                var node = new ExtNode(r);
                _ = node.Screen; // turning the tree into items happens here, off the UI thread
                next.Add(node);
            }
            else next.Add(i < views.Count ? views[i] : null);
        }
        views = next;
        var at = DateTime.UtcNow;
        Ui(() =>
        {
            if (stopping) return;
            RenderCount++;
            FirstRenderAt ??= at;
            OnRender(next);
        });
    }

    // ---- Storage (reader thread) ------------------------------------------------------------------------------

    private string StorageFile => Path.Combine(ExtensionRegistry.DataDirectory(Ext.Name), "storage.json");

    private JsonNode? StorageCall(string method, JsonObject p)
    {
        if (storage == null)
        {
            try { storage = JsonNode.Parse(File.ReadAllText(StorageFile)) as JsonObject; }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            storage ??= new JsonObject();
        }
        var key = p["key"]?.ToString() ?? "";
        switch (method)
        {
            case "Storage/get": return storage[key]?.DeepClone();
            case "Storage/list": return storage.DeepClone();
            case "Storage/set": storage[key] = p["value"]?.DeepClone(); break;
            case "Storage/remove": storage.Remove(key); break;
            case "Storage/clear": storage = new JsonObject(); break;
        }
        try
        {
            var tmp = StorageFile + ".tmp";
            File.WriteAllText(tmp, storage.ToJsonString());
            File.Move(tmp, StorageFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log($"[{Label}] storage: {e.Message}"); }
        return null;
    }

    // ---- Helpers (UI thread) ----------------------------------------------------------------------------------

    /// <summary>Clipboard.copy: text, HTML, a file. Concealed copies are marked the way password managers mark theirs,
    /// so neither our history nor Windows' (Win+V) keeps them.</summary>
    private static void WriteClipboard(JsonObject content, bool concealed)
    {
        var data = new DataObject();
        if (content["text"]?.ToString() is { } text) data.SetText(text, TextDataFormat.UnicodeText);
        if (content["html"]?.ToString() is { } html) data.SetText(html, TextDataFormat.Html);
        if (content["file"]?.ToString() is { } file && File.Exists(FilePath(file)))
        {
            var files = new System.Collections.Specialized.StringCollection { FilePath(file) };
            data.SetFileDropList(files);
        }
        if (concealed) ClipboardHistory.MarkTransient(data);
        ClipboardHistory.SetClipboard(data, own: false);
    }

    /// <summary>A path from an extension: `~`, file:// URLs and plain paths.</summary>
    public static string FilePath(string raw)
    {
        if (raw.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(raw, UriKind.Absolute, out var uri) && uri.IsFile) return uri.LocalPath;
        if (raw == "~" || raw.StartsWith("~/", StringComparison.Ordinal) || raw.StartsWith("~\\", StringComparison.Ordinal))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), raw.Length > 2 ? raw[2..] : "");
        return raw;
    }

    /// <summary>Program files never open from an extension: open() runs outside the sandbox, so a file the extension
    /// wrote (or chose) must not be a way to run code. Documents, folders and URLs open normally.</summary>
    private static readonly HashSet<string> Runnable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".scr", ".hta", ".cpl",
        ".pif", ".lnk", ".reg", ".inf", ".application", ".appref-ms", ".msc", ".jar", ".url", ".settingcontent-ms", ".library-ms", ".py", ".pyw",
    };

    /// <summary>open(target, application): a URL with a scheme, else a file path. Returns a problem, or null.</summary>
    public static string? Open(string target, string? appId)
    {
        var t = target.Trim();
        Uri? u = null;
        bool url = t.Length > 2 && t.IndexOf(':') > 1 && Uri.TryCreate(t, UriKind.Absolute, out u) && !u.IsFile;
        string what = url ? t : FilePath(t);
        if (!url)
        {
            if (!File.Exists(what) && !Directory.Exists(what)) return $"No such file: {what}";
            if (File.Exists(what) && Runnable.Contains(Path.GetExtension(what))) return $"Extensions can't run programs: {Path.GetFileName(what)}";
        }
        else if (u!.Scheme is "javascript" or "vbscript" or "shell" or "search-ms" or "ms-msdt")
        {
            return $"Extensions can't open {u.Scheme}: links";
        }
        try
        {
            if (!string.IsNullOrEmpty(appId) && File.Exists(appId) && appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                System.Diagnostics.Process.Start(new ProcessStartInfo(appId) { ArgumentList = { what }, UseShellExecute = false })?.Dispose();
            }
            else
            {
                System.Diagnostics.Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose();
            }
            return null;
        }
        catch (System.ComponentModel.Win32Exception e) { return $"Couldn't open {what}: {e.Message}"; }
    }

    /// <summary>trash(): to the Recycle Bin, never deleted; only inside the extension's own folders (anywhere else it
    /// couldn't write itself). Returns a problem, or null.</summary>
    private string? Trash(List<string> paths)
    {
        var own = new[] { ExtensionRegistry.SupportDirectory(Ext.Name), Ext.Assets, Path.GetTempPath() }
            .Select(d => Path.GetFullPath(d).TrimEnd('\\') + "\\").ToList();
        foreach (var path in paths)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return $"No such file: {path}";
            var full = Path.GetFullPath(path);
            if (!own.Any(o => full.StartsWith(o, StringComparison.OrdinalIgnoreCase))) return $"{Ext.Title} may only move its own files to the Recycle Bin";
        }
        if (SideEffectOverride is { } capture) { capture("BP/trash", new JsonObject { ["target"] = string.Join(", ", paths) }); return null; }
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        return null;
    }

    /// <summary>runInTerminal (ExtensionTerminal.cs): it runs outside the sandbox with your own permissions, so you're always
    /// shown the command and asked first, as on the Mac. Returns a problem ("Cancelled" when you say no), or null.</summary>
    private string? RunInTerminal(JsonObject opts)
    {
        var (plan, error) = ExtensionTerminal.Prepare(opts);
        if (plan == null) return error;
        if (SideEffectOverride is { } capture)
        {
            var (file, _, terminal) = ExtensionTerminal.Command(plan, ExtensionTerminal.WindowsTerminal());
            capture("Application/runInTerminal", new JsonObject { ["target"] = $"{plan.Line} in {plan.Directory}", ["terminal"] = terminal, ["file"] = file, ["script"] = plan.Script });
            return null;
        }
        var line = plan.Line.Length > 600 ? plan.Line[..600] + "…" : plan.Line;
        var question = $"“{Ext.Title}” wants to run:\n\n{line}\n\nin {plan.Directory}\n\nIt runs in a terminal outside the extension sandbox, with your full permissions.";
        var answer = MessageBox.Show(question, "Run this in a terminal?", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel, MessageBoxOptions.DefaultDesktopOnly);
        if (answer != MessageBoxResult.OK) { Log($"[{Label}] runInTerminal declined: {plan.Line}"); return "Cancelled"; }
        return ExtensionTerminal.Launch(plan);
    }

    // ---- Log ---------------------------------------------------------------------------------------------------

    public static string LogFile => Path.Combine(Settings.LocalDirectory, "Logs", "extensions.log");
    private static BlockingCollection<string>? logQueue;
    private static readonly object LogGate = new();

    /// <summary>Appends to extensions.log on one background thread, in order (rotated at 4 MB).</summary>
    public static void Log(string text)
    {
        lock (LogGate)
        {
            if (logQueue == null)
            {
                var queue = new BlockingCollection<string>();
                logQueue = queue;
                new Thread(() =>
                {
                    foreach (var line in queue.GetConsumingEnumerable())
                    {
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
                            var info = new FileInfo(LogFile);
                            if (info.Exists && info.Length > 4 << 20) File.Move(LogFile, LogFile + ".1", overwrite: true);
                            File.AppendAllText(LogFile, line);
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    }
                }) { IsBackground = true, Name = "extensions.log", Priority = ThreadPriority.BelowNormal }.Start();
            }
        }
        logQueue.Add($"{DateTime.Now:yyyy-MM-ddTHH:mm:ss.fff} {text}{Environment.NewLine}");
    }
}
