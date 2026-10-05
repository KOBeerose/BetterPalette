#!/usr/bin/env python3
# Remote MCP mock for the Windows self-test (127.0.0.1 only), with two tools: add(a, b) and whoami().
#   /mcp      streamable HTTP: POST -> one JSON reply; /mcp?sse=1 answers with an SSE stream instead.
#             Needs the header "X-BP-Test: yes" (else 401) and, after initialize, the session id it handed out.
#   /sse      the older HTTP+SSE transport: GET opens the stream and names the POST endpoint in an "endpoint"
#             event; replies come back on the stream. POST /sse itself is refused (405), which is what makes a
#             client fall back from streamable HTTP.
# Prints the port it listens on.
import json
import queue
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

SESSION = "bp-session-1"
streams = {}


def answer(msg, who):
    if "id" not in msg:
        return None
    method, rid = msg.get("method"), msg["id"]
    if method == "initialize":
        result = {"protocolVersion": "2025-06-18", "capabilities": {"tools": {}}, "serverInfo": {"name": "remote-mock", "version": "1"}}
    elif method == "tools/list":
        result = {"tools": [
            {"name": "add", "description": "Add two numbers",
             "inputSchema": {"type": "object", "properties": {"a": {"type": "number"}, "b": {"type": "number"}}, "required": ["a", "b"]}},
            {"name": "whoami", "description": "Says how the call arrived", "inputSchema": {"type": "object", "properties": {}}}]}
    elif method == "tools/call":
        params = msg.get("params", {})
        args = params.get("arguments", {})
        text = who if params.get("name") == "whoami" else str(args.get("a", 0) + args.get("b", 0))
        result = {"content": [{"type": "text", "text": text}]}
    else:
        return {"jsonrpc": "2.0", "id": rid, "error": {"code": -32601, "message": "unknown"}}
    return {"jsonrpc": "2.0", "id": rid, "result": result}


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def plain(self, status, text="", headers=()):
        out = text.encode()
        self.send_response(status)
        for k, v in headers:
            self.send_header(k, v)
        self.send_header("Content-Length", str(len(out)))
        self.end_headers()
        self.wfile.write(out)

    def do_GET(self):
        if not self.path.startswith("/sse"):
            return self.plain(405)
        sid = str(len(streams) + 1)
        q = streams[sid] = queue.Queue()
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.send_header("Connection", "close")
        self.end_headers()
        self.close_connection = True
        try:
            self.wfile.write(("event: endpoint\ndata: /messages?s=%s\n\n" % sid).encode())
            self.wfile.flush()
            while True:
                reply = q.get()
                if reply is None:
                    break
                self.wfile.write(("event: message\ndata: " + json.dumps(reply) + "\n\n").encode())
                self.wfile.flush()
        except OSError:
            pass

    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", "0")))
        if self.path.startswith("/messages"):
            sid = self.path.split("s=")[-1]
            if sid not in streams:
                return self.plain(404, "no such session")
            reply = answer(json.loads(body), "sse stream %s auth=%s" % (sid, self.headers.get("Authorization")))
            if reply is not None:
                streams[sid].put(reply)
            return self.plain(202, "Accepted")
        if not self.path.startswith("/mcp"):
            return self.plain(405, "Method Not Allowed")
        if self.headers.get("X-BP-Test") != "yes":
            return self.plain(401, json.dumps({"error": "missing X-BP-Test header"}), [("Content-Type", "application/json")])
        msg = json.loads(body)
        if msg.get("method") != "initialize" and self.headers.get("Mcp-Session-Id") != SESSION:
            return self.plain(400, "missing session")
        reply = answer(msg, "http session=%s version=%s auth=%s" % (
            self.headers.get("Mcp-Session-Id"), self.headers.get("MCP-Protocol-Version"), self.headers.get("Authorization")))
        if reply is None:
            return self.plain(202)
        extra = [("Mcp-Session-Id", SESSION)] if msg.get("method") == "initialize" else []
        if "sse=1" in self.path:
            # A server may answer a POST with a short SSE stream: a notification first, then the reply.
            note = {"jsonrpc": "2.0", "method": "notifications/message", "params": {"level": "info", "data": "working"}}
            text = "event: message\ndata: %s\n\nevent: message\ndata: %s\n\n" % (json.dumps(note), json.dumps(reply))
            return self.plain(200, text, [("Content-Type", "text/event-stream")] + extra)
        return self.plain(200, json.dumps(reply), [("Content-Type", "application/json")] + extra)


server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
server.daemon_threads = True
print(server.server_address[1], flush=True)
server.serve_forever()
