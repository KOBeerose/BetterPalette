"""A FAKE Claude Code / Codex CLI for the Windows self-test (AI.Cli.cs, SelfTestChecks.Cli.cs). Never the real CLIs.

Run as `python fake_cli.py claude|codex <the arguments BetterPalette passes>`. Prints canned output in the CLI's
format (`claude -p --output-format stream-json --include-partial-messages` lines, or `codex exec --json` JSONL
events) and records what it was given in $BP_FAKE_CLI_LOG as JSON: its argv, the raw command line, the working
directory, stdin and its pid.

$BP_FAKE_CLI_MODE:
  ok     (default) a short streamed answer with a non-ASCII character;
  tool   asks for a tool (Bash / a shell command), then waits: BetterPalette must kill it;
  slow   starts a child process (ping), streams one word, then waits: cancelling must kill both;
  error  the CLI's own error (not signed in / usage limit), exit code 1.
"""

import ctypes
import json
import os
import subprocess
import sys
import time

kind = sys.argv[1]
args = sys.argv[2:]
mode = os.environ.get("BP_FAKE_CLI_MODE", "ok")
stdin = sys.stdin.buffer.read().decode("utf-8")
child = None
if mode == "slow":
    ping = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "PING.EXE")
    child = subprocess.Popen([ping, "-n", "120", "127.0.0.1"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

log = os.environ.get("BP_FAKE_CLI_LOG")
if log:
    ctypes.windll.kernel32.GetCommandLineW.restype = ctypes.c_wchar_p
    record = {
        "args": args,
        "commandLine": ctypes.windll.kernel32.GetCommandLineW(),
        "cwd": os.getcwd(),
        "stdin": stdin,
        "pid": os.getpid(),
        "childPid": child.pid if child else 0,
    }
    with open(log, "w", encoding="utf-8") as f:
        json.dump(record, f, ensure_ascii=False)


def say(obj):
    sys.stdout.buffer.write((json.dumps(obj, ensure_ascii=False) + "\n").encode("utf-8"))
    sys.stdout.buffer.flush()


def delta(text):
    return {"type": "stream_event", "event": {"type": "content_block_delta", "index": 0, "delta": {"type": "text_delta", "text": text}}}


if kind == "claude":
    say({"type": "system", "subtype": "init", "session_id": "fake", "tools": [], "mcp_servers": [], "model": "claude-fake"})
    if mode == "tool":
        say({"type": "stream_event", "event": {"type": "content_block_start", "index": 0, "content_block": {"type": "tool_use", "id": "toolu_1", "name": "Bash", "input": {}}}})
        time.sleep(60)
    elif mode == "slow":
        say(delta("Thinking"))
        time.sleep(120)
    elif mode == "error":
        say({"type": "result", "subtype": "success", "is_error": True, "result": "Invalid API key \u00b7 Please run /login"})
        sys.exit(1)
    else:
        answer = "Bonjour from the fake CLI \u2713"
        say({"type": "stream_event", "event": {"type": "message_start", "message": {"id": "msg_1", "content": []}}})
        say({"type": "stream_event", "event": {"type": "content_block_start", "index": 0, "content_block": {"type": "text", "text": ""}}})
        say(delta("Bonjour "))
        say(delta("from the fake CLI \u2713"))
        say({"type": "assistant", "message": {"content": [{"type": "text", "text": answer}]}})
        say({"type": "result", "subtype": "success", "is_error": False, "result": answer})
else:
    say({"type": "thread.started", "thread_id": "fake"})
    say({"type": "turn.started"})
    if mode == "tool":
        say({"type": "item.started", "item": {"id": "item_0", "type": "command_execution", "command": "dir", "status": "in_progress"}})
        time.sleep(60)
    elif mode == "slow":
        say({"type": "item.updated", "item": {"id": "item_1", "type": "agent_message", "text": "Thinking"}})
        time.sleep(120)
    elif mode == "error":
        say({"type": "turn.failed", "error": {"message": "You have hit your usage limit."}})
        sys.exit(1)
    else:
        say({"type": "item.completed", "item": {"id": "item_0", "type": "reasoning", "text": "Thinking about it"}})
        say({"type": "item.updated", "item": {"id": "item_1", "type": "agent_message", "text": "Hello"}})
        say({"type": "item.completed", "item": {"id": "item_1", "type": "agent_message", "text": "Hello from Codex \u2713"}})
        say({"type": "turn.completed", "usage": {"input_tokens": 12, "cached_input_tokens": 0, "output_tokens": 5}})
sys.exit(0)
