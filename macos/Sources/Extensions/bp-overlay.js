// BetterPalette's additions to Vicinae's Raycast shim (vendor/vicinae-runtime, kept unmodified).
// Preloaded with `node -r` (ExtensionHost.swift); Node runs preloads in worker threads too, so this
// runs in each extension worker before the command loads.
//
// How it hooks in: the worker's patchRequire (.examples/vicinae/src/typescript/extension-manager/
// src/patch-require.ts:57-69) assigns Module.prototype.require to route "@raycast/api" to the
// compat module. We catch that assignment and wrap it, so "@raycast/api" resolves to the compat
// module with these exports replaced:
//   AI.ask (streamed), environment.canAccess(AI), getSelectedText (a real Error on failure),
//   getSelectedFinderItems, MenuBarExtra (+ Item/Section/Submenu/Separator as host elements),
//   showToast / Toast with primaryAction and secondaryAction, OAuth.PKCEClient's redirect URI.
//
// Requests go over the extension's own RPC transport (globalThis.vicinae.client.transport,
// extension-manager/src/proto/api.ts:22-58) with BetterPalette-only methods, answered by
// ExtensionHost.swift:
//   BP/aiAsk {id, prompt, creativity, model} → full answer; events BP/aiChunk {id, text} stream it
//   BP/aiCancel {id}
//   BP/getSelectedFinderItems {} → [path]
//   BP/toastActions {toastId, actions: [{id, title, shortcut, style}]}; event BP/toastAction {id}
"use strict";

const { isMainThread } = require("node:worker_threads");

if (!isMainThread) install();
else watchParent();

// The main thread (extension manager) exits when BetterPalette goes away: its stdin closes, or it is
// re-parented to launchd (crash, force quit, kill -9), so no orphaned Node processes are left behind.
function watchParent() {
	const parent = process.ppid;
	process.stdin.on("end", () => process.exit(0));
	process.stdin.on("close", () => process.exit(0));
	setInterval(() => {
		if (process.ppid !== parent || process.ppid === 1) process.exit(0);
	}, 2000).unref();
}

function install() {
	const Module = require("node:module");
	let current = Module.prototype.require;
	Object.defineProperty(Module.prototype, "require", {
		configurable: true,
		enumerable: false,
		get() {
			return current;
		},
		set(fn) {
			current = function (id) {
				const result = fn.call(this, id);
				return id === "@raycast/api" ? raycastApi(result) : result;
			};
			patchEnvironment();
		},
	});
}

const transport = () => globalThis.vicinae.client.transport;

// Raycast's native Swift/Rust modules, rewritten at install time from `import("swift:…")`
// (scripts/install-extension.sh). BetterPalette implements the ones it can natively.
globalThis.__bpNative = async (spec) => {
	if (/color-picker$/.test(spec)) {
		return {
			// {red, green, blue, alpha, colorSpace} in 0…1, or null if you pressed Esc.
			pickColor: () => bp("BP/pickColor", {}),
			pick_color: () => bp("BP/pickColor", {}),
			extractColor: () => Promise.reject(new Error("Extracting colours from images isn't available in BetterPalette yet")),
		};
	}
	throw new Error(`This command needs Raycast's native module ${spec}, which BetterPalette doesn't build`);
};
const bp = (method, params) => transport().request(method, params || {});
const toError = (e) => (e instanceof Error ? e : new Error((e && e.message) || String(e)));
const randomId = (prefix) => prefix + require("node:crypto").randomBytes(8).toString("hex");

let augmented;
let ours;

function raycastApi(base) {
	if (augmented) return augmented;
	ours = overrides(base);
	augmented = new Proxy(base, {
		get(target, prop, receiver) {
			if (typeof prop === "string" && Object.prototype.hasOwnProperty.call(ours, prop)) return ours[prop];
			return Reflect.get(target, prop, receiver);
		},
	});
	return augmented;
}

function patchEnvironment() {
	const environ = globalThis.vicinae && globalThis.vicinae.environ;
	if (!environ || environ.__bp) return;
	Object.defineProperty(environ, "__bp", { value: true });
	if (process.env.BP_COMMAND_MODE) environ.commandMode = process.env.BP_COMMAND_MODE;
	const canAccess = environ.canAccess;
	// AI goes to BetterPalette's own provider; with none set up, AI.ask explains how to pick one.
	environ.canAccess = (api) => (ours && api === ours.AI) || (typeof canAccess === "function" && canAccess(api));
}

function overrides(base) {
	const out = {};

	// MARK: AI
	const ask = (prompt, options) => {
		options = options || {};
		const id = randomId("ai_");
		const listeners = [];
		const sub = transport().subscribe("BP/aiChunk", (p) => {
			if (!p || p.id !== id) return;
			for (const l of listeners) {
				try {
					l(p.text);
				} catch (e) {
					console.error(e);
				}
			}
		});
		const promise = bp("BP/aiAsk", {
			id,
			prompt: String(prompt),
			creativity: options.creativity ?? null,
			model: options.model ?? null,
		}).then(
			(r) => {
				sub.unsubscribe();
				return typeof r === "string" ? r : (r && r.text) || "";
			},
			(e) => {
				sub.unsubscribe();
				throw toError(e);
			},
		);
		if (options.signal) {
			options.signal.addEventListener("abort", () => bp("BP/aiCancel", { id }).catch(() => {}), { once: true });
		}
		promise.on = (event, cb) => {
			if (event === "data" && typeof cb === "function") listeners.push(cb);
			return promise;
		};
		return promise;
	};
	out.AI = Object.assign({}, base.AI, { ask });

	// MARK: Selection
	out.getSelectedText = async () => {
		try {
			return await transport().request("UI/getSelectedText", {});
		} catch (e) {
			throw toError(e);
		}
	};
	out.getSelectedFinderItems = async () => {
		try {
			const paths = await bp("BP/getSelectedFinderItems", {});
			return (paths || []).map((path) => ({ path }));
		} catch (e) {
			throw toError(e);
		}
	};

	// MARK: MenuBarExtra: host elements, drawn as an NSMenu by ExtensionMenuBar.swift.
	const element = (type, name) => {
		const C = (props) => require("react").createElement(type, props);
		C.displayName = name;
		return C;
	};
	const Item = (props) => {
		const { alternate, ...rest } = props;
		const React = require("react");
		return React.createElement(
			"menu-bar-extra-item",
			rest,
			alternate ? React.createElement("menu-bar-extra-alternate", null, alternate) : null,
		);
	};
	Item.displayName = "MenuBarExtra.Item";
	const MenuBarExtra = element("menu-bar-extra", "MenuBarExtra");
	MenuBarExtra.Item = Item;
	MenuBarExtra.Section = element("menu-bar-extra-section", "MenuBarExtra.Section");
	MenuBarExtra.Submenu = element("menu-bar-extra-submenu", "MenuBarExtra.Submenu");
	MenuBarExtra.Separator = element("menu-bar-extra-separator", "MenuBarExtra.Separator");
	out.MenuBarExtra = MenuBarExtra;

	// MARK: Toast actions
	const handlers = new Map();
	let subscribed = false;
	const syncActions = async (toast) => {
		const actions = [];
		for (const [kind, a] of [["primary", toast.primaryAction], ["secondary", toast.secondaryAction]]) {
			if (!a || typeof a.onAction !== "function") continue;
			const id = `${toast.id}_${kind}`;
			handlers.set(id, () => a.onAction(toast));
			actions.push({ id, title: a.title || "Action", shortcut: a.shortcut || null, style: a.style || null });
		}
		if (!actions.length && !toast.__bpHadActions) return;
		toast.__bpHadActions = actions.length > 0;
		if (!subscribed) {
			subscribed = true;
			transport().subscribe("BP/toastAction", (p) => {
				const h = p && handlers.get(p.id);
				if (h) Promise.resolve().then(h).catch((e) => console.error(e));
			});
		}
		await bp("BP/toastActions", { toastId: toast.id, actions }).catch(() => {});
	};
	class Toast extends base.Toast {
		constructor(props) {
			super(props);
			let primary = props && props.primaryAction;
			let secondary = props && props.secondaryAction;
			Object.defineProperty(this, "__bpHadActions", { value: false, writable: true });
			Object.defineProperty(this, "primaryAction", {
				get: () => primary,
				set: (v) => {
					primary = v;
					syncActions(this);
				},
			});
			Object.defineProperty(this, "secondaryAction", {
				get: () => secondary,
				set: (v) => {
					secondary = v;
					syncActions(this);
				},
			});
		}
		async show() {
			await super.show();
			await syncActions(this);
		}
	}
	out.Toast = Toast;
	out.showToast = async (init, title = "", message) => {
		const toast = typeof init === "string" ? new Toast({ style: init, title, message }) : new Toast(init);
		await toast.show();
		return toast;
	};

	// MARK: Icon: Raycast names Vicinae's enum lacks (Icon.Globe, …) would be undefined; Raycast's
	// values are the kebab-case names, which ExtIcons maps to SF Symbols.
	if (base.Icon) {
		out.Icon = new Proxy(base.Icon, {
			get(target, prop, receiver) {
				if (typeof prop !== "string" || prop in target || !/^[A-Z]/.test(prop)) return Reflect.get(target, prop, receiver);
				return prop.replace(/([a-z0-9])([A-Z])/g, "$1-$2").replace(/([A-Z])([A-Z][a-z])/g, "$1-$2").toLowerCase();
			},
		});
	}

	// MARK: OAuth: our own redirect, never Raycast's (raycast.com/redirect, raycast://).
	const PKCE = base.OAuth && base.OAuth.PKCEClient;
	if (PKCE && PKCE.prototype) {
		PKCE.prototype.getRedirectURI = function () {
			return "betterpalette://oauth?package_name=Extension";
		};
	}

	return out;
}
