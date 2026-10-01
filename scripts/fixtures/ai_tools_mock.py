#!/usr/bin/env python3
# OpenAI-compatible mock for scripts/test.sh: asks for mock__add(2, 3), then answers with the tool's result.
# Prints the port it listens on (127.0.0.1 only).
import json
from http.server import BaseHTTPRequestHandler, HTTPServer


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        tool_msgs = [m for m in body["messages"] if m.get("role") == "tool"]
        names = [t["function"]["name"] for t in body.get("tools", [])]
        user = " ".join(str(m.get("content")) for m in body["messages"] if m.get("role") == "user")
        system = " ".join(str(m.get("content")) for m in body["messages"] if m.get("role") == "system")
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
