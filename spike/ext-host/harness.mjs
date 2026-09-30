// Feasibility check for "lift Vicinae's extension runtime": act as the host (what BetterPalette's
// Rust core would be), drive the unmodified extension-manager.js over stdio, load a Raycast
// extension built from source, and print what it renders. No Vicinae app involved.
//
//   node harness.mjs <node-runtime> <extension-manager.js> <extension-dir> <command> [seconds]
import { spawn } from "node:child_process";
import os from "node:os";
import path from "node:path";

const [runtime, managerJs, extDir, command, secs = "8"] = process.argv.slice(2);
const child = spawn(runtime, [managerJs], { stdio: ["pipe", "pipe", "inherit"] });

let nextId = 1;
const pending = new Map();
const call = (method, params) =>
  new Promise((resolve) => {
    const id = nextId++;
    pending.set(id, resolve);
    const body = Buffer.from(JSON.stringify({ jsonrpc: "2.0", id, method, params }));
    const head = Buffer.alloc(4);
    head.writeUInt32BE(body.length);
    child.stdin.write(Buffer.concat([head, body]));
  });

const stats = { messages: 0, methods: {}, firstRender: null, lastRender: null, renders: 0, crash: null };
const storage = new Map();
let sessionId = null;
const replyToExtension = (id, result) => {
  if (!sessionId) return;
  call("Manager/messageExtension", { session_id: sessionId, payload: JSON.stringify({ jsonrpc: "2.0", id, result }) });
};
// Minimal host services, i.e. what BetterPalette's core would implement from tsapi.fig.
const hostHandlers = {
  "Storage/get": ({ key }) => (storage.has(key) ? storage.get(key) : null),
  "Storage/set": ({ key, value }) => { storage.set(key, value); return null; },
  "Storage/remove": ({ key }) => { storage.delete(key); return null; },
  "Storage/clear": () => { storage.clear(); return null; },
  "Storage/list": () => Object.fromEntries(storage),
};
let buf = Buffer.alloc(0);
child.stdout.on("data", (chunk) => {
  buf = Buffer.concat([buf, chunk]);
  while (buf.length >= 4 && buf.length >= 4 + buf.readUInt32BE(0)) {
    const len = buf.readUInt32BE(0);
    const msg = JSON.parse(buf.subarray(4, 4 + len).toString("utf8"));
    buf = buf.subarray(4 + len);
    if (msg.id !== undefined && pending.has(msg.id)) { pending.get(msg.id)(msg.result); pending.delete(msg.id); continue; }
    if (msg.method === "Manager/extensionCrash") stats.crash = msg.params.reason;
    if (msg.method === "Manager/extensionMessage") {
      stats.messages++;
      let inner;
      try { inner = JSON.parse(msg.params.payload); } catch { inner = { method: "(non-json)" }; }
      const m = inner.method ?? (inner.result !== undefined ? "(reply)" : "(?)");
      stats.methods[m] = (stats.methods[m] ?? 0) + 1;
      if (/render/i.test(m)) {
        stats.renders++;
        const r = { at_ms: Date.now() - t0, payload: inner };
        if (!stats.firstRender) stats.firstRender = r;
        stats.lastRender = r;
      }
      if (inner.id !== undefined && inner.method) {
        const handler = hostHandlers[inner.method];
        replyToExtension(inner.id, handler ? handler(inner.params ?? {}) : null);
      }
    }
  }
});

const t0 = Date.now();
const support = path.join(os.tmpdir(), "bp-ext-harness");
const { session_id } = await call("Manager/load", {
  opts: {
    mode: "View", env: "Production", vicinae_path: support, entrypoint: path.join(extDir, `${command}.js`),
    is_raycast: true, command_name: command, extension_id: "local.svgl", extension_name: "svgl",
    owner_or_author_name: "harness", arguments: {}, preferences: {}, launch_context: {}, launch_type: "User",
    capabilities: { browserExtension: false, windowManagement: false, wallpaper: false, fileSearch: false },
  },
});
sessionId = session_id;
await call("Manager/ready", { session_id });

setTimeout(() => {
  const parse = (r) => { try { return JSON.parse(r.payload.params.json); } catch { return r?.payload?.params; } };
  const walk = (node, depth, out) => {
    if (!node || typeof node !== "object" || out.length > 16) return;
    const type = node.type ?? node.kind;
    if (type) out.push(`${"  ".repeat(depth)}${type}${node.props?.title ? ` "${String(node.props.title).slice(0, 50)}"` : ""}`);
    for (const c of node.children ?? []) walk(c, depth + 1, out);
  };
  const last = stats.lastRender ? parse(stats.lastRender) : null;
  const lines = [];
  walk(Array.isArray(last) ? last[0] : last?.root ?? last, 0, lines);
  const raw = JSON.stringify(last ?? {});
  console.log(JSON.stringify({ messages: stats.messages, methods: stats.methods, renders: stats.renders, crash: stats.crash,
    first_render_ms: stats.firstRender?.at_ms ?? null, last_render_ms: stats.lastRender?.at_ms ?? null,
    last_render_bytes: raw.length, list_items: (raw.match(/"(list-item|grid-item)"/g) || []).length }, null, 2));
  console.log("last render tree (first nodes):\n" + lines.join("\n"));
  if (!lines.length) console.log("raw start: " + raw.slice(0, 600));
  child.kill();
  process.exit(0);
}, Number(secs) * 1000);
