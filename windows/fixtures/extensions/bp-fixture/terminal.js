"use strict";
// No-view command: runInTerminal (answered by the host, Extensions/ExtensionTerminal.cs). The self-test records the
// terminal it would open instead of opening one; a run for real always asks first.
const api = require("@raycast/api");

async function run() {
	const attempt = async (f) => {
		try {
			const v = await f();
			return v === undefined ? "ok" : String(v);
		} catch (e) {
			return "error: " + ((e && e.message) || e);
		}
	};
	const ran = await attempt(() => api.runInTerminal(["echo", "it's ok", "$HOME; & | ‘curly’"], { workingDirectory: "~", hold: true, title: "Fixture Terminal" }));
	const quoted = await attempt(() => api.runInTerminal(["echo", 'say "hi"']));
	const nowhere = await attempt(() => api.runInTerminal(["dir"], { workingDirectory: "C:\\no\\such\\bp-folder" }));
	await api.showHUD(`ran ${ran} · quote ${quoted} · folder ${nowhere}`);
}

module.exports = { default: run };
