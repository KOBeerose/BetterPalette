"use strict";
// No-view command: Raycast's BrowserExtension API (answered by the host, Extensions/ExtensionBrowser.cs; the self-test
// runs it against the host's fake browsers, so no real browser is read). The HUD is a JSON report.
const api = require("@raycast/api");
const { BrowserExtension, environment } = api;

async function run() {
	const out = {};
	const attempt = async (f) => {
		try {
			const v = await f();
			return v === undefined ? "ok" : v;
		} catch (e) {
			return "error: " + ((e && e.message) || e);
		}
	};
	out.canAccess = environment.canAccess(BrowserExtension);
	const tabs = await attempt(() => BrowserExtension.getTabs());
	out.tabs = Array.isArray(tabs) ? tabs.map((t) => `${t.active ? "*" : "-"} ${t.title} <${t.url}>`) : tabs;
	if (Array.isArray(tabs)) {
		const again = await attempt(() => BrowserExtension.getTabs());
		out.sameIds = Array.isArray(again) && again.map((t) => t.id).join(",") === tabs.map((t) => t.id).join(",");
		out.uniqueIds = new Set(tabs.map((t) => t.id)).size === tabs.length && tabs.every((t) => typeof t.id === "number");
	}
	out.markdown = await attempt(() => BrowserExtension.getContent());
	out.text = await attempt(() => BrowserExtension.getContent({ format: "text" }));
	out.html = await attempt(() => BrowserExtension.getContent({ format: "html" }));
	const active = Array.isArray(tabs) ? tabs.find((t) => t.active) : null;
	const background = Array.isArray(tabs) ? tabs.find((t) => !t.active) : null;
	out.byId = active ? await attempt(() => BrowserExtension.getContent({ tabId: active.id, format: "text" })) : "no active tab";
	out.background = background ? await attempt(() => BrowserExtension.getContent({ tabId: background.id })) : "no background tab";
	out.selector = await attempt(() => BrowserExtension.getContent({ cssSelector: "h1", format: "text" }));
	out.badFormat = await attempt(() => BrowserExtension.getContent({ format: "pdf" }));
	out.unknownTab = await attempt(() => BrowserExtension.getContent({ tabId: 9999 }));
	await api.showHUD(JSON.stringify(out));
}

module.exports = { default: run };
