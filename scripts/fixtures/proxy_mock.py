#!/usr/bin/env python3
# A stand-in corporate HTTP proxy for the Windows self-test (CorporateNetwork.cs), 127.0.0.1 only. It never forwards
# anything; it answers as the site would, with "proxied <host><path>", so a test can see that Node sent its request
# here. Both ways a client uses a proxy for http:// work: an absolute-URL request (Node's http module), and a CONNECT
# tunnel to port 80 with a plain request inside (undici's fetch tunnels everything). A tunnel to 443 (TLS) is refused
# with 403. Prints the port.
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse


def answer(handler, body, status=200):
    data = body.encode()
    handler.wfile.write(b"HTTP/1.1 %d OK\r\nContent-Type: text/plain\r\nContent-Length: %d\r\nConnection: close\r\n\r\n" % (status, len(data)) + data)
    handler.wfile.flush()


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def do_GET(self):
        url = urlparse(self.path)
        if url.scheme == "http":
            answer(self, "proxied %s%s" % (url.netloc, url.path))
        else:
            answer(self, "not a proxy request", 400)
        self.close_connection = True

    def do_CONNECT(self):
        host, _, port = self.path.rpartition(":")
        if port == "443":
            self.wfile.write(b"HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\n\r\n")
            self.close_connection = True
            return
        self.wfile.write(b"HTTP/1.1 200 Connection established\r\n\r\n")
        self.wfile.flush()
        # The request inside the tunnel: "GET /path HTTP/1.1" and headers, answered as the site.
        line = self.rfile.readline().decode("latin-1").split()
        while self.rfile.readline() not in (b"\r\n", b"\n", b""):
            pass
        path = line[1] if len(line) > 1 else "/"
        answer(self, "proxied %s%s" % (host, path))
        self.close_connection = True

    def log_message(self, *args):
        pass


server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
print(server.server_address[1], flush=True)
try:
    server.serve_forever()
except KeyboardInterrupt:
    sys.exit(0)
