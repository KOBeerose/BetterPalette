// Remote MCP servers (ROADMAP 5.7; Windows first): the transport under McpClient when a server has a URL.
//
// Streamable HTTP (MCP 2025-03-26 and later): every JSON-RPC message is a POST to the server's one URL, with
// "Accept: application/json, text/event-stream". The reply is a JSON body, or a short SSE stream whose "message"
// events carry it (after any notifications). The server may hand out a session in "Mcp-Session-Id" on initialize;
// it goes back on every later request, with "MCP-Protocol-Version" once the version is agreed.
//
// Fallback, the older HTTP+SSE transport (2024-11-05): when the initialize POST is refused with 400, 404 or 405,
// a GET on the same URL opens an SSE stream; its first event, "endpoint", names where to POST, and replies come
// back on the stream.
//
// Your headers (Authorization, an API key: secrets.dat, never settings.json) go on every request to that server
// and nowhere else: redirects aren't followed, and an "endpoint" on another origin is refused. No OAuth: a server
// that needs it answers 401, which is shown as it is.

using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BetterPalette;

internal sealed class McpHttp : IDisposable
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = Timeout.InfiniteTimeSpan, // an SSE stream stays open; each request has its own time limit
    };

    private readonly string name;
    private readonly Uri url;
    private readonly IReadOnlyDictionary<string, string> headers;
    private readonly Action<string> received;
    private readonly Action<string> closed;
    private readonly CancellationTokenSource life = new();
    private Uri? legacyEndpoint;
    private string? session;
    private volatile bool open = true;

    public McpHttp(string name, Uri url, IReadOnlyDictionary<string, string> headers, Action<string> received, Action<string> closed)
    {
        this.name = name;
        this.url = url;
        this.headers = headers;
        this.received = received;
        this.closed = closed;
    }

    public bool IsOpen => open;
    /// <summary>The version agreed in initialize; sent as MCP-Protocol-Version afterwards.</summary>
    public string? ProtocolVersion { get; set; }
    /// <summary>"streamable HTTP", or "HTTP+SSE" after the fallback.</summary>
    public string Kind => legacyEndpoint != null ? "HTTP+SSE" : "streamable HTTP";

    /// <summary>Sends one JSON-RPC message. Replies (now, or later on the SSE stream) arrive through `received`.</summary>
    public async Task Send(JsonObject message, CancellationToken token)
    {
        bool initialize = message["method"] is JsonValue m && m.TryGetValue<string>(out var method) && method == "initialize";
        if (legacyEndpoint == null)
        {
            using var response = await Post(url, message, token);
            if (initialize && (int)response.StatusCode is 400 or 404 or 405)
            {
                await OpenLegacy((int)response.StatusCode, token);
            }
            else
            {
                await Consume(response, message["id"]?.ToJsonString(), token);
                return;
            }
        }
        using var posted = await Post(legacyEndpoint!, message, token);
        if (!posted.IsSuccessStatusCode) throw new McpException($"{name}: HTTP {(int)posted.StatusCode}{Hint((int)posted.StatusCode)}");
    }

    private async Task<HttpResponseMessage> Post(Uri to, JsonObject message, CancellationToken token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, to) { Content = new StringContent(message.ToJsonString(), Encoding.UTF8, "application/json") };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        AddHeaders(request);
        return await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
    }

    private void AddHeaders(HttpRequestMessage request)
    {
        foreach (var (key, value) in headers) request.Headers.TryAddWithoutValidation(key, value);
        if (session != null) request.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);
        if (ProtocolVersion != null) request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", ProtocolVersion);
    }

    private static string Hint(int status) => status is 401 or 403 ? " (check the server's headers; OAuth sign-in isn't supported)" : "";

    /// <summary>A streamable-HTTP reply: nothing (202), one JSON body, or an SSE stream read until the reply to `id` is in.</summary>
    private async Task Consume(HttpResponseMessage response, string? id, CancellationToken token)
    {
        int status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode)
        {
            if (status == 404 && session != null) open = false; // the session ended: the next question connects again
            var body = await response.Content.ReadAsStringAsync(token);
            body = body.ReplaceLineEndings(" ").Trim();
            throw new McpException($"{name}: HTTP {status}{Hint(status)}{(body.Length == 0 ? "" : ": " + (body.Length > 200 ? body[..200] : body))}");
        }
        if (response.Headers.TryGetValues("Mcp-Session-Id", out var ids) && ids.FirstOrDefault() is { Length: > 0 } sid) session = sid;
        if (status is 202 or 204) return;
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
        {
            using var stream = await response.Content.ReadAsStreamAsync(token);
            await ReadEvents(stream, (_, data) =>
            {
                received(data);
                return !IsReplyTo(data, id); // the server may keep the stream open: the reply is all this request waits for
            }, token);
            return;
        }
        var text = await response.Content.ReadAsStringAsync(token);
        if (text.Trim().Length > 0) received(text);
    }

    private static bool IsReplyTo(string data, string? id)
    {
        if (id == null) return false;
        try { return JsonNode.Parse(data) is JsonObject o && o["method"] == null && o["id"]?.ToJsonString() == id; }
        catch (JsonException) { return false; }
    }

    /// <summary>The 2024-11-05 transport: GET the stream, wait for its "endpoint" event, keep reading replies from it.</summary>
    private async Task OpenLegacy(int postStatus, CancellationToken token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        AddHeaders(request);
        var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "text/event-stream")
        {
            int status = (int)response.StatusCode;
            response.Dispose();
            throw new McpException($"{name}: no MCP endpoint at {url} (POST: HTTP {postStatus}, GET: HTTP {status}{Hint(status)})");
        }
        var endpoint = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(async () =>
        {
            try
            {
                using (response)
                using (var stream = await response.Content.ReadAsStreamAsync(life.Token))
                {
                    await ReadEvents(stream, (kind, data) =>
                    {
                        if (kind == "endpoint")
                        {
                            // Same origin only: your headers never go to a host the stream merely names.
                            if (Uri.TryCreate(url, data.Trim(), out var to) && to.Scheme == url.Scheme && to.Host == url.Host && to.Port == url.Port) endpoint.TrySetResult(to);
                            else endpoint.TrySetException(new McpException($"{name}: the server named an endpoint on another origin"));
                        }
                        else
                        {
                            received(data);
                        }
                        return true;
                    }, life.Token);
                }
            }
            catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException or ObjectDisposedException) { }
            open = false;
            endpoint.TrySetException(new McpException($"{name}: the event stream closed"));
            closed($"{name} disconnected");
        });
        try { legacyEndpoint = await endpoint.Task.WaitAsync(TimeSpan.FromSeconds(15), token); }
        catch (TimeoutException) { throw new McpException($"{name}: the event stream named no endpoint"); }
    }

    /// <summary>Server-sent events: "event:" and "data:" lines up to a blank line. `onEvent` returns false to stop reading.</summary>
    internal static async Task ReadEvents(Stream stream, Func<string, string, bool> onEvent, CancellationToken token)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        string kind = "message";
        var data = new StringBuilder();
        bool any = false;
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (line.Length == 0)
            {
                if (any && !onEvent(kind, data.ToString())) return;
                kind = "message";
                data.Clear();
                any = false;
                continue;
            }
            if (line[0] == ':') continue; // a comment (keep-alive)
            int colon = line.IndexOf(':');
            var field = colon < 0 ? line : line[..colon];
            var value = colon < 0 ? "" : line[(colon + 1)..];
            if (value.StartsWith(' ')) value = value[1..];
            if (field == "event") kind = value;
            else if (field == "data")
            {
                if (any) data.Append('\n');
                data.Append(value);
                any = true;
            }
        }
        if (any) onEvent(kind, data.ToString()); // a stream that ends without the last blank line
    }

    public void Dispose()
    {
        bool wasOpen = open;
        open = false;
        try { life.Cancel(); } catch (ObjectDisposedException) { }
        // Streamable HTTP: tell the server the session is over (best effort; nothing waits for it).
        if (wasOpen && session != null && legacyEndpoint == null)
        {
            var request = new HttpRequestMessage(HttpMethod.Delete, url);
            AddHeaders(request);
            _ = Client.SendAsync(request, new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception;
                request.Dispose();
            }, TaskScheduler.Default);
        }
    }
}
