"use strict";
// AI tool (ROADMAP 6.15): what the host's wrapper (ExtensionTools.cs) calls with the AI's input. Reads a preference and
// copies to the clipboard (recorded in tests) to show it runs with the extension's own API, then returns a string.
const api = require("@raycast/api");

async function tool(input) {
	const prefs = api.getPreferenceValues();
	if (input.fail) throw new Error("asked to fail");
	const text = `${prefs.greeting}: ${input.text || ""}`;
	await api.Clipboard.copy(text);
	return input.asObject ? { echoed: text, length: text.length } : `echo ${text}`;
}

module.exports = { default: tool };
