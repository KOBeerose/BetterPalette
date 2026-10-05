#!/usr/bin/env python3
# Mock of the extension Store's three hosts for scripts/test.sh (`--store-test`), 127.0.0.1 only:
#   /api/v1/...            Raycast's store listing (store_listings, store_listings/search, extensions/<author>/<name>)
#   /github/git/trees/...  GitHub's tree API for raycast/extensions (<commit>:<path>?recursive=1)
#   /raw/<commit>/<path>   raw.githubusercontent.com
# It serves scripts/fixtures/store-extension/bp-store-fixture, plus "bp-store-tampered" whose files
# don't match their hashes (the Store must refuse it). GET /control/v2 "publishes" a new version.
# Prints the port it listens on.
import hashlib, json, os, sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, unquote, urlparse

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "store-extension")
FIXTURE = "bp-store-fixture"
STATE = {"version": 1}


def commit(name):
    base = {"bp-store-fixture": "a", "bp-store-tampered": "b"}[name]
    return (base if STATE["version"] == 1 or name != FIXTURE else "c") * 40


def files():
    out = {}
    src = os.path.join(ROOT, FIXTURE)
    for dirpath, _, names in os.walk(src):
        for n in names:
            path = os.path.join(dirpath, n)
            out[os.path.relpath(path, src).replace(os.sep, "/")] = open(path, "rb").read()  # git paths, on Windows too
    if STATE["version"] == 2:
        out["CHANGELOG.md"] = b"# v2\n"
    return out


def blob(data):
    return hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest()


def listing(name, port):
    pkg = json.load(open(os.path.join(ROOT, FIXTURE, "package.json")))
    c = commit(name)
    return {
        "name": name, "title": "BP Store Fixture" if name == FIXTURE else "BP Store Tampered",
        "description": "A tiny extension for the Store test" if name == FIXTURE else "Its files don't match their hashes",
        "author": {"name": "BP Test", "handle": "bp-test"}, "download_count": 1234 if name == FIXTURE else 5,
        "commit_sha": c, "relative_path": f"extensions/{name}/", "platforms": ["macOS"], "kill_listed_at": None,
        "store_url": f"https://www.raycast.com/bp-test/{name}", "source_url": f"https://github.com/raycast/extensions/tree/{c}/extensions/{name}/",
        "icons": {"light": f"http://127.0.0.1:{port}/icons/{name}.png", "dark": None},
        "updated_at": 1700000000 if STATE["version"] == 1 else 4000000000,
        "commands": [{"name": c["name"], "title": c["title"], "description": c.get("description", ""), "mode": c["mode"]} for c in pkg["commands"] if name == FIXTURE],
    }


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def send(self, code, body, kind="application/json"):
        data = body if isinstance(body, bytes) else json.dumps(body).encode()
        self.send_response(code)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        url = urlparse(self.path)
        path, query = unquote(url.path), parse_qs(url.query)
        port = self.server.server_address[1]
        names = [FIXTURE, "bp-store-tampered"]
        if path == "/control/v2":
            STATE["version"] = 2
            return self.send(200, {"ok": True})
        if path == "/api/v1/store_listings":
            return self.send(200, {"data": [listing(n, port) for n in names]})
        if path == "/api/v1/store_listings/search":
            q = query.get("q", [""])[0].lower()
            hay = lambda l: " ".join([l["name"], l["title"], l["description"]] + [c["title"] for c in l["commands"]]).lower()
            return self.send(200, {"data": [l for l in (listing(n, port) for n in names) if q in hay(l)]})
        if path.startswith("/api/v1/extensions/"):
            _, author, name = path.rsplit("/", 2)
            return self.send(200, listing(name, port)) if author == "bp-test" and name in names else self.send(404, {"error": "not found"})
        if path.startswith("/github/git/trees/"):
            ref = path[len("/github/git/trees/"):]
            sha, _, rel = ref.partition(":")
            name = rel.strip("/").split("/")[-1]
            if name not in names or sha != commit(name):
                return self.send(404, {"message": "Not Found"})
            fs = files()
            tree = [{"path": p, "mode": "100644", "type": "blob", "sha": blob(d), "size": len(d)} for p, d in sorted(fs.items())]
            tree.append({"path": "metadata/screenshot.png", "mode": "100644", "type": "blob", "sha": "0" * 40, "size": 9})  # skipped
            tree.append({"path": "link", "mode": "120000", "type": "blob", "sha": "1" * 40, "size": 4})  # symlinks are never written
            tree_id = hashlib.sha1("".join(t["sha"] for t in tree).encode()).hexdigest()
            return self.send(200, {"sha": tree_id, "tree": tree if "recursive" in query else tree[:1], "truncated": False})
        if path.startswith("/raw/"):
            sha, _, rest = path[len("/raw/"):].partition("/")
            prefix, rel = rest.split("/", 2)[1], rest.split("/", 2)[2]
            if prefix not in names or sha != commit(prefix) or rel not in files():
                return self.send(404, b"404", "text/plain")
            data = files()[rel]
            return self.send(200, data + (b"\n// changed in transit\n" if prefix == "bp-store-tampered" else b""), "application/octet-stream")
        if path.startswith("/icons/"):
            return self.send(200, open(os.path.join(ROOT, FIXTURE, "assets", "icon.png"), "rb").read(), "image/png")
        self.send(404, {"error": path})


ThreadingHTTPServer.request_queue_size = 64  # the Store downloads a few files at once
server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
print(server.server_address[1], flush=True)
sys.stdout.close()
server.serve_forever()
