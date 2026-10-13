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
//   showToast / Toast with primaryAction and secondaryAction, OAuth.PKCEClient's redirect URI,
//   WindowManagement and BrowserExtension (+ canAccess), trash (to the Trash, not `rm -r`),
//   open(target, application) with Raycast Application objects, showInFinder, Action.Open /
//   ShowInFinder / Trash, runInTerminal, Tool and captureMemorySnapshot. It also answers
//   `swift:`/`rust:` imports (require hook and __bpNative) with stubs whose implemented functions
//   go to the host.
//
// Requests go over the extension's own RPC transport (globalThis.vicinae.client.transport,
// extension-manager/src/proto/api.ts:22-58) with BetterPalette-only methods, answered by
// ExtensionHost.swift:
//   BP/aiAsk {id, prompt, creativity, model} → full answer; events BP/aiChunk {id, text} stream it
//   BP/aiCancel {id}
//   BP/getSelectedFinderItems {} → [path]
//   BP/toastActions {toastId, actions: [{id, title, shortcut, style}]}; event BP/toastAction {id}
//   BP/getActiveWindow, BP/getWindowsOnActiveDesktop, BP/getDesktops, BP/setWindowBounds (ExtensionWindows.swift)
//   BP/browserTabs, BP/browserContent {tabId, format, cssSelector} (ExtensionBrowser.swift)
//   BP/native {module, fn, args} (ExtensionNative.swift), BP/pickColor, BP/trash {paths}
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
				// Static `import … from "swift:…"` is bundled as require("swift:…"): answer it here.
				if (typeof id === "string" && /^(swift|rust):/.test(id)) return nativeModule(id);
				const result = fn.call(this, id);
				return id === "@raycast/api" ? raycastApi(result) : result;
			};
			patchEnvironment();
		},
	});
}

const transport = () => globalThis.vicinae.client.transport;

// Raycast's native Swift/Rust modules: dynamic `import("swift:…")` is rewritten at install time to
// __bpNative (scripts/install-extension.sh); static imports arrive through require above. Each module
// becomes an object of async functions: the ones BetterPalette implements go to the host (BP/native,
// ExtensionNative.swift; Color Picker's to BP/pickColor), any other rejects when called with a message
// naming the module, so only the commands that use it break.
const NATIVE = {
	SafariTabs: ["getLocalTabs"],
	fullscreen: ["fullScreen"],
	movecursor: ["moveCursor"],
	Location: ["getLocationFromAddress"],
	QuitAllButFocused: ["quitButFront"],
	contacts: ["fetchAllContacts"],
};
const nativeModules = new Map();
function nativeModule(spec) {
	if (nativeModules.has(spec)) return nativeModules.get(spec);
	const name = spec.replace(/^(swift|rust):/, "").replace(/\/+$/, "").split("/").pop();
	const impl = {};
	for (const fn of NATIVE[name] || []) {
		impl[fn] = (...args) => bp("BP/native", { module: name, fn, args }).catch((e) => Promise.reject(toError(e)));
	}
	if (name === "color-picker") {
		// {red, green, blue, alpha, colorSpace} in 0…1, or null if you pressed Esc.
		impl.pickColor = impl.pick_color = () => bp("BP/pickColor", {});
		impl.extractColor = () => Promise.reject(new Error("Extracting colours from images isn't available in BetterPalette yet"));
	}
	const missing = (fn) => () =>
		Promise.reject(new Error(`This command needs Raycast's native module ${spec} (${fn}), which BetterPalette doesn't build`));
	const mod = new Proxy(impl, {
		get(target, prop) {
			if (typeof prop !== "string") return undefined;
			if (Object.prototype.hasOwnProperty.call(target, prop)) return target[prop];
			if (prop === "then" || prop === "__esModule" || prop === "default" || prop === "toJSON") return undefined;
			return missing(prop);
		},
	});
	nativeModules.set(spec, mod);
	return mod;
}
globalThis.__bpNative = async (spec) => nativeModule(spec);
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
		has(target, prop) {
			return (typeof prop === "string" && Object.prototype.hasOwnProperty.call(ours, prop)) || Reflect.has(target, prop);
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
	// WindowManagement and BrowserExtension are answered by the host (it explains missing permissions).
	environ.canAccess = (api) =>
		(ours && (api === ours.AI || api === ours.WindowManagement || api === ours.BrowserExtension)) ||
		(typeof canAccess === "function" && canAccess(api));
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

	// MARK: WindowManagement (ExtensionWindows.swift, Accessibility): Raycast's shapes, with setWindowBounds.
	const call = (method) => async (params) => {
		try {
			return await bp(method, params || {});
		} catch (e) {
			throw toError(e);
		}
	};
	const DesktopType = { User: 0, FullScreen: 1, 0: "User", 1: "FullScreen" };
	out.WindowManagement = {
		DesktopType,
		getActiveWindow: () => call("BP/getActiveWindow")(),
		getWindowsOnActiveDesktop: () => call("BP/getWindowsOnActiveDesktop")(),
		getDesktops: () => call("BP/getDesktops")(),
		setWindowBounds: async (options) => {
			if (!options || options.id === undefined) throw new Error("setWindowBounds needs a window id");
			await call("BP/setWindowBounds")(options);
		},
	};

	// MARK: BrowserExtension (ExtensionBrowser.swift, Apple Events to the running browser).
	out.BrowserExtension = {
		getTabs: () => call("BP/browserTabs")(),
		getContent: (options) => {
			const o = options || {};
			return call("BP/browserContent")({
				format: o.format || "markdown",
				cssSelector: o.cssSelector ?? null,
				tabId: typeof o.tabId === "number" ? o.tabId : null,
			});
		},
	};

	// MARK: Files and apps
	// trash(): to the Trash (BP/trash), never Vicinae's `rm -r`.
	out.trash = async (path) => {
		const paths = (Array.isArray(path) ? path : [path]).map((p) => (p instanceof URL ? p.href : String(p)));
		await call("BP/trash")({ paths });
	};
	// open(target, application): Raycast's Application objects carry bundleId/path, not Vicinae's id.
	const appId = (app) => (!app ? undefined : typeof app === "string" ? app : app.bundleId || app.path || app.id || app.name);
	out.open = async (target, application) => {
		await call("Application/open")({ target: target instanceof URL ? target.href : String(target), appId: appId(application) });
	};
	out.showInFinder = async (path) => {
		await call("Application/showInFileBrowser")({ target: path instanceof URL ? path.href : String(path), select: true });
	};
	// Vicinae stubs unknown names (a throwing proxy), so check what the module really exports.
	if (!("runInTerminal" in base)) {
		out.runInTerminal = async (args, options) => {
			const o = options || {};
			await call("Application/runInTerminal")({
				opts: { cmdline: args, hold: !!o.hold, appId: o.appId, title: o.title, workingDirectory: o.workingDirectory },
			});
		};
	}
	// Actions whose Vicinae versions use the above internally (and Action.Open's `application` prop,
	// which Vicinae calls `app`).
	if (base.Action) {
		const React = () => require("react");
		const close = () => base.closeMainWindow && base.closeMainWindow().catch(() => {});
		const failed = (title) => (e) => base.showToast && base.showToast({ style: (base.Toast && base.Toast.Style && base.Toast.Style.Failure) || "failure", title, message: toError(e).message });
		const Open = ({ target, application, app, onOpen, ...props }) =>
			React().createElement(base.Action, {
				...props,
				onAction: () => {
					out.open(target, application || app).then(() => onOpen && onOpen(target), failed("Couldn't open"));
					close();
				},
			});
		const ShowInFinder = ({ path, onShow, title = "Show in Finder", ...props }) =>
			React().createElement(base.Action, {
				title,
				...props,
				onAction: () => {
					out.showInFinder(path).then(() => onShow && onShow(path), failed("Couldn't show in Finder"));
					close();
				},
			});
		const Trash = ({ paths, onTrash, title, ...props }) =>
			React().createElement(base.Action, {
				title: title || "Move to Trash",
				style: (base.Action.Style && base.Action.Style.Destructive) || "destructive",
				...props,
				onAction: async () => {
					try {
						await out.trash(paths);
						if (onTrash) onTrash(paths);
					} catch (e) {
						if (toError(e).message !== "Cancelled") failed("Couldn't move to the Trash")(e);
					}
				},
			});
		Open.displayName = "Action.Open";
		ShowInFinder.displayName = "Action.ShowInFinder";
		Trash.displayName = "Action.Trash";
		const replaced = { Open, ShowInFinder, Trash };
		out.Action = new Proxy(base.Action, {
			get(target, prop, receiver) {
				if (typeof prop === "string" && Object.prototype.hasOwnProperty.call(replaced, prop)) return replaced[prop];
				return Reflect.get(target, prop, receiver);
			},
		});
		out.OpenAction = Open;
		out.ShowInFinderAction = ShowInFinder;
		out.TrashAction = Trash;
	}
	// Raycast exports Vicinae's compat module lacks.
	if (!("captureMemorySnapshot" in base)) out.captureMemorySnapshot = async () => {};
	if (!("Tool" in base)) out.Tool = { Confirmation: {} };

	// MARK: OAuth: our own redirect, never Raycast's (raycast.com/redirect, raycast://).
	const PKCE = base.OAuth && base.OAuth.PKCEClient;
	if (PKCE && PKCE.prototype) {
		PKCE.prototype.getRedirectURI = function () {
			return "betterpalette://oauth?package_name=Extension";
		};
		// The host refuses sign-ins through Raycast's own OAuth service (and reports other failures) with a
		// plain object; uncaught, that crashed the command as "undefined". An Error keeps the message.
		const authorize = PKCE.prototype.authorize;
		if (typeof authorize === "function") {
			PKCE.prototype.authorize = async function (...args) {
				try {
					return await authorize.apply(this, args);
				} catch (e) {
					if (e instanceof Error) throw e;
					throw new Error((e && (e.message || e.error_description || e.error)) || String(e));
				}
			};
		}
	}

	return out;
}
