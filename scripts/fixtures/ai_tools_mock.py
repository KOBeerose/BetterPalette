#!/usr/bin/env python3
# OpenAI-compatible mock for scripts/test.sh: asks for mock__add(2, 3), then answers with the tool's result.
# Prints the port it listens on (127.0.0.1 only).
import base64
import hashlib
import json
import urllib.parse
from http.server import BaseHTTPRequestHandler, HTTPServer

OAUTH_CODES = {}  # code -> PKCE challenge (the OAuth mock below)


class Handler(BaseHTTPRequestHandler):
    streamed = 0

    def log_message(self, *args):
        pass

    def stream(self, body):
        # A streamed chat (the Windows self-test: saved chats, regenerate, the model picker, code blocks).
        Handler.streamed += 1
        last = [m for m in body["messages"] if m.get("role") == "user"][-1].get("content")
        text = "Reply %d to %s with %s" % (Handler.streamed, last, body.get("model"))
        if "code" in str(last):
            text += "\n```python\nprint('bp')\n```\nthen\n```\nsecond block\n```\n"
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.end_headers()
        half = len(text) // 2
        for part in (text[:half], text[half:]):
            self.wfile.write(("data: " + json.dumps({"choices": [{"delta": {"content": part}}]}) + "\n\n").encode())
            self.wfile.flush()
        self.wfile.write(b"data: [DONE]\n\n")

    def do_GET(self):
        # OAuth mock for the Windows extension self-test (windows/fixtures/extensions/bp-fixture/oauth.js): the
        # authorization page "approves" at once and redirects with a code bound to the PKCE challenge.
        url = urllib.parse.urlparse(self.path)
        q = {k: v[0] for k, v in urllib.parse.parse_qs(url.query).items()}
        if url.path != "/oauth/authorize" or q.get("code_challenge_method") != "S256" or not q.get("code_challenge") or not q.get("redirect_uri"):
            self.send_response(400)
            self.end_headers()
            return
        code = "code-%d" % (len(OAUTH_CODES) + 1)
        OAUTH_CODES[code] = q["code_challenge"]
        sep = "&" if "?" in q["redirect_uri"] else "?"
        self.send_response(302)
        self.send_header("Location", q["redirect_uri"] + sep + urllib.parse.urlencode({"code": code, "state": q.get("state", "")}))
        self.send_header("Content-Length", "0")
        self.end_headers()

    def oauth_token(self):
        form = {k: v[0] for k, v in urllib.parse.parse_qs(self.rfile.read(int(self.headers["Content-Length"])).decode()).items()}
        challenge = base64.urlsafe_b64encode(hashlib.sha256(form.get("code_verifier", "").encode()).digest()).decode().rstrip("=")
        ok = OAUTH_CODES.pop(form.get("code", ""), None) == challenge
        out = json.dumps({"access_token": "mock-access", "refresh_token": "mock-refresh", "expires_in": 3600, "scope": "read"} if ok else {"error": "invalid_grant"}).encode()
        self.send_response(200 if ok else 400)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(out)))
        self.end_headers()
        self.wfile.write(out)

    def do_POST(self):
        if self.path.startswith("/oauth/token"):
            return self.oauth_token()
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        # Two branches for the Windows self-test; the flows below are as scripts/test.sh expects them.
        if self.headers.get("Authorization") == "Bearer bp-bad-key":
            out = json.dumps({"error": {"message": "Incorrect API key provided"}}).encode()
            self.send_response(401)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(out)))
            self.end_headers()
            self.wfile.write(out)
            return
        if body.get("stream") and "bp-fixture-ai" not in json.dumps(body["messages"]):
            return self.stream(body)
        tool_msgs = [m for m in body["messages"] if m.get("role") == "tool"]
        names = [t["function"]["name"] for t in body.get("tools", [])]
        user = " ".join(str(m.get("content")) for m in body["messages"] if m.get("role") == "user")
        system = " ".join(str(m.get("content")) for m in body["messages"] if m.get("role") == "system")
        if "bp-fixture-ai" in user and body.get("stream"):
            # AI.ask from an extension (Windows self-test): streamed as SSE deltas; says how many tools came along (none).
            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.send_header("Connection", "close")
            self.end_headers()
            for piece in ["Hello ", "fixture, ", "tools=%d profile=%s" % (len(names), "PROFILE-MARK" in system)]:
                self.wfile.write(("data: " + json.dumps({"choices": [{"delta": {"content": piece}}]}) + "\n\n").encode())
                self.wfile.flush()
            self.wfile.write(b"data: [DONE]\n\n")
            self.close_connection = True
            return
        if "best express" in user:
            msg = {"role": "assistant", "content": "🚀 🎉 🥳"}
        elif "remember that" in user:
            if not tool_msgs:
                msg = {"role": "assistant", "content": None, "tool_calls": [{"id": "call_m", "type": "function", "function": {
                    "name": "memory__remember" if "memory__remember" in names else "missing", "arguments": json.dumps({"fact": "BP likes tea"})}}]}
            else:
                msg = {"role": "assistant", "content": "Noted"}
        elif "what do i like" in user.lower():
            msg = {"role": "assistant", "content": "profile=%s fact=%s" % ("PROFILE-MARK" in system, "BP likes tea" in system)}
        elif "Reply with OK" in user:
            msg = {"role": "assistant", "content": "OK from " + str(body.get("model"))}
        elif "Translate into Spanish" in user:
            msg = {"role": "assistant", "content": "Hola (mock)"}
        elif "Translate into French" in user:
            msg = {"role": "assistant", "content": "Bonjour (mock)"}
        elif "image_url" in user and "data:image/png;base64," in user:
            msg = {"role": "assistant", "content": "Saw a PNG screenshot"}
        elif "skill" in user:
            # Skills flow: load the test skill, then quote it (and say whether the agent's instructions arrived).
            if not tool_msgs:
                msg = {"role": "assistant", "content": None, "tool_calls": [{"id": "call_s", "type": "function", "function": {
                    "name": "skills__load_skill" if "skills__load_skill" in names else "missing", "arguments": json.dumps({"name": "bp-test-skill"})}}]}
            else:
                marker = next((l for l in tool_msgs[-1]["content"].splitlines() if "BP-SKILL" in l), "none")
                msg = {"role": "assistant", "content": "Skill says " + marker + " agent=" + ("yes" if "AGENT-MARK" in system else "no")}
        elif not tool_msgs:
            msg = {"role": "assistant", "content": None, "tool_calls": [{"id": "call_1", "type": "function", "function": {
                "name": "mock__add" if "mock__add" in names else "missing", "arguments": json.dumps({"a": 2, "b": 3})}}]}
        else:
            msg = {"role": "assistant", "content": "The sum is " + tool_msgs[-1]["content"]}
        out = json.dumps({"choices": [{"message": msg}]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(out)))
        self.end_headers()
        self.wfile.write(out)


server = HTTPServer(("127.0.0.1", 0), Handler)
print(server.server_address[1], flush=True)
server.serve_forever()
