#!/usr/bin/env python3
# OAuth-protected remote MCP mock for the Windows self-test (127.0.0.1 only): the MCP authorization spec end to end,
# with the MCP server and its authorization server on one port.
#   POST /mcp     streamable HTTP, tools add(a, b) and whoami(). Without a valid "Authorization: Bearer" it answers
#                 401 with WWW-Authenticate: Bearer resource_metadata=".../.well-known/oauth-protected-resource/mcp",
#                 scope="mcp:tools".
#   GET  /.well-known/oauth-protected-resource/mcp    RFC 9728: resource .../mcp, authorization server .../as
#   GET  /.well-known/oauth-authorization-server/as   RFC 8414, an issuer with a path; S256 only, iss in redirects
#   POST /as/register    RFC 7591; refuses custom-scheme redirects while "loopback only" is on
#   GET  /as/authorize   the browser step, approved at once: 302 to the redirect with code, state and iss. Checks
#                        the client, its redirect (any port on 127.0.0.1), S256 and the resource first.
#   POST /as/token       authorization_code (checks the PKCE verifier, the redirect and the resource) and
#                        refresh_token (rotates it; checks the resource)
#   POST /as/revoke      RFC 7009
#   /control/state (GET) what was seen, one line each; POST /control/expire (access tokens stop working),
#   /control/drop (access and refresh tokens stop working), /control/loopback-only
# Prints the port it listens on.
import base64
import hashlib
import json
import threading
import urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

lock = threading.Lock()
# "preset" stands for a client you registered yourself (Settings: the client ID on the server's card).
S = {"clients": {"preset": {"redirect": "betterpalette://oauth/mcp"}}, "registered": 0, "codes": {}, "access": {},
     "refresh": {}, "seen": [], "loopback_only": False, "n": 0}
PORT = 0


def root():
    return "http://127.0.0.1:%d" % PORT


def seen(line):
    S["seen"].append(line)


def same_redirect(registered, given):
    if registered == given:
        return True
    a, b = urllib.parse.urlsplit(registered), urllib.parse.urlsplit(given)
    # RFC 8252 7.3: any port on the loopback address.
    return a.scheme == b.scheme == "http" and a.hostname == b.hostname == "127.0.0.1" and a.path == b.path


def answer(msg, who):
    if "id" not in msg:
        return None
    method, rid = msg.get("method"), msg["id"]
    if method == "initialize":
        result = {"protocolVersion": "2025-06-18", "capabilities": {"tools": {}}, "serverInfo": {"name": "oauth-mock", "version": "1"}}
    elif method == "tools/list":
        result = {"tools": [
            {"name": "add", "description": "Add two numbers",
             "inputSchema": {"type": "object", "properties": {"a": {"type": "number"}, "b": {"type": "number"}}}},
            {"name": "whoami", "description": "Says which token came", "inputSchema": {"type": "object", "properties": {}}}]}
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

    def send(self, status, body=b"", headers=()):
        if isinstance(body, (dict, list)):
            body = json.dumps(body).encode()
            headers = list(headers) + [("Content-Type", "application/json")]
        elif isinstance(body, str):
            body = body.encode()
        self.send_response(status)
        for k, v in headers:
            self.send_header(k, v)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def body(self):
        return self.rfile.read(int(self.headers.get("Content-Length", "0")))

    def do_GET(self):
        url = urllib.parse.urlsplit(self.path)
        q = dict(urllib.parse.parse_qsl(url.query))
        with lock:
            if url.path == "/.well-known/oauth-protected-resource/mcp":
                return self.send(200, {"resource": root() + "/mcp", "authorization_servers": [root() + "/as"],
                                       "scopes_supported": ["mcp:tools"], "bearer_methods_supported": ["header"]})
            if url.path == "/.well-known/oauth-authorization-server/as":
                base = root() + "/as"
                return self.send(200, {
                    "issuer": base, "authorization_endpoint": base + "/authorize", "token_endpoint": base + "/token",
                    "registration_endpoint": base + "/register", "revocation_endpoint": base + "/revoke",
                    "response_types_supported": ["code"], "grant_types_supported": ["authorization_code", "refresh_token"],
                    "code_challenge_methods_supported": ["S256"], "token_endpoint_auth_methods_supported": ["none"],
                    "authorization_response_iss_parameter_supported": True})
            if url.path == "/as/authorize":
                client = S["clients"].get(q.get("client_id"))
                problem = None
                if client is None:
                    problem = "unknown client"
                elif not same_redirect(client["redirect"], q.get("redirect_uri", "")):
                    problem = "redirect_uri not registered"
                elif q.get("response_type") != "code" or q.get("code_challenge_method") != "S256" or not q.get("code_challenge"):
                    problem = "no S256 challenge"
                elif q.get("resource") != root() + "/mcp":
                    problem = "resource %s" % q.get("resource")
                elif not q.get("state"):
                    problem = "no state"
                if problem:
                    seen("authorize refused: " + problem)
                    return self.send(400, problem)
                S["n"] += 1
                code = "code-%d" % S["n"]
                S["codes"][code] = {"client": q["client_id"], "challenge": q["code_challenge"], "redirect": q["redirect_uri"],
                                    "resource": q["resource"], "scope": q.get("scope", "")}
                seen("authorize client=%s scope=%s resource=%s" % (q["client_id"], q.get("scope"), q["resource"]))
                sep = "&" if "?" in q["redirect_uri"] else "?"
                location = q["redirect_uri"] + sep + urllib.parse.urlencode({"code": code, "state": q["state"], "iss": root() + "/as"})
                return self.send(302, "", [("Location", location)])
            if url.path == "/control/state":
                return self.send(200, {"seen": S["seen"], "registered": S["registered"], "access": len(S["access"]), "refresh": len(S["refresh"])})
        return self.send(404, "not found")

    def do_POST(self):
        url = urllib.parse.urlsplit(self.path)
        raw = self.body()
        with lock:
            if url.path == "/mcp":
                auth = self.headers.get("Authorization", "")
                token = auth[7:] if auth.startswith("Bearer ") else None
                if token not in S["access"]:
                    seen("mcp 401")
                    challenge = 'Bearer resource_metadata="%s/.well-known/oauth-protected-resource/mcp", scope="mcp:tools"' % root()
                    if token:
                        challenge += ', error="invalid_token"'
                    return self.send(401, {"error": "unauthorized"}, [("WWW-Authenticate", challenge)])
                if S["access"][token] != root() + "/mcp":
                    return self.send(401, {"error": "token for another resource"})
                reply = answer(json.loads(raw), "token=%s" % token)
                if reply is None:
                    return self.send(202)
                return self.send(200, reply)
            if url.path == "/as/register":
                meta = json.loads(raw)
                redirect = (meta.get("redirect_uris") or [""])[0]
                seen("register redirect=%s auth=%s" % (redirect, meta.get("token_endpoint_auth_method")))
                if S["loopback_only"] and not redirect.startswith("http://127.0.0.1"):
                    return self.send(400, {"error": "invalid_redirect_uri", "error_description": "loopback redirects only"})
                S["registered"] += 1
                cid = "client-%d" % S["registered"]
                S["clients"][cid] = {"redirect": redirect}
                return self.send(201, {"client_id": cid, "redirect_uris": [redirect], "token_endpoint_auth_method": "none",
                                       "grant_types": ["authorization_code", "refresh_token"]})
            if url.path == "/as/token":
                f = dict(urllib.parse.parse_qsl(raw.decode()))
                grant = f.get("grant_type")
                if grant == "authorization_code":
                    entry = S["codes"].pop(f.get("code", ""), None)
                    verifier = f.get("code_verifier", "")
                    computed = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
                    problem = None
                    if entry is None:
                        problem = "unknown code"
                    elif entry["client"] != f.get("client_id"):
                        problem = "client"
                    elif entry["redirect"] != f.get("redirect_uri"):
                        problem = "redirect"
                    elif computed != entry["challenge"]:
                        problem = "pkce"
                    elif f.get("resource") != entry["resource"]:
                        problem = "resource"
                    if problem:
                        seen("token authorization_code refused: %s" % problem)
                        return self.send(400, {"error": "invalid_grant", "error_description": problem})
                    seen("token authorization_code pkce=ok resource=%s" % f["resource"])
                elif grant == "refresh_token":
                    rt = f.get("refresh_token", "")
                    entry = S["refresh"].pop(rt, None)
                    if entry is None or entry["client"] != f.get("client_id") or f.get("resource") != entry["resource"]:
                        seen("token refresh_token refused")
                        return self.send(400, {"error": "invalid_grant"})
                    seen("token refresh_token resource=%s" % f["resource"])
                else:
                    return self.send(400, {"error": "unsupported_grant_type"})
                S["n"] += 1
                access, refresh = "access-%d" % S["n"], "refresh-%d" % S["n"]
                S["access"][access] = entry["resource"]
                S["refresh"][refresh] = {"client": f.get("client_id"), "resource": entry["resource"]}
                return self.send(200, {"access_token": access, "token_type": "Bearer", "expires_in": 3600,
                                       "refresh_token": refresh, "scope": "mcp:tools"}, [("Cache-Control", "no-store")])
            if url.path == "/as/revoke":
                f = dict(urllib.parse.parse_qsl(raw.decode()))
                token = f.get("token", "")
                S["access"].pop(token, None)
                S["refresh"].pop(token, None)
                seen("revoke %s client=%s" % (f.get("token_type_hint"), f.get("client_id")))
                return self.send(200)
            if url.path == "/control/expire":
                S["access"].clear()
                return self.send(200)
            if url.path == "/control/drop":
                S["access"].clear()
                S["refresh"].clear()
                return self.send(200)
            if url.path == "/control/loopback-only":
                S["loopback_only"] = True
                return self.send(200)
        return self.send(404, "not found")


server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
server.daemon_threads = True
PORT = server.server_address[1]
print(PORT, flush=True)
server.serve_forever()
