#!/usr/bin/env python3
# Mock image host for the Windows self-test of script commands' URL icons (ScriptIcons.cs), 127.0.0.1 only:
#   /icon.png    a 1x1 PNG (counts its requests: GET /count says how many)
#   /big.png     an "image" over the 256 KB limit
#   /page.html   text/html, not an image
#   /moved.png   a redirect to another host (never followed)
# Prints the port it listens on.
import base64, sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PNG = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")
COUNT = {"icon": 0}


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def send(self, code, body, kind, extra=None):
        self.send_response(code)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        for k, v in (extra or {}).items():
            self.send_header(k, v)
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        if self.path == "/icon.png":
            COUNT["icon"] += 1
            self.send(200, PNG, "image/png")
        elif self.path == "/big.png":
            self.send(200, PNG + b"\0" * (300 * 1024), "image/png")
        elif self.path == "/page.html":
            self.send(200, b"<html></html>", "text/html")
        elif self.path == "/moved.png":
            self.send(302, b"", "text/plain", {"Location": "https://example.com/icon.png"})
        elif self.path == "/count":
            self.send(200, str(COUNT["icon"]).encode(), "text/plain")
        else:
            self.send(404, b"", "text/plain")


server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
print(server.server_address[1], flush=True)
server.serve_forever()
