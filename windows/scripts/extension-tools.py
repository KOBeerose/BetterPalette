#!/usr/bin/env python3
# The input schemas of a Raycast extension's AI tools (the manifest's `tools`), for windows\install-extension.ps1.
# Raycast's own build turns each tool's TypeScript `Input` type into a JSON schema; esbuild only strips types, so this
# reads the type from the source instead: `type Input = { … }` or `interface Input { … }` in src/tools/<name>.ts(x),
# each field's `/** comment */` as its description. string, number, boolean, string-literal unions (an enum), arrays of
# those, and optional fields (`name?:`) are understood; anything else is left untyped. Writes tools.json:
#   { "<tool>": { "input": <JSON schema> } }
# Usage: extension-tools.py <source dir> <out dir>. Only reads text; nothing in the source is run.
import json
import os
import re
import sys

src, out = sys.argv[1], sys.argv[2]
with open(os.path.join(src, "package.json"), encoding="utf-8") as f:
    manifest = json.load(f)

FIELD = re.compile(r"(?:readonly\s+)?(?P<name>[A-Za-z_$][\w$]*|\"[^\"]+\"|'[^']+')\s*(?P<opt>\?)?\s*:\s*(?P<type>[^;,\n/]+(?:\n\s*\|[^;,\n/]+)*)\s*[;,]?")


def fields(body):
    """(name, optional, type, doc) for each field, comments (/** */, /* */, //) taken as the next field's description."""
    i, doc, found = 0, None, []
    while i < len(body):
        if body[i].isspace():
            i += 1
        elif body.startswith("/*", i):
            j = body.find("*/", i + 2)
            j = len(body) if j < 0 else j
            doc = body[i + 2 : j].lstrip("*")
            i = j + 2
        elif body.startswith("//", i):
            j = body.find("\n", i)
            j = len(body) if j < 0 else j
            doc = body[i + 2 : j]
            i = j
        else:
            m = FIELD.match(body, i)
            if m:
                found.append((m.group("name").strip("\"'"), bool(m.group("opt")), m.group("type"), doc))
                doc = None
                i = m.end()
            else:
                i += 1
    return found


def body_of(text):
    """The `{ … }` of the Input type (balanced braces), or None."""
    m = re.search(r"(?:type\s+Input\s*=\s*|interface\s+Input\s*)\{", text)
    if not m:
        return None
    depth, start = 0, m.end() - 1
    for i in range(start, len(text)):
        if text[i] == "{":
            depth += 1
        elif text[i] == "}":
            depth -= 1
            if depth == 0:
                return text[start + 1 : i]
    return None


def schema_of(t):
    t = t.strip().rstrip(";,").strip()
    if t.endswith("[]"):
        return {"type": "array", "items": schema_of(t[:-2])}
    m = re.fullmatch(r"Array<(.+)>", t)
    if m:
        return {"type": "array", "items": schema_of(m.group(1))}
    parts = [p.strip() for p in t.split("|") if p.strip()]
    parts = [p for p in parts if p not in ("undefined", "null")]
    if parts and all(re.fullmatch(r"\"[^\"]*\"|'[^']*'", p) for p in parts):
        return {"type": "string", "enum": [p[1:-1] for p in parts]}
    if len(parts) == 1 and parts[0] in ("string", "number", "boolean"):
        return {"type": parts[0]}
    return {}


def doc_text(doc):
    lines = [re.sub(r"^\s*\*\s?", "", l).strip() for l in (doc or "").splitlines()]
    return " ".join(l for l in lines if l and not l.startswith("@")).strip()


tools = {}
for tool in manifest.get("tools") or []:
    name = tool.get("name") if isinstance(tool, dict) else None
    if not name or not re.fullmatch(r"[\w-]+", name):
        continue
    text = None
    for ext in ("ts", "tsx", "js", "jsx"):
        path = os.path.join(src, "src", "tools", name + "." + ext)
        if os.path.isfile(path):
            with open(path, encoding="utf-8", errors="replace") as f:
                text = f.read()
            break
    schema = {"type": "object", "properties": {}}
    body = body_of(text or "")
    if body is not None:
        required = []
        depth = 0
        flat = []
        # Only the top level of the Input type: nested object types are left untyped.
        for ch in body:
            if ch == "{":
                depth += 1
                if depth == 1:
                    flat.append("object")
                continue
            if ch == "}":
                depth -= 1
                continue
            if depth == 0:
                flat.append(ch)
        for key, optional, kind, doc in fields("".join(flat)):
            prop = {"type": "object"} if kind.strip() == "object" else schema_of(kind)
            doc = doc_text(doc)
            if doc:
                prop["description"] = doc
            schema["properties"][key] = prop
            if not optional and key not in required:
                required.append(key)
        if required:
            schema["required"] = required
    tools[name] = {"input": schema}

with open(os.path.join(out, "tools.json"), "w", encoding="utf-8") as f:
    json.dump(tools, f, indent=1)
print("  tools.json: %d tool(s)%s" % (len(tools), (": " + ", ".join(sorted(tools))) if tools else ""))
