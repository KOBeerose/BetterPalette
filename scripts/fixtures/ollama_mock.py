#!/usr/bin/env python3
# Mock of Ollama's model library API for the Windows self-test (OllamaLibrary.cs), 127.0.0.1 only:
#   GET    /api/tags     the installed models (llama3.2:latest at the start)
#   POST   /api/pull     {"model"} streamed as JSON lines like Ollama's (pulling manifest, a layer in steps,
#                        verifying, writing, success), then the model is installed; "no-such-model" gets Ollama's error line
#   DELETE /api/delete   {"model"}: removed, or 404 {"error": "model '…' not found"}
# Prints the port it listens on.
import json, sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

MODELS = {"llama3.2:latest": {"size": 2019393189, "parameter_size": "3.2B", "quantization_level": "Q4_K_M"}}


def model_json(name, m):
    return {
        "name": name, "model": name, "modified_at": "2026-10-01T12:00:00.000000-04:00", "size": m["size"],
        "digest": "a80c4f17acd5" + "0" * 52,
        "details": {"format": "gguf", "family": "llama", "parameter_size": m["parameter_size"], "quantization_level": m["quantization_level"]},
    }


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def body(self):
        n = int(self.headers.get("Content-Length") or 0)
        return json.loads(self.rfile.read(n) or b"{}")

    def send(self, status, obj):
        data = json.dumps(obj).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        if self.path == "/api/tags":
            self.send(200, {"models": [model_json(k, v) for k, v in MODELS.items()]})
        else:
            self.send(404, {"error": "not found"})

    def do_POST(self):
        if self.path != "/api/pull":
            return self.send(404, {"error": "not found"})
        name = self.body().get("model", "")
        self.send_response(200)
        self.send_header("Content-Type", "application/x-ndjson")
        self.send_header("Transfer-Encoding", "chunked")
        self.end_headers()

        def line(obj):
            data = (json.dumps(obj) + "\n").encode()
            self.wfile.write(b"%x\r\n%s\r\n" % (len(data), data))
            self.wfile.flush()

        if name == "no-such-model":
            line({"status": "pulling manifest"})
            line({"error": "pull model manifest: file does not exist"})
        else:
            line({"status": "pulling manifest"})
            total = 4000000
            for done in (0, 1000000, 2500000, 4000000):
                line({"status": "pulling 6a0746a1ec1a", "digest": "sha256:6a0746a1ec1a", "total": total, "completed": done})
            line({"status": "verifying sha256 digest"})
            line({"status": "writing manifest"})
            line({"status": "success"})
            MODELS[name if ":" in name else name + ":latest"] = {"size": total, "parameter_size": "1B", "quantization_level": "Q8_0"}
        self.wfile.write(b"0\r\n\r\n")
        self.wfile.flush()

    def do_DELETE(self):
        if self.path != "/api/delete":
            return self.send(404, {"error": "not found"})
        name = self.body().get("model", "")
        key = name if name in MODELS else name + ":latest"
        if key in MODELS:
            del MODELS[key]
            self.send(200, {})
        else:
            self.send(404, {"error": "model '%s' not found" % name})

    def log_message(self, *args):
        pass


server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
print(server.server_address[1], flush=True)
try:
    server.serve_forever()
except KeyboardInterrupt:
    sys.exit(0)
