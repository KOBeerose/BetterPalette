"use strict";
// No-view command: reads a preference, counts runs in LocalStorage, copies to the clipboard and shows a HUD.
const api = require("@raycast/api");

async function hello() {
	const prefs = api.getPreferenceValues();
	const count = Number((await api.LocalStorage.getItem("count")) || 0) + 1;
	await api.LocalStorage.setItem("count", String(count));
	await api.Clipboard.copy(`${prefs.greeting} #${count}`);
	await api.showHUD(`${prefs.greeting} from the fixture (${count})`);
}

module.exports = { default: hello };
