#!/usr/bin/env bash
# Rebuild shared/bangs.json, the bang list both apps ship, from Kagi's bangs (MIT, kagisearch/bangs).
#   bash scripts/fetch-examples.sh   (once: clones kagi-bangs into .examples/)
#   bash scripts/update-bangs.sh
# Written in the compact form the apps read: {"c": [categories], "b": [[trigger or [triggers], name,
# category index, rank, url with %s]]}. Kagi's {{{s}}} becomes %s; it has no ranks, so every rank is 0.
# A build can use another list in that form instead: BANGS_JSON=... (macOS), -Bangs ... (Windows).
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SRC="${1:-$ROOT/.examples/kagi-bangs/data/bangs.json}"
[[ -f "$SRC" ]] || { echo "no $SRC: run scripts/fetch-examples.sh first" >&2; exit 1; }
python3 -I - "$SRC" "$ROOT/shared/bangs.json" <<'PY'
import json, sys
rows = json.load(open(sys.argv[1], encoding="utf-8"))
cats = sorted({r["c"] for r in rows if r.get("c")})
out = []
for r in rows:
    t, u = r.get("t"), r.get("u")
    if not t or not u or "{{{s}}}" not in u:
        continue
    triggers = [t] + [x for x in r.get("ts", []) if x and x != t]
    out.append([triggers if len(triggers) > 1 else t, r.get("s") or t,
                cats.index(r["c"]) if r.get("c") in cats else -1, 0, u.replace("{{{s}}}", "%s")])
json.dump({"c": cats, "b": out}, open(sys.argv[2], "w", encoding="utf-8"), ensure_ascii=False, separators=(",", ":"))
print(f"shared/bangs.json: {len(out)} bangs from {sys.argv[1]}")
PY
