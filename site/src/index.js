// The site is static files, plus what a static host can't do: hand out the builds. They're over Workers'
// 25 MiB asset limit, so they live in an R2 bucket and stream from here. Modelled on DualWhisper's site.
//
//   /download                  -> the current Windows zip, as an attachment
//   /download/latest.json      -> { version, file, size, sha256, published }
//   /download/<version>        -> that version's zip, never replaced
//   /download/mac              -> the current Mac zip
//   /download/mac/latest.json  -> the Mac's manifest
//   /download/mac/<version>    -> that version's Mac zip
//   /install.ps1, /install.sh  -> the install scripts (static files), served as text so `irm | iex` and `curl | bash` read them
//
// "Current" is whatever the manifest in the bucket names, so a release is two uploads and no deploy
// (scripts/publish-release.sh).

const PLATFORMS = {
  windows: { manifest: "latest.json", file: (v) => `BetterPalette-${v}-win-x64.zip` },
  mac: { manifest: "latest-mac.json", file: (v) => `BetterPalette-${v}-mac.zip` },
};

// A "not yet" must not be remembered: the release may be minutes away.
const NOT_YET = { "cache-control": "no-store" };

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname === "/install.ps1" || url.pathname === "/install.sh") {
      const res = await env.ASSETS.fetch(request);
      if (!res.ok) return res;
      const headers = new Headers(res.headers);
      headers.set("content-type", "text/plain; charset=utf-8");
      headers.set("cache-control", "public, max-age=300");
      return new Response(res.body, { status: res.status, headers });
    }
    const route = /^\/download(?:\/(mac))?(?:\/(latest\.json|\d+\.\d+\.\d+))?\/?$/.exec(url.pathname);
    if (!route) return env.ASSETS.fetch(request);
    const platform = PLATFORMS[route[1] ?? "windows"];
    const what = route[2];

    if (what === "latest.json") {
      const meta = await env.DOWNLOADS.get(platform.manifest);
      if (!meta) return new Response("no release yet", { status: 404, headers: NOT_YET });
      return new Response(meta.body, {
        headers: { "content-type": "application/json", "cache-control": "public, max-age=300" },
      });
    }
    let file;
    if (what) {
      file = platform.file(what);
    } else {
      const meta = await env.DOWNLOADS.get(platform.manifest);
      if (!meta) return new Response("no release yet", { status: 404, headers: NOT_YET });
      ({ file } = await meta.json());
    }
    // Only honour a range when one was asked for: passing the headers through always made a plain GET a 206.
    const opts = request.headers.has("range") ? { range: request.headers } : {};
    const obj = request.method === "HEAD" ? await env.DOWNLOADS.head(file) : await env.DOWNLOADS.get(file, opts);
    if (!obj) return new Response("build missing", { status: 404, headers: NOT_YET });
    const headers = new Headers();
    obj.writeHttpMetadata(headers);
    headers.set("etag", obj.httpEtag);
    headers.set("content-type", "application/zip");
    headers.set("content-disposition", `attachment; filename="${file}"`);
    headers.set("cache-control", "public, max-age=3600");
    headers.set("accept-ranges", "bytes");
    if (request.method === "HEAD") {
      headers.set("content-length", String(obj.size));
      return new Response(null, { status: 200, headers });
    }
    if (request.headers.has("range") && obj.range && "offset" in obj.range) {
      const { offset, length } = obj.range;
      headers.set("content-range", `bytes ${offset}-${offset + length - 1}/${obj.size}`);
      return new Response(obj.body, { status: 206, headers });
    }
    headers.set("content-length", String(obj.size));
    return new Response(obj.body, { status: 200, headers });
  },
};
