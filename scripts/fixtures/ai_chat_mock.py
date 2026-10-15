#!/usr/bin/env python3
# Mock AI provider for the Windows self-test of chat depth, context and built-in tools (127.0.0.1 only; prints its port).
# OpenAI-compatible (/v1/chat/completions) and Anthropic (/v1/messages), streamed or not. Every answer echoes what the
# request carried, so the test can check what was sent:
#   "echo model=… temperature=… reasoning=… thinking=… effort=… max_tokens=… images=<media types> context=<sources>
#    tools=<names> system-mark=<yes|no> last=<the last user text>"
# Built-in tools: a question with "@clipboard", "@files", "@snippets" or "@quicklinks" (OpenAI-compatible, not streamed, tools offered) first asks
# for clipboard__search / files__search / snippets__search / quicklinks__search with {"query": <the word after "find">}, then answers "tool said: <result>";
# "@<extension>" does the same with that extension's first tool and {"text": <the word after "find">}.
import json
import re
from http.server import BaseHTTPRequestHandler, HTTPServer


def text_of(content):
    if isinstance(content, str):
        return content
    if isinstance(content, list):
        return " ".join(p.get("text", "") for p in content if isinstance(p, dict) and p.get("type") == "text")
    return ""


def media_of(content):
    out = []
    if isinstance(content, list):
        for p in content:
            if not isinstance(p, dict):
                continue
            if p.get("type") == "image_url":
                url = p["image_url"]["url"]
                out.append(url[5:url.index(";")])
            if p.get("type") == "image":
                out.append(p["source"]["media_type"])
    return out


def echo(body, anthropic):
    messages = body.get("messages", [])
    users = [m for m in messages if m.get("role") == "user" and text_of(m.get("content"))]
    last = text_of(users[-1]["content"]) if users else ""
    media = media_of(users[-1]["content"]) if users else []
    system = body.get("system", "") if anthropic else " ".join(text_of(m.get("content")) for m in messages if m.get("role") == "system")
    sources = re.findall(r'<context source="([a-z]+)"', last)
    question = re.sub(r'<context source=.*?</context>\s*', "", last, flags=re.S).strip()
    tools = [t.get("name") or t.get("function", {}).get("name") for t in body.get("tools", [])]
    thinking = body.get("thinking") or {}
    return "echo model=%s temperature=%s reasoning=%s thinking=%s effort=%s max_tokens=%s images=%s context=%s tools=%s system-mark=%s page=%s last=%s" % (
        body.get("model"), body.get("temperature", (body.get("options") or {}).get("temperature", "-")), body.get("reasoning_effort", "-"),
        thinking.get("type", "-") + (":" + str(thinking["budget_tokens"]) if "budget_tokens" in thinking else ""),
        (body.get("output_config") or {}).get("effort", "-"), body.get("max_tokens", "-"), ",".join(media) or "-", ",".join(sources) or "-",
        ",".join(tools) or "-", "yes" if "MCP-INSTR-MARK" in system else "no", "yes" if "Hello from the test page" in last else "no", question)


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def send_json(self, obj):
        out = json.dumps(obj).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(out)))
        self.end_headers()
        self.wfile.write(out)

    def sse(self, events):
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.send_header("Connection", "close")
        self.end_headers()
        for e in events:
            self.wfile.write(("data: " + json.dumps(e) + "\n\n").encode())
            self.wfile.flush()
        self.close_connection = True

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        anthropic = self.path.endswith("/v1/messages")
        text = echo(body, anthropic)
        if anthropic:
            if body.get("stream"):
                half = len(text) // 2
                self.sse([{"type": "content_block_delta", "delta": {"type": "thinking_delta", "thinking": "hmm"}}]
                         + [{"type": "content_block_delta", "delta": {"type": "text_delta", "text": p}} for p in (text[:half], text[half:])])
            else:
                self.send_json({"content": [{"type": "thinking", "thinking": "", "signature": "x"}, {"type": "text", "text": text}]})
            return
        if body.get("stream"):
            half = len(text) // 2
            self.sse([{"choices": [{"delta": {"content": p}}]} for p in (text[:half], text[half:])])
            self.wfile.write(b"data: [DONE]\n\n")
            return
        messages = body.get("messages", [])
        names = [t["function"]["name"] for t in body.get("tools", [])]
        tool_msgs = [m for m in messages if m.get("role") == "tool"]
        user = " ".join(text_of(m.get("content")) for m in messages if m.get("role") == "user")
        for mention, tool in (("@clipboard", "clipboard__search"), ("@files", "files__search"), ("@snippets", "snippets__search"), ("@quicklinks", "quicklinks__search")):
            if mention in user and tool in names:
                if not tool_msgs:
                    word = re.search(r"find (\S+)", user)
                    call = {"id": "call_t", "type": "function", "function": {"name": tool, "arguments": json.dumps({"query": word.group(1) if word else ""})}}
                    return self.send_json({"choices": [{"message": {"role": "assistant", "content": None, "tool_calls": [call]}}]})
                return self.send_json({"choices": [{"message": {"role": "assistant", "content": "tool said: " + tool_msgs[-1]["content"]}}]})
        # An extension's tools (Windows, ExtensionTools.cs): "@bp-fixture find X" calls its first tool with {"text": X}.
        for mention in re.findall(r"@([\w-]+)", user):
            offered = [n for n in names if n.startswith(mention + "__")]
            if offered:
                if not tool_msgs:
                    word = re.search(r"find (\S+)", user)
                    call = {"id": "call_e", "type": "function", "function": {"name": offered[0], "arguments": json.dumps({"text": word.group(1) if word else ""})}}
                    return self.send_json({"choices": [{"message": {"role": "assistant", "content": None, "tool_calls": [call]}}]})
                return self.send_json({"choices": [{"message": {"role": "assistant", "content": "tool said: " + tool_msgs[-1]["content"]}}]})
        self.send_json({"choices": [{"message": {"role": "assistant", "content": text}}]})


server = HTTPServer(("127.0.0.1", 0), Handler)
print(server.server_address[1], flush=True)
server.serve_forever()
