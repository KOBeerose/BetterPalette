"use strict";
// No-view command: what the host says about the app the palette was opened over: Explorer's selected files
// (getSelectedFinderItems) and the frontmost application.
const api = require("@raycast/api");

async function describe() {
	let selection;
	try {
		const items = await api.getSelectedFinderItems();
		selection = items.map((item) => item.path).join(", ") || "nothing";
	} catch (error) {
		selection = `error ${error.message}`;
	}
	let front;
	try {
		const app = await api.getFrontmostApplication();
		front = `${app.name} at ${app.path}`;
	} catch (error) {
		front = `error ${error.message}`;
	}
	await api.showHUD(`Selected: ${selection} · Front: ${front}`);
}

module.exports = { default: describe };
