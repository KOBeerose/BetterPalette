"use strict";
// No-view command: Raycast's WindowManagement API (answered by the host, Extensions/ExtensionWindows.cs; the self-test
// runs it against the host's fake world of two monitors and four windows, so nothing on screen moves). The same calls
// as the Mac's @compat test (macos/Sources/SelfTest.swift); the HUD is a JSON report.
const api = require("@raycast/api");
const { WindowManagement, environment } = api;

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
	out.canAccess = environment.canAccess(WindowManagement);
	const desktops = await attempt(() => WindowManagement.getDesktops());
	out.desktops = Array.isArray(desktops) ? desktops.map((d) => `${d.id} ${d.size.width}x${d.size.height}${d.active ? " active" : ""} type=${d.type}`) : desktops;
	const wins = await attempt(() => WindowManagement.getWindowsOnActiveDesktop());
	out.windows = Array.isArray(wins)
		? wins.map((w) => `${w.id} ${w.application && w.application.name} ${JSON.stringify(w.bounds)} resizable=${w.resizable} desktop=${w.desktopId}${w.active ? " active" : ""}`)
		: wins;
	const active = await attempt(() => WindowManagement.getActiveWindow());
	out.activeWindow = active && active.id ? `${active.id} ${active.application.name}` : active;
	if (Array.isArray(wins) && wins.some((w) => w.id === "102")) {
		out.moveToDesktop2 = await attempt(() => WindowManagement.setWindowBounds({ id: "102", desktopId: "2", bounds: { position: { x: 10, y: 20 }, size: { width: 900 } } }));
		out.fullscreen = await attempt(() => WindowManagement.setWindowBounds({ id: "101", bounds: "fullscreen" }));
		out.resizeFixed = await attempt(() => WindowManagement.setWindowBounds({ id: "103", bounds: { size: { width: 500, height: 500 } } }));
		out.missingWindow = await attempt(() => WindowManagement.setWindowBounds({ id: "999", bounds: { position: { x: 0 } } }));
	}
	await api.showHUD(JSON.stringify(out));
}

module.exports = { default: run };
