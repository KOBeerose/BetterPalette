#!/usr/bin/env python3
# Mock of CoinGecko's simple price API for the Windows self-test of crypto rates (CryptoRates.cs), 127.0.0.1 only:
#   /api/v3/simple/price?ids=…&vs_currencies=eur   {"bitcoin": {"eur": 50000}, "ethereum": {"eur": 2500}} for the ids
#                                                  asked (others unknown); counts requests and keeps the last query
#   /count                                         "<requests> <last query>"
# Prints the port it listens on.
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlparse

PRICES = {"bitcoin": 50000, "ethereum": 2500}
STATE = {"count": 0, "query": ""}


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def send(self, code, body, kind):
        self.send_response(code)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        url = urlparse(self.path)
        if url.path == "/api/v3/simple/price":
            STATE["count"] += 1
            STATE["query"] = url.query
            q = parse_qs(url.query)
            ids = (q.get("ids") or [""])[0].split(",")
            vs = (q.get("vs_currencies") or [""])[0]
            body = "{" + ",".join('"%s":{"%s":%s}' % (i, vs, PRICES[i]) for i in ids if i in PRICES) + "}"
            self.send(200, body.encode(), "application/json")
        elif url.path == "/count":
            self.send(200, ("%d %s" % (STATE["count"], STATE["query"])).encode(), "text/plain")
        else:
            self.send(404, b"", "text/plain")


server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
print(server.server_address[1], flush=True)
server.serve_forever()
