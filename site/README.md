# site/: the public website

The landing page, the install scripts and a Cloudflare Worker that serves the downloads. No cookies, no analytics, and a CSP that keeps every request on the site's own origin. The manual is built into it under `/manual/`.

| Path | What |
|---|---|
| `landing/` | The static landing page (`index.html`, `style.css`, `main.js` with a live, typeable demo palette), `install.sh` and `install.ps1`, `_headers` (the CSP), `robots.txt`, `404.html`, `assets/` |
| `src/index.js` | The Worker: `/download*` streams zips and manifests from the R2 bucket, `/install.sh` and `/install.ps1` are served as text |
| `wrangler.jsonc` | Worker config: static assets from `./dist`, the R2 binding `DOWNLOADS` (bucket `betterpalette-downloads`) |
| `package.json`, `package-lock.json` | The pinned `wrangler` (install with `npm ci --ignore-scripts`) |
| `dist/` | Build output (generated) |

Build and deploy:

```bash
bash scripts/build-site.sh              # landing page + manual -> site/dist/ (view it through a server: it uses absolute paths)
bash scripts/deploy-site.sh login       # once per machine
bash scripts/deploy-site.sh --dry-run   # build and check, no upload
bash scripts/deploy-site.sh             # build and deploy
```

Releases (the zips) are not part of a site deploy: `scripts/publish-release.sh` uploads them to R2. See [.agent/releasing.md](../.agent/releasing.md).
